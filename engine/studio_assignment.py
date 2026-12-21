"""Classify native Studio paths and prepare reviewed, registered jobs.

The saved thumbnail never supplies cut coordinates. Autodetection suggests
assignments only. Re-read the source and apply explicit choices for a cut.
"""
import hashlib
import numpy as np

import studio3 as s
import rear_export
from print_proof import ProofError

MAX_LINES = 4096
MAX_POINTS = 200000


def _require(condition, message):
    if not condition:
        raise ProofError(message)


def _read(blob, *, registration=None):
    from studio_lines import read_lines
    _require(rear_export.TAG not in blob and rear_export.NAME.encode() not in blob,
             'Use the saved back cuts for a rear sheet.')
    result = read_lines(blob, registration=registration)
    lines = result['lines']
    _require(len(lines) <= MAX_LINES and sum(len(v['points']) for v in lines) <= MAX_POINTS,
             'This project has too many lines to edit.')
    for v in lines:
        _require(v['color'] in ('red', 'blue', 'none') and len(v['points']) >= 2,
                 'Invalid Studio line data.')
        if v.get('artwork'):
            v['color'] = 'none'
    return result


def _detect(lines):
    """Compare actual contours, independent of Studio grouping or line color."""
    automatic = [None] * len(lines)
    rings = {}
    for i, line in enumerate(lines):
        if line.get('perimeter'):
            automatic[i] = 'red'
        elif line['closed']:
            rings[i] = s._CheckRing(np.asarray(line['points'], dtype=float))
            if line.get('artwork'):
                automatic[i] = 'none'
    if not rings:
        return automatic
    # AABB filtering is only a first pass. Check strict enclosure in page
    # space so a second sticker in a concavity cannot become an inner cut.
    ids = list(rings)
    bounds = np.array([[r.left, r.top, r.right, r.bottom] for r in rings.values()])
    size = bounds[:, 2:] - bounds[:, :2]
    area = np.prod(size, axis=1)
    parents = {}
    comparisons = 0
    artwork = {i for i in rings if lines[i].get('artwork')}
    # Studio offsets can retain the original clipped PNG fill on both
    # cut lines. A larger stroked clip surrounding another clip can then
    # serve as a vector for Autodetect. It stays unassigned until reviewed.
    clips = {i for i in artwork if lines[i].get('clip')}
    for j, k in enumerate(ids):
        candidates = np.flatnonzero((bounds[:, 0] < bounds[j, 0]) & (bounds[:, 1] < bounds[j, 1]) &
                                    (bounds[:, 2] > bounds[j, 2]) & (bounds[:, 3] > bounds[j, 3]))
        for index in candidates[np.argsort(area[candidates])]:
            parent = ids[index]
            if parent in artwork and not (k in clips and parent in clips):
                continue
            outer, inner = rings[parent], rings[k]
            comparisons += 1
            if comparisons > 12000:
                raise ValueError('Too many overlapping contours to classify.')
            if (outer.contains(inner.p[0]) and len(inner.p) * len(outer.p) <= 48000000
                    and s._check_distance(outer, inner, .5) > 0):
                parents[k] = parent
                if k in clips and parent in clips:
                    artwork.discard(parent)
                break
    # Start with the artwork, when available. Its nearest enclosing vector
    # is the existing inner cut if a second similar outline encloses it.
    def similar(a, b):
        x, y = rings[a], rings[b]
        return (x.right-x.left >= .55*(y.right-y.left) and
                x.bottom-x.top >= .55*(y.bottom-y.top))

    pairs = {}
    for child, parent in parents.items():
        if child not in artwork and similar(child, parent):
            pairs.setdefault(parent, []).append(child)
    # Walk from the largest contour inward. Do not assign the same path
    # twice, or guess between adjacent independent shapes.
    used = set()
    for index in np.argsort(-area):
        outer = ids[index]
        children = pairs.get(outer, [])
        if outer in used or len(children) != 1:
            continue
        inner = children[0]
        automatic[outer], automatic[inner] = 'blue', 'red'
        used.update((outer, inner))
    for edge in artwork:
        parent = parents.get(edge)
        if parent is not None:
            if automatic[parent] == 'red' or parent in pairs:
                continue
            # Only a single outline around this artwork. The visible artwork
            # edge supplies the missing inner, never its transparent frame.
            automatic[parent], automatic[edge] = 'blue', 'red'
        else:
            # No enclosing outline. A coincident edge, crossing border, or
            # background image that surrounds vectors must not be doubled.
            r = rings[edge]
            overlap = any(i not in artwork and other.left <= r.right and other.right >= r.left
                          and other.top <= r.bottom and other.bottom >= r.top
                          for i, other in rings.items())
            if not overlap:
                automatic[edge] = 'red'
    return automatic


