"""Read a Sheet Maker project into one print preview and two optional cut overlays.

The legacy proof includes registration marks and the optional alignment dot.
The companion requests clean artwork plus independent vector guides. Neither
guide belongs to a cut mask.
"""
import base64
import hashlib
import io
import json
import math
from pathlib import Path
import struct
import sys

import numpy as np
from PIL import Image, ImageDraw

# The bundled interpreter uses an isolated search path for script launches.
if __name__ == '__main__':
    sys.path.insert(0, str(Path(__file__).resolve().parent))
import sheet_view as view
import studio3 as s
import studio_marks
import rear_export


RED, BLUE = '#FF0000', '#0000FF'
SIZE = 1680
MAX_BYTES = 96 * 1024 * 1024
MAX_PIXELS = 40_000_000


class ProofError(ValueError):
    pass


def _require(ok):
    if not ok:
        raise ProofError('Choose a supported .studio3 sheet or rebuild it in Sticker Sheet Maker.')


def _profiles(sections):
    """Resolve the actual stored carriage 1 profiles by ink, never by row number."""
    doc = sections[0]
    _require(doc[:13] == s.BLANK[:13] and len(doc) <= 32 * 1024 * 1024)
    _require(all(len(sections[k]) < 65536 for k in (10, 11, 13)))
    action = s._action_at(doc)
    idx = s.end(doc, action)
    _require(len(doc)-action < 65536 and s.u(doc, action+5) == 2 and s.u(doc, action+10) < 32)
    _require(s.u(doc, idx+5) < 32 and s.end(doc, idx) <= s.end(doc, 13))
    rows = s.sticker_settings(sections)['groups']
    _require(len(rows) == 3)
    return rows[0]['line'] == RED, {
        row['line']: [row[k] for k in ('force', 'speed', 'passes')]
        for row in rows if row['enabled']
    }


def _template(doc, red_kiss):
    """Reject unrelated pages or edited guides rather than drawing the wrong ones."""
    base = s.BASE_DOC
    paper = s.paper_of(doc)
    table = s.table_at(doc)
    _require(doc[79:s.end(doc, 79)] == s.page_record(paper, s.registration_of(doc)))
    guides = s._sheet_fixtures(doc)
    perimeter, dot = 'outline' in guides, 'red_dot' in guides
    _require(doc[table+9:s.outline_at(doc)] == base[975:s.OUTLINE_AT])
    stop = s.end(doc, table)
    after_edge = s.end(base, s.OUTLINE_AT)
    edge = s.perimeter_record(red_kiss, paper)
    tail = ((edge if perimeter else b'') + base[after_edge:s.DOT_AT] +
            (s.dot_record(paper, s.saved_dot_flip(doc, paper)) if dot else b'') +
            base[s.end(base, s.DOT_AT):s.end(base, 966)])
    _require(doc[stop-len(tail):stop] == tail)
    layers = s.u(base, 971) + 1 - len(s.FIXTURES)
    count = s.u(doc, table+5) + 1 - layers - len(guides)
    _require(0 < count <= 4096)
    return count, perimeter, dot


def _stroke_nodes(rec, crosses=False):
    """Bound curve subdivision before flattening data from a user-selected file."""
    _require(rec[11] == 2 and rec.startswith(s.cut_command('all'), 48))
    start = s.end(rec, 6) + 65
    stop = s.end(rec, start)
    _require(stop - start <= 256 * 1024)
    rings = s.read_geometry(rec[start:stop], False)
    _require(rings and sum(len(nodes) for _, nodes in rings) <= 8192)
    for closed, nodes in rings:
        _require((closed or (crosses and len(nodes)==2)) and nodes and np.max(np.abs(nodes)) <= 2*s.PAGE)
        coords = np.asarray(nodes).reshape(-1, 3, 2)
        _require(np.abs(np.diff(coords[:, 0], axis=0)).sum() +
                 np.abs(coords[:, 1:]).sum() < 100*s.PAGE)
        yield nodes


def _strokes(rec, scale, crosses=False):
    for nodes in _stroke_nodes(rec, crosses):
        points = np.asarray(nodes)[:, :2] if crosses else s.flatten_outline(nodes, .18 / scale)
        yield points * scale


