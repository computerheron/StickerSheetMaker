//! Choose a narrow return on a single closed cut. Coordinates are millimetres.
//! Keep the reference order (block pair, vertex, segment) to resolve equal
//! detours identically, including contacts across the start of the path.
use std::{panic::catch_unwind, slice};

type Point = [f64; 2];

#[inline]
fn dot(a: Point, b: Point) -> f64 {
    a[0] * b[0] + a[1] * b[1]
}

#[derive(Clone, Copy)]
struct Bounds {
    lo: Point,
    hi: Point,
}

impl Bounds {
    fn around(a: Point, b: Point) -> Self {
        Self {
            lo: [a[0].min(b[0]), a[1].min(b[1])],
            hi: [a[0].max(b[0]), a[1].max(b[1])],
        }
    }

    fn intersects(self, other: Self, r: f64) -> bool {
        self.lo[0] <= other.hi[0] + r && self.hi[0] >= other.lo[0] - r
            && self.lo[1] <= other.hi[1] + r && self.hi[1] >= other.lo[1] - r
    }

    fn near(self, p: Point, r: f64) -> bool {
        p[0] <= self.hi[0] + r && p[0] >= self.lo[0] - r
            && p[1] <= self.hi[1] + r && p[1] >= self.lo[1] - r
    }
}

struct Segment {
    v: Point,
    d2: f64,
    bounds: Bounds,
}

#[repr(C)]
pub struct Contact {
    i: usize,
    j: usize,
    t: f64,
    width: f64,
    center: Point,
    reverse: usize,
}

fn search(points: &[Point], lengths: &[f64], arc: &[f64], block: usize,
          gap: f64, r: f64) -> Option<Contact> {
    let n = points.len();
    let perimeter = arc[n];
    let next = |i: usize| if i + 1 == n { 0 } else { i + 1 };
    let prev = |i: usize| if i == 0 { n - 1 } else { i - 1 };
    let edges: Vec<_> = points.iter().enumerate().map(|(i, &p)| {
        let q = points[next(i)];
        let v = [q[0] - p[0], q[1] - p[1]];
        Segment { v, d2: dot(v, v), bounds: Bounds::around(p, q) }
    }).collect();
    let boxes: Vec<_> = edges.chunks(block).map(|chunk| {
        let mut b = chunk[0].bounds;
        for edge in &chunk[1..] {
            for k in 0..2 {
                b.lo[k] = b.lo[k].min(edge.bounds.lo[k]);
                b.hi[k] = b.hi[k].max(edge.bounds.hi[k]);
            }
        }
        b
    }).collect();
    let mut best = None;
    let mut longest = gap;
    for (a, &left) in boxes.iter().enumerate() {
        for (b, &right) in boxes.iter().enumerate() {
            if !left.intersects(right, r) { continue; }
            for i in a*block..n.min((a+1)*block) {
                let p = points[i];
                if !right.near(p, r) { continue; }
                for j in b*block..n.min((b+1)*block) {
                    let edge = &edges[j];
                    if !edge.bounds.near(p, r) { continue; }
                    let q = points[j];
                    let t = (dot([p[0]-q[0], p[1]-q[1]], edge.v) / edge.d2).clamp(0., 1.);
                    let u = [q[0] + edge.v[0]*t - p[0], q[1] + edge.v[1]*t - p[1]];
                    let d2 = dot(u, u);
                    if d2 > r*r { continue; }
                    let ds = (arc[j] + t*lengths[j] - arc[i]).rem_euclid(perimeter);
                    let detour = ds.min(perimeter-ds);
                    if detour <= longest { continue; }

                    // Short bends are eligible only at a local minimum.
                    // Long returns still need two opposing faces to avoid
                    // trimming a collinear extension beyond a slot's lip.
                    let a0 = dot(edges[prev(i)].v, u);
                    let a1 = dot(edges[i].v, u);
                    let b0 = dot(edges[prev(j)].v, u);
                    let b1 = dot(edges[next(j)].v, u);
                    let minimum = a0 >= -1e-12 && a1 <= 1e-12
                        && (t > 0. || b0 <= 1e-12) && (t < 1. || b1 >= -1e-12);
                    let width = d2.sqrt();
                    if !minimum {
                        let slant = 0.82 * width;
                        if detour < std::f64::consts::PI * gap
                            || a0 < -slant * lengths[prev(i)] || a1 > slant * lengths[i]
                            || (t == 0. && b0 > slant * lengths[prev(j)])
                            || (t == 1. && b1 < -slant * lengths[next(j)])
                            || dot(edge.v, u).abs() > slant * lengths[j] { continue; }
                    }
                    longest = detour;
                    best = Some(Contact {
                        i, j, t, width,
                        center: [p[0] + 0.5*u[0], p[1] + 0.5*u[1]],
                        reverse: usize::from(ds > perimeter * 0.5),
                    });
                }
            }
        }
    }
    best
}

/// # Safety
/// The caller owns n consecutive XY pairs, n lengths, n+1 arc coordinates,
/// and a separate aligned writable Contact. No pointers outlive this call.
#[no_mangle]
pub unsafe extern "C" fn ssm_cut_contact(
    points: *const Point, lengths: *const f64, arc: *const f64, n: usize,
    block: usize, gap: f64, r: f64, out: *mut Contact,
) -> i32 {
    if points.is_null() || lengths.is_null() || arc.is_null() || out.is_null()
        || !(3..=1_000_000).contains(&n) || !(1..=256).contains(&block)
        || !gap.is_finite() || gap <= 0. || !r.is_finite() || r < gap {
        return -1;
    }
    catch_unwind(|| {
        let points = slice::from_raw_parts(points, n);
        let lengths = slice::from_raw_parts(lengths, n);
        let arc = slice::from_raw_parts(arc, n+1);
        if !arc[n].is_finite() || arc[n] <= 0. || lengths.iter().any(|&l| l <= 0.) {
            return -1;
        }
        match search(points, lengths, arc, block, gap, r) {
            Some(contact) => { out.write(contact); 1 }
            None => 0,
        }
    }).unwrap_or(-1)
}