def preview(blob, *, registration=None):
    """Preserve the ordinary Studio preview even for unknown vector records."""
    result = _read(blob, registration=registration)
    lines = result['lines']
    if not lines:
        return {}
    try:
        for line, value in zip(lines, _detect(lines)):
            line['automatic'] = value
    except (ValueError, ArithmeticError):
        # Manual assignment is still useful when automatic pairing is ambiguous.
        result['line_note'] = 'Some contours could not be paired. Use Edit lines to assign them.'
    if any(line.get('clip') and line.get('automatic') == 'blue' for line in lines):
        result['line_note'] = (result['line_note'] +
            ' Use Edit lines and Autodetect to assign nested image outlines.').strip()
    for line in lines:
        line.pop('clip', None)
    return dict(**result, sha256=hashlib.sha256(blob).hexdigest())


def extract(blob, choices, *, registration=None):
    """Only an explicit red/blue assignment can put a line in this job."""
    result = _read(blob, registration=registration)
    _require(result['registered'],
             'This Studio page needs supported media and enabled registration marks for direct cutting.')
    (left, top), (right, _), (_, bottom) = result['marks'][:3]
    lines = result['lines']
    _require(0 < len(lines) == len(choices) and all(c in 'rb-' for c in choices),
             'The Studio line list changed. Reload this tab and review the assignments.')
    cuts = {'r': [], 'b': []}
    edge, edge_red, seen = [], True, set()
    for index, (line, color) in enumerate(zip(lines, choices), 1):
        if color == '-':
            continue
        points = line['points']
        name = 'Line %d' % index
        _require(all(len(p) == 2 and all(type(v) is int for v in p)
                     and left <= p[0] <= right and top <= p[1] <= bottom for p in points),
                 name+' extends outside the registration marks. Set it to No color.')
        _require((points[0] == points[-1]) == bool(line['closed']) and
                 all(a != b for a, b in zip(points, points[1:])),
                 name+' has invalid endpoints. Check the drawing in Studio.')
        if line['closed']:
            # Bound the work of the sweep even for intentionally dense paths.
            xy = np.asarray(points[:-1], dtype=float)
            low, high = np.sort(np.stack([xy[:, 0], np.roll(xy[:, 0], 1)]), axis=0)
            cost = np.searchsorted(np.sort(low), high, side='right').sum() - len(low)*(len(low)+1)//2
            _require(cost < 3000000 and s.outline_is_simple(xy),
                     name+' crosses itself or collapses on the cutter grid. Set it to No color.')
        _require(not line.get('artwork') or line['closed'], 'Artwork must have a closed outer edge.')
        for a, b in zip(points, points[1:]):
            segment = tuple(a+b) if a < b else tuple(b+a)
            _require(segment not in seen, name+' repeats a cut segment. Set duplicate paths to No color.')
            seen.add(segment)
        if line.get('perimeter'):
            _require(not edge and line['closed'], 'Unexpected sheet perimeter.')
            edge.append(points)
            edge_red = color == 'r'
        else:
            cuts[color].append(points)
    _require(any(cuts.values()) or edge, 'Select at least one red or blue line to cut.')
    return dict(sha256=hashlib.sha256(blob).hexdigest(), studio_lines=True,
                red=cuts['r'], blue=cuts['b'], perimeter=edge, red_inner=edge_red,
                dot=bool(result['studio_dot']), tool='deepcut', blade_depth=3, registration_crosses=False,
                **{k: result[k] for k in ('width_in', 'height_in', 'marks', 'arm_steps',
                                          'stroke_steps', 'registration', 'cross_arm')})
