"""Rebuild the blue cut at a physical distance from the edited red cut.

The first contour in a family bounds the stock. Subsequent contours bound
cutouts, so expanding the stock moves those contours toward their centers.
"""
import math

import numpy as np
from PIL import Image, ImageDraw

import studio3 as s


def _bounds(nodes):
    return np.array(s.bounds([(True, nodes)])).reshape(2, 2)


def _separate(field, level):
    """Trace eroded lobes independently if the offset closes a narrow neck."""
    try:
        yield s._level_ring(field, level)
        return
    except ValueError:
        pass
    for runs in s._art_regions(field >= level):
        top, bottom = runs[0][0]-1, runs[-1][0]+2
        left = min(x for _, x, _ in runs)-1
        right = max(x for _, _, x in runs)+1
        part = field[top:bottom, left:right].copy()
        part[part >= level] = 0.
        for y, a, b in runs:
            part[y-top, a-left:b-left] = field[y, a:b]
        try:
            yield s._level_ring(part, level) + [left, top]
        except ValueError:
            continue


def _trace(nodes, radius, inset):
    """Subpixel parallel curves with a bounded distance band around the edge."""
    poly = s.flatten_outline(nodes, .0009)
    lo = poly.min(axis=0)
    size = np.ptp(poly, axis=0)
    if inset and size.min() < 2*radius+s.self_gap_mm()-.005:
        return
    # At larger radii the maximum chord error permits a coarser raster.
    # Bounding the scatter footprint keeps wide margins interactive.
    pitch = max(.026, radius/52., size.max()/4100)
    reach = math.ceil(radius/pitch)+2
    pad = reach+3
    xy = (poly-lo)/pitch + pad
    nx, ny = np.ceil(size/pitch).astype(int)+2*pad+1
    band = np.full((ny, nx), (radius+1.)**2, dtype=np.float32)
    # Bound the sagitta from discrete boundary sites to ~1 micron.
    step = math.sqrt(.008*radius)
    count = np.ceil(np.linalg.norm(poly-np.roll(poly, 1, axis=0), axis=1)/step).astype(int)
    ix = np.repeat(np.arange(len(poly)), count)
    t = ((np.arange(len(ix))-(count.cumsum()-count)[ix])/count[ix])[:, None]
    pts = xy[ix-1]*(1.-t)+xy[ix]*t
    s._scatter_distances(band, pts[:, 0], pts[:, 1], reach, pitch, pitch)
    mask = Image.new('1', (int(nx), int(ny)))
    ImageDraw.Draw(mask).polygon(list(map(tuple, np.rint(xy).tolist())), fill=1)
    band[np.asarray(mask) != inset] = 0.
    if inset:
        if band.max() < radius**2:
            return
        for path in _separate(band, radius**2):
            yield (path-pad)*pitch+lo
    else:
        np.negative(band, out=band)
        yield (s._level_ring(band, -radius**2)-pad)*pitch+lo


def _ring(nodes):
    return s._CheckRing(s.flatten_outline(nodes, .001))


def _outside(inner, box, radius, body):
    """Restore exact extremal dimensions lost in the smooth cubic fit."""
    poly = next(_trace(inner, radius, False))
    target = box + np.array([[-radius], [radius]])
    # A difficult inside corner can need a tighter refit to keep clearance.
    tol0 = min(.014, radius*.075)
    for tol in (tol0, .7*tol0, .4*tol0):
        try:
            curve = s.fit_outline(poly, tol)
            before = _bounds(curve)
            ratio = (target[1]-target[0])/(before[1]-before[0])
            pts = np.asarray(curve).reshape(-1, 3, 2)*ratio
            pts[:, 0] += target[0]-before[0]*ratio
            family = s.merge_close_runs(pts.reshape(-1, 6).tolist())
            if np.max(np.abs(_bounds(family[0])-target)) > 1.e-7:
                continue
            edge = _ring(family[0])
            if (not s.outline_is_simple(edge.p) or not edge.contains(body.p[0]) or
                    s._check_distance(body, edge, radius+.01) < radius-.035):
                continue
            return family
        except ValueError:
            continue
    raise ValueError('Cannot maintain the outer spacing here. Shorten the drag or widen the turn.')


def follow(state, overall_mm, outer_mm):
    """Return a new six-field fitted state, without changing any input paths.

    Fit the requested finished size *before* offsetting. An outward parallel
    adds exactly one radius to each extreme. Scaling the finished pair after
    a large pull instead would also shrink the specified physical spacing.
    """
    width, height, inner, _, links, corrected = state
    if not math.isfinite(outer_mm) or outer_mm <= 0:
        raise ValueError('Use positive outer spacing.')
    box = _bounds(inner[0])
    extent = max(box[1]-box[0])
    if extent <= 0 or (overall_mm is not None and
                       (not math.isfinite(overall_mm) or overall_mm <= 2*outer_mm)):
        raise ValueError('Increase the overall size or decrease the outer spacing.')
    scale = 1. if overall_mm is None else (overall_mm-2*outer_mm)/extent
    inner = [(np.asarray(nodes)*scale).tolist() for nodes in inner]
    links = [(np.asarray(a)*scale, np.asarray(b)*scale) for a, b in links]
    body = _ring(inner[0])
    if not s.outline_is_simple(body.p) or s._cut_contact(inner[0]) is not None:
        raise ValueError(f'The inner cut crosses or returns within {s.trim_thou()/1000:.3f} in. Shorten the drag.')
    if not s._safe_holes(inner):
        raise ValueError('An interior cut would be too narrow or too close to another cut.')
    family = _outside(inner[0], box*scale, outer_mm, body)
    outer = family[:1]
    add_insets(inner, outer, outer_mm, body, family[1:])
    return (width*scale, height*scale, inner, outer, links,
            [corrected[0], True])


def add_insets(inner, outer, outer_mm, body, pockets=(), first=1):
    """Offset each hole toward its center using the same clearance as a drag."""
    boundaries = [body]+[_ring(loop) for loop in inner[1:]]
    refs = {}

    def keep(nodes, parent=None):
        if not s._safe_hole(nodes, outer[0], outer[1:], refs=refs):
            return
        ring = _ring(nodes)
        if parent is None:
            if body.contains(ring.p[0]):
                return
        elif not parent.contains(ring.p[0]):
            return
        if all(s._check_distance(ref, ring, outer_mm+.01) >= outer_mm-.045
               for ref in boundaries):
            outer.append(nodes)

    for loop in pockets:
        keep(loop)
    for hole, parent in zip(inner[first:], boundaries[first:]):
        # The red hole remains even when there is insufficient space for
        # a second, smaller blue cut. Never substitute a coincident pass.
        before = len(outer)
        have_core = False
        for poly in _trace(hole, outer_mm, True):
            have_core = True
            try:
                candidate = s.fit_outline(poly, min(.015, outer_mm*.075))
            except ValueError:
                continue
            keep(candidate, parent)
        if have_core and len(outer) == before and s.trim_thou():
            # A narrow waist may leave two large lobes joined by a slit.
            # Open the slit and test each inset lobe as an independent cut.
            radius = .6*s.self_gap_mm()
            for poly in _trace(hole, outer_mm+radius, True):
                try:
                    core = s.fit_outline(poly, .01)
                    rounded = next(_trace(core, radius, False))
                    candidate = s.fit_outline(rounded, .01)
                except ValueError:
                    continue
                keep(candidate, parent)
