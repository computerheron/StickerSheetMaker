"""Render a full-size sheet for the Windows printer, independent of the preview."""
import hashlib
import json
import struct
from pathlib import Path
import sys

import numpy as np
from PIL import Image, ImageChops, ImageDraw

if __name__ == '__main__':
    sys.path.insert(0, str(Path(__file__).resolve().parent))
import print_proof as proof
import sheet_view as view
import studio3 as s
import studio_marks
import rear_export


def _assigned_paths(blob, choices, unmarked=None):
    """Read the same validated source paths and ordering as the line editor."""
    import cut_paths
    import sheet_lines
    if not isinstance(choices, str) or not 1 <= len(choices) <= 4096 or set(choices) - set('rb-'):
        raise proof.ProofError('Invalid test print colors. Review the cut lines again.')
    if unmarked is not None:
        # Unmarked sheets never qualify for a cutter job. Their optional
        # proof ink uses the same closed paths and order as the line editor.
        lines = sheet_lines.preview(blob, unmarked)
        proof._require(len(lines) == len(choices) and all(row['closed'] for row in lines))
        return [(np.asarray(row['points'][:-1], dtype=float)/cut_paths.UNITS,
                 proof.RED if color == 'r' else proof.BLUE)
                for row, color in zip(lines, choices) if color != '-']
    job = sheet_lines.reassign(blob, choices)
    inks = ((job['red'], proof.RED), (job['blue'], proof.BLUE),
            (job['perimeter'], proof.RED if job['red_inner'] else proof.BLUE))
    return [(np.asarray(path[:-1], dtype=float)/cut_paths.UNITS, ink)
            for paths, ink in inks for path in paths]


def _studio(blob, doc, dpi, marks, dot, red, blue, choices, registration):
    """Only verified original images are printable, never a Studio thumbnail."""
    import studio_assignment
    import studio_background
    import studio_preview
    dims = studio_preview._page_size(doc)
    proof._require(dims in studio_marks.SUPPORTED)
    _, rects = studio_marks.layout(doc, *dims, registration)
    page, dot_points = studio_background.page(blob, *dims, dpi=dpi)
    scale = dpi/25.4
    pen = ImageDraw.Draw(page)
    if red or blue:
        lines = studio_assignment._read(blob, registration=registration)['lines']
        if choices is None:
            choices = ''.join({'red':'r', 'blue':'b', 'none':'-'}[line['color']] for line in lines)
        proof._require(len(lines) == len(choices) and set(choices) <= set('rb-'))
        for line, color in zip(lines, choices):
            if (red and color == 'r') or (blue and color == 'b'):
                xy = np.asarray(line['points'])*dpi/508
                pen.line(np.rint(xy).astype(int).ravel().tolist(),
                         fill=proof.RED if color == 'r' else proof.BLUE, width=max(1, round(.11*scale)))
    if dot and dot_points is not None:
        pen.polygon(np.rint(dot_points * scale).astype(int).ravel().tolist(), fill='#df0b17')
    if marks:
        proof._draw_marks(pen, rects, scale)
    return page


