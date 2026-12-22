"""A fast, coarse count only. No fitted curves, placement output or project writer."""
from functools import lru_cache
from pathlib import Path
import math

import numpy as np
from numpy.lib.stride_tricks import sliding_window_view
from PIL import Image, ImageDraw

import studio3 as studio


@lru_cache(maxsize=4)
def _small(file_key, edge):
    # Use the same border rule on a thumbnail. The optional link sketch
    # below only needs a few sample pixels from each visible area.
    with Image.open(file_key[0]) as source:
        if source.format not in studio.IMAGE_TYPES or getattr(source, 'is_animated', False):
            raise ValueError('Choose a still PNG, JPG or WebP image.')
        source.thumbnail((256, 256), Image.Resampling.NEAREST)
        clean, _ = studio.clean_sticker(source, edge[0], aggression=edge[1])
    shape = np.asarray(clean.getchannel('A')) >= 128
    groups = studio._art_regions(shape)
    segments = []
    if 1 < len(groups) <= 50:
        # Link isolated details to the nearest point of the central shape.
        # Choosing a central run keeps the sketch inside the artwork bounds.
        edges = np.asarray([(x,y) for y,a,b in groups[0] for x in (a,b-1)])
        for group in groups[1:]:
            y,a,b = max(group, key=lambda row: row[2]-row[1])
            point = ((a+b-1)//2, y)
            near = edges[((edges-point)**2).sum(axis=1).argmin()]
            segments.append((point, tuple(near.tolist())))
    return shape, segments


def _linked(mask, segments, size, margin, inner, join):
    if not segments: return mask
    # The disk expansion in _spans adds the inner margin to both sides
    # of the link sketch, so subtract it here to avoid double counting.
    pixels = max(mask.shape) / (size-2*margin)
    diameter = max(1, min(2*max(mask.shape), round((join-2*inner)*pixels)))
    canvas = Image.fromarray(mask.astype('uint8'))
    pen = ImageDraw.Draw(canvas)
    for a,b in segments:
        pen.line((a,b), fill=1, width=diameter)
    return np.asarray(canvas)!=0


@lru_cache(maxsize=2)
def _limits(paper='12x12'):
    outline, dot = studio._sheet_guides(paper=paper)
    # Vertical chains of the selected stepped page.
    left = outline[[2,1,0,11,10,9]] / 25.4
    right = outline[[3,4,5,6,7,8]] / 25.4
    right[1:3,1] = right[1:3,1].mean()
    return left, right, dot / 25.4


def _walls(gap, size, draw_dot=True, paper='12x12'):
    left, right, marker = _limits(paper)
    bottom = min(left[-1,1], right[-1,1]) - gap*.5
    top = max(left[0,1], right[0,1]) + gap*.5
    span = bottom - top
    # A half-gap around both the wall and each piece accounts for spacing.
    n = max(128, min(420, round(92*span/size)))
    h = span/n
    y = top + (np.arange(n)+.5)*h
    # Move the wall sample toward the nearer corner for vertical clearance.
    y_corner = np.where(y < (top+bottom)*.5, y-gap*.5, y+gap*.5)
    a = np.interp(y_corner, left[:,1], left[:,0])
    b = np.interp(y_corner, right[:,1], right[:,0])
    sel = (y >= marker[:,1].min() - gap*.5) & (y <= marker[:,1].max() + gap*.5)
    if draw_dot: a[sel] = np.maximum(a[sel], marker[:,0].max())
    return a + gap*.5, b - gap*.5, h


def _spans(mask, scale, radius, h):
    # Approximate the silhouette as a left/right span at each sampled y.
    # The disk extension covers both outline offsets and half the page gap.
    rows = np.flatnonzero(mask.any(axis=1))
    selected = mask[rows]
    physical_height = mask.shape[0]*scale + 2*radius
    n = max(1, round(physical_height/h))
    centers = ((np.arange(n)+.5) * physical_height/n)[:,None]
    delta = np.abs(centers - ((rows+.5)*scale + radius))
    delta = np.maximum(0, delta - (.5*scale + .5*physical_height/n))
    extension = np.sqrt(np.maximum(0, radius**2 - delta**2))
    extension[delta > radius + 1e-9] = -np.inf
    a = selected.argmax(axis=1)*scale + radius
    b = (mask.shape[1] - selected[:,::-1].argmax(axis=1))*scale + radius
    return (a-extension).min(axis=1), (b+extension).max(axis=1)


def _capacity(mask, size, gap, margin, draw_dot=True, paper='12x12'):
    wall_a, wall_b, _ = _limits(paper)
    width = wall_b[:,0].max() - wall_a[:,0].min()
    height = min(wall_a[-1,1], wall_b[-1,1]) - max(wall_a[0,1], wall_b[0,1])
    if size + 2*gap > max(width, height) or 2*gap >= height:
        return 0
    left, right, h = _walls(gap, size, draw_dot, paper)
    n = len(left)
    scale = (size-2*margin) / max(mask.shape)
    radius = margin + gap*.5
    shapes = []
    for m in (mask, np.rot90(mask,-1)):
        if m.shape[1]*scale+2*radius > right.max()-left.min(): continue
        if m.shape[0]*scale+2*radius > h*n: continue
        lo, hi = _spans(m, scale, radius, h)
        width = m.shape[1]*scale + 2*radius
        shapes.extend([(lo, hi, width), (width-hi[::-1], width-lo[::-1], width)])
    if not shapes: return 0
    # Count aligned rows first, trying all vertical starts. Use physical
    # limits at each corner rather than a single rectangular safe area.
    starts = np.full((len(shapes), n), np.inf)
    stops = np.full_like(starts, -np.inf)
    best = 0
    for i,(lo,hi,width) in enumerate(shapes):
        k = len(lo)
        starts[i,:n-k+1] = (sliding_window_view(left,k)-lo).max(axis=1)
        stops[i,:n-k+1] = (sliding_window_view(right,k)-hi).min(axis=1)
        pitch = max(.001,float((hi-lo).max()))
        caps = np.maximum(0, 1 + np.floor((stops[i]-starts[i])/pitch))
        best = max(best, int(np.bincount(np.arange(n)%k, caps).max()))
    if best == 0 or best > 135: return best
    # A tiny table of horizontal clearances at different y offsets lets
    # adjacent pieces turn and interleave. Only the count is retained.
    reach = max(len(a) for a,b,w in shapes)
    step = np.full((len(shapes),len(shapes),2*reach+1),-np.inf)
    for i,(_,a,_) in enumerate(shapes):
        for j,(b,_,_) in enumerate(shapes):
            k = len(b)
            overlap = sliding_window_view(np.pad(a,k-1,constant_values=-np.inf),k)
            step[i,j,reach-k+1:reach+len(a)] = (overlap-b).max(axis=1)
    widths = np.array([w for _,_,w in shapes])[:,None]
    for weight in (0., .15, 1.):
        penalty = widths + weight*h*np.arange(n)
        for first in range(len(shapes)):
            x = starts.copy()
            count = 0
            while True:
                score = x+penalty
                score[x>stops] = np.inf
                if count == 0:
                    i,y = first,score[first].argmin()
                else:
                    i,y = divmod(score.argmin(),n)
                if not math.isfinite(score[i,y]): break
                count += 1
                a,b = max(0,y-reach),min(n,y+reach+1)
                view = x[:,a:b]
                np.maximum(view,x[i,y]+step[i,:,a-y+reach:b-y+reach],out=view)
            best = max(best,count)
    return best


def count(req):
    """Estimate copies on the calibrated sheet, retaining both outline margins.

    Edits, curve fitting, close returns and the exact connection shoulders are
    left to Preview sheet. Hidden cut colors still reserve the same footprint.
    """
    path = Path(req['source']).absolute()
    studio.check_trim(req.get('trim',25))
    if path.suffix.lower() not in studio.IMAGE_SUFFIXES:
        raise ValueError('Choose a PNG, JPG or WebP image.')
    size, gap = float(req['size']), float(req['gap'])/1000
    inner, outer, join = float(req['inner']), float(req['outer']), float(req['join'])
    margin = (inner+outer)/1000
    paper=req.get('paper','12x12')
    longest=max(studio.page_inches(paper))
    if not 0 < size < longest or not .05 <= gap < longest:
        raise ValueError('Check the sticker size and sheet gap.')
    if not 5 <= inner <= 250 or not 5 <= outer <= 250:
        raise ValueError('Outline spacing must be 0.005 to 0.250 in.')
    if not .08 <= join <= .6:
        raise ValueError('Choose a join width of 0.08 to 0.60 inch.')
    if size-2*margin <= 1e-8 / 25.4:
        raise ValueError('Increase overall size or reduce the outline spacing.')
    stat = path.stat()
    key = (path,stat.st_size,stat.st_mtime_ns,stat.st_ctime_ns)
    mask, segments = _small(key, studio.edge_policy(req['border'], req.get('aggression',50)))
    mask = _linked(mask, segments, size, margin, inner/1000, join)
    return int(_capacity(mask, size, gap, margin, req.get('draw_dot',True), paper))
