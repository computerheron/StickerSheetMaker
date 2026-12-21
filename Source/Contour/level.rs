//! Marching-squares topology from sorted horizontal and vertical crossings.
//! Interpolation stays in the original NumPy dtype. This module only carries
//! indices, so even crossings at an exact corner retain the original phase.
use std::{panic, slice};

const NONE: usize = usize::MAX;

// The reference visits cells touching a top edge first, then bottom, left,
// and finally right. Retain that priority and row order for each vertex.
// Reversing the walk alone would shift the seam of a fitted closed curve.
#[derive(Clone, Copy)]
struct Links {
    next: [usize; 2],
    priority: u8,
}

impl Links {
    fn add(&mut self, id: usize, priority: u8) -> Option<()> {
        if self.next[1] != NONE { return None; }
        if priority < self.priority {
            self.next[1] = self.next[0];
            self.next[0] = id;
            self.priority = priority;
        } else {
            self.next[1] = id;
        }
        Some(())
    }
}

fn connect(h: &[usize], v: &[usize], high: &[u8], width: usize) -> Option<Vec<Links>> {
    let mut links = vec![Links { next: [NONE; 2], priority: 4 }; h.len()+v.len()];
    // A horizontal edge belongs to the cell at its position and the one
    // above it. A vertical edge belongs to its own cell and the one left.
    // Merge four already-sorted streams so work scales with boundary length.
    let mut cursors = [0; 4];
    let sources = [h, v, h, v];
    let offsets = [0, 1, width, 0];
    let starts = [0, h.len(), 0, h.len()];
    let mut keys = [NONE; 4];
    for side in 0..4 {
        keys[side] = sources[side].first()?.checked_sub(offsets[side])?;
    }
    loop {
        let cell = *keys.iter().min()?;
        if cell == NONE { break; }
        let mut hits = [NONE; 4];
        let mut n = 0;
        let mut priority = 4;
        for side in 0..4 {
            if keys[side] == cell {
                priority = priority.min([0,3,1,2][side]);
                hits[n] = starts[side] + cursors[side];
                n += 1;
                cursors[side] += 1;
                keys[side] = match sources[side].get(cursors[side]) {
                    Some(&pos) => pos.checked_sub(offsets[side])?,
                    None => NONE,
                };
            }
        }
        let mut pair = |a: usize, b: usize| {
            links[a].add(b, priority)?;
            links[b].add(a, priority)
        };
        match hits {
            [a,b,NONE,NONE] if b != NONE => pair(a,b)?,
            [a,b,c,d] if d != NONE => {
                // Connect the high side through a saddle, using the exact
                // top-left comparison that selected the crossings.
                if high[a] != 0 { pair(a,b)?; pair(c,d)?; }
                else { pair(a,d)?; pair(b,c)?; }
            }
            _ => return None, // open frame or unsupported topology
        }
    }
    Some(links)
}

fn trace(links: &[Links], order: &mut [u32], ends: &mut [u32]) -> Option<usize> {
    let mut seen = vec![false; links.len()];
    let (mut cursor, mut loops) = (0,0);
    for start in 0..links.len() {
        if seen[start] { continue; }
        let mut k = start;
        while !seen[k] {
            seen[k] = true;
            order[cursor] = k as u32;
            cursor += 1;
            let [a,b] = links[k].next;
            if a == NONE || b == NONE { return None; }
            if seen[a] && seen[b] {
                if a != start && b != start { return None; }
                break;
            }
            k = if seen[a] { b } else { a };
        }
        ends[loops] = cursor as u32;
        loops += 1;
    }
    Some(loops)
}

/// # Safety
/// The caller owns sorted row-major edge arrays and one high-side byte
/// for each horizontal edge. Each disjoint output has nh+nv u32 slots.
/// Zero requests a retry with the reference implementation.
#[no_mangle]
pub unsafe extern "C" fn ssm_level_loops(
    h: *const usize, nh: usize, v: *const usize, nv: usize,
    high: *const u8, width: usize, order: *mut u32, ends: *mut u32,
) -> usize {
    if h.is_null() || v.is_null() || high.is_null() || order.is_null() || ends.is_null()
        || nh == 0 || nv == 0 || width < 2 || nh.saturating_add(nv) > 2_000_000 {
        return 0;
    }
    panic::catch_unwind(|| {
        let links = connect(slice::from_raw_parts(h, nh), slice::from_raw_parts(v, nv),
                            slice::from_raw_parts(high, nh), width)?;
        trace(&links, slice::from_raw_parts_mut(order, nh+nv),
                      slice::from_raw_parts_mut(ends, nh+nv))
    }).ok().flatten().unwrap_or(0)
}
