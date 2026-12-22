"""Redraw short runs of cubics inside a drag or a smoothing stroke."""
import math

import numpy as np

import localfit
import studio3 as s


def regions(moves, name):
    return tuple(('drag',r,(x,y,x+dx,y+dy)) for _,target,x,y,dx,dy,r in moves
                 if target in (name,'both'))


def _unit(v, fallback):
    if abs(v)<1.e-10:
        v=fallback
    return v/max(1.e-12,abs(v))


def _run(raw, start, end, strength, tolerance):
    """Refit an open interval with fixed endpoints and tangent directions."""
    z=raw[:,0]+1j*raw[:,1]
    arc=np.r_[0.,np.cumsum(abs(np.diff(z)))]
    length=arc[-1]
    if length<.03:
        return None
    count=max(10,math.ceil(length/.030))
    pitch=length/count
    z=np.interp(np.linspace(0.,length,count+1),arc,z)
    sigma=s.SMOOTH_GAIN*min(.04+.36*strength,length/10)
    extent=max(1,int(math.ceil(3*sigma/pitch)))
    v=np.arange(-extent,extent+1)*pitch
    weights=np.exp(-.5*(v/sigma)**2)
    d=np.convolve(np.pad(z,extent,mode='edge'),weights/weights.sum(),mode='valid')-z
    # Ease both ends into the original tangent. Never move the two seams.
    fade=np.minimum(1.,np.minimum(np.arange(count+1),np.arange(count,-1,-1))/(extent+1))
    limit=s.SMOOTH_GAIN*(.025+.10*strength)
    z+=fade**2*(3-2*fade)*d/np.sqrt(1.+(abs(d)/limit)**2)
    tangent=np.roll(z,-1)-np.roll(z,1)
    tangent/=np.maximum(1.e-10,abs(tangent))
    tangent[0]=_unit(complex(*start[4:]),z[1]-z[0])
    tangent[-1]=_unit(-complex(*end[2:4]),z[-1]-z[-2])
    arc=np.r_[0.,np.cumsum(abs(np.diff(z)))]
    pending=[(0,count)]
    curves=[]
    while pending:
        a,b=pending.pop()
        split,handles=s._fit_cubic(z[a:b+1],arc[a:b+1],tangent[a],tangent[b],tolerance)
        if split:
            if not 0<split<b-a:
                return None
            pending.extend(((a+split,b),(a,a+split)))
        else:
            curves.append((a,handles))
    # Relative incoming and outgoing handles belong to opposite segments.
    # Leave the outside-facing handle of each seam completely untouched.
    result=[list(start)]
    for j,(i,(left,right)) in enumerate(curves):
        result[-1][4:]=[left.real,left.imag]
        last=j==len(curves)-1
        point=z[curves[j+1][0]] if not last else z[-1]
        result.append(list(end) if last else [point.real,point.imag,0.,0.,0.,0.])
        result[-1][2:4]=[right.real,right.imag]
    return result


def _ring(nodes, brushes, scale, strength, tolerance, margin, periodic):
    p,t=s._sample_cut(nodes)
    inside=np.zeros(len(p),bool)
    for _,r,(x,y,ex,ey) in brushes:
        a=np.array([x,y])*scale
        v=np.array([ex-x,ey-y])*scale
        near=np.clip(np.sum((p-a)*v,axis=1)/max(1.e-16,v@v),0.,1.)
        inside|=np.sum((p-a-near[:,None]*v)**2,axis=1)<(r*scale+.025)**2
    if not inside.any():
        return nodes
    # A drag subdivides long cubics on its own. Limit the fit to segments
    # whose complete sampled span lies in the brush, never a distant turn.
    selected=np.ones(len(nodes),bool)
    selected[t[~inside].astype(int)]=False
    selected &= np.roll(inside[np.searchsorted(t,np.arange(len(nodes)))%len(p)],-1)
    if not selected.any():
        return nodes
    if selected.all():
        return s.fit_outline(periodic(p, .18+.52*strength, margin), tolerance)
    first=int(np.flatnonzero(~selected)[0])
    selected=np.roll(selected,-first)
    old=list(nodes[first:])+list(nodes[:first])
    p,t=s._sample_cut(old)
    p=np.vstack((p,p[0]))
    old.append(old[0])
    new=[list(old[0])]
    i=0
    while i<len(selected):
        if not selected[i]:
            i+=1
            new.append(list(old[i]))
            continue
        j=i+1
        while j<len(selected) and selected[j]:
            j+=1
        a,b=np.searchsorted(t,[i,j])
        run=_run(p[a:b+1],old[i],old[j],strength,tolerance)
        if run:
            new[-1][4:]=run[0][4:]
            new.extend(run[1:])
        else:
            new.extend(list(node) for node in old[i+1:j+1])
        i=j
    new[0][2:4]=new[-1][2:4]
    new.pop()
    if len(new)<3 or not s.outline_is_simple(s.flatten_outline(new,.001)) or s._cut_contact(new) is not None:
        return nodes
    return new


