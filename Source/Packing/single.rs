//! Parallel single-design skyline searches. Each trial owns its mutable skyline.
//! The caller still chooses the regular grid when the best trial only ties it.
use std::{panic, slice, thread};

struct Board<'a> {
    n: usize,
    reach: usize,
    pitch: f64,
    lo: &'a [f64],
    hi: &'a [f64],
    widths: &'a [f64],
    forbidden: &'a [f64],
}

type Pose = [f64; 3]; // turn index, row, x

impl Board<'_> {
    fn search(&self, slope: f64, first: Option<usize>, capacity: usize) -> Vec<Pose> {
        let mut starts = self.lo.to_vec();
        let mut penalties = Vec::with_capacity(starts.len());
        for &width in self.widths {
            penalties.extend((0..self.n).map(|r| r as f64 * self.pitch * slope + width));
        }
        let mut poses = Vec::new();
        let mut seed = first;
        loop {
            // Scan in angle/row order, preserving the first minimum on ties.
            let range = match seed {
                Some(i) => i * self.n..(i + 1) * self.n,
                None => 0..starts.len(),
            };
            let mut best = f64::INFINITY;
            let mut at = 0;
            for k in range {
                let cost = starts[k] + penalties[k];
                if starts[k] <= self.hi[k] && cost < best {
                    best = cost;
                    at = k;
                }
            }
            if !best.is_finite() {
                if seed.take().is_some() { continue; }
                break;
            }
            seed = None;
            let (turn, row, x) = (at / self.n, at % self.n, starts[at]);
            poses.push([turn as f64, row as f64, x]);
            if poses.len() > capacity { break; }
            let a = row.saturating_sub(self.reach);
            let b = self.n.min(row + self.reach + 1);
            for (i, sky) in starts.chunks_exact_mut(self.n).enumerate() {
                let off = (turn * self.widths.len() + i) * (2 * self.reach + 1)
                    + a + self.reach - row;
                let blocked = &self.forbidden[off..off + b - a];
                for (start, &dx) in sky[a..b].iter_mut().zip(blocked) {
                    *start = start.max(x + dx);
                }
            }
        }
        poses
    }
}

/// Safety: rust_single.py owns contiguous f64 input buffers matching these
/// dimensions, a separate writeable capacity-by-3 buffer and one worker count.
/// All scoped threads finish before those buffers are returned to Python.
#[no_mangle]
pub unsafe extern "C" fn ssm_single_search(
    n: usize, count: usize, reach: usize, pitch: f64, grid: usize,
    lo: *const f64, hi: *const f64, widths: *const f64, forbidden: *const f64,
    slopes: *const f64, num_slopes: usize,
    out: *mut Pose, capacity: usize, workers: *mut usize,
) -> isize {
    if !(1..=4).contains(&count) || !(1..=65536).contains(&n) || reach > n
        || !(1..=7).contains(&num_slopes) || !(1..=4096).contains(&capacity)
        || grid > capacity || !pitch.is_finite() || pitch <= 0.0
        || [lo, hi, widths, forbidden, slopes].iter().any(|p| p.is_null())
        || out.is_null() || workers.is_null()
    {
        return -1;
    }
    panic::catch_unwind(|| {
        let board = Board {
            n, reach, pitch,
            lo: slice::from_raw_parts(lo, n * count),
            hi: slice::from_raw_parts(hi, n * count),
            widths: slice::from_raw_parts(widths, count),
            forbidden: slice::from_raw_parts(forbidden, count * count * (2 * reach + 1)),
        };
        let slopes = slice::from_raw_parts(slopes, num_slopes);
        // The original loop switches to one unrestricted first turn at
        // the next slope after a trial exceeds 120. Compute both choices,
        // then replay that decision in order regardless of finish times.
        let stride = if grid <= 120 { count + 1 } else { 1 };
        let jobs = num_slopes * stride;
        let mut trials = vec![Vec::new(); jobs];
        let block = jobs.div_ceil(super::threads(jobs));
        *workers = jobs.div_ceil(block);
        thread::scope(|scope| {
            let board = &board;
            for (k, chunk) in trials.chunks_mut(block).enumerate() {
                scope.spawn(move || {
                    for (j, result) in chunk.iter_mut().enumerate() {
                        let job = k * block + j;
                        let turn = job % stride;
                        let first = (turn + 1 < stride).then_some(turn);
                        *result = board.search(slopes[job / stride], first, capacity);
                    }
                });
            }
        });
        let mut best: &[Pose] = &[];
        for group in trials.chunks_exact(stride) {
            let choices = if grid.max(best.len()) <= 120 {
                &group[..count]
            } else {
                &group[stride - 1..]
            };
            for result in choices {
                if result.len() > best.len() { best = result; }
            }
        }
        if best.len() > capacity { return -1; }
        std::ptr::copy_nonoverlapping(best.as_ptr(), out, best.len());
        best.len() as isize
    }).unwrap_or(-1)
}
