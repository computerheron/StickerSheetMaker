"""Convert checked Studio vector contours to absolute 0.05 mm page coordinates.

The cutter interface handles registration, axis order, tool selection and
passes. Sticker paths are closed. Validated back cuts and the exact five
calibration crosses use open, two-point strokes.
This module never sends commands or traces pixels from the preview.
"""
import hashlib
import json
from pathlib import Path
import sys

import numpy as np

if __name__ == '__main__':
    sys.path.insert(0, str(Path(__file__).resolve().parent))
import print_proof as proof
import studio3 as s
import rear_export


UNITS = 20
MAX_POINTS = 200_000
# 0.012 mm chord error + sqrt(2)*0.025 mm rounding error < one device step.
TOLERANCE = .012


def _check(ok, message='Unsupported or modified cut data. Rebuild this sheet in Sticker Sheet Maker.'):
    if not ok:
        raise proof.ProofError(message)


def _quantize(points):
    """Preserve corners and remove only zero moves and straight continuations."""
    _check(3 <= len(points) <= 16384 and np.isfinite(points).all()
           and np.min(points) >= 0 and np.max(points) <= s.PAGE)
    xy = np.rint(points * UNITS).astype(np.int64)
    xy = xy[np.any(xy != np.roll(xy, 1, axis=0), axis=1)]
    dx, dy = (xy - np.roll(xy, 1, axis=0)).T
    ex, ey = np.roll(dx, -1), np.roll(dy, -1)
    xy = xy[(dx * ey != dy * ex) | (dx * ex + dy * ey <= 0)]
    _check(len(xy) >= 3 and s.outline_is_simple(xy),
           'A contour would collapse or cross on the cutter grid. Adjust its outline and rebuild.')
    return xy


def _profile(sections, red_inner, profiles):
    # Check all three material trees including tool, depth, offset and matless
    # flags. Only the user-facing force, speed and passes may have changed.
    expected = s._dual_sections(profiles[proof.BLUE], profiles[proof.RED], red_kiss=red_inner)
    _check(all(sections[i] == expected[i] for i in (10, 11, 13)),
           'The material or blade profile has changed. Rebuild the sheet before cutting.')


def _group_paths(paths, budget):
    """Check grid resolution before passing any path to the command writer."""
    outputs = {}
    boundaries = []
    for record in paths:
        ink = s._stroke(record)
        _check(ink in (proof.BLUE, proof.RED) and ink not in outputs)
        rings = []
        for nodes in proof._stroke_nodes(record):
            coords = np.asarray(nodes).reshape(-1, 3, 2)
            _check(np.abs(np.diff(coords[:, 0], axis=0)).sum() +
                   np.abs(coords[:, 1:]).sum() < 10 * s.PAGE and len(rings) < 128)
            xy = _quantize(s.flatten_outline(nodes, TOLERANCE))
            budget -= len(xy) + 1
            _check(budget >= 0, 'Too many cut points. Increase smoothness or use fewer stickers.')
            edge = s._CheckRing(xy)
            _check(all(s._check_distance(edge, prior, 1.) > 1.e-8 for prior in boundaries),
                   'Two paths touch on the cutter grid. Increase outline spacing and rebuild.')
            boundaries.append(edge)
            ring = xy.tolist()
            ring.append(ring[0])
            rings.append(ring)
        # Sheet Maker stores the body first. Cut interior holes before releasing it.
        outputs[ink] = rings[1:] + rings[:1]
    return outputs, budget