class _Artwork:
    """Verify each design and use the same physical placement in all three readers."""
    def __init__(self, resource, paper):
        self.resources = s.read_bitmap_resources(resource)
        self.media = np.asarray(s.page_inches(paper)) * 25.4
        self.designs = {}
        self.tiles = {}
        self.cached = self.pixels = 0
        self.images = {}
        self.edges = {}
        total = 0
        for size, png in self.resources.values():
            if min(size) < 1 or math.prod(size) > MAX_PIXELS:
                raise ProofError('An embedded image exceeds the 40 megapixel preview limit.')
            total += math.prod(size)
            _require(total <= 4 * MAX_PIXELS)
            with Image.open(io.BytesIO(png), formats=['PNG']) as original:
                _require(original.size == size and not original.is_animated)
                original.verify()

    def _image(self, key):
        if key not in self.images:
            with Image.open(io.BytesIO(self.resources[key][1]), formats=['PNG']) as original:
                self.images[key] = original.convert('RGBA')
        return self.images[key]

    def _ink_edges(self, key):
        if key not in self.edges:
            alpha = np.asarray(self._image(key).getchannel('A')) > 0
            transpose = alpha.shape[0] > alpha.shape[1]
            if transpose:
                alpha = alpha.T
            rows = np.flatnonzero(alpha.any(axis=1))
            _require(len(rows) > 0)
            left = alpha.argmax(axis=1)[rows]
            right = alpha.shape[1] - 1 - alpha[:, ::-1].argmax(axis=1)[rows]
            points = np.column_stack((np.r_[left, right], np.tile(rows, 2)))
            self.edges[key] = points[:, ::-1] if transpose else points
        return self.edges[key]

    def _check_ink(self, key, matrix, origin):
        # A rotated PNG can have transparent corners outside the page. Test
        # both endpoints of every nonempty row, accounting for pixel area.
        low = origin + np.minimum(matrix, 0).sum(axis=1)
        high = origin + np.maximum(matrix, 0).sum(axis=1)
        offsets = self._ink_edges(key) @ matrix.T
        _require(np.all(offsets.min(axis=0) + low >= -.01) and
                 np.all(offsets.max(axis=0) + high <= self.media + .01))

    def place(self, frame, inks, page=None, scale=None):
        _require(len(frame) <= 4096 and frame.startswith(s.cut_command('ignore'), 32))
        info = s.bitmap_info(frame)
        _require(info and info[0] in self.resources)
        key = info[0]
        size = self.resources[key][0]
        _require(info[1:3] == size)
        a, b, x, c, d, y, *last = struct.unpack_from('<9f', frame, s.end(frame, 6))
        _require(last == [0, 0, 1])
        matrix = np.array(((a, b), (c, d)))
        origin = np.array((x, y))
        unit = math.hypot(a, c)
        # A proper rotation and uniform physical pixel size. No reflections,
        # skew, collapsed axes, or changes in profile between copies.
        _require(0 < unit * max(size) <= max(self.media) + .01 and
                 abs(a - d) <= unit * 1e-6 and abs(b + c) <= unit * 1e-6)
        saved, colors = self.designs.setdefault(key, (unit, inks))
        _require(colors == inks and math.isclose(saved, unit, rel_tol=1e-6))
        extent = matrix * size
        spans = np.abs(extent).sum(axis=1)
        corner = origin + np.minimum(extent, 0).sum(axis=1)
        _require(np.all(corner < self.media) and np.all(corner + spans > 0))
        if np.any(corner < -.01) or np.any(corner + spans > self.media + .01):
            self._check_ink(key, matrix, origin)
        if page is None:
            return
        # Full matrix and resource ID distinguish arbitrary rotations, even
        # when two different stickers share exactly the same pixel dimensions.
        ident = key, a, b, c, d
        tile = self.tiles.get(ident)
        if tile is None:
            tile = view._tile(self._image(key), matrix, scale)
            area = tile.width * tile.height
            if self.cached + area > MAX_PIXELS:
                self.tiles.clear()
                self.cached = 0
            self.tiles[ident] = tile
            self.cached += area
        self.pixels += tile.width * tile.height
        _require(self.pixels <= 12 * page.width * page.height)
        page.paste(tile, tuple(np.rint(corner * scale).astype(int)), tile)

    def finish(self):
        _require(self.designs.keys() == self.resources.keys())
        self.tiles.clear()
        self.images.clear()
        self.edges.clear()


