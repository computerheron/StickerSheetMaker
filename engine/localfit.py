"""Retain the original cubic spans outside a local brush edit.

Each candidate must be outside the swept brush, agree with the new curve
and travel along it in the same order. A stroke that removes a neck can
change topology well beyond its brush disk. The extra geometric checks
prevent bringing that neck back when restoring the undisturbed portions.
"""

import math

import numpy as np

import studio3 as s


def _project(points, line, limit, closed=True):
    """Nearest chord and fraction for each point within limit millimeters."""
    end = np.roll(line, -1, axis=0) if closed else line[1:]
    if not closed:
        line = line[:-1]
    length = len(points)
    # Reject pairs of distant runs before allocating any point/chord arrays.
    block = 16
    a, b = np.arange(0, length, block), np.arange(0, len(line), block)
    lo = np.minimum.reduceat(points, a)-limit
    hi = np.maximum.reduceat(points, a)+limit
    left = np.minimum.reduceat(np.minimum(line, end), b)
    right = np.maximum.reduceat(np.maximum(line, end), b)
    ai, bi = np.nonzero((lo[:, 0, None] <= right[:, 0]) & (lo[:, 1, None] <= right[:, 1]) &
                        (hi[:, 0, None] >= left[:, 0]) & (hi[:, 1, None] >= left[:, 1]))
    score = np.full(length, np.inf)
    address = np.zeros(length)
    step = np.arange(block)
    delta = end-line
    den = np.maximum(np.einsum('ij,ij->i', delta, delta), 1.e-24)
    for k in range(0, len(ai), 256):
        ix = np.minimum(a[ai[k:k+256], None]+step, length-1)
        jx = np.minimum(b[bi[k:k+256], None]+step, len(line)-1)
        d = points[ix, None]-line[jx[:, None]]
        v = delta[jx[:, None]]
        t = np.clip(np.sum(d*v, axis=-1)/den[jx[:, None]], 0, 1)
        d -= t[:, :, :, None]*v
        dsq = np.einsum('ijkl,ijkl->ijk', d, d)
        choice = dsq.argmin(axis=2)
        r = np.arange(len(ix))[:, None]
        best = dsq[r, step, choice]
        np.minimum.at(score, ix, best)
        active = best == score[ix]
        address[ix[active]] = (jx[r, choice]+t[r, step, choice])[active]
    return np.sqrt(score), address


def _unpainted(points, brushes):
    keep = np.ones(len(points), dtype=bool)
    for path, radius in brushes:
        # Leave a little space to fit the joins on either side of the brush.
        bounds = np.all((points >= path.min(axis=0)-radius) &
                        (points <= path.max(axis=0)+radius), axis=1)
        ids = np.flatnonzero(keep & bounds)
        if not len(ids):
            continue
        if len(path) == 1:
            dist = np.linalg.norm(points[ids]-path[0], axis=1)
        else:
            dist, _ = _project(points[ids], path, radius, closed=False)
        keep[ids[dist <= radius]] = False
    return keep


def _samples(nodes):
    p, parameter = s._sample_cut(nodes)
    distance = np.r_[0., np.cumsum(np.linalg.norm(np.roll(p, -1, axis=0)-p, axis=1))]
    return p, np.r_[parameter, len(nodes)], distance


def _pieces(nodes, start, stop):
    """Exact relative handles on whole spans, de Casteljau on the end spans."""
    n = len(nodes)
    start %= n
    stop %= n
    if stop <= start:
        stop += n
    pieces = []
    for i in range(math.floor(start), math.ceil(stop)):
        u, v = max(0., start-i), min(1., stop-i)
        if v-u <= 1.e-10:
            continue
        left, right = nodes[i % n], nodes[(i+1) % n]
        a, b, c, d = left[:2], left[4:], right[2:4], right[:2]
        if u == 0. and v == 1.:
            pieces.append([a, b, c, d])
        else:
            curve = np.array([a, a+b, d+c, d])
            if v < 1.:
                curve = s._split_cubic(curve, v)[0]
            if u > 0.:
                curve = s._split_cubic(curve, u/v)[1]
            a, b, c, d = curve
            pieces.append([a, b-a, c-d, d])
    if not pieces:
        raise ValueError('No matching span.')
    return pieces


def _join(handle, adjacent):
    """Match tangents only if this leaves the changed arc essentially intact."""
    norm = np.linalg.norm(adjacent)
    if norm > 1.e-9:
        aligned = -adjacent*(np.linalg.norm(handle)/norm)
        if np.dot(aligned, handle) > 0 and np.linalg.norm(aligned-handle) < .05:
            return aligned
    return handle


