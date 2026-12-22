"""Read editable paths from a Studio document, independent of its preview.

Native display nodes already include all parent transforms. Use the editable
copy as an independent check and never apply a parent matrix twice. An object
ID can occur more than once after copying a group in Studio. Preserve paint
order, including subpaths, to give each occurrence a separate assignment.
"""
import struct
import numpy as np

import studio3 as s
import studio_marks
import studio_preview


MAX_LINES = 4096
MAX_POINTS = 200_000
UNITS = 20  # absolute page steps per mm
TOLERANCE = .012  # mm, same chord error as Sheet Maker's cut extractor
_EDGE = next(k for k, v in s.FIXTURES.items() if v[0] == 'outline')
_DOT = next(k for k, v in s.FIXTURES.items() if v[0] == 'red_dot')
_REFERENCE_EDGE, _REFERENCE_DOT = s._sheet_guides()
_TEXTURE = bytes(12) + s.pk('BBB3fBBB', 8, 0, 4, 1, 1, 0, 0, 1, 0)
_IDENTITY = s.pk('B9f', 1, 1, 0, 0, 0, 1, 0, 0, 0, 1)


def _check(condition):
    if not condition:
        raise ValueError('Unrecognized Studio vector data.')


def _texture(rec, fill):
    """Read Studio's pixel-to-local transform, including scaled or translated fills."""
    key, pos = s._read_string(rec, fill+1)
    start = pos + len(_TEXTURE) + len(_IDENTITY)
    stop = start + len(_IDENTITY)
    _check(1 <= len(key) <= 260 and rec.startswith(_TEXTURE + _IDENTITY, pos)
           and rec[start] == 1 and rec.startswith(_IDENTITY, stop)
           and stop + len(_IDENTITY) <= s.end(rec, 17))
    texture = np.array(struct.unpack_from('<9f', rec, start+1)).reshape(3, 3)
    _check(np.array_equal(texture[2], [0, 0, 1]) and np.max(np.abs(texture)) <= 1e7
           and abs(np.linalg.det(texture)) >= 1e-12)
    return key, texture


def _actions(doc, stop, root):
    """Read the selected Send mode and each row's enable bit, not the UI highlight."""
    try:
        start = s.end(doc, stop)
        end = s.end(doc, start)
        _check(end <= root and end-start < 4*1024*1024)
        mode = s.u(doc, start+5)
        rows, _, _ = s._action_rows(doc[start:end])
        flags = {}
        for key, body in rows.items():
            _, pos = s._read_string(body, 0)
            if pos < len(body) and body[pos] in (0, 1):
                flags[key] = 'red' if body[pos] else 'blue'
        return mode, flags
    except (IndexError, ValueError, struct.error):
        return None, {}


def _style(rec, mode, flags, *, drawing=False):
    """A style includes both the Simple command and the stroke used in Line mode."""
    _check(rec[23] in (0, 1))
    start = 48 if rec[23] else 32
    end = s.end(rec, start) if rec[start] else start+1
    command = s._read_string(rec, start+5)[0] if rec[start] else b''
    fill = end+1
    for _ in range(2):
        fill = s._read_string(rec, fill)[1]+1
    fill -= 1
    _check(fill < s.end(rec, 17) <= 12+s.u(rec, 12))
    if drawing and rec[fill] not in (0, 5) and _DOT not in rec:
        raise ValueError('Unknown Studio fill.')
    if mode == 6:
        key = {b'': b'@cnon:', b'cut': b'@ccut:', b'cutunion': b'@cced:'}.get(command)
    elif mode == 2:
        stroke = s._stroke(rec)
        key = b'@line:' + stroke[1:].encode('ascii') if stroke else s.NO_LINE
    else:
        key = None
    return flags.get(key, 'none'), fill if rec[fill] == 5 else None


def _records(doc, table, stop):
    count = struct.unpack_from('<i', doc, table+5)[0]+1
    _check(0 <= count <= 20000)
    pos = table+9
    for _ in range(count):
        end = s.end(doc, pos)
        _check(pos+12 <= end <= stop)
        yield doc[pos:end]
        pos = end
    _check(pos == stop)