def _encode(image):
    buf = io.BytesIO()
    image.save(buf, format='PNG', compress_level=1)
    return base64.b64encode(buf.getvalue()).decode('ascii')


def registration_args(argv):
    """Keep old positional command lines valid when no device override is supplied."""
    if argv[:1] == ['--registration']:
        _require(len(argv) >= 2 and argv[1] in s.REGISTRATIONS)
        return argv[2:], argv[1]
    return argv, None


def _layout(doc, registration=None):
    # An attached device may substitute a different pattern on a marked
    # sheet, but it cannot add registration to a deliberately unmarked one.
    disabled = s.registration_of(doc) == 'none'
    _require(registration is None or registration in s.REGISTRATIONS)
    _require(disabled or registration != 'none')
    data, rects = studio_marks.layout(doc, *s.page_inches(s.paper_of(doc)),
                                      None if disabled else registration)
    if disabled:
        _require(not data['registered'] and not rects and not data['marks'])
        data['registration'] = 'none'
    else:
        _require(data['registered'])
    return data, rects


def _guide_geometry(doc, scale, dot_points, registration=None):
    """Keep the physical dimensions of the guides independent of proof resolution."""
    unit = scale / 2
    _, rects = _layout(doc, registration)
    polygon = [] if dot_points is None else (dot_points * unit).ravel().tolist()
    return dict(markRects=[value * unit for value in rects], dotPoints=polygon)


def _draw_marks(pen, rects, scale):
    for x, y, w, h in np.asarray(rects).reshape(-1, 4) * scale:
        # Endpoints are inclusive. Small screens still need a visible mark.
        a, b = round(x), round(y)
        pen.rectangle((a, b, max(a, round(x+w)-1), max(b, round(y+h)-1)), fill='black')


def render(blob, size=SIZE, *, separate_guides=False, registration=None):
    """Render a full sheet, preserving all copies, rotations and free cutouts."""
    sections = s.sections(blob)
    doc = sections[0]
    red_kiss, profiles = _profiles(sections)
    count, perimeter, dot = _template(doc, red_kiss)
    rear = rear_export.read(sections)
    if rear:
        _require(count == 1 and red_kiss and not perimeter)
    cross_arm = s.registration_arm(doc) if red_kiss else 0
    crosses = cross_arm != 0
    paper = s.paper_of(doc)
    artwork = _Artwork(sections[1], paper)
    layout, rects = _layout(doc, registration)
    layout['cross_arm'] = cross_arm
    inches = s.page_inches(paper)
    target = tuple(round(size * v / max(inches)) for v in inches)
    scale = 2 * size / (max(inches) * 25.4)
    page = Image.new('RGB', tuple(2*v for v in target), 'white')
    pen = ImageDraw.Draw(page)
    masks = {}
    width = max(2, round(.24 * scale))

    def stroke(ink, points):
        if ink not in masks:
            masks[ink] = Image.new('L', page.size)
        view._stroke(ImageDraw.Draw(masks[ink]), points, 255, width)

    edge, dot_points = s._sheet_guides(dot, paper, s.saved_dot_flip(doc, paper))
    if perimeter:
        stroke(RED if red_kiss else BLUE, edge * scale)

    colors = set()
    copies = 0
    for group in view._groups(doc):
        _require(1 <= len(group) <= 3 and copies < count)
        paths, frame = group[:-1], group[-1]
        inks = tuple(s._stroke(rec) for rec in paths)
        _require(set(inks) <= {RED, BLUE} and len(set(inks)) == len(inks))
        colors.update(inks)
        artwork.place(frame, inks, page, scale)
        for rec, ink in zip(paths, inks):
            strokes = np.asarray(rear['strokes'])*scale if rear else _strokes(rec, scale, crosses)
            for points in strokes:
                stroke(ink, points)
        copies += 1
    _require(copies == count)
    artwork.finish()
    guides = {}
    if separate_guides:
        guides = _guide_geometry(doc, scale, dot_points, registration)
    else:
        if dot:
            pen.polygon(np.rint(dot_points * scale).astype(int).ravel().tolist(), fill='#df0b17')
        _draw_marks(pen, rects, scale)
    if rear:
        copies = rear['copies']
        guides.update(side='rear', front_sha256=rear['front_sha256'])

    def layer(ink):
        if ink not in masks:
            return ''
        # Downsample the mask before introducing RGB to avoid dark halos.
        alpha = masks[ink].resize(target, Image.Resampling.LANCZOS)
        image = Image.new('RGBA', alpha.size, ink)
        image.putalpha(alpha)
        return _encode(image)

    return dict(copies=copies, red=profiles[RED], blue=profiles[BLUE], registration_crosses=crosses, **layout,
                hasRed=RED in masks, hasBlue=BLUE in masks,
                redSticker=RED in colors, blueSticker=BLUE in colors, redKiss=red_kiss,
                perimeter=perimeter, dot=dot,
                art=_encode(page.resize(target, Image.Resampling.LANCZOS)),
                redLayer=layer(RED), blueLayer=layer(BLUE), **guides)


