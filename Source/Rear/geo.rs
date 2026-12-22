//! All geometry in inches. Input is the already mirrored rear silhouette,
//! in sheet coordinates, x right and y down. Positive angles are clockwise.
use std::{cmp::Ordering, collections::BinaryHeap, ops::{Add, Sub, Mul}};

#[derive(Clone, Copy, Debug, Default, PartialEq)]
pub struct Pt(pub f64, pub f64);
impl Pt {
    pub fn dot(self, b: Pt) -> f64 { self.0*b.0 + self.1*b.1 }
    pub fn cross(self, b: Pt) -> f64 { self.0*b.1 - self.1*b.0 }
    pub fn length2(self) -> f64 { self.dot(self) }
    pub fn angle(degrees: f64) -> Pt {
        let (s,c) = degrees.rem_euclid(360.).to_radians().sin_cos();
        Pt(c,s)
    }
    pub fn rot(self, axis: Pt) -> Pt { Pt(axis.dot(Pt(self.0,-self.1)), axis.1*self.0 + axis.0*self.1) }
    pub fn local(self, axis: Pt) -> Pt { Pt(axis.dot(self), axis.cross(self)) }
}
impl Add for Pt { type Output = Self; fn add(self, b: Self) -> Self { Pt(self.0+b.0,self.1+b.1) } }
impl Sub for Pt { type Output = Self; fn sub(self, b: Self) -> Self { Pt(self.0-b.0,self.1-b.1) } }
impl Mul<f64> for Pt { type Output = Self; fn mul(self, k: f64) -> Self { Pt(self.0*k,self.1*k) } }

pub fn bounds(points: &[Pt]) -> (Pt,Pt) {
    let mut lo = points[0];
    let mut hi = lo;
    for &Pt(x,y) in points {
        lo = Pt(lo.0.min(x),lo.1.min(y));
        hi = Pt(hi.0.max(x),hi.1.max(y));
    }
    (lo,hi)
}

pub fn edges(points: &[Pt]) -> impl Iterator<Item=(Pt,Pt)> + '_ {
    points.iter().copied().zip(points.iter().copied().cycle().skip(1))
}

fn inside(p: Pt, points: &[Pt]) -> bool {
    let mut result = false;
    for (a,b) in edges(points) {
        if (a.1 > p.1) != (b.1 > p.1) &&
            p.0 < (b.0-a.0)*(p.1-a.1)/(b.1-a.1)+a.0 {
            result = !result;
        }
    }
    result
}

#[inline]
fn dist2(p: Pt, a: Pt, b: Pt) -> f64 {
    let d = b-a;
    let t = (p-a).dot(d);
    if t <= 0. { return (p-a).length2(); }
    let n = d.length2();
    if t >= n { return (p-b).length2(); }
    let h = d.cross(p-a);
    h*h/n
}

fn signed_distance(p: Pt, points: &[Pt]) -> f64 {
    let d2 = edges(points).fold(f64::INFINITY, |m,(a,b)| m.min(dist2(p,a,b)));
    if inside(p, points) { d2.sqrt() } else { -d2.sqrt() }
}

// Bbox centers can fall outside strongly concave designs. In that case use
// the pole of inaccessibility. A cell's half diagonal bounds the improvement
// of any enclosed point over the cell center. Limit work for long thin slits.
#[derive(PartialEq)]
struct Cell { center: Pt, half: Pt, d: f64, upper: f64 }
impl Eq for Cell {}
impl Ord for Cell {
    fn cmp(&self, b: &Self) -> Ordering { self.upper.total_cmp(&b.upper) }
}
impl PartialOrd for Cell {
    fn partial_cmp(&self, b: &Self) -> Option<Ordering> { Some(self.cmp(b)) }
}
fn interior(points: &[Pt], center: Pt, half: Pt, clearance: f64) -> (Pt,f64) {
    let mut best = (center, signed_distance(center,points));
    if best.1 > clearance || half.0.min(half.1) <= clearance+1e-10 { return best; }
    let mut cells = BinaryHeap::new();
    cells.push(Cell{center, half, d:best.1, upper:best.1+half.length2().sqrt()});
    let precision = half.0.min(half.1).clamp(1e-6, 1.)*0.001;
    for _ in 0..1024 {
        let Some(c) = cells.pop() else { break };
        if c.upper <= best.1+precision { break; }
        let delta = if c.half.0 >= c.half.1 { Pt(c.half.0*0.5,0.) } else { Pt(0.,c.half.1*0.5) };
        let h = c.half-delta;
        let radius = h.length2().sqrt();
        for center in [c.center-delta,c.center+delta] {
            let d = signed_distance(center,points);
            if d > best.1 { best = (center,d); }
            if d+radius > best.1+precision {
                cells.push(Cell{center, half:h, d, upper:d+radius});
            }
        }
    }
    best
}

