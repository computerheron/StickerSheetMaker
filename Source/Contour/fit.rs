//! Tangent-constrained cubic approximation. Input samples and knot distances
//! come from the same resampling pass used by the reference editor.
use std::{collections::HashMap, panic::catch_unwind, slice};

type Point = [f64; 2];
type Handles = [Point; 2];
type Node = [f64; 6];

#[derive(Clone, Copy)]
enum Trial {
    Split(usize),
    Fit(Handles),
}

#[derive(Clone, Copy, Default)]
struct Sample {
    t: f64,
    m: f64,
    n: f64,
    residual: Point,
}

fn dot(a: Point, b: Point) -> f64 {
    a[0] * b[0] + a[1] * b[1]
}

fn scale(a: Point, s: f64) -> Point {
    [a[0] * s, a[1] * s]
}

fn sub(a: Point, b: Point) -> Point {
    [a[0] - b[0], a[1] - b[1]]
}

// The scalar reductions and NumPy's BLAS dot products can round differently.
// If a decision rests on roundoff, let the reference choose the split.
fn close(a: f64, b: f64) -> bool {
    (a - b).abs() < 1e-12 * a.abs().max(b.abs()).max(1.0)
}

fn cubic(
    points: &[Point], arc: &[f64], left: Point, right: Point, tol: f64,
    samples: &mut Vec<Sample>,
) -> Option<Trial> {
    let len = points.len();
    let length = arc[len-1] - arc[0];
    if len <= 3 {
        let a = scale(left, length);
        let b = scale(right, -length);
        return Some(Trial::Fit([[a[0]/3., a[1]/3.], [b[0]/3., b[1]/3.]]));
    }
    if length <= 0.0 || !length.is_finite() { return None; }
    let chord = sub(points[len-1], points[0]);
    if chord[0].hypot(chord[1]) < length * 0.45 {
        return Some(Trial::Split(len/2));
    }
    samples.resize(len, Sample::default());
    for (s, d) in samples.iter_mut().zip(arc) {
        s.t = (d - arc[0]) / length;
    }
    let projection = dot(left, right);
    let mut limit = tol;
    let mut best = None;
    let mut worst = 0;
    let mut tied = false;
    for step in 0..8 {
        let (mut aa, mut bb, mut ab, mut f, mut g) = (0., 0., 0., 0., 0.);
        for (s, &p) in samples.iter_mut().zip(points) {
            let (t, v) = (s.t, 1. - s.t);
            s.m = 3. * t * v * v;
            s.n = -3. * v * t * t;
            let line = scale(scale(scale(chord, t), t), 3. - 2. * t);
            s.residual = sub(sub(p, points[0]), line);
            aa += s.m * s.m;
            bb += s.n * s.n;
            ab += s.m * s.n;
            f += s.m * dot(s.residual, left);
            g += s.n * dot(s.residual, right);
        }
        ab *= projection;
        let det = aa * bb - ab * ab;
        if det <= 1e-12 { return Some(Trial::Split(len/2)); }
        let lower = (length * 0.1).min(0.03);
        let upper = length * 0.72;
        let a = scale(left, ((bb*f - ab*g) / det).clamp(lower, upper));
        let b = scale(right, ((aa*g - ab*f) / det).clamp(lower, upper));
        let middle = sub(sub(chord, a), b);
        let (mut peak, mut runner_up, mut prev): (f64, f64, f64) = (-1., -1., 0.);
        for (i, s) in samples.iter_mut().enumerate() {
            let error = [a[0]*s.m + b[0]*s.n - s.residual[0],
                         a[1]*s.m + b[1]*s.n - s.residual[1]];
            let mag2 = dot(error, error);
            if mag2 > peak {
                runner_up = peak;
                peak = mag2;
                worst = i;
            } else {
                runner_up = runner_up.max(mag2);
            }
            if step < 7 {
                let (t, v) = (s.t, 1. - s.t);
                let speed = [
                    3. * (v*v*a[0] + 2.*t*v*middle[0] + t*t*b[0]),
                    3. * (v*v*a[1] + 2.*t*v*middle[1] + t*t*b[1]),
                ];
                let correction = dot(error,speed) / dot(speed,speed).max(1e-14);
                s.t = (t - correction).clamp(prev,1.);
                prev = s.t;
            }
        }
        let error = peak.sqrt();
        if !error.is_finite() || (close(error, limit) && limit > 1e-10) { return None; }
        tied = close(error, runner_up.sqrt());
        if error <= limit {
            limit = error;
            best = Some(Trial::Fit([a, scale(b, -1.)]));
            if limit <= tol * 0.4 { break; }
        } else if best.is_some() {
            break;
        }
        if step == 0 && error > (length * 0.16).max(tol * 16.) { break; }
    }
    if best.is_some() { return best; }
    if tied { return None; }
    let k = 2.max(len/12);
    Some(Trial::Split(worst.max(k).min(len - 1 - k)))
}

