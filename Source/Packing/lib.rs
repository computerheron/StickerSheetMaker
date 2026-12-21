//! Contour nesting for Sheet Maker. ABI 1, Windows x64, lengths in elements.
//! Python owns each buffer for the duration of one synchronous call. No native
//! thread or borrowed memory survives the return to the worker.
use std::{collections::HashMap, panic::catch_unwind, slice, thread};

mod single;

#[no_mangle]
pub extern "C" fn ssm_packing_abi() -> u32 { 1 }

fn threads(jobs: usize) -> usize {
    thread::available_parallelism().map_or(1, |n| n.get()).min(8).min(jobs).max(1)
}

// Reduce adjacent translations together. The compiler can vectorize across
// independent rows, without allocating a 2-D matrix of subtractions.
#[inline(always)]
fn slide<const MAX: bool>(wall: &[f64], shape: &[f64], out: &mut [f64]) {
    assert!(!shape.is_empty() && wall.len() >= out.len() + shape.len() - 1);
    let initial = if MAX { f64::NEG_INFINITY } else { f64::INFINITY };
    let select = |x, y| if (MAX && x > y) || (!MAX && x < y) { x } else { y };
    let mut chunks = out.chunks_exact_mut(16);
    for (block, dst) in chunks.by_ref().enumerate() {
        let base = block * 16;
        let mut v = [initial; 16];
        for (&b, a) in shape.iter().zip(wall[base..].windows(16)) {
            for k in 0..16 {
                v[k] = select(a[k] - b, v[k]);
            }
        }
        dst.copy_from_slice(&v);
    }
    let start = out.len() / 16 * 16;
    for (i, dst) in out[start..].iter_mut().enumerate() {
        *dst = wall[start+i..].iter().zip(shape)
            .fold(initial, |x, (&a, &b)| select(a-b, x));
    }
}

#[cfg(target_arch="x86_64")]
#[target_feature(enable="avx2")]
unsafe fn wide<const MAX: bool>(wall: &[f64], shape: &[f64], out: &mut [f64]) {
    slide::<MAX>(wall, shape, out);
}

fn offsets<const MAX: bool>(wall: &[f64], shape: &[f64], out: &mut [f64]) {
    #[cfg(target_arch="x86_64")]
    if is_x86_feature_detected!("avx2") {
        // SAFETY: guarded by runtime feature detection, including OS support.
        return unsafe { wide::<MAX>(wall, shape, out) };
    }
    slide::<MAX>(wall, shape, out)
}

/// # Safety
/// Inputs are contiguous f64 arrays of the declared sizes. Output is a
/// separate writable array with wall_len - shape_len + 1 elements.
#[no_mangle]
pub unsafe extern "C" fn ssm_offsets(wall: *const f64, wall_len: usize, shape: *const f64,
                                    shape_len: usize, maximum: u32, out: *mut f64) -> i32 {
    if wall.is_null() || shape.is_null() || out.is_null() ||
        shape_len == 0 || shape_len > wall_len || wall_len > 2_000_000 { return 0; }
    catch_unwind(|| {
        let wall = slice::from_raw_parts(wall, wall_len);
        let shape = slice::from_raw_parts(shape, shape_len);
        let dst = slice::from_raw_parts_mut(out, wall_len-shape_len+1);
        if maximum != 0 { offsets::<true>(wall, shape, dst) }
        else { offsets::<false>(wall, shape, dst) }
        1
    }).unwrap_or(0)
}

// Only these C descriptors contain pointers. Convert them to checked,
// immutable slices before dispatching any of the independent searches.
#[repr(C)]
pub struct Turn {
    left: *const f64, right: *const f64, raw: *const f64, limit: *const f64,
    span: usize, rows: usize, width: f64, height: f64, angle: f64,
}
#[repr(C)]
pub struct Block { left: *const f64, right: *const f64, base: usize, len: usize }
#[repr(C)]
pub struct Trial { steps: *const [usize; 2], len: usize, slope: f64, first: f64,
                   output: *mut [f64; 3], placed: usize }