def extract(blob, *, registration=None):
    _check(len(blob) <= proof.MAX_BYTES)
    sections = s.sections(blob)
    doc = sections[0]
    red_inner, profiles = proof._profiles(sections)
    count, perimeter, dot = proof._template(doc, red_inner)
    rear = rear_export.read(sections)
    if rear:
        _check(count == 1 and red_inner and not perimeter)
    paper = s.paper_of(doc)
    layout, _ = proof._layout(doc, registration)
    _check(layout['registered'], 'Direct cutting requires a sheet with registration marks.')
    layout['cross_arm'] = s.registration_arm(doc) if red_inner else 0
    crosses = layout['cross_arm'] != 0
    _profile(sections, red_inner, profiles)
    artwork = proof._Artwork(sections[1], paper)

    edge = []
    if perimeter:
        # _template verifies this native perimeter byte-for-byte. The red
        # alignment dot and registration marks are never added to any path.
        ring = _quantize(s._sheet_guides(draw_dot=False, paper=paper)[0]).tolist()
        edge.append(ring + ring[:1])
    budget = MAX_POINTS - sum(map(len, edge))
    cuts = {proof.RED: [], proof.BLUE: []}
    at = s.outline_at(doc)
    for _ in range(count):
        stop = s.end(doc, at)
        _check(stop <= s.end(doc, s.table_at(doc)))
        records = s.group_children(doc[at:stop])
        _check(1 <= len(records) <= 3)
        artwork.place(records[-1], tuple(s._stroke(r) for r in records[:-1]))
        if rear:
            # Native, already validated two-point strokes only. Never infer
            # cuts from a logo silhouette or close a path back on itself.
            _check(0 < 2*len(rear['strokes']) <= budget)
            cuts[proof.BLUE] = np.rint(np.asarray(rear['strokes']) * UNITS).astype(int).tolist()
            layout['side'] = 'rear'
        elif crosses:
            # Keep each open segment in native order with no closing move.
            for line in proof._stroke_nodes(records[0], crosses=True):
                cuts[proof.BLUE].append(np.rint(np.asarray(line)[:, :2] * UNITS).astype(int).tolist())
        else:
            group, budget = _group_paths(records[:-1], budget)
            for ink, rings in group.items():
                cuts[ink].extend(rings)
        at = stop

    artwork.finish()
    # Reuse the generator's checks for transforms, duplicate IDs, editable
    # versus displayed geometry, cut commands, clearances and nesting.
    report = s.inspect_file(blob)
    _check(len(report['sticker_groups']) == count)
    _check(not any(g['close_returns'] for g in report['sticker_groups']),
           'A path doubles back too closely. Rebuild its outlines before cutting.')
    (left, top), (right, _), (_, bottom) = layout['marks'][:3]
    for path in edge + cuts[proof.RED] + cuts[proof.BLUE]:
        _check(all(left <= x <= right and top <= y <= bottom for x, y in path),
               'A path is outside the registration marks. Rebuild the sheet before cutting.')
    return dict(sha256=hashlib.sha256(blob).hexdigest(), red=cuts[proof.RED], blue=cuts[proof.BLUE],
                perimeter=edge, red_inner=red_inner, dot=dot, **layout,
                tool='deepcut', blade_depth=3, registration_crosses=crosses)


def main(argv):
    try:
        argv, registration = proof.registration_args(argv)
        if len(argv) == 3 and argv[0] == '--studio-lines':
            import studio_assignment
            result = studio_assignment.extract(proof.read_blob(argv[2]), argv[1], registration=registration)
        elif len(argv) == 3 and argv[0] == '--sheet-lines':
            import sheet_lines
            result = sheet_lines.reassign(proof.read_blob(argv[2]), argv[1], registration=registration)
        else:
            _check(len(argv) == 1)
            result = extract(proof.read_blob(argv[0]), registration=registration)
    except proof.ProofError as exc:
        result = {'error': str(exc)}
    except OSError:
        result = {'error': 'Cannot read this sheet. Check its location and embedded artwork.'}
    except Exception:
        result = {'error': 'Unsupported or damaged cut paths. Rebuild the sheet in Sticker Sheet Maker.'}
    print(json.dumps(result, ensure_ascii=True, separators=(',', ':')))


if __name__ == '__main__':
    main(sys.argv[1:])
