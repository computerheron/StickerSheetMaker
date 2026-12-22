"""Physical contour smoothing and artwork-relative, reversible local edits.

A move records x, y, dx, dy and r in units of the long trimmed image edge.
The projection on each selected line is recalculated on every replay. No
node index, window coordinate, page rotation or pixel density is persisted.
Redraw is an ordered command. Replay refits the selected curves in their
current shape, then subsequent moves project against those new curves.
A guard is a lightweight redraw that skips refitting when the drag is safe.
"""
from collections import OrderedDict
import hashlib
import math
from functools import lru_cache

import numpy as np

import studio3 as s
import offset
import localfit
import retouch


# The editor frequently replays a new list of operations over the same contour.
# Store one unmodified fit. Only the alpha channel influences sticker geometry.
_last_fit = None


def _smooth(points, strength, offset, *, automatic=False):
    """Periodic Gaussian on equal-length samples, with a bounded displacement."""
    span = np.r_[0., np.cumsum(np.linalg.norm(np.roll(points, -1, axis=0) - points, axis=1))]
    count = max(36, int(math.ceil(span[-1] / .032)))
    pitch = span[-1] / count
    z = points[:, 0] + 1j * points[:, 1]
    base = np.interp(np.arange(count) * pitch, span, np.r_[z, z[0]])
    sigma = s.SMOOTH_GAIN * min(.62 * strength, span[-1] / 20)
    width = max(1, math.ceil(3.5 * sigma / pitch))
    weights = np.exp(-.5 * (np.arange(-width, width+1) * pitch / sigma)**2)
    limit = s.SMOOTH_GAIN * min(.29, .45 * offset)
    if automatic:
        # The automatic fit must still enclose printed tips at small offsets.
        limit = min(limit, .45 * offset)
    kernel = weights / weights.sum()
    if s.rust_contour:
        points = s.rust_contour.smooth(base, kernel, limit)
        if points is not NotImplemented:
            return points
    blur = np.convolve(np.pad(base, width, mode='wrap'), kernel, mode='valid')
    delta = blur - base
    z = base + delta / np.sqrt(1 + (abs(delta)/limit)**2)
    return np.column_stack((z.real, z.imag))


def _initial(im, art_mm, overall_mm, inner_mm, outer_mm, tolerance, bridge, smoothness, detect_gaps=False):
    if smoothness <= 50:
        tol = tolerance if smoothness == 50 else tolerance * (.36 + .64 * smoothness/50)
        if not detect_gaps:
            return s._fitted_sticker(im, art_mm, overall_mm, inner_mm, outer_mm, tol, bridge)
    else:
        tol = tolerance * (1 + (smoothness-50)/50)
    # Smooth newly detected boundaries once before offsetting. Replaying a
    # separate Smooth All command here would also change later user edits.
    strength = smoothness/100 if detect_gaps else (smoothness-50)/50
    tol = min(.1, inner_mm*.22, outer_mm*.28, tol)
    diameter = bridge*25.4 + max(.12, 2.5*tol)
    pitch = art_mm/max(im.size)
    width, height = im.width*pitch, im.height*pitch
    links = s._support_anchors(im, width, height, diameter)
    def fit_ring(path):
        if strength:
            path = _smooth(path, strength, inner_mm, automatic=True)
        return s.fit_outline(path, tol)
    paths = s._trace_inner(im, width, height, links, diameter, inner_mm, interiors=detect_gaps)
    blue0 = fit_ring(paths[0] if detect_gaps else paths)
    red0 = s._parallel_outline(blue0, min(.022 + .015*strength, tol), outer_mm)
    blue, red = s._cut_families(blue0, red0, outer_mm)
    if detect_gaps:
        first = len(blue)
        refs = {}
        for raw in paths[1:]:
            if len(raw)<3 or np.ptp(raw,axis=0).min() < s.self_gap_mm()-.002:
                continue
            try:
                candidate = fit_ring(raw)
            except ValueError:
                continue
            if s._safe_hole(candidate, blue[0], blue[1:], refs=refs):
                blue.append(candidate)
        if len(blue)>first:
            offset.add_insets(blue, red, outer_mm, offset._ring(blue[0]), first=first)
    corrected = [blue[0] is not blue0, red[0] is not red0]
    return float(width), float(height), blue, red, links, corrected