struct Shape<'a> {
    left: &'a [f64], right: &'a [f64], raw: &'a [f64], limit: &'a [f64],
    width: f64, height: f64, angle: f64,
}
struct Obstacle<'a> { left: &'a [f64], right: &'a [f64], base: usize }
struct Board<'a> {
    wall: &'a [f64], pitch: f64, pad: usize, shapes: Vec<Shape<'a>>,
    fixed: Vec<Obstacle<'a>>, variants: &'a [usize],
}
struct Job<'a> { steps: &'a [[usize; 2]], slope: f64, first: f64 }

// A frozen copy can have empty space behind it. Only skip over an
// obstruction when the candidate actually lies inside its forbidden range.
fn first_free(mut x: f64, row: usize, shape: &Shape, fixed: &[Obstacle]) -> f64 {
    for _ in 0..=fixed.len() {
        let initial = x;
        for ob in fixed {
            let start = row.max(ob.base);
            let end = (row+shape.left.len()).min(ob.base+ob.left.len());
            if start >= end { continue; }
            let (k,j,n) = (start-row, start-ob.base, end-start);
            if !(0..n).any(|i| x > ob.left[j+i]-shape.right[k+i]) { continue; }
            for (&a,&b) in ob.right[j..j+n].iter().zip(&shape.left[k..k+n]) {
                x = x.max(a-b);
            }
            if x > shape.limit[row]+1e-9 { return x; }
        }
        if x == initial { break; }
    }
    x
}

fn displacement(raw: &[f64], left: &[f64]) -> Vec<f64> {
    let pad = left.len()-1;
    let mut wall = vec![f64::NEG_INFINITY; raw.len()+2*pad];
    wall[pad..pad+raw.len()].copy_from_slice(raw);
    let mut result = vec![0.; raw.len()+pad];
    offsets::<true>(&wall, left, &mut result);
    result
}

fn arrange(board: &Board, job: &Job) -> Vec<[f64; 3]> {
    let mut sky = board.wall.to_vec();
    let mut placed = Vec::with_capacity(job.steps.len());
    let penalty: Vec<_> = (0..sky.len()).map(|r| r as f64 * board.pitch * job.slope).collect();
    let reuse = board.fixed.is_empty() && job.steps.len() >= 6;
    let mut profiles = HashMap::<usize,Vec<f64>>::new();
    let mut cache = HashMap::<(usize,usize),Vec<f64>>::new();
    for (step, &[begin,end]) in job.steps.iter().enumerate() {
        let mut best = f64::INFINITY;
        let mut pick = None;
        for &id in &board.variants[begin..end] {
            let s = &board.shapes[id];
            let xs = profiles.entry(id).or_insert_with(|| {
                let mut x = vec![0.; s.limit.len()];
                offsets::<true>(&sky, s.left, &mut x);
                x
            });
            let mut score = f64::INFINITY;
            let mut candidate = (0,0.);
            for (row, (&x, &limit)) in xs.iter().zip(s.limit).enumerate() {
                if x > limit+1e-9 || x+penalty[row] >= score { continue; }
                let x = if board.fixed.is_empty() { x } else { first_free(x,row,s,&board.fixed) };
                let rank = x+penalty[row];
                if x <= limit+1e-9 && rank < score {
                    score = rank;
                    candidate = (row,x);
                }
            }
            let cost = score + s.width + job.slope*s.height;
            if cost < best {
                best = cost;
                pick = Some((id,candidate));
                if step == 0 && s.angle == job.first { break; }
            }
        }
        let Some((id,(row,x))) = pick else { break };
        placed.push([id as f64,row as f64,x]);
        let start = row+board.pad;
        let raw = board.shapes[id].raw;
        for (dst,&r) in sky[start..start+raw.len()].iter_mut().zip(raw) {
            *dst = dst.max(x+r);
        }
        if step+1 == job.steps.len() { break; }
        if !reuse || job.steps[step+1] != [begin,end] {
            profiles.clear();
            cache.clear();
            continue;
        }
        // For a run of identical designs the skyline can only advance.
        // Apply relative separations using the same grouping as the reference.
        for (&turn, xs) in &mut profiles {
            let left = board.shapes[turn].left;
            if cache.len() >= 512 { cache.clear(); }
            let delta = cache.entry((id,turn)).or_insert_with(|| displacement(raw,left));
            let lo = start.saturating_sub(left.len()-1);
            let hi = xs.len().min(start+raw.len());
            if lo < hi {
                let offset = lo+left.len()-1-start;
                for (v,&d) in xs[lo..hi].iter_mut().zip(&delta[offset..]) { *v = v.max(x+d); }
            }
        }
    }
    placed
}