def _matrix(rec, parent):
    tr = s.end(rec, 6)
    local = np.array(struct.unpack_from('<9f', rec, tr)).reshape(3, 3)
    _check(np.array_equal(local[2], [0, 0, 1]) and np.max(np.abs(local)) <= 1e7)
    matrix = parent @ local
    _check(np.max(np.abs(matrix)) <= 1e7)
    return matrix


def _geometry(rec, matrix):
    tr = s.end(rec, 6)
    begin = 12+s.u(rec, 12)
    end = s.end(rec, tr+65)
    _check(0 < tr-begin < 4*1024*1024 and end-tr < 4*1024*1024)
    local = s.read_geometry(rec[begin:tr], True)
    page = s.read_geometry(rec[tr+65:end], False)
    _check(len(local) == len(page) <= MAX_LINES)
    for (lc, source), (pc, display) in zip(local, page):
        _check(lc == pc and 2 <= len(source) == len(display) <= 16384)
        # Handle vectors transform linearly. Only anchors take the translation.
        transformed = np.array(source).reshape(-1, 3, 2) @ matrix[:2, :2].T
        transformed[:, 0] += matrix[:2, 2]
        _check(np.max(np.abs(transformed.reshape(-1, 6)-display)) <= .002)
    name, pos = s._read_string(rec, s.end(rec, end+9))
    uid, _ = s._read_string(rec, pos+4)
    name = ''.join(c for c in name[:160].decode('utf-8', 'replace') if c.isprintable()).strip()
    return local, page, name[:64], uid


def _curve(nodes, closed):
    arr = np.array(nodes, dtype=float)
    # Bound subdivision work even on damaged files with extreme handle lengths.
    _check(np.max(np.abs(arr)) <= 25400 and
           np.abs(np.diff(arr[:, :2], axis=0)).sum()+np.abs(arr[:, 2:]).sum() <= 200000)
    if not closed:
        # The existing flattener emits segment starts, never the repeated end.
        # A straight dummy last-to-first segment therefore adds just the final
        # endpoint, with no closing move or extra curved samples.
        arr[0, 2:4] = arr[-1, 4:6] = 0
    return s.flatten_outline(arr, TOLERANCE)


def _grid(points, closed):
    _check(2 <= len(points) <= MAX_POINTS and np.max(np.abs(points)) <= 25400)
    xy = np.rint(points*UNITS).astype(np.int64)
    keep = np.any(xy != np.roll(xy, 1, axis=0), axis=1)
    if not closed:
        keep[0] = True
    xy = xy[keep]
    _check(len(xy) >= (3 if closed else 2))
    dx, dy = (xy - np.roll(xy, 1, axis=0)).T
    ex, ey = np.roll(dx, -1), np.roll(dy, -1)
    keep = (dx*ey != dy*ex) | (dx*ex+dy*ey <= 0)
    if not closed:
        keep[0] = keep[-1] = True
    xy = xy[keep]
    _check((3 if closed else 2) <= len(xy) <= 16384)
    points = xy.tolist()
    if closed:
        points.append(points[0].copy())
    return points


def _rectangular(nodes):
    """Recognize a source frame even if a resave inserted extra edge nodes."""
    if len(nodes) < 4:
        return False
    a = np.array(nodes)
    p = a[:, :2]
    q = np.roll(p, -1, axis=0)
    handles = np.stack([p, q, p + a[:, 4:], np.roll(p + a[:, 2:4], -1, axis=0)])
    sides = ((np.abs(handles-p.min(axis=0)) < .001).all(axis=0) |
             (np.abs(handles-p.max(axis=0)) < .001).all(axis=0))
    return bool(sides.any(axis=1).all())