def _splice(old, new, brushes, tolerance):
    p, param, arc = _samples(old)
    q, other, length = _samples(new)
    if s._area(p)*s._area(q) < 0:
        new = new[::-1, [0, 1, 4, 5, 2, 3]]
        q, other, length = _samples(new)
    dist, index = _project(p, q, tolerance)
    pos = np.interp(index, np.arange(len(other)), other)
    along = np.interp(index, np.arange(len(length)), length)
    keep = (dist < tolerance) & _unpainted(p, brushes)
    step = np.diff(arc)
    jump = np.roll(along, -1)-along
    jump -= np.rint(jump/length[-1])*length[-1]
    good = keep & np.roll(keep, -1) & (jump >= -1.e-5) & (jump < 1.45*step+.045)
    if not np.any(good):
        return None
    if np.all(good):
        # Whole-ring replacement also requires agreement in the reverse
        # direction, so that we cannot discard a small protrusion.
        if np.all(_project(q, p, tolerance)[0] < tolerance):
            return old.tolist()
        return None
    starts = np.flatnonzero(good & ~np.roll(good, 1))
    stops = np.flatnonzero(~good & np.roll(good, 1))
    stops = np.r_[stops[stops > starts[0]], stops[stops < starts[0]]+len(p)]
    # Prefer cutting at an original knot. If a long straight side crosses
    # a brush, keep its exact unpainted subcurves instead of dropping it.
    knots = np.interp(np.arange(len(new)+1), other, length)
    run = np.r_[arc[:-1], arc+arc[-1]]

    def seam(first, last, at_start):
        extent = min(.85, (run[last]-run[first])*.28)
        candidates = np.arange(first, last+1)
        inset = np.abs(run[candidates]-run[first if at_start else last])
        ids = candidates % len(p)
        adjoining = np.floor(pos[ids]) if at_start else np.ceil(pos[ids])
        room = np.abs(along[ids]-knots[adjoining.astype(int)])
        allowed = (inset <= extent) & (room >= .10+4*dist[ids])
        if not np.any(allowed):
            return None
        rank = dist[ids]+.028*inset+.04*(param[ids] % 1. > 1.e-8)
        return int(candidates[np.argmin(np.where(allowed, rank, np.inf))])

    spans = []
    for i, j in zip(starts, stops):
        if run[j]-run[i] < .6:
            continue
        a, b = seam(i, j, True), seam(i, j, False)
        if a is None or b is None or run[b]-run[a] < .4:
            continue
        a, b = a % len(p), b % len(p)
        spans.append((pos[a], pos[b], _pieces(old, param[a], param[b])))
    if not spans:
        return None
    spans.sort(key=lambda part: part[0])
    result = []
    for i, (a, b, unchanged) in enumerate(spans):
        next_a, _, after = spans[(i+1) % len(spans)]
        if (b-a) % len(new) >= ((next_a-a) % len(new) or len(new)):
            return None
        changed = _pieces(new, b, next_a)
        changed[0][0] = unchanged[-1][3]
        changed[0][1] = _join(changed[0][1], unchanged[-1][2])
        changed[-1][3] = after[0][0]
        changed[-1][2] = _join(changed[-1][2], after[0][1])
        result.extend(unchanged)
        result.extend(changed)
    parts = np.asarray(result)
    return np.column_stack((parts[:, 0], np.roll(parts[:, 2], 1, axis=0), parts[:, 1])).tolist()


def restore(original, result, width, height, strokes, margin=0.):
    """Preserve verified old spans, falling back to the fresh fit on ambiguity."""
    unit = max(width, height)
    brushes = [(np.asarray(xy, dtype=float).reshape(-1, 2)*unit,
                r*unit+margin+.25) for mode, r, xy in strokes]
    if not result or not original or not brushes:
        return list(result)
    restored = []
    for i, fresh in enumerate(result):
        previous = original[1:] if i else original[:1]
        if any(fresh is old or np.array_equal(fresh, old) for old in previous):
            restored.append(fresh)
            continue
        new = np.asarray(fresh, dtype=float)
        lo, hi = new[:, :2].min(axis=0)-.1, new[:, :2].max(axis=0)+.1
        options = []
        for nodes in previous:
            old = np.asarray(nodes, dtype=float)
            if np.all(old[:, :2].max(axis=0) >= lo) and np.all(old[:, :2].min(axis=0) <= hi):
                options.append(old)
        candidate = None
        if len(options) == 1:
            try:
                # A refit can round a sharp corner by up to 0.005 in.
                # The outer offset has a tighter clearance budget.
                candidate = _splice(options[0], new, brushes, .05 if margin else .13)
            except (ValueError, FloatingPointError):
                pass
        if candidate is not None:
            poly = s.flatten_outline(candidate, .001)
            if not s.outline_is_simple(poly) or s._cut_contact(candidate) is not None:
                candidate = None
        restored.append(candidate if candidate is not None else fresh)
    for i, hole in enumerate(restored[1:], 1):
        if not s._safe_hole(hole, restored[0], restored[1:i]):
            return list(result)
    return restored