def _base(im, art_mm, overall_mm, inner_mm, outer_mm, tolerance, bridge, smoothness, detect_gaps=False):
    global _last_fit
    key = (im.size, hashlib.blake2b(im.getchannel('A').tobytes(), digest_size=16).digest(),
           art_mm, overall_mm, inner_mm, outer_mm, tolerance, bridge, smoothness, s.trim_thou(), detect_gaps)
    entry = _last_fit
    if entry is None or entry[0] != key:
        base = _initial(im, art_mm, overall_mm, inner_mm, outer_mm, tolerance, bridge, smoothness, detect_gaps)
        entry = key, base
        _last_fit = entry
    return entry


def _nearest(rings, target):
    winner = None
    for k, ring in enumerate(rings):
        poly, _ = s._sample_cut(ring)
        vec = np.roll(poly, -1, axis=0) - poly
        sq = np.einsum('ij,ij->i', vec, vec)
        t = np.clip(np.einsum('ij,ij->i', target-poly, vec)/np.maximum(sq, 1.e-20), 0, 1)
        near = poly + vec * t[:, None]
        distance = np.sum((near-target)**2, axis=1)
        i = distance.argmin()
        if winner is None or distance[i] < winner[0]:
            winner = distance[i], k, near[i]
    return winner[1:]


def _deform(nodes, center, move, radius):
    """Approximate a smooth spatial warp by compact, tangent-matched cubics.

    De Casteljau splits let the user pull on the middle of a single long
    straight segment. Only segments inside the brush require extra nodes.
    """
    # Each complex number represents one XY position or derivative.
    base = complex(*center)
    delta = complex(*move)
    z = np.asarray(nodes).reshape(-1, 3, 2)
    z = z[:, :, 0] + 1j*z[:, :, 1]
    cubic = np.stack((z[:, 0], z[:, 0]+z[:, 2], np.roll(z[:, 0]+z[:, 1], -1),
                      np.roll(z[:, 0], -1)), axis=1)
    control = cubic - base
    active = ((control.real.min(axis=1) < radius) & (control.real.max(axis=1) > -radius) &
              (control.imag.min(axis=1) < radius) & (control.imag.max(axis=1) > -radius))
    segments = []

    def warp(p):
        t = min(1., abs(p-base)/radius)
        return p + delta * ((1.-t)**2 * (1.+2.*t))

    def derivative(p, v):
        # Differential of displacement times smoothstep falloff. The endpoint
        # tangent is transformed identically on both sides of a shared node.
        diff = p-base
        scale = -6.*max(0., 1.-abs(diff)/radius) / radius**2
        return v + delta * (scale * (diff.conjugate()*v).real)

    def split(a, b, c, d, depth=0):
        # Bézier control hulls enclose the whole curve, including excursions
        # missed by the endpoints and midpoint of a long straight edge.
        cps = (a, b, c, d)
        if depth:
            xs = tuple(p.real for p in cps)
            ys = tuple(p.imag for p in cps)
            if (min(xs) > base.real+radius or max(xs) < base.real-radius or
                    min(ys) > base.imag+radius or max(ys) < base.imag-radius):
                segments.append(cps)
                return
        span = abs(a-b)+abs(b-c)+abs(c-d)
        if span <= radius*.7 or depth >= 18:
            u, x = warp(a), warp(d)
            trial = (u, u+derivative(a, b-a), x+derivative(d, c-d), x)
            if depth >= 18 or all(abs(s.bez(*trial, t) - warp(s.bez(*cps, t))) <= .002
                                  for t in (.25, .5, .75)):
                segments.append(trial)
                return
        first, mid, last = (a+b)*.5, (b+c)*.5, (c+d)*.5
        left, right = (first+mid)*.5, (mid+last)*.5
        center = (left+right)*.5
        split(a, first, left, center, depth+1)
        split(center, right, last, d, depth+1)

    for flag, curve in zip(active, cubic.tolist()):
        if flag:
            split(*curve)
        else:
            segments.append(curve)
    parts = np.asarray(segments)
    anchors = parts[:, 0]
    handles = np.column_stack((anchors, np.roll(parts[:, 2], 1)-anchors, parts[:, 1]-anchors))
    return handles.view(np.float64).reshape(-1, 6).tolist()