// Preserve candidate order even when multiple searches finish out of order.
fn solve(board: &Board, jobs: &[Job], n: usize) -> Vec<Vec<[f64;3]>> {
    if n==1 { return jobs.iter().map(|j| arrange(board,j)).collect(); }
    thread::scope(|scope| {
        let run = |worker: usize| {
            (worker..jobs.len()).step_by(n).map(|i| (i,arrange(board,&jobs[i]))).collect::<Vec<_>>()
        };
        let handles: Vec<_> = (1..n).map(|k| scope.spawn(move || run(k))).collect();
        let mut out = vec![Vec::new(); jobs.len()];
        for (i,r) in run(0).into_iter().chain(handles.into_iter().flat_map(|h| h.join().unwrap())) {
            out[i]=r;
        }
        out
    })
}

/// # Safety
/// Arrays must follow the descriptors in engine/rust_pack.py. The caller
/// owns the arrays until all workers join. Trial outputs are disjoint,
/// each with space for len triples, and may not alias any inputs.
#[no_mangle]
pub unsafe extern "C" fn ssm_arrange(
    wall: *const f64, n: usize, pitch: f64, pad: usize,
    turns: *const Turn, nt: usize, obstacles: *const Block, no: usize,
    variants: *const usize, nv: usize, trials: *mut Trial, nj: usize
) -> i32 {
    catch_unwind(|| {
        assert!(n>0 && n<=100_000 && pad<n && nj>0 && nj<=32 && nt<=4096 && no<=4097 && nv<=500_000);
        let mut shapes = Vec::with_capacity(nt);
        for t in slice::from_raw_parts(turns,nt) {
            assert!(t.span>2*pad && t.span<=n && t.rows>0 && t.rows<=n-t.span+1);
            shapes.push(Shape {
                left:slice::from_raw_parts(t.left,t.span), right:slice::from_raw_parts(t.right,t.span),
                raw:slice::from_raw_parts(t.raw,t.span-2*pad), limit:slice::from_raw_parts(t.limit,t.rows),
                width:t.width, height:t.height, angle:t.angle,
            });
        }
        let mut fixed = Vec::with_capacity(no);
        for o in slice::from_raw_parts(obstacles,no) {
            assert!(o.base<n && o.len<=n-o.base);
            fixed.push(Obstacle { base:o.base, left:slice::from_raw_parts(o.left,o.len),
                                  right:slice::from_raw_parts(o.right,o.len) });
        }
        let board = Board { wall:slice::from_raw_parts(wall,n), pitch,pad,shapes,fixed,
                            variants:slice::from_raw_parts(variants,nv) };
        let raw = slice::from_raw_parts_mut(trials,nj);
        let jobs: Vec<_> = raw.iter().map(|t| {
            assert!(t.len<=4096);
            Job { steps:slice::from_raw_parts(t.steps,t.len), slope:t.slope, first:t.first }
        }).collect();
        let workers = threads(nj);
        for (trial, results) in raw.iter_mut().zip(solve(&board,&jobs,workers)) {
            let out = slice::from_raw_parts_mut(trial.output,trial.len);
            trial.placed = results.len();
            out[..results.len()].copy_from_slice(&results);
        }
        workers as i32
    }).unwrap_or(0)
}
