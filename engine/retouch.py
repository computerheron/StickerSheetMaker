"""Redraw short runs of cubics inside the swept area of a drag."""
import math

import numpy as np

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
    sigma=min(.04+.36*strength,length/10)
    extent=max(1,int(math.ceil(3*sigma/pitch)))
    v=np.arange(-extent,extent+1)*pitch
    weights=np.exp(-.5*(v/sigma)**2)
    d=np.convolve(np.pad(z,extent,mode='edge'),weights/weights.sum(),mode='valid')-z
    # Ease both ends into the original tangent. Never move the two seams.
    fade=np.minimum(1.,np.minimum(np.arange(count+1),np.arange(count,-1,-1))/(extent+1))
    z+=fade**2*(3-2*fade)*d/np.sqrt(1.+(abs(d)/(.025+.10*strength))**2)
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


def _ring(nodes, brushes, scale, strength, tolerance):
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
        return s.fit_outline(p,tolerance)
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


def refit(family,name,moves,scale,strength,margin):
    brushes=regions(moves,name)
    if not brushes:
        return family
    f=strength/100.
    tol=min(.009+.039*f,.14*margin)
    return [_ring(path,brushes,scale,f,tol) for path in family]