def _validate_ink(im, width, height, families):
    """Intersect the final outline with scanlines through opaque pixel centers.

    Ordinary rasterization can mark an entire edge pixel as covered even
    when the edited cut crosses its center. Use even-odd parity between
    consecutive crossings, counting a shared endpoint only once.
    """
    visible = np.asarray(im.getchannel('A')) >= 128
    scale = np.array([im.width/width, im.height/height])
    for family in families:
        for j, nodes in enumerate(family):
            poly = s.flatten_outline(nodes, .001)*scale - .5
            ink = visible
            if j:
                # A cutout cannot affect any pixel outside its own bounds.
                lo = np.maximum(0, np.floor(poly.min(axis=0)).astype(int))
                hi = np.minimum(im.size, np.ceil(poly.max(axis=0)).astype(int)+1)
                if np.any(lo >= hi):
                    continue
                ink = visible[lo[1]:hi[1], lo[0]:hi[0]]
                poly -= lo
            start = np.clip(np.ceil(poly[:, 1]).astype(int), 0, ink.shape[0])
            stop = np.roll(start, -1)
            count = np.abs(stop-start)
            edge = np.repeat(np.arange(len(poly)), count)
            y = np.arange(len(edge)) + np.repeat(np.minimum(start, stop)+count-count.cumsum(), count)
            x0, y0 = poly[edge].T
            x1, y1 = poly[(edge+1) % len(poly)].T
            x = np.ceil(x0 + (y-y0)*(x1-x0)/(y1-y0)).astype(int)
            mask = np.zeros(ink.shape, dtype=np.uint8)
            valid = x < ink.shape[1]
            np.bitwise_xor.at(mask, (y[valid], np.maximum(0, x[valid])), 1)
            np.bitwise_xor.accumulate(mask, axis=1, out=mask)
            if np.any(ink & (mask == bool(j))):
                raise ValueError('A generated cut enters the artwork. Increase the inner outline or reduce smoothness.')


def _repair(family, name):
    if not s.outline_is_simple(s.flatten_outline(family[0], .001)):
        raise ValueError('The '+name+' line crosses itself. Undo the move or use a wider brush.')
    result = s.merge_close_runs(family[0])
    for hole in family[1:]:
        if not s._safe_hole(hole, result[0], result[1:]):
            raise ValueError('The '+name+' interior cut is too close. Undo the move or reduce its distance.')
        result.append(hole)
    return result


def _trim_folds(poly, name):
    """Remove a tiny spur left by pulling a brush across its own path.

    At a crossing retain the larger arc only when the other arc is below
    the existing pocket threshold. Reject ambiguous large loops. The final
    bridge and clearance checks still apply to the repaired fit.
    """
    def cross(a, b):
        return a[0]*b[1]-a[1]*b[0]

    for _ in range(12):
        poly = poly[np.linalg.norm(poly-np.roll(poly,1,axis=0),axis=1)>1.e-8]
        if len(poly)<3:
            break
        if s.outline_is_simple(poly):
            return poly
        # A drag along a straight edge can leave a collinear double-back.
        delta = np.roll(poly,-1,axis=0)-poly
        unit = delta / np.maximum(1.e-12,np.linalg.norm(delta,axis=1))[:,None]
        turns = np.sum(unit*np.roll(unit,1,axis=0),axis=1)
        if turns.min() < -1.+1.e-12:
            # Collapse the whole collinear run, including samples in both
            # directions. Never spend one retry per subdivided vertex.
            poly = poly[np.abs(turns)<1.-1.e-12]
            continue
        ring = s._CheckRing(poly)
        indices = np.arange(len(poly))
        trimmed = None
        for i in range(len(poly)-2):
            # Only nonadjacent segments with overlapping boxes can cross.
            hits = ((indices > i+1) & (indices < i+len(poly)-1) &
                    (ring.lo[0] <= ring.hi[0,i]) & (ring.hi[0] >= ring.lo[0,i]) &
                    (ring.lo[1] <= ring.hi[1,i]) & (ring.hi[1] >= ring.lo[1,i]))
            for j in np.flatnonzero(hits):
                denom = cross(delta[i],delta[j])
                if abs(denom) < 1.e-15:
                    continue
                diff = poly[j]-poly[i]
                t,u = cross(diff,delta[j])/denom, cross(diff,delta[i])/denom
                if not (-1.e-9 <= t <= 1+1.e-9 and -1.e-9 <= u <= 1+1.e-9):
                    continue
                at = poly[i] + t*delta[i]
                a = np.vstack((at, poly[i+1:j+1]))
                b = np.vstack((at, poly[j+1:], poly[:i+1]))
                small, large = sorted((a,b), key=lambda p:abs(s._area(p)))
                if abs(s._area(small)) < s.POCKET_AREA:
                    trimmed = large
                    break
            if trimmed is not None:
                break
        if trimmed is None:
            break
        poly = trimmed
    raise ValueError('The '+name+' line has a crossing too large to redraw. Undo the move or use a wider brush.')