def read_blob(path):
    path = Path(path)
    _require(path.suffix.lower() == '.studio3' and path.is_file())
    length = path.stat().st_size
    if length > MAX_BYTES:
        raise ProofError('The project exceeds the 96 MB preview limit.')
    with path.open('rb') as source:
        blob = source.read(length+1)
    _require(len(blob) == length)
    return blob


def read(path, *, separate_guides=False, registration=None):
    path = Path(path)
    _require(path.suffix.lower() == '.studio3' and path.is_file())
    blob = None
    try:
        blob = read_blob(path)
        result = render(blob, separate_guides=separate_guides, registration=registration)
    except Exception:
        if blob is not None and (rear_export.TAG in blob or rear_export.NAME.encode() in blob):
            # A damaged rear must not fall back to treating its print-only
            # artwork as a candidate path in the Studio line editor.
            raise ProofError('Rebuild the rear sheet in Sheet Maker before opening it.')
        # Only the interactive reader can fall back to a saved Studio preview.
        # The actual-size print renderer and cut extractor stay strict.
        if not separate_guides:
            raise
        import studio_preview
        try:
            if blob is None:
                with path.open('rb') as stream:
                    preview = studio_preview.read(stream, guides=True, registration=registration)
            else:
                with io.BytesIO(blob) as stream:
                    preview = studio_preview.read(stream, guides=True, registration=registration)
            if blob is not None:
                try:
                    import studio_assignment
                    preview.update(studio_assignment.preview(blob, registration=registration))
                except Exception:
                    # A malformed vector or unsupported Studio feature must
                    # not prevent the saved document image from opening.
                    pass
                # A saved thumbnail can be cropped. Only original images with
                # verified placements qualify for full-resolution printing.
                try:
                    import studio_background
                    dims = preview['width_in'], preview['height_in']
                    page, dot = studio_background.page(blob, *dims)
                    points = [] if dot is None else (dot / (np.array(dims)*25.4)).ravel().tolist()
                    printable = dims in studio_marks.SUPPORTED
                    preview.update(art=_encode(page), page_art=True, studio_dot=points,
                                   studio_printable=printable, sha256=hashlib.sha256(blob).hexdigest(),
                                   note=('Original artwork. No editable cut paths.' if printable else
                                         'Open in Studio to print this paper size.'))
                except Exception:
                    pass
            return dict(studioOnly=True, name=path.name, **preview)
        except ValueError as exc:
            raise ProofError('This is not a readable Silhouette Studio project.') from exc
    result['name'] = Path(path).name
    if separate_guides:
        result['sha256'] = hashlib.sha256(blob).hexdigest()
        if result.get('side') == 'rear':
            result['lines'] = []
            return result
        try:
            import sheet_lines
            result['lines'] = sheet_lines.preview(blob, result)
        except (ValueError, IndexError, OverflowError, struct.error):
            # Preserve a readable preview if the editor's point limit is exceeded.
            result['lines'] = []
    return result


def main(argv):
    try:
        argv, registration = registration_args(argv)
        separate = len(argv) == 2 and argv[0] == '--separate-guides'
        _require(separate or len(argv) == 1)
        answer = read(argv[-1], separate_guides=separate, registration=registration)
    except ProofError as error:
        answer = {'error': str(error)}
    except OSError:
        answer = {'error': 'Could not read the sheet. Check the file and its embedded image.'}
    except Exception:
        answer = {'error': 'This sheet is damaged or unsupported. Generate a new sheet in Sticker Sheet Maker.'}
    print(json.dumps(answer, ensure_ascii=True, separators=(',', ':')))


if __name__ == '__main__':
    main(sys.argv[1:])