struct Edge { a: Pt, b: Pt, low: Pt, normal: Pt, threshold: f64 }
impl Edge {
    // SAT in the two rectangle directions and the segment normal detects
    // crossings even when both segment endpoints lie outside the logo.
    fn new(a: Pt, b: Pt) -> Self {
        let d = b-a;
        let n = d.length2().sqrt();
        let low = Pt(a.0.min(b.0).max(-a.0.max(b.0)), a.1.min(b.1).max(-a.1.max(b.1)));
        let (normal, threshold) = if n > 0. { (Pt(d.1.abs()/n,d.0.abs()/n),d.cross(a).abs()/n) }
            else { (Pt(0.,0.), f64::NEG_INFINITY) };
        Self{a,b,low,normal,threshold}
    }
    fn permits(&self, half: Pt, gap: f64) -> bool {
        if self.low.0 >= half.0+gap || self.low.1 >= half.1+gap ||
            self.threshold >= self.normal.dot(half)+gap { return true; }
        if gap <= 0. { return false; }
        // For a segment outside a rectangle, the closest pair always
        // contains a rectangle corner or one of the segment endpoints.
        // This final check rounds the gap at corners in Euclidean inches.
        let gap2 = gap*gap;
        let outside = self.low.0 > half.0 || self.low.1 > half.1 ||
            self.threshold > self.normal.dot(half);
        if !outside { return false; }
        for p in [self.a,self.b] {
            let dx = (p.0.abs()-half.0).max(0.);
            let dy = (p.1.abs()-half.1).max(0.);
            if dx*dx+dy*dy < gap2 { return false; }
        }
        for x in [-half.0,half.0] {
            for y in [-half.1,half.1] {
                if dist2(Pt(x,y),self.a,self.b) < gap2 { return false; }
            }
        }
        true
    }
}

// Find a large rectangle of the right aspect in the entire silhouette.
// One bit per cell keeps the search independent of image resolution. Exclude
// every cell crossed by an edge, even a notch too small for a row sample.
fn placement(points: &[Pt], lo: Pt, hi: Pt, aspect: f64, gap: f64) -> Option<Pt> {
    const N: usize = 96;
    let step = (hi-lo)*(1./(N-1) as f64);
    let origin = lo-step*0.5;
    let grid = |p: Pt| Pt((p.0-origin.0)/step.0,(p.1-origin.1)/step.1);
    let mut rows = [0u128;N];
    let mut boundary = [0u128;N];
    for (a,b) in edges(points) {
        let (a,b) = if a.1<=b.1 {(grid(a),grid(b))} else {(grid(b),grid(a))};
        let x = |y:f64| if y<=a.1 {a.0} else if y>=b.1 {b.0}
            else {a.0+(b.0-a.0)*((y-a.1)/(b.1-a.1))};
        for j in a.1 as usize..=b.1 as usize {
            let y = j as f64;
            if a.1 <= y+0.5 && b.1 > y+0.5 {
                rows[j] ^= u128::MAX << x(y+0.5) as usize;
            }
            let (l,r) = (x(y) as usize,x(y+1.) as usize);
            boundary[j] |= (u128::MAX << l.min(r)) & (u128::MAX >> (127-l.max(r)));
        }
    }

    // A monotone stack visits maximal free rectangles in one pass over
    // the grid. Rank by logo width with clearance, not empty rectangle area.
    let mut height = [0usize;N+1];
    let mut stack = [(0usize,0usize);N];
    let mut best = None;
    let mut score = 0.;
    let mut distance = f64::INFINITY;
    for (j,&row) in rows.iter().enumerate() {
        let free = row & !boundary[j];
        let mut len = 0;
        for x in 0..=N {
            let h = if x<N && (free>>x)&1!=0 {height[x]+1} else {0};
            height[x] = h;
            let mut left = x;
            while len>0 && stack[len-1].1>h {
                len-=1;
                let (start,run) = stack[len];
                left=start;
                let width = (step.0*(x-start) as f64-2.*gap)
                    .min((step.1*run as f64-2.*gap)*aspect);
                if width<=0. || width<score { continue; }
                let c = origin+Pt(step.0*(x+start) as f64,step.1*(2*(j+1)-run) as f64)*0.5;
                let d = (c-(lo+hi)*0.5).length2();
                if width>score || d<distance {
                    best=Some(c);
                    score=width;
                    distance=d;
                }
            }
            if h>0 && (len==0 || stack[len-1].1<h) {
                stack[len]=(left,h);
                len+=1;
            }
        }
    }
    best
}