def _redraw(family, name, smoothness, tolerance, margin):
    # Each new preview replays all preceding redraws. Cache by exact cubic
    # coordinates in mm. Clearances still get checked every time.
    rings = tuple(np.asarray(path,dtype=np.float64).tobytes() for path in family)
    fitted = _refit(rings,name,smoothness,tolerance,margin,s.trim_thou())
    return [np.frombuffer(path,dtype=np.float64).reshape(-1,6).tolist() for path in fitted]


@lru_cache(maxsize=32)
def _refit(rings, name, smoothness, tolerance, margin, trim):
    """Refit the edited shape, preserving its location and physical scale."""
    strength = .18 + .52*smoothness/100
    tol = min(.075, margin*.17, tolerance*(.40+1.2*smoothness/100))
    redrawn = []
    for ring in rings:
        nodes = np.frombuffer(ring,dtype=np.float64).reshape(-1,6)
        raw = s.flatten_outline(nodes,.001)
        simple = s.outline_is_simple(raw)
        if not simple:
            raw = _trim_folds(raw, name)
        points = _smooth(raw,strength,min(.44,margin))
        curve = s.fit_outline(points,tol)
        # A few microns of fitting error at the red extrema would otherwise
        # resize the artwork and a locked blue line during final sizing.
        if simple:
            before = np.array(s.bounds([(True,nodes)])).reshape(2,2)
            after = np.array(s.bounds([(True,curve)])).reshape(2,2)
            ratio = (before[1]-before[0])/(after[1]-after[0])
            coords = np.asarray(curve).reshape(-1,3,2)*ratio
            coords[:,0] += before[0]-after[0]*ratio
            curve = coords.reshape(-1,6).tolist()
        redrawn.append(curve)
    result = _repair(redrawn,name)
    return tuple(np.asarray(path,dtype=np.float64).tobytes() for path in result)


def _nested(blue, red, clearance=.005):
    a = s._CheckRing(s.flatten_outline(blue[0], .001))
    b = s._CheckRing(s.flatten_outline(red[0], .001))
    if not b.contains(a.p[0]) or s._check_distance(a, b, clearance+.01) <= clearance:
        return False
    if len(red) > 1:
        holes = [s._CheckRing(s.flatten_outline(n, .001)) for n in blue[1:]]
        # Match the clearance the native document reader expects between
        # the two inks around cutouts, with room for Studio's float storage.
        near = max(clearance, .053, s._check_distance(a,b,6.36)-.060)
        for nodes in red[1:]:
            pocket = s._CheckRing(s.flatten_outline(nodes, .001))
            if (pocket.contains(a.p[0]) or
                (a.contains(pocket.p[0]) and not any(h.contains(pocket.p[0]) for h in holes)) or
                any(s._check_distance(ref, pocket, near+.01) <= near for ref in [a]+holes)):
                return False
    return True


_NAMES = ('blue', 'red')


