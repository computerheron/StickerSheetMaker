"""Per-tab assignments on Sheet Maker vectors. Source data stays immutable."""
import numpy as np

import cut_paths as cp
import print_proof as proof
import sheet_view as view
import studio3 as s
import studio_lines


def _edges(blob, red_inner, has_inner, crosses, available, budget):
    """Offer a PNG silhouette only where the file has no native inner path."""
    if crosses or has_inner or available <= 0 or budget < 4:
        return []
    output = []
    data = studio_lines.read_lines(blob)
    if not data['registered']:
        return []
    (left, top), (right, _), (_, bottom) = data['marks'][:3]
    for line in data['lines']:
        if not line.get('artwork') or not line['closed']:
            continue
        pts = line['points']
        if len(output) == available or len(pts) > budget:
            return []
        if any(not (left <= x <= right and top <= y <= bottom) for x, y in pts):
            continue
        budget -= len(pts)
        output.append(line)
    return output


def ordered(blob, job):
    """Job order is stable across the preview, cut worker and test prints."""
    paths = job['red'] + job['blue'] + job['perimeter']
    inner = job['red'] if job['red_inner'] else job['blue']
    edges = _edges(blob, job['red_inner'], bool(inner), job['registration_crosses'],
                   4096-len(paths), cp.MAX_POINTS-sum(map(len, paths)))
    return paths + [line['points'] for line in edges]


def preview(blob, info):
    """Read the same native nodes as the cutter, without a second full inspection."""
    doc = s.sections(blob)[0]
    crosses = info['registration_crosses']
    red_inner = info['redKiss']
    red, blue = [], []
    count = total = 0
    positions = ('Top left', 'Top right', 'Center', 'Bottom left', 'Bottom right')
    for i, group in enumerate(view._groups(doc)):
        # The print-only bitmap reference is shared by every copy of this
        # design even when packed at different positions or angles.
        design = None if crosses else s.bitmap_info(group[-1])[0].hex()
        for rec in group[:-1]:
            is_red = s._stroke(rec) == proof.RED
            inner = red_inner == is_red
            paths = []
            for index, nodes in enumerate(proof._stroke_nodes(rec, crosses)):
                if crosses:
                    xy = np.asarray(nodes)[:, :2]
                    label = positions[i] + (' horizontal' if index == 0 else ' vertical')
                else:
                    xy = s.flatten_outline(nodes, cp.TOLERANCE)
                    label = 'Sticker %d  %s' % (i+1, 'inner' if inner else 'outer')
                    if index:
                        label += ' hole %d' % index
                points = studio_lines._grid(xy, not crosses)
                paths.append(dict(name=label, points=points, closed=not crosses,
                                  color='red' if is_red else 'blue',
                                  automatic='red' if inner else 'blue'))
                if design:
                    paths[-1]['design'] = design
                count += 1
                total += len(points)
                proof._require(count <= 4096 and total <= cp.MAX_POINTS)
            # Interior loops are sent before the body. Calibration axes stay in order.
            (red if is_red else blue).extend(paths if crosses else paths[1:] + paths[:1])
    lines = red + blue
    if info['perimeter']:
        ring = studio_lines._grid(s._sheet_guides(draw_dot=False, paper=s.paper_of(doc))[0], True)
        total += len(ring)
        lines.append(dict(name='Sheet perimeter', points=ring, closed=True, perimeter=True,
                          color='red' if red_inner else 'blue', automatic='red'))
    for line in _edges(blob, red_inner, bool(red if red_inner else blue), crosses,
                       4096-len(lines), cp.MAX_POINTS-total):
        lines.append(dict(name='Artwork edge', points=line['points'], closed=True,
                          artwork=True, design=line.get('design'),
                          color='none', automatic='red'))
    return lines


def reassign(blob, choices, *, registration=None):
    # Native jobs must pass the original object, material, registration,
    # clearance and contour checks before colors can affect routing.
    job = cp.extract(blob, registration=registration)
    proof._require(not job['registration_crosses'] and job.get('side') != 'rear')
    rows = ordered(blob, job)
    proof._require(0 < len(choices) == len(rows) <= 4096 and all(c in 'rb-' for c in choices))
    edge_at = len(job['red']) + len(job['blue']) if job['perimeter'] else -1
    native = len(job['red']) + len(job['blue']) + len(job['perimeter'])
    red, blue, perimeter = [], [], []
    for i, (color, path) in enumerate(zip(choices, rows)):
        if color == '-':
            continue
        if i == edge_at:
            perimeter.append(path)
            job['red_inner'] = color == 'r'
        else:
            if i >= native:
                cp._check(len(path) > 3 and path[0] == path[-1] and s.outline_is_simple(path[:-1]),
                          'An artwork edge cannot be cut cleanly. Set it to No color.')
            (red if color == 'r' else blue).append(path)
    job.update(red=red, blue=blue, perimeter=perimeter, sheet_edits=True)
    return job