def _outer_clips(local, page):
    """A hole inside a bitmap clip is not the outside edge of the artwork."""
    _check(len(page) <= 128)
    rings = []
    total = 0
    for closed, nodes in page:
        _check(closed)
        xy = _curve(nodes, True)
        total += len(xy)
        _check(total <= MAX_POINTS)
        rings.append(s._CheckRing(xy))
    for ring, (_, source) in zip(rings, local):
        if not any(other is not ring and other.left < ring.left and other.top < ring.top
                   and other.right > ring.right and other.bottom > ring.bottom
                   and other.contains(ring.p[0]) for other in rings):
            _check(not _rectangular(source))
            yield ring.p


class _Reader:
    def __init__(self, sections, draw_image=None):
        self.lines = []
        self.remaining = MAX_POINTS
        self.shapes = 0
        self.skipped = 0
        self.unknown = 0
        self.artwork = None
        self.resources = sections[1]
        self.draw_image = draw_image
        self.dot = None

    def add(self, name, color, xy, closed, perimeter=False, artwork=False):
        points = _grid(xy, closed)
        if len(self.lines) >= MAX_LINES or len(points) > self.remaining:
            raise OverflowError('Too many Studio vectors.')
        self.remaining -= len(points)
        if artwork:
            label = 'Artwork edge'
        elif perimeter:
            label = 'Sheet perimeter'
        else:
            label = name or ('Closed path' if closed else 'Open path')
        self.lines.append(dict(name=label, color=color, points=points, closed=bool(closed),
                               perimeter=bool(perimeter), artwork=artwork))
        if color == 'none' and not artwork:
            self.unknown += 1

    def trace(self, key, texture, local, matrix):
        """A rectangular bitmap frame is never a path. Use verified alpha only."""
        inverse = np.linalg.inv(texture)
        corners = np.array(local[0][1])[:, :2] @ inverse[:2, :2].T + inverse[:2, 2]
        width, height = np.rint(corners.max(axis=0)).astype(int)
        _check(0 < width <= 65535 and 0 < height <= 65535 and
               np.max(np.abs(corners.min(axis=0))) < .001 and
               np.max(np.abs(corners.max(axis=0)-[width, height])) < .001)
        if self.artwork is None:
            from studio_artwork import Artwork
            self.artwork = Artwork(self.resources)
        scale = float(np.max(np.linalg.norm(matrix[:2, :2], axis=0)))
        shapes = self.artwork.edges(key, int(width), int(height), physical_scale=scale)
        if not shapes and key not in self.artwork.entries:
            self.skipped += 1
        for points in shapes:
            xy = np.asarray(points, dtype=float) @ matrix[:2, :2].T + matrix[:2, 2]
            self.add('', 'none', xy, True, artwork=True)

    def visit(self, rec, parent, depth=0):
        self.shapes += 1
        if self.shapes > 20000 or depth > 16:
            raise OverflowError('Too many nested Studio objects.')
        try:
            if rec[11] == 36:  # layer boundaries have no geometry
                return
            matrix = _matrix(rec, parent)
            if rec[11] == 5:  # groups carry their own unrelated Simple command
                # A flat group with one placed image can identify its sticker
                # outlines. Never group by name, repeated object IDs or size.
                children = s.group_children(rec)
                start, skipped = len(self.lines), self.skipped
                designs = []
                for child in children:
                    design = self.visit(child, matrix, depth+1)
                    if design:
                        designs.append(design)
                if (len(designs) == 1 and skipped == self.skipped
                        and not any(child[11] == 5 for child in children)):
                    for line in self.lines[start:]:
                        if line['closed'] and not line['perimeter']:
                            line['design'] = designs[0]
                return
            _check(rec[11] in (0, 1, 2))
            color, fill = _style(rec, self.mode, self.flags, drawing=self.draw_image is not None)
            if self.draw_image is not None and fill is None and _DOT not in rec:
                return
            local, page, name, uid = _geometry(rec, matrix)
            if uid == _DOT:
                if len(page) == 1 and page[0][0] and len(page[0][1]) == 4:
                    dot = s.flatten_outline(page[0][1], .001)
                    if (np.all(dot >= 0) and np.all(dot <= self.mm)
                            and np.all(np.abs(np.ptp(dot, axis=0)-np.ptp(_REFERENCE_DOT, axis=0)) < .02)):
                        self.dot = dot
                return
            if fill is not None:
                key, texture = _texture(rec, fill)
                start = len(self.lines)
                placed = matrix @ texture
                _check(np.max(np.abs(placed)) <= 1.e7)
                if self.draw_image is not None:
                    self.draw_image(key, placed, page)
                elif len(local) == 1 and local[0][0] and _rectangular(local[0][1]):
                    self.trace(key, texture, local, placed)
                else:
                    for xy in _outer_clips(local, page):
                        self.add('', 'none', xy, True, artwork=True)
                        if s._stroke(rec):
                            self.lines[-1]['clip'] = True
                if self.draw_image is None:
                    design = key.hex()
                    for line in self.lines[start:]:
                        line['design'] = design
                    return design
                return
            for closed, nodes in page:
                xy = _curve(nodes, closed)
                if closed and len(nodes) == 4:
                    # Also protect a duplicated alignment dot whose ID changed.
                    box = s.bounds([(True, nodes)])
                    if np.any(np.max(np.abs(self.dot_boxes-box), axis=1) < .02):
                        continue
                # The stepped perimeter can be shortened for Letter or have
                # three notches on classic pages. Keep it last in a cut job.
                perimeter = (closed and len(page) == 1 and (
                    uid == _EDGE or
                    (len(xy) == len(_REFERENCE_EDGE) and np.max(np.abs(xy-_REFERENCE_EDGE)) < .002)
                    or (len(xy) in (10, 12) and self.mark_box is not None
                        and np.max(np.abs(np.r_[xy.min(axis=0), xy.max(axis=0)]-self.mark_box)) < 1)))
                self.add(name, color, xy, closed, perimeter)
        except (ValueError, IndexError, struct.error, ImportError, OSError, FloatingPointError):
            self.skipped += 1

    def run(self, doc, registration=None):
        _check(doc[:13] == b'silhouette05;')
        root = s.end(doc, 13)
        page = s.end(doc, 18)
        page_end = s.end(doc, page)
        dims = studio_preview._page_size(doc)
        self.mm = np.array(dims) * 25.4
        self.dot_boxes = _dot_boxes(self.mm)
        layout, _ = studio_marks.layout(doc, *dims, registration)
        self.mark_box = None
        if layout['registered']:
            (left, top), (right, _), (_, bottom) = layout['marks'][:3]
            self.mark_box = np.array([left, top, right, bottom]) / UNITS
        table = s.end(doc, s.end(doc, page_end))
        stop = s.end(doc, table)
        _check(stop <= root)
        self.mode, self.flags = _actions(doc, stop, root)
        for rec in _records(doc, table, stop):
            self.visit(rec, np.eye(3))
        notes = []
        if self.skipped:
            notes.append('Some objects or effects could not be imported.')
        if self.unknown:
            notes.append('Unrecognized cut actions start with no color.')
        dot = [] if self.dot is None else (self.dot/self.mm).ravel().tolist()
        return dict(lines=self.lines, line_note=' '.join(notes), studio_dot=dot, **layout)


def _dot_boxes(mm):
    """Exclude duplicates in the front corner and both rear flip positions."""
    lo, hi = _REFERENCE_DOT.min(axis=0), _REFERENCE_DOT.max(axis=0)
    boxes = np.tile(np.r_[lo, hi], (3, 1))
    for axis in (0, 1):
        boxes[axis+1, axis::2] = mm[axis]-np.array([hi[axis], lo[axis]])
    return boxes


def read_lines(blob, *, registration=None):
    """Keep the saved preview available for unsupported or oversized projects."""
    try:
        _check(len(blob) <= 96*1024*1024)
        sections = s.sections(blob)
        _check(len(sections[0]) <= 32*1024*1024)
        return _Reader(sections).run(sections[0], registration=registration)
    except (ValueError, IndexError, OverflowError, struct.error, OSError, FloatingPointError):
        return dict(lines=[], registered=False, marks=[],
                    line_note='This Studio document has unsupported or oversized vector data.')