def _commands(edits):
    """Normalize legacy drags and both kinds of rebuild before attempting repairs."""
    commands = []
    for op in edits or ():
        try:
            target = op['line']
            redraw, guard = op.get('redraw',False), op.get('guard',False)
            follow = op.get('follow', False)
            strokes = op.get('paint')
            local,whole = op.get('local',False),op.get('smooth',False)
            strength = op.get('strength')
            if (type(local) is not bool or type(whole) is not bool or
                (local and whole) or ((local or whole) and (not redraw or guard)) or
                (strength is not None and (type(strength) is not int or not 0<=strength<=100))):
                raise ValueError
            path = []
            if type(follow) is not bool or (follow and (redraw or target!='both')):
                raise ValueError
            if target not in ('blue','red','both') or type(redraw) is not bool or type(guard) is not bool:
                raise ValueError
            brush = op.get('brush')
            if brush is not None:
                # Raster erasures are handled before replaying contour edits.
                r, xy = float(brush['r']), tuple(map(float, brush['xy']))
                if (not local or strokes is not None or brush['mode'] != 'smooth' or
                        not 0 < r <= 10000 or not xy or len(xy)%2 or not all(map(math.isfinite,xy))):
                    raise ValueError
                commands.append(('brush',(target,strength,(r,xy))))
                continue
            if strokes is not None:
                if not strokes or not redraw or guard or target!='both':
                    raise ValueError
                for stroke in strokes:
                    mode, r = stroke['mode'], float(stroke['r'])
                    xy = tuple(map(float,stroke['xy']))
                    if (mode not in ('include','exclude','erase') or not 0 < r <= 10000 or
                        not xy or len(xy)%2 or not all(map(math.isfinite,xy))):
                        raise ValueError
                    path.append((mode,r,xy))
            if path or local or whole:
                action='smooth' if whole else 'local' if local else 'paint'
                commands.append((action,(target,strength,tuple(path))))
                continue
            if redraw:
                commands.append(('guard' if guard else 'redraw', target))
                continue
            x, y, dx, dy, r = (float(op[k]) for k in ('x','y','dx','dy','r'))
            if guard or not all(map(math.isfinite, (x,y,dx,dy,r))) or r <= 0:
                raise ValueError
            if dx or dy:
                commands.append(('follow' if follow else 'move',target,x,y,dx,dy,r))
        except (ValueError, TypeError, KeyError, AttributeError):
            raise ValueError('Invalid contour edit. Undo or reset the affected edits.') from None
    # Legacy erase entries remove paint regardless of which Redraw applied it.
    # Associate its mask with earlier intersecting batches before caching.
    # Consequently Undo can reuse the old checkpoint and a new erase cannot.
    erasers=[]
    def limits(stroke):
        _,r,xy=stroke
        x,y=xy[::2],xy[1::2]
        return min(x)-r,min(y)-r,max(x)+r,max(y)+r
    def overlap(a,b):
        return a[0]<=b[2] and a[1]<=b[3] and b[0]<=a[2] and b[1]<=a[3]
    for i in range(len(commands)-1,-1,-1):
        if commands[i][0] not in ('local','paint','smooth'):
            continue
        kind,(target,strength,strokes)=commands[i]
        if not strokes:
            continue
        if erasers:
            ink=[limits(st) for st in strokes if st[0]!='erase']
            tail=tuple(st for rect,st in erasers if any(overlap(rect,k) for k in ink))
            if tail:
                commands[i]=(kind,(target,strength,strokes+tail))
        erasers.extend((limits(st),st) for st in strokes if st[0]=='erase')
    return tuple(commands)


def _copy(state):
    # Rings are immutable between edits. New deformation replaces each affected
    # path. Only these outer lists can change when dropping optional pockets.
    w,h,blue,red,links,corrected = state
    return w,h,list(blue),list(red),list(links),list(corrected)