def refit(family,name,moves,scale,strength,margin,periodic):
    brushes=regions(moves,name)
    if not brushes:
        return family
    f=strength/100.
    tol=min(.009+.039*f,.14*margin)
    return [_ring(path,brushes,scale,f,tol,margin,periodic) for path in family]


def smooth_stroke(family, brush, scale, strength, margin, periodic):
    """Refit only arcs under the round brush, including interior contours."""
    radius, xy = brush
    path = np.asarray(xy).reshape(-1, 2)*scale
    disk = (path, radius*scale)
    amount = strength/100.
    tolerance = min(.009+.039*amount, .14*margin)

    def smooth(nodes):
        p, t = s._sample_cut(nodes)
        hit = ~localfit._unpainted(p, (disk,))
        if not np.any(hit):
            return nodes
        if np.all(hit):
            # A small hole can fit completely inside a single brush dab.
            return s.fit_outline(periodic(p, .18+.52*amount, margin), tolerance)
        original = np.asarray(nodes, dtype=float)
        starts = np.flatnonzero(hit & ~np.roll(hit, 1))
        stops = np.flatnonzero(hit & ~np.roll(hit, -1))
        stops = np.r_[stops[stops >= starts[0]], stops[stops < starts[0]]+len(p)]
        arcs = []
        for i, j in zip(starts, stops):
            if j-i < 2:
                continue
            raw = p[np.arange(i, j+1) % len(p)]
            # Skip straight runs rather than creating needless knots.
            x, y = (raw-raw[0]).T
            if np.max(np.abs(x*y[-1]-y*x[-1])) <= .001*math.hypot(x[-1],y[-1]):
                continue
            a, b = t[i], t[j % len(p)]
            old = localfit._pieces(original, a, b)
            start = [*old[0][0], 0., 0., *old[0][1]]
            end = [*old[-1][3], *old[-1][2], 0., 0.]
            result = _run(raw, start, end, amount, tolerance)
            if result:
                arcs.append((a, b, result))
        if not arcs:
            return nodes
        # The brush can stop in the middle of a very long cubic. Reuse its
        # untouched subcurve exactly, with a matching tangent at each seam.
        pieces = []
        for i, (_, end, run) in enumerate(arcs):
            pieces.extend((a[:2], a[4:], b[2:4], b[:2]) for a,b in zip(run,run[1:]))
            pieces.extend(localfit._pieces(original, end, arcs[(i+1) % len(arcs)][0]))
        parts = np.asarray(pieces)
        return np.column_stack((parts[:,0], np.roll(parts[:,2],1,axis=0), parts[:,1])).tolist()

    result = [smooth(nodes) for nodes in family]
    for before, after in zip(family, result):
        if before is after:
            continue
        if len(after)<3 or not s.outline_is_simple(s.flatten_outline(after,.001)) or s._cut_contact(after) is not None:
            raise ValueError('Smoothing would leave a narrow return or crossing. Try a smaller brush.')
    if any(not s._safe_hole(hole,result[0],result[1:i]) for i,hole in enumerate(result[1:],1)):
        raise ValueError('Smoothing would move an interior cut too close to another line. Try a smaller brush.')
    return result
