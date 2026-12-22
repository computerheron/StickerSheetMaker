"""Display a generated sticker sheet with simulated registration marks.

The project already carries Studio's real registration settings. This raster
only illustrates them for the desktop viewer. It never becomes a cut object.
"""
import io
import math
import struct

import numpy as np
from PIL import Image, ImageDraw

import studio3 as s


def _registration(pen, doc, scale):
    style = s.registration_of(doc)
    if style == 'none':
        return
    reg = s.reg_at(doc)
    classic = style == 'classic'
    arm, width = struct.unpack_from('<2f', doc, reg+15)
    left, top, right, bottom = struct.unpack_from('<4f', doc, reg+31)
    stroke = max(2, round(width * scale))
    for x, dx in ((left, arm), (right, -arm)):
        for y, dy in ((top, arm), (bottom, -arm)):
            cx, cy = round(x * scale), round(y * scale)
            if classic and x == right and y == bottom:
                continue
            if classic and x == left and y == top:
                side = max(1, round(5 * scale))
                pen.rectangle((cx, cy, cx+side-1, cy+side-1), fill='black')
                continue
            end_x, end_y = round((x + dx) * scale), round((y + dy) * scale)
            # Square caps keep the outside corner solid even at low resolution.
            before, after = stroke // 2, (stroke - 1) // 2
            pen.rectangle((min(cx, end_x) - before, cy - before,
                           max(cx, end_x) + after, cy + after), fill='black')
            pen.rectangle((cx - before, min(cy, end_y) - before,
                           cx + after, max(cy, end_y) + after), fill='black')


def _groups(doc):
    """Yield native outer, inner and art records, skipping any disabled cuts."""
    table = s.table_at(doc)
    pos = table+9
    for _ in range(s.u(doc, table+5) + 1):
        end = s.end(doc, pos)
        if doc[pos + 11] == 5:
            yield s.group_children(doc[pos:end])
        pos = end


def _loops(rec, scale):
    offset = s.end(rec, 6) + 65
    stored = rec[offset:s.end(rec, offset)]
    for _, nodes in s.read_geometry(stored, False):
        yield s.flatten_outline(nodes, .18 / scale) * scale


def _tile(image, matrix, scale):
    # Keep the fast path for right angles. For other angles, map the
    # destination box back through the stored physical transform.
    width, height = np.linalg.norm(matrix, axis=0) * image.size * scale
    out = image.resize((max(1, round(width)), max(1, round(height))),
                       Image.Resampling.LANCZOS)
    quarters = math.atan2(matrix[1, 0], matrix[0, 0]) * 2 / math.pi
    if abs(quarters-round(quarters)) > 1.e-7:
        extent = matrix * image.size * scale
        offset = np.minimum(extent, 0).sum(axis=1)
        dims = tuple(np.maximum(1, np.ceil(np.abs(extent).sum(axis=1))).astype(int))
        inverse = np.linalg.inv(extent / out.size)
        affine = np.column_stack((inverse, inverse @ offset)).ravel()
        return out.transform(dims, Image.Transform.AFFINE, affine, Image.Resampling.BICUBIC)
    turn = round(quarters) % 4
    if not turn:
        return out
    return out.transpose((None, Image.Transpose.ROTATE_270, Image.Transpose.ROTATE_180,
                          Image.Transpose.ROTATE_90)[turn])


def _stroke(pen, points, ink, width):
    xy = np.rint(points).astype(int).ravel().tolist()
    pen.line(xy if len(xy)==4 else xy + xy[:2], fill=ink, width=width)


def render(blob, size=1200):
    """Return an antialiased PNG from a checked project, including the selected guides."""
    doc, resource = s.sections(blob)[:2]
    resources = s.read_bitmap_resources(resource)
    images = {}
    paper = s.paper_of(doc)
    media = s.page_inches(paper)
    dims = tuple(round(size * axis / max(media)) for axis in media)
    scale = 2*size / (max(media)*25.4)
    page = Image.new('RGB', tuple(2*n for n in dims), 'white')
    pen = ImageDraw.Draw(page)
    width = max(2, round(.24 * scale))
    guides = s._sheet_fixtures(doc)
    edge, dot = s._sheet_guides('red_dot' in guides, paper, s.saved_dot_flip(doc, paper))
    if 'outline' in guides:
        # The first Send color is always the kiss cut, even on older sheets.
        first = s._line_order(doc, s.end(doc, s._action_at(doc)))[0]
        _stroke(pen, edge * scale, s._sticker_colors(first == s.RED)[0], width)
    if dot is not None:
        pen.polygon(np.rint(dot * scale).astype(int).ravel().tolist(), fill='#df0b17')

    # Reuse the raster and sampled curves for each design and orientation.
    copies = {}
    for *paths, frame in _groups(doc):
        transform = struct.unpack_from('<6f', frame, s.end(frame, 6))
        colors = tuple(s._stroke(rec) for rec in paths)
        ref = s.bitmap_info(frame)[0]
        key = transform[:2] + transform[3:5] + (colors, ref)
        origin = np.asarray((transform[2], transform[5])) * scale
        if key not in copies:
            if ref not in images:
                with Image.open(io.BytesIO(resources[ref][1])) as original:
                    images[ref] = original.convert('RGBA')
            art = images[ref]
            matrix = np.asarray(key[:4]).reshape(2, 2)
            delta = np.minimum(matrix * art.size, 0).sum(axis=1) * scale
            strokes = [(loop - origin, ink) for rec, ink in zip(paths, colors)
                       for loop in _loops(rec, scale)]
            copies[key] = _tile(art, matrix, scale), delta, strokes
        tile, delta, strokes = copies[key]
        page.paste(tile, tuple(np.rint(origin + delta).astype(int)), tile)
        for points, ink in strokes:
            _stroke(pen, points + origin, ink, width)

    _registration(pen, doc, scale)
    result = io.BytesIO()
    page.resize(dims, Image.Resampling.LANCZOS).save(result, 'PNG', compress_level=1)
    return result.getvalue()