// Grow to the actual segments, independent of the coarse grid resolution.
fn fit_at(points: &[Pt], center: Pt, lo: Pt, hi: Pt, aspect: f64, gap: f64) -> f64 {
    if !inside(center,points) { return 0.; }
    let mut high = ((hi.0-center.0).min(center.0-lo.0)-gap).min(
        ((hi.1-center.1).min(center.1-lo.1)-gap)*aspect);
    if high<=0. { return 0.; }
    // As the width shrinks, every edge already cleared stays clear. Only
    // bisect when a segment actually tightens the current size limit.
    for (a,b) in edges(points) {
        let edge = Edge::new(a-center,b-center);
        if edge.permits(Pt(high,high/aspect),gap) { continue; }
        let mut low = 0.;
        for _ in 0..32 {
            let w = (low+high)*0.5;
            if edge.permits(Pt(w,w/aspect),gap) { low=w; } else { high=w; }
        }
        high=low;
        if high==0. { break; }
    }
    high
}

pub fn fit(points: &[Pt], aspect: f64, degrees: f64, gap: f64) -> (Pt,Pt) {
    let (lo,hi) = bounds(points);
    let half = (hi-lo)*0.5;
    let mid = (lo+hi)*0.5;
    if half.0.min(half.1)<=gap.max(0.)+1e-10 { return (mid,Pt(0.,0.)); }
    let mut center = mid;
    let mut width = fit_at(points,mid,lo,hi,aspect,gap);
    let limit = (half.0-gap).min((half.1-gap)*aspect);
    if width < limit-1e-9 {
        if let Some(candidate) = placement(points,lo,hi,aspect,gap) {
            let w = fit_at(points,candidate,lo,hi,aspect,gap);
            if w > width+1e-9 { center=candidate; width=w; }
        }
        // A sliver with less than a grid cell of spare space can still fit.
        if width==0. {
            let (p,d) = interior(points,mid,half,gap.max(0.));
            if d>gap.max(0.)+1e-10 { center=p; width=fit_at(points,p,lo,hi,aspect,gap); }
        }
    }
    // Find the pivot in the sticker's own frame, independent of later turns.
    if degrees!=0. && width>0. {
        let axis = Pt::angle(degrees);
        let local: Vec<_> = points.iter().map(|p| p.local(axis)).collect();
        let (min,max) = bounds(&local);
        width=fit_at(&local,center.local(axis),min,max,aspect,gap);
    }
    (center,Pt(width*2.,width*2./aspect))
}

