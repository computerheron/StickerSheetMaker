"""Boolean edits to cut paths and separate, non-destructive artwork erasures.

Brush strokes are round-ended polylines in normalized artwork coordinates.
Trace the zero level of the union/difference of signed distance functions.
Keeping subpixel distances on both sides of each edge lets the fitter see a
smooth boundary rather than the stair steps of a low resolution bitmap.
"""
import math

import numpy as np
import studio3 as s


_SPLIT = ('Paint would leave separate pieces. Connect Include to the sticker '
          'or shorten the Exclude stroke.')
_HOLE = ('A painted hole is too narrow or close to another edge. Use a wider '
         'brush or leave at least {:.3f} in of material around the hole.')


def erases_art(op):
    # Earlier saved paint arrays can contain an 'erase' command that restores
    # cut geometry. Keep that history separate from the artwork eraser.
    brush = op.get('brush') if isinstance(op, dict) else None
    return isinstance(brush, dict) and brush.get('mode') == 'erase_art'


def cut_edits(edits):
    return [op for op in edits if not erases_art(op)]


def erased(image, edits):
    """Mask pixels at source resolution, keeping the original extent and paths."""
    from PIL import Image
    span = max(image.size)
    result = image
    for op in edits:
        if not erases_art(op):
            continue
        brush = op['brush']
        radius = float(brush['r'])
        path = np.asarray(brush['xy'], dtype=float).reshape(-1, 2)
        if not 0 < radius <= 10000 or not len(path) or not np.all(np.abs(path) <= 10000):
            raise ValueError('Invalid artwork eraser stroke. Undo it and try again.')
        # Pixel centers are half a sample inside the bitmap. Limit distance
        # work to the affected rectangle and antialias the edge in one pixel.
        path = path * span - .5
        radius *= span
        lo = np.maximum(0, np.floor(path.min(axis=0)-radius-1).astype(int))
        hi = np.minimum(image.size, np.ceil(path.max(axis=0)+radius+1).astype(int))
        if (lo >= hi).any():
            continue
        if result is image:
            result = image.copy()
        # Bound working memory for diagonal strokes on large photographs.
        width = hi[0]-lo[0]
        rows = max(1, 1_048_576//width)
        for top in range(lo[1], hi[1], rows):
            bottom = min(hi[1], top+rows)
            field = np.full((bottom-top, width), 1., np.float32)
            _stroke(field, 'exclude', radius, path-(lo[0], top))
            if field.min() >= .5:
                continue
            # RGBA is unpremultiplied. Partial coverage decreases only alpha,
            # avoiding a dark fringe when printed on white stock.
            tile = np.array(result.crop((lo[0], top, hi[0], bottom)))
            alpha = tile[:, :, 3]
            field += .5
            np.clip(field, 0., 1., out=field)
            field *= alpha
            alpha[:] = np.rint(field)
            tile[alpha==0] = 0
            result.paste(Image.fromarray(tile), (lo[0], top))
    return result


def _seed(polygons, rings, shape):
    """Even/odd fill plus exact point-to-chord distances near the cut.

    Keep each ring's scanline crossings as a fingerprint. When a new hole
    is cut in the middle, the original exterior keeps every Bezier handle.
    """
    occupied = np.zeros(shape, np.uint8)
    field = np.full(shape, 4., np.float32)
    known = {}
    for p, nodes in zip(polygons, rings):
        first = np.ceil(p[:, 1]).astype(int)
        last = np.roll(first, -1)
        count = np.abs(last-first)
        i = np.repeat(np.arange(len(p)), count)
        y = np.arange(len(i)) + np.repeat(np.minimum(first,last)+count-count.cumsum(), count)
        x0, y0 = p[i].T
        x1, y1 = p[(i+1) % len(p)].T
        x = np.ceil(x0 + (y-y0)*(x1-x0)/(y1-y0)).astype(int)
        edge, hits = np.unique(y*shape[1]+x, return_counts=True)
        edge = edge[hits % 2 == 1]
        occupied.ravel()[edge] ^= 1
        known[edge.tobytes()] = nodes

        # Every grid site bracketing a crossing is at most one step from
        # its edge. Splat a 3x3 band around samples one step apart.
        delta = np.roll(p, -1, axis=0)-p
        length2 = np.sum(delta**2, axis=1)
        count = np.ceil(np.sqrt(length2)).astype(int)
        count[count>0] += 1
        i = np.repeat(np.arange(len(p)), count)
        t = (np.arange(len(i))-np.repeat(count.cumsum()-count,count))/(count[i]-1)
        px, py = p[i].T
        dx, dy = delta[i].T
        x = np.rint(px+t*dx).astype(int)
        y = np.rint(py+t*dy).astype(int)
        denom = length2[i]
        for v in (-1,0,1):
            for u in (-1,0,1):
                a,b = x+u-px,y+v-py
                f = np.clip((a*dx+b*dy)/denom,0,1)
                np.minimum.at(field,(y+v,x+u),(a-f*dx)**2+(b-f*dy)**2)
    np.bitwise_xor.accumulate(occupied,axis=1,out=occupied)
    np.sqrt(field,out=field)
    np.maximum(field,1.e-5,out=field)
    np.negative(field, out=field, where=(occupied == 0))
    return field,known


def _simplify(path):
    """Skip redundant mouse samples within 0.15 grid steps of a chord.

    The swept round brush follows each entire chord. This keeps a broad,
    slow stroke from repainting essentially the same pixels hundreds of
    times, without rounding corners or skipping reversals.
    """
    if len(path)<6:
        return path
    keep = np.zeros(len(path),dtype=bool)
    keep[0]=keep[-1]=True
    stack = [(0,len(path)-1)]
    while stack:
        i,j = stack.pop()
        if j<=i+1:
            continue
        a,b = path[i],path[j]
        dx,dy = b-a
        x,y = (path[i+1:j]-a).T
        t = np.clip((x*dx+y*dy)/max(dx*dx+dy*dy,1.e-25),0,1)
        d2 = (x-t*dx)**2+(y-t*dy)**2
        k = int(d2.argmax())
        if d2[k]>.15**2:
            split = i+1+k
            keep[split]=True
            stack.extend(((i,split),(split,j)))
    return path[keep]


def _stroke(field, mode, radius, path, seed=None, added=None):
    """Compose the swept disks in order, including single clicks."""
    height,width = field.shape
    pad = radius+2
    path = _simplify(path)
    if len(path)==1:
        path = np.repeat(path,2,axis=0)
    for a,b in zip(path[:-1],path[1:]):
        # Tile very long strokes to bound memory and skip empty corners.
        num = max(1,math.ceil(np.max(np.abs(b-a))/max(2*pad,128)))
        for i in range(num):
            lo,hi = a+(b-a)*(i/num), a+(b-a)*((i+1)/num)
            x0,y0 = np.maximum(0, np.floor(np.minimum(lo,hi)-pad).astype(int))
            x1,y1 = np.minimum((width,height),np.ceil(np.maximum(lo,hi)+pad).astype(int))
            if x0>=x1 or y0>=y1:
                continue
            dx,dy = (hi-lo).astype(np.float32)
            x = (np.arange(x0,x1,dtype=np.float32)-np.float32(lo[0]))[None,:]
            for start in range(y0,y1,256):
                stop = min(y1,start+256)
                y = (np.arange(start,stop,dtype=np.float32)-np.float32(lo[1]))[:,None]
                if dx==dy==0:
                    dist = np.sqrt(x*x+y*y)
                else:
                    u = np.clip((x*dx + y*dy)/(dx*dx+dy*dy),0,1)
                    dist = np.sqrt((x-u*dx)**2+(y-u*dy)**2)
                part = field[start:stop,x0:x1]
                # Remember which *current edges* surround newly added
                # material. Old brush centers alone would misclassify a
                # closed exclusion drawn over fully erased paint.
                if added is not None:
                    marks = added[start:stop,x0:x1]
                    if mode=='include':
                        marks |= (part<0) & (dist<=np.float32(radius))
                    elif mode=='exclude':
                        marks[dist<np.float32(radius)]=False
                if mode=='include':
                    np.maximum(part,np.float32(radius)-dist,out=part)
                elif mode=='exclude':
                    np.minimum(part,dist-np.float32(radius),out=part)
                else:
                    # Erasing reinstates the original geometry on either
                    # side of its edge. At the boundary of an erased patch
                    # use the signed distance to the brush for a smooth rim.
                    original = seed[start:stop,x0:x1]
                    inside = dist<=np.float32(radius)+1.e-4
                    removed = part<0
                    stock = original>=0
                    d = np.float32(radius)+1.e-4-dist
                    add = removed & stock
                    trim = ~removed & ~stock
                    if added is not None:
                        marks |= inside & add
                        marks[inside & trim]=False
                    np.copyto(part,original,where=inside & ~(add | trim))
                    np.clip(d,part,original,out=part,where=add)
                    np.clip(-d,original,part,out=part,where=trim)


def _loops(field,known,pitch,origin,added):
    """Trace all boundaries. Pair crossings consistently at a saddle."""
    x,y,dx,u,v,dy = s._level_edges(field,0.)
    n = len(x)+len(u)
    if not n:
        raise ValueError('Exclude removed the whole sticker. Undo or use a smaller brush.')
    coords = np.column_stack((np.r_[x+dx,u],np.r_[y,v+dy]))*pitch+origin
    # Each crossing belongs to two cells. Sort the cell sides clockwise.
    w = field.shape[1]
    hcode,vcode = y*w+x,v*w+u
    if added is not None:
        # Select the material side of each crossing for the island test.
        material = np.r_[hcode+(field[y,x]<0),vcode+w*(field[v,u]<0)]
        fresh = added.ravel()[material]
    keys = np.r_[4*hcode,4*vcode+3,4*(hcode-w)+2,4*(vcode-1)+1]
    order = np.argsort(keys)
    cell = keys[order]//4
    if (cell[::2]!=cell[1::2]).any():
        raise ValueError('A painted line reaches the trace limit. Shorten the stroke.')
    pairs = 2*np.flatnonzero(cell[1:-1:2]==cell[2::2])
    pairs = pairs[field.ravel()[cell[pairs]]<0.]
    order[pairs+1],order[pairs+3] = order[pairs+3],order[pairs+1]
    mates = np.empty_like(order)
    mates[order] = order[np.arange(len(order))^1] % n
    left,right = mates[:n].tolist(),mates[n:].tolist()
    seen = bytearray(n)
    loops = []
    for start in range(n):
        if seen[start]:
            continue
        ring = []
        k = start
        while not seen[k]:
            seen[k]=1
            ring.append(k)
            k = right[k] if seen[left[k]] else left[k]
        poly = coords[ring]
        poly = poly[np.linalg.norm(poly-np.roll(poly,1,axis=0),axis=1)>1.e-7]
        area = s._area(poly)
        if len(poly)<3 or abs(area)<1.e-7:
            continue
        indices = np.asarray(ring)
        key = np.sort(hcode[indices[indices<len(x)]]+1).tobytes()
        modified = added is not None and fresh[indices].any()
        loops.append((abs(area),poly if area>0 else poly[::-1],known.get(key),modified))
    loops.sort(key=lambda item: -item[0])
    return loops


def apply(inner,width,height,strokes,smoothness,*,local=False):
    """Return [main, *holes] in artwork millimeters, retaining free cutouts."""
    strokes = tuple(strokes)
    span = max(width,height)
    polys = [s.flatten_outline(nodes,.0015) for nodes in inner]
    low,high = polys[0].min(axis=0),polys[0].max(axis=0)
    brushes = []
    gap=s.self_gap_mm()
    for mode,r,xy in strokes:
        path = np.asarray(xy,dtype=np.float64).reshape(-1,2)
        radius = float(r)*span
        if (mode not in ('include','exclude','erase') or not len(path)
                or not np.isfinite(path).all() or not math.isfinite(radius)
                or radius<=0):
            raise ValueError('Invalid paint stroke. Undo it and paint again.')
        path = path*span
        # Reserve a thousandth of an inch for fitting error at the minimum
        # permitted diameter when scaled-down strokes are replayed.
        if gap and mode in ('exclude','erase') and 2*radius>=gap-1.e-7:
            radius=max(radius,(gap+.0254)/2)
        if mode=='erase' and not brushes:
            continue
        if mode=='include':
            low = np.minimum(low,path.min(axis=0)-radius)
            high = np.maximum(high,path.max(axis=0)+radius)
        brushes.append((mode,radius,path))
    if not brushes:
        return list(inner)
    extent = high-low
    pitch = max(.025,extent.max()/3600)
    origin = low-pitch*5
    shape = tuple(np.ceil(extent[::-1]/pitch).astype(int)+11)
    field,known = _seed([(p-origin)/pitch for p in polys],inner,shape)
    modes = set(mode for mode,r,path in brushes)
    seed = field.copy() if 'erase' in modes else None
    added = np.zeros(shape,dtype=bool) if len(modes)>1 else None
    for mode,radius,path in brushes:
        _stroke(field,mode,radius/pitch,(path-origin)/pitch,seed,added)
    if seed is not None and np.array_equal(field>=0,seed>=0):
        # A fully erased batch must leave every existing node, handle
        # and pocket in its original order, even with local fitting on.
        return list(inner)
    del seed
    loops = _loops(field,known,pitch,origin,added)
    if not loops:
        raise ValueError('Keep part of the sticker when using Exclude.')

    # A closed exclusion can leave a positive island inside a hole. Cut
    # just the enclosing rim, never a second loose piece inside that waste.
    body = s._CheckRing(loops[0][1])
    holes = []
    for area,poly,old,modified in loops[1:]:
        if not body.contains(poly[0]):
            raise ValueError(_SPLIT)
        if any(h.contains(poly[0]) for h,old_nodes in holes):
            if old is inner[0] or 'exclude' not in modes or modified:
                raise ValueError(_SPLIT)
            continue
        holes.append((s._CheckRing(poly),old))

    def fit(p,old):
        if old is not None:
            return old
        # Keep the sample pitch and cubic precision stable. Increasing fit
        # tolerance instead makes distant handles drift after local touchups.
        tolerance = min(.012+.00032*smoothness, .009*np.ptp(p,axis=0).min())
        return s.fit_outline(p,max(.004,tolerance),smooth_gain=s.SMOOTH_GAIN)

    main = fit(loops[0][1],loops[0][2])
    result = [main] if loops[0][2] is not None else s.merge_close_runs(main)
    for h,old in holes:
        if abs(s._area(h.p))<.65*gap**2 or np.ptp(h.p,axis=0).min()<gap-.002:
            raise ValueError(_HOLE.format(s.trim_thou()/1000))
        hole = fit(h.p,old)
        if old is None and s._cut_contact(hole) is not None:
            hole = s.merge_close_runs(hole)[0]
        if not s._safe_hole(hole,result[0],result[1:]):
            raise ValueError(_HOLE.format(s.trim_thou()/1000))
        result.append(hole)
    if local:
        import localfit
        return localfit.restore(inner,result,width,height,strokes)
    return result