def _attempt(base, moves, redraw, spec, coupled=False, local_moves=None, brush=None, automatic=False,
             detect_gaps=False):
    """Check one complete candidate without mutating the last accepted contours."""
    im,overall_mm,inner_mm,outer_mm,tolerance,bridge,smoothness,paired,enabled = spec
    follow = any(m[0]=='follow' for m in moves) or (paired and redraw=='both' and not moves and brush is None)
    draw_blue, draw_red = enabled
    width, height, blue, red, links, corrected = _copy(base)
    scale = max(width, height)
    changed = [False,False]
    families = (blue, red)
    for kind,target,x,y,dx,dy,r in moves:
        center = np.array([x,y])*scale
        move = np.array([dx,dy])*scale
        for k,name in enumerate(_NAMES):
            if (k==0 if kind=='follow' else enabled[k] and target in (name,'both')):
                family = families[k]
                i, projection = _nearest(family,center)
                # Applying one continuous displacement field to both outlines
                # carries the opposing side along without inverting the gap.
                anchor = center if coupled else projection
                family[i] = _deform(family[i],anchor,move,r*scale)
                changed[k] = True
    for k,name in enumerate(_NAMES):
        family = families[k]
        selected = k==0 if follow else enabled[k]
        if selected and redraw in (name,'both'):
            if brush is not None:
                smoothed = retouch.smooth_stroke(family,brush,scale,smoothness,min(inner_mm,outer_mm),_smooth)
                if all(a is b for a,b in zip(family,smoothed)):
                    continue
                family[:] = smoothed
            elif local_moves is not None:
                family[:] = retouch.refit(family,name,local_moves,scale,smoothness,min(inner_mm,outer_mm),_smooth)
            else:
                family[:] = _redraw(family,name,smoothness,tolerance,min(inner_mm,outer_mm))
            corrected[k] = changed[k] = True
        elif changed[k]:
            updated = _repair(family,name)
            corrected[k] |= updated[0] is not family[0]
            family[:] = updated
    if brush is not None and not any(changed):
        return base
    if smoothness == 50 and not any(changed) and not detect_gaps:
        return width,height,blue,red,links,corrected
    # Keep a conservative packing envelope even without an outer cut.
    if follow:
        new = offset.follow((width,height,blue,red,links,corrected),overall_mm,outer_mm)
        if local_moves:
            new = _restore_outer(base,new,retouch.regions(local_moves,'blue'),overall_mm,outer_mm)
        width,height,blue,red,links,corrected = new
    elif draw_blue and not draw_red and not _nested(blue, red):
        red = s.merge_close_runs(s._parallel_outline(blue[0], .022, outer_mm))
    if overall_mm is not None and not follow:
        x0, y0, x1, y1 = s.bounds([(True, red[0])])
        factor = overall_mm / max(x1-x0, y1-y0)
        if abs(factor-1.) > 1e-12:
            for family in (blue, red):
                family[:] = [(np.asarray(path)*factor).tolist() for path in family]
            links = [(a*factor,b*factor) for a,b in links]
            width *= factor
            height *= factor
            if factor < 1:
                for family, active in ((blue, draw_blue), (red, draw_red)):
                    # Resizing affects both same-ring returns and spacing from
                    # retained pockets to the rest of the same toolpath.
                    if active and (s._cut_contact(family[0]) is not None or not s._safe_holes(family)):
                        raise ValueError(f'A cut returns within {s.trim_thou()/1000:.3f} in. Shorten the drag or increase overall size.')
    # Check after final sizing. Leave 40% of the selected outer offset,
    # capped at 0.010 in, plus the chord error of both flattened curves.
    separation = min(.254, .4*outer_mm)+.0021 if any(changed) else .005
    if draw_blue and draw_red and not _nested(blue,red,separation):
        raise ValueError('Blue and red would cross or run too close. Move both lines together or increase the outer spacing.')
    if links:
        before = len(blue)
        blue, red, _ = s._finish_joins(blue, red, links, bridge, im, width, height, draw_blue, draw_red,
                                      edited=not automatic, detect_gaps=detect_gaps)
        if draw_blue and draw_red and len(blue)<before and len(red)>1 and not _nested(blue,red,separation):
            raise ValueError('An outer pocket would cut through the inner sticker.')
    # Join validation checks automatic ink coverage when there are links.
    # Every edited curve is allowed to pass through printed artwork.
    if automatic and not links and any(enabled):
        _validate_ink(im, width, height, [f for f,on in zip((blue,red),enabled) if on])
    return width, height, blue, red, links, corrected