def render(blob, dpi, marks=True, dot=True, red=False, blue=False, *, choices=None, registration=None):
    """Use the native bitmap transforms. Visible cut overlays are opt-in calibration ink."""
    if type(dpi) is not int or not 300 <= dpi <= 720:
        raise proof.ProofError('Choose a print resolution from 300 through 720 dpi.')
    sections = s.sections(blob)
    doc, resource = sections[:2]
    rear = rear_export.read(sections)
    try:
        inner_red, _ = proof._profiles(sections)
        count, perimeter, has_dot = proof._template(doc, inner_red)
    except (ValueError, IndexError, KeyError, struct.error):
        if rear:
            raise proof.ProofError('The rear print layout is damaged. Rebuild the sheet.')
        return _studio(blob, doc, dpi, marks, dot, red, blue, choices, registration)
    if rear:
        proof._require(count == 1 and inner_red and not perimeter and choices is None)
    paper = s.paper_of(doc)
    layout, rects = proof._layout(doc, registration)
    crosses = inner_red and s.registration_crosses(doc)
    # Calibration ink is the printed scale, never the two center strokes.
    if crosses:
        red = blue = False
    assigned = None
    if choices is not None and (red or blue):
        unmarked = None if layout['registered'] else dict(
            registration_crosses=crosses, redKiss=inner_red, perimeter=perimeter)
        assigned = _assigned_paths(blob, choices, unmarked)
    artwork = proof._Artwork(resource, paper)

    target = tuple(round(dpi * v) for v in s.page_inches(paper))
    factor = 2 if dpi <= 360 else 1
    scale = dpi * factor / 25.4
    page = Image.new('RGB', tuple(v * factor for v in target), 'white')
    enabled = {proof.RED: red, proof.BLUE: blue}
    overlays = []
    copies = 0
    for group in view._groups(doc):
        proof._require(1 <= len(group) <= 3 and copies < count)
        paths, frame = group[:-1], group[-1]
        inks = tuple(s._stroke(rec) for rec in paths)
        proof._require(set(inks) <= enabled.keys() and len(inks) == len(set(inks)))
        artwork.place(frame, inks, page, scale)
        if assigned is None:
            overlays.extend((rec, ink) for rec, ink in zip(paths, inks) if enabled[ink])
        copies += 1
    proof._require(copies == count)
    artwork.finish()

    pen = ImageDraw.Draw(page)
    width = max(1, round(.11 * scale))
    for rec, ink in overlays:
        strokes = np.asarray(rear['strokes'])*scale if rear else proof._strokes(rec, scale, crosses)
        for points in strokes:
            view._stroke(pen, points, ink, width)
    edge, dot_points = s._sheet_guides(dot and has_dot, paper, s.saved_dot_flip(doc, paper))
    edge_ink = proof.RED if inner_red else proof.BLUE
    if assigned is not None:
        for points, ink in assigned:
            if enabled[ink]:
                view._stroke(pen, points * scale, ink, width)
    elif perimeter and enabled[edge_ink]:
        view._stroke(pen, edge * scale, edge_ink, width)
    if dot_points is not None:
        pen.polygon(np.rint(dot_points * scale).astype(int).ravel().tolist(), fill='#df0b17')
    if marks:
        proof._draw_marks(pen, rects, scale)
    if page.size != target:
        return page.resize(target, Image.Resampling.LANCZOS)
    return page


def _write(page, path):
    """Emit unpadded, top-down 24-bit BGR. The GDI caller aligns individual bands."""
    left, top, right, bottom = page.width, page.height, 0, 0
    # A pre-created empty temporary is fine, but never overwrite a document.
    target = Path(path)
    if target.exists() and target.stat().st_size:
        raise proof.ProofError('Choose an empty temporary print file.')
    with target.open('wb') as output:
        for y in range(0, page.height, 128):
            strip = page.crop((0, y, page.width, min(page.height, y + 128)))
            bounds = ImageChops.invert(strip).getbbox()
            if bounds:
                x0, y0, x1, y1 = bounds
                left, top = min(left, x0), min(top, y + y0)
                right, bottom = max(right, x1), max(bottom, y + y1)
            output.write(strip.tobytes('raw', 'BGR'))
    if not right:
        raise proof.ProofError('Nothing is visible on this sheet.')
    return dict(width=page.width, height=page.height, left=left, top=top, right=right, bottom=bottom)


def main(argv):
    try:
        argv, registration = proof.registration_args(argv)
        proof._require(len(argv) in (5, 6))
        source, expected, dpi, flags, output = argv[:5]
        choices = argv[5] if len(argv) == 6 else None
        flags = int(flags)
        proof._require(0 <= flags <= 15 and Path(output).resolve() != Path(source).resolve())
        blob = proof.read_blob(source)
        if hashlib.sha256(blob).hexdigest() != expected.lower():
            raise proof.ProofError('The sheet changed since preview. Reload the tab before printing.')
        with render(blob, int(dpi), *(bool(flags & bit) for bit in (1, 2, 4, 8)), choices=choices,
                    registration=registration) as page:
            result = _write(page, output)
    except proof.ProofError as exc:
        result = {'error': str(exc)}
    except OSError:
        result = {'error': 'Cannot read the sheet or write the temporary print image. Check available space.'}
    except Exception:
        result = {'error': 'Cannot render this project. Rebuild the sheet in Sticker Sheet Maker.'}
    print(json.dumps(result, separators=(',', ':')))
    return int('error' in result)


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