pub fn cuts(points: &[Pt], base: f64, degrees: f64, shift: Pt, overrun: f64) -> Option<[Pt;4]> {
    let base_axis = Pt::angle(base);
    let local: Vec<_> = points.iter().map(|p| p.local(base_axis)).collect();
    let (lo,hi) = bounds(&local);
    let size = hi-lo;
    if size.0 <= 1e-7 || size.1 <= 1e-7 { return None; }
    let turn = if size.1 > size.0+1e-6 { 90. } else { 0. };
    let axis = Pt::angle(base+turn+degrees);
    let projected: Vec<_> = points.iter().map(|p| p.local(axis)).collect();
    let (lo,hi) = bounds(&projected);
    let step = (hi.0-lo.0)/3.;
    let offset = shift.local(axis);
    // Translating both lines as a unit keeps even spacing. Restrict only
    // the normal displacement so both chords intersect the silhouette.
    let limit = step-(0.001_f64).min(step*0.1);
    let dx = offset.0.clamp(-limit,limit);
    let mut out = [Pt(0.,0.);4];
    for k in 0..2 {
        let x = lo.0 + step*(k+1) as f64 + dx;
        let mut bottom = f64::NEG_INFINITY;
        let mut top = f64::INFINITY;
        for (a,b) in edges(&projected) {
            if (a.0 > x) != (b.0 > x) {
                let y = a.1 + (b.1-a.1)*(x-a.0)/(b.0-a.0);
                top = top.min(y);
                bottom = bottom.max(y);
            } else if (a.0-x).abs() < 1e-9 {
                top = top.min(a.1);
                bottom = bottom.max(a.1);
            }
        }
        if top > bottom { return None; }
        // A drag along the chord may move both endpoints so long as both
        // are still outside. Extend the trailing end for longer drags.
        let excess = overrun.max(0.001);
        let guard = excess.min(0.001);
        let shift_y = offset.1.clamp(-excess,excess);
        out[k*2] = Pt(x,(top-excess+shift_y).min(top-guard)).rot(axis);
        out[k*2+1] = Pt(x,(bottom+excess+shift_y).max(bottom+guard)).rot(axis);
    }
    Some(out)
}

fn intervals_far(a:(Pt,Pt), b:(Pt,Pt), gap: f64) -> bool {
    a.0.0 > b.1.0+gap || b.0.0 > a.1.0+gap || a.0.1 > b.1.1+gap || b.0.1 > a.1.1+gap
}

#[inline]
fn crosses(a: Pt, b: Pt, c: Pt, d: Pt) -> bool {
    (b-a).cross(c-a)*(b-a).cross(d-a) < 0. && (d-c).cross(a-c)*(d-c).cross(b-c) < 0.
}

pub fn spaced(a: &[Pt], b: &[Pt], gap: f64) -> bool {
    if intervals_far(bounds(a),bounds(b),gap) { return true; }
    // Sweep the broad phase on x. Test Euclidean segment distance only for
    // edge pairs also close in y. Do not miss fully nested polygons.
    let mut scan: Vec<_> = edges(b).map(|(c,d)| (bounds(&[c,d]),c,d)).collect();
    scan.sort_unstable_by(|u,v| (u.0).0.0.total_cmp(&(v.0).0.0));
    let mut right = f64::NEG_INFINITY;
    let end: Vec<_> = scan.iter().map(|&(bb,_,_)| {
        right = right.max(bb.1.0);
        right
    }).collect();
    let gap2 = (gap-1e-6).max(0.).powi(2);
    for (p,q) in edges(a) {
        let bb = bounds(&[p,q]);
        let first = end.partition_point(|v| *v < bb.0.0-gap);
        for &(box_b,c,d) in &scan[first..] {
            if box_b.0.0 > bb.1.0+gap { break; }
            if intervals_far(bb,box_b,gap) { continue; }
            if crosses(p,q,c,d) || dist2(p,c,d) < gap2 || dist2(q,c,d) < gap2 ||
                dist2(c,p,q) < gap2 || dist2(d,p,q) < gap2 { return false; }
        }
    }
    if gap > 1e-6 { return !inside(a[0],b) && !inside(b[0],a); }
    // At zero gap shared edges may touch, but shared interior must fail.
    for (p,q) in [(a,b),(b,a)] {
        for (s,t) in edges(p) {
            for x in [s,(s+t)*0.5] {
                if signed_distance(x,q) > 1e-7 { return false; }
            }
        }
    }
    let (lo,hi) = bounds(a);
    let (p,r) = interior(a,(lo+hi)*0.5,(hi-lo)*0.5,0.);
    r > 0. && signed_distance(p,b) <= 1e-7
}