def _constrain(base, move, unlocked, spec, tried=False):
    """Keep the requested grab point whenever surrounding geometry can give.

    First try a wider, shared brush, then search along the original drag.
    A brush wider than 1.5 times the displacement bounds the smoothstep
    gradient below one, preventing local orientation reversal. Every result
    still has to pass the spacing and connection checks.
    """
    if not tried:
        try:
            return _attempt(base,[move],None,spec)
        except ValueError:
            pass
    kind,target,x,y,dx,dy,r = move
    scale = max(base[:2])
    travel = math.hypot(dx,dy)
    both = unlocked=='both' and all(spec[-1])
    spread = max(1.75*travel, r, 3*spec[3]/scale if both else 0.)
    # For a single-color adjustment the other color might be locked.
    # Only an explicit two-color repair may move the neighboring line.
    wide = kind,'both' if both else target,x,y,dx,dy,spread
    if both or spread>r:
        try:
            return _attempt(base,[wide],None,spec,coupled=both)
        except ValueError:
            pass
    # Keep earlier valid edits. Never accept a value that has only passed
    # a coarse screen-space test. Stop well below one thousandth of an inch.
    lo, hi = 0., 1.
    last = base
    for _ in range(10):
        mid = .5*(lo+hi)
        candidate = kind,target,x,y,dx*mid,dy*mid,max(r,1.75*travel*mid)
        try:
            last = _attempt(base,[candidate],None,spec)
            lo = mid
        except ValueError:
            hi = mid
        if (hi-lo)*travel*scale < .012:
            break
    return last


def _commit(base, moves, mode, unlocked, spec):
    """Guards leave legal drags untouched. Redraw also simplifies the curves."""
    redraw = unlocked if mode=='redraw' else None
    try:
        return _attempt(base,moves,redraw,spec)
    except ValueError:
        if mode=='strict':
            # Retain the direct API's validation for uncommitted raw moves.
            raise
    # Old histories may contain several crossed moves before one Redraw.
    # Resolve each while retaining all unaffected earlier and later edits.
    state = base
    for move in moves:
        state = _constrain(state,move,unlocked,spec,tried=len(moves)==1 and not redraw)
    if redraw:
        try:
            return _attempt(state,[],redraw,spec)
        except ValueError:
            # Very tight spacing may be legal before simplification only.
            # Keep the verified corrected curves in this case.
            pass
    return state


# A drag and its guard form one checkpoint. Resuming from the latest exact
# prefix makes normal drag-release latency independent of undo-history length.
_checkpoints = OrderedDict()


def _restore_outer(base,new,brushes,overall,margin):
    """Use original outer handles outside the changed arcs if still safe."""
    w,h,old_inner,old_outer,_,_ = base
    width,height,inner,outer,links,corrected = new
    def scaled(family,f):
        return list(family) if f==1 else [(np.asarray(path)*f).tolist() for path in family]
    ratio = width/w
    prior = scaled(old_outer,ratio)
    saved = localfit.restore(prior,outer,width,height,brushes,margin)
    box = np.array(s.bounds([(True,saved[0])])).reshape(2,2)
    factor = overall/max(box[1]-box[0]) if overall is not None else 1.
    # Undo the small size correction introduced by the fresh outer fit.
    # In particular, internal edits should leave both exterior rings exact.
    if abs(factor*ratio-1)<1.e-10:
        factor = 1/ratio
    candidate=scaled(saved,factor)
    core=scaled(inner,factor)
    if abs(factor*ratio-1)<1.e-10:
        for paths,previous in [(core,old_inner),(candidate,old_outer)]:
            for i,(path,before) in enumerate(zip(paths,previous)):
                if len(path)==len(before) and np.allclose(path,before,atol=1.e-10,rtol=0):
                    paths[i]=before
    for paths in (core,candidate):
        if s._cut_contact(paths[0]) is not None or not s._safe_holes(paths):
            return new
    if not _nested(core,candidate):
        return new
    # The two different inks have independent spacing around free holes.
    # Do not replace a wider, safe offset by splicing into an old bottleneck.
    def distance(a,b):
        return s._check_distance(s._CheckRing(s.flatten_outline(a[0],.001)),
                                 s._CheckRing(s.flatten_outline(b[0],.001)),margin+.05)
    if distance(core,candidate)<min(margin-.052,distance(old_inner,old_outer)*ratio*factor-.003):
        return new
    return width*factor,height*factor,core,candidate,[(a*factor,b*factor) for a,b in links],corrected


