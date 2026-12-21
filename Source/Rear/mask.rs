//! Anti-aliased tile mask. At each sample row the offset boundary is
//! the union of closed edge capsules. Subtract it from the silhouette for
//! a positive inset, or add it to let the pattern bleed past the edge.
use super::geo::{Pt, edges};

type Span = (f64,f64);
struct Band {
    a: Pt, b: Pt, delta: Pt, length: f64, first: f64, last: f64,
}

impl Band {
    fn new(a: Pt, b: Pt, r: f64) -> Self {
        let delta = b-a;
        Self { a,b,delta, length:delta.length2().sqrt(), first:a.1.min(b.1)-r, last:a.1.max(b.1)+r }
    }

    // Intersection of one horizontal line and the Minkowski sum of
    // a segment with a disk. Includes both circular caps.
    fn capsule(&self, y: f64, r: f64) -> Option<Span> {
        let mut lo = f64::INFINITY;
        let mut hi = f64::NEG_INFINITY;
        for Pt(x,sy) in [self.a,self.b] {
            let dy = y-sy;
            if dy.abs() <= r {
                let dx = (r*r-dy*dy).max(0.).sqrt();
                lo = lo.min(x-dx);
                hi = hi.max(x+dx);
            }
        }
        let Pt(dx,dy) = self.delta;
        // Intersect both parallel sides of the strip with the row.
        // Horizontal segments already attain their extremes at the caps.
        if dy.abs() > 1e-12 {
            let n = Pt(-dy,dx)*(r/self.length);
            for sign in [-1.,1.] {
                let p = self.a + n*sign;
                let t = (y-p.1)/dy;
                if (0.0..=1.0).contains(&t) {
                    let x = p.0 + t*dx;
                    lo = lo.min(x);
                    hi = hi.max(x);
                }
            }
        }
        (hi>lo).then_some((lo,hi))
    }
}

// Merge all row intervals, avoiding a per-pixel point-in-polygon test.
fn merge(spans: &mut Vec<Span>) {
    spans.sort_unstable_by(|a,b| a.0.total_cmp(&b.0));
    let mut n = 0;
    for i in 0..spans.len() {
        let (lo,hi) = spans[i];
        if n > 0 && lo <= spans[n-1].1 {
            spans[n-1].1 = spans[n-1].1.max(hi);
        } else {
            spans[n] = (lo,hi);
            n += 1;
        }
    }
    spans.truncate(n);
}

fn cover(row: &mut [f32], from: f64, to: f64) {
    let a = from.max(0.);
    let b = to.min(row.len() as f64);
    if b <= a { return; }
    let first = a as usize;
    let last = b.ceil() as usize-1;
    if first == last {
        row[first] += (b-a) as f32;
    } else {
        row[first] += (1.+first as f64-a) as f32;
        row[last] += (b-last as f64) as f32;
        for value in &mut row[first+1..last] { *value += 1.; }
    }
}

pub fn mask(width: usize, height: usize, polygon: &[Pt], clearance: f64) -> Vec<u8> {
    const SAMPLES: usize = 4;
    let r = clearance.abs();
    let mut bands: Vec<_> = edges(polygon).map(|(a,b)| Band::new(a,b,r)).collect();
    bands.sort_unstable_by(|a,b| a.first.total_cmp(&b.first));
    let mut next = 0;
    let mut active: Vec<&Band> = Vec::new();
    let mut crosses = Vec::new();
    let mut spans = Vec::new();
    let mut row = vec![0f32;width];
    let mut pixels = vec![0u8;width*height];
    for (j,dst) in pixels.chunks_exact_mut(width).enumerate() {
        row.fill(0.);
        for sample in 0..SAMPLES {
            let y = j as f64+(sample as f64+0.5)/SAMPLES as f64;
            while next < bands.len() && bands[next].first <= y {
                active.push(&bands[next]);
                next += 1;
            }
            active.retain(|s| s.last >= y);
            spans.clear();
            crosses.clear();
            for s in &active {
                if (s.a.1>y) != (s.b.1>y) {
                    crosses.push(s.a.0+s.delta.0*((y-s.a.1)/s.delta.1));
                }
                if r > 1e-10 {
                    if let Some(span) = s.capsule(y,r) { spans.push(span); }
                }
            }
            crosses.sort_unstable_by(f64::total_cmp);
            if clearance < 0. {
                for p in crosses.chunks_exact(2) { spans.push((p[0],p[1])); }
                merge(&mut spans);
                for &(a,b) in &spans { cover(&mut row,a,b); }
            } else {
                merge(&mut spans);
                let mut k = 0;
                for pair in crosses.chunks_exact(2) {
                    let (mut a,b) = (pair[0],pair[1]);
                    while k < spans.len() && spans[k].1 <= a { k += 1; }
                    for &(start,end) in &spans[k..] {
                        if start >= b { break; }
                        if a < start { cover(&mut row,a,start); }
                        a = a.max(end);
                        if a >= b { break; }
                    }
                    cover(&mut row,a,b);
                }
            }
        }
        for (pixel,&opacity) in dst.iter_mut().zip(row.iter()) {
            *pixel = (opacity*(255./SAMPLES as f32)+0.5) as u8;
        }
    }
    pixels
}