fn closed(
    points: &[Point], arc: &[f64], first: &[Point], last: &[Point],
    corners: &[u8], anchors: &[usize], tol: f64,
) -> Option<Vec<Node>> {
    let n = first.len();
    if anchors.len() < 3 || anchors.iter().any(|&i| i >= n)
        || anchors.windows(2).any(|w| w[0] >= w[1]) { return None; }
    let mut attempts = HashMap::new();
    let mut scratch = Vec::new();
    let mut trial = |i: usize, j: usize| -> Option<Trial> {
        if let Some(&result) = attempts.get(&(i,j)) { return Some(result); }
        let result = cubic(&points[i..=j], &arc[i..=j], first[i%n], last[j%n],
                           tol, &mut scratch)?;
        attempts.insert((i,j), result);
        Some(result)
    };
    let mut stack: Vec<_> = (0..anchors.len()).rev().map(|i| {
        (anchors[i], anchors.get(i+1).copied().unwrap_or(anchors[0]+n))
    }).collect();
    let mut segments: Vec<(usize,Handles)> = Vec::new();
    while let Some((mut i,j)) = stack.pop() {
        let mut handles = match trial(i,j)? {
            Trial::Split(k) => {
                if k == 0 || i + k >= j { return None; }
                stack.push((i+k,j));
                stack.push((i,i+k));
                continue;
            }
            Trial::Fit(h) => h,
        };
        // Retain corners and at least three vertices around the loop.
        while !segments.is_empty() && (i >= n || corners[i] == 0)
            && segments.len() + stack.len() >= 3 {
            let prev = segments.last()?.0;
            let Trial::Fit(merged) = trial(prev,j)? else { break };
            handles = merged;
            i = prev;
            segments.pop();
        }
        segments.push((i, handles));
    }
    if corners.iter().all(|&x| x == 0) && segments.len() > 3 {
        if let Trial::Fit(merged) = trial(segments.last()?.0, n + segments[1].0)? {
            segments.last_mut()?.1 = merged;
            segments.remove(0);
        }
    }
    let mut incoming = segments.last()?.1[1];
    let mut nodes = Vec::with_capacity(segments.len());
    for (i, [outgoing, next]) in segments {
        let [x, y] = points[i];
        nodes.push([x, y, incoming[0], incoming[1], outgoing[0], outgoing[1]]);
        incoming = next;
    }
    Some(nodes)
}

/// # Safety
/// rust_fit.py supplies two immutable arrays of length n, two directions,
/// and a separate writable buffer of four doubles for the two handles.
#[no_mangle]
pub unsafe extern "C" fn ssm_fit_cubic(
    points: *const Point, arc: *const f64, n: usize, directions: *const Point,
    tol: f64, output: *mut Handles,
) -> isize {
    if !(2..=1_000_000).contains(&n) || !tol.is_finite() || tol <= 0.
        || points.is_null() || arc.is_null() || directions.is_null() || output.is_null()
    { return -1; }
    catch_unwind(|| {
        let z = slice::from_raw_parts(points,n);
        let d = slice::from_raw_parts(arc,n);
        let t = slice::from_raw_parts(directions,2);
        match cubic(z,d,t[0],t[1],tol,&mut Vec::new()) {
            Some(Trial::Fit(h)) => { *output = h; 0 }
            Some(Trial::Split(k)) => k as isize,
            None => -1,
        }
    }).unwrap_or(-1)
}

/// # Safety
/// rust_fit.py supplies 2*n points and distances, n endpoint tangent pairs,
/// n corner flags, num_anchors indices, and a separate n-by-6 output.
#[no_mangle]
pub unsafe extern "C" fn ssm_fit_closed(
    points: *const Point, arc: *const f64, first: *const Point, last: *const Point,
    corners: *const u8, n: usize, anchors: *const usize, num_anchors: usize,
    tol: f64, output: *mut Node,
) -> isize {
    if !(3..=1_000_000).contains(&n) || !(3..=n).contains(&num_anchors)
        || !tol.is_finite() || tol <= 0. || points.is_null() || arc.is_null()
        || first.is_null() || last.is_null() || corners.is_null()
        || anchors.is_null() || output.is_null()
    { return -1; }
    catch_unwind(|| {
        let result = closed(
            slice::from_raw_parts(points,2*n), slice::from_raw_parts(arc,2*n),
            slice::from_raw_parts(first,n), slice::from_raw_parts(last,n),
            slice::from_raw_parts(corners,n), slice::from_raw_parts(anchors,num_anchors),
            tol,
        );
        let Some(nodes) = result else { return -1; };
        if !(3..=n).contains(&nodes.len()) { return -1; }
        std::ptr::copy_nonoverlapping(nodes.as_ptr(),output,nodes.len());
        nodes.len() as isize
    }).unwrap_or(-1)
}