def _paint(state, strokes, spec, local=False):
    from paint import apply
    im,overall,_,outer_mm,_,bridge,smooth = spec[:7]
    w,h,original,old_outer,anchors,_ = _copy(state)
    body = apply(original,w,h,strokes,smooth,local=local)
    if body==original:
        return state
    result = offset.follow((w,h,body,old_outer,anchors,[True,True]),overall,outer_mm)
    if local:
        result = _restore_outer(state,result,strokes,overall,outer_mm)
    width,height,inner,outer,links,_ = result
    if not _nested(inner,outer):
        raise ValueError('The painted curves overlap. Enlarge the painted area or move it away from the edge.')
    if links:
        s._finish_joins(inner,outer,links,bridge,im,width,height,edited=True)
    return result


def fit(im, art_mm, overall_mm, inner_mm, outer_mm, tolerance, bridge,
        smoothness=50, edits=None, draw_blue=True, draw_red=True, *, detect_gaps=False):
    """Return the same six fields as studio3._fitted_sticker for preview or export."""
    if not isinstance(smoothness, (float, int)) or not 0 <= smoothness <= 100:
        raise ValueError('Smoothness must be between 0 and 100.')
    commands = _commands(edits)
    enabled = draw_blue,draw_red
    params = im,overall_mm,inner_mm,outer_mm,tolerance,bridge,smoothness
    paired = False
    key, state = _base(im, art_mm, overall_mm, inner_mm, outer_mm, tolerance, bridge, smoothness, detect_gaps)
    start = 0
    for i in range(len(commands)-1,-1,-1):
        if commands[i][0] in ('move','follow'):
            continue
        prefix = key,enabled,commands[:i+1]
        if prefix in _checkpoints:
            state,paired = _checkpoints[prefix]
            _checkpoints.move_to_end(prefix)
            start = i+1
            break
    if not start and (smoothness!=50 or detect_gaps):
        state = _attempt(state,[],None,params+(paired,enabled),automatic=True,detect_gaps=detect_gaps)
    for i in range(start,len(commands)):
        if commands[i][0] in ('move','follow'):
            continue
        mode,target = commands[i]
        spec = params+(paired,enabled)
        moves = commands[start:i]
        if mode=='brush':
            line,amount,brush = target
            if moves:
                state = _commit(state,moves,'guard','both',spec)
                paired = moves[-1][0]=='follow'
            strength = smoothness if amount is None else amount
            selected = params[:-1]+(strength,paired,enabled)
            result = _attempt(state,[],line,selected,brush=brush)
            if result is not state:
                state,paired = result,False
        elif mode in ('paint','local','smooth'):
            target,amount,strokes=target
            if amount is None:
                amount=smoothness
            if moves:
                state = _commit(state,moves,'guard','both',spec)
                paired = moves[-1][0]=='follow'
            selected=params[:-1]+(amount,)
            if mode=='local':
                first=i
                while first>0 and commands[first-1][0] in ('guard','move','follow'):
                    first-=1
                recent=[c for c in commands[first:i] if c[0] in ('move','follow')]
                if recent:
                    # Only the continuous runs touched since the previous
                    # explicit action are eligible. Leave valid guarded curves
                    # in place when a new fit would compromise a clearance.
                    try:
                        state = _attempt(state,[],target,selected+(paired,enabled),local_moves=recent)
                    except ValueError:
                        pass
            if any(k!='erase' for k,r,xy in strokes):
                result = _paint(state,strokes,selected+(paired,enabled),local=mode=='local')
                if result is not state:
                    state=result
                    paired=True
            if mode=='smooth':
                # Global smoothing is explicit, including all retained holes.
                state=_attempt(state,[],'both',selected+(paired,enabled))
        else:
            state = _commit(state,moves,mode,target,spec)
            if moves:
                paired = moves[-1][0]=='follow'
            if target!='both':
                paired = False
        start = i+1
        _checkpoints[key,enabled,commands[:start]] = state,paired
        if len(_checkpoints)>96:
            _checkpoints.popitem(last=False)
    if start<len(commands):
        state = _commit(state,commands[start:],'strict',None,params+(paired,enabled))
    return _copy(state)
