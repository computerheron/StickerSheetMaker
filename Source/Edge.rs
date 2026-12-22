//! Separate print artwork from an exterior matte, enclosed gaps and sticker rims.
//! Work in the source pixel grid. All pixel changes happen after detection.
use std::{panic::catch_unwind, slice};

type Pixel = [u8; 4];
const BACKGROUND: u32 = 1;
const SHADOW_BORDER: u32 = 3;
const OPEN: u8 = 0;
const OUTSIDE: u8 = 1;
const STICKER: u8 = 2;
const RIM: u8 = 3;
const KEEP: u8 = 4;
const FIRST_GAP: u8 = 5;
type Span = (usize,usize);

// Anchor the previous thresholds at the middle of the slider. Higher
// aggression follows the matte through more opacity and color variation.
fn threshold(low: u8, normal: u8, high: u8, aggression: u32) -> u8 {
    let (a,b) = if aggression<=50 {(low,normal)} else {(normal,high)};
    let t = if aggression<=50 {aggression} else {aggression-50};
    ((u32::from(a)*(50-t) + u32::from(b)*t + 25)/50) as u8
}

fn distance(a: Pixel, b: Pixel) -> u8 {
    a[0].abs_diff(b[0]).max(a[1].abs_diff(b[1])).max(a[2].abs_diff(b[2]))
}

fn median(colors: impl Iterator<Item = Pixel>) -> Pixel {
    let mut bins = [[0usize; 256]; 4];
    let mut n = 0;
    for p in colors {
        for c in 0..4 {bins[c][p[c] as usize] += 1;}
        n += 1;
    }
    std::array::from_fn(|c| {
        let mut sum = 0;
        bins[c].iter().position(|&count| {sum += count; sum > n/2}).unwrap_or(0) as u8
    })
}

// Span stack rather than a queue containing every pixel of the exterior.
// With an edge-dependent pass condition, separate the vertical runs wherever
// two adjacent candidates could not be reached from each other horizontally.
fn fill(mask: &mut [u8], w: usize, seed: usize, mark: u8,
        pass: impl Fn(usize, usize) -> bool, stack: &mut Vec<usize>,
        mut spans: Option<&mut Vec<Span>>) -> usize {
    let old = mask[seed];
    stack.push(seed);
    let mut area = 0;
    while let Some(i) = stack.pop() {
        if mask[i] != old {continue;}
        let row = i / w * w;
        let (mut x, mut end) = (i, i+1);
        while x>row && mask[x-1]==old && pass(x,x-1) {x-=1;}
        while end<row+w && mask[end]==old && pass(end-1,end) {end+=1;}
        mask[x..end].fill(mark);
        if let Some(rows) = &mut spans {rows.push((x,end));}
        area += end-x;
        for step in [w.wrapping_neg(),w] {
            if row.wrapping_add(step)>=mask.len() {continue;}
            let mut run = false;
            for j in x..end {
                let k = j.wrapping_add(step);
                let next = mask[k]==old && pass(j,k);
                if next && (!run || !pass(k-1,k)) {stack.push(k);}
                run = next;
            }
        }
    }
    area
}

fn neighbors(i: usize, w: usize, n: usize) -> [usize;4] {
    let col = i%w;
    [if col==0 {i} else {i-1}, if col+1==w {i} else {i+1},
     if i<w {i} else {i-w}, if i+w>=n {i} else {i+w}]
}

// Inspect runs of one connected piece from both ends, including crossings
// into an enclosed gap. Each run is measured once in each direction. The
// scan visits that piece's spans, never a whole-image scan per component.
type Sample = (usize, isize, usize);
fn rays(mask: &[u8], w: usize, spans: &[Span], samples: &mut [Vec<Sample>], active: &mut Vec<usize>) -> bool {
    let n = mask.len();
    // Alternating one-pixel perforations can otherwise produce more probes
    // than pixels. Bound scratch memory; do not strip a partial rim when
    // there are too many transitions to establish a coherent band.
    let mut budget = (4*(w+n/w)).max(65536);
    let mut sample = |neighbor:u8, ray:Sample| {
        if budget==0 {return;}
        budget-=1;
        let group = &mut samples[neighbor as usize];
        if group.is_empty() {active.push(neighbor as usize);}
        group.push(ray);
    };
    let mut line = |start: usize, step: usize, len: usize| {
        let end = start+(len-1)*step;
        let row = start/w*w;
        let (before,after) = if step==1 {
            (start>row,end+1<row+w)
        } else {(start>=w,end+w<n)};
        if before {
            sample(mask[start-step],(start,step as isize,len));
        }
        if after {
            sample(mask[end+step],(end,-(step as isize),len));
        }
    };
    for &(a,b) in spans {
        line(a,1,b-a);
        for i in a..b {
            if i>=w && mask[i-w]==STICKER {continue;}
            let mut end = i+w;
            while end<n && mask[end]==STICKER {end+=w;}
            line(i,w,(end-i)/w);
        }
    }
    budget>0
}

// Check local contrast and cast shadows separately. A gray gradient with
// no sticker edge should not turn into a hard cut at an arbitrary opacity.
fn profile(p: &[Pixel], samples: &[Sample], w: usize, h: usize,
           alpha: bool, aggression: u32) -> (bool,bool) {
    let (mut sharp,mut cast,mut tested) = (0,0,0);
    let contrast = threshold(68,44,20,aggression);
    let shade = threshold(25,12,3,aggression);
    let drop = threshold(100,52,16,aggression) as i32;
    for &(i,step,len) in samples {
        if len<2 {continue;}
        let space = match step {
            1 => i%w,
            -1 => w-1-i%w,
            s if s>0 => i/w,
            _ => h-1-i/w
        };
        if space<2 {continue;}
        tested+=1;
        let near = p[i.wrapping_add_signed(-2*step)];
        if alpha {
            let inside = p[i.wrapping_add_signed(step)];
            if inside[3].saturating_sub(near[3])>contrast || distance(inside,near)>56 {sharp+=1;}
            if near[3]>=shade && near[3]<inside[3] {cast+=1;}
        } else if space>=4 {
            let depth = space.min((w.min(h)/10).max(5));
            let far = p[i.wrapping_add_signed(-(depth as isize)*step)];
            let light = |q: Pixel| q[0] as i32 + 2*q[1] as i32 + q[2] as i32;
            if light(far)-light(near)>drop && (0..3).all(|k| far[k]>=near[k].saturating_sub(8)) {
                cast+=1;
            }
        }
    }
    (!alpha || tested==0 || sharp*2>=tested, cast>=2 && cast*16>=tested)
}

// A true rim is a recurring thin band with a second sharp transition to the
// illustration. Never remove a solid fill just because its edge is uniform.
fn rim(p: &[Pixel], mask: &mut [u8], w: usize, h: usize, samples: &[Sample],
       aggression: u32) -> usize {
    if samples.len()<12 {return 0;}
    let cap = (w.min(h)/6).max(2);
    let tolerance = threshold(20,48,78,aggression);
    let contrast = threshold(30,18,9,aggression);
    let support = threshold(68,50,32,aggression) as usize;
    // On a resampled edge, the first pixel may still mix the shadow and
    // the rim. Look a few pixels beyond that transition for a stable band.
    // Prefer the first strong boundary, preserving thin intentional strokes.
    let mut best = None;
    let mut depths = Vec::new();
    for offset in 0..=3usize {
        let at = |i: usize, step: isize| i.wrapping_add_signed(step*offset as isize);
        let color = median(samples.iter().filter(|s| s.2>offset).map(|s| p[at(s.0,s.1)]));
        depths.clear();
        let mut crisp = 0;
        for &(i,step,span) in samples {
            if span/3<=offset {continue;}
            let mut j = at(i,step);
            if mask[j]!=STICKER || distance(p[j],color)>tolerance {continue;}
            for depth in offset+1..=cap.min(span/3) {
                let next = j.wrapping_add_signed(step);
                if mask[next]!=STICKER {break;}
                if distance(p[next],color)>tolerance {
                    if distance(p[next],p[j])>=contrast {
                        depths.push(depth);
                        if distance(p[next],p[j])>128 ||
                            (distance(p[i],color)==0 && distance(p[j],color)==0) {crisp+=1;}
                    }
                    break;
                }
                j = next;
            }
        }
        if depths.len()*100<samples.len()*support {continue;}
        let k = depths.len()/2;
        let depth = *depths.select_nth_unstable(k).1;
        let clear = depth>=offset+3 || crisp*2>depths.len();
        if best.is_none() || clear {best=Some((color,depth,offset));}
        if clear {break;}
    }
    let Some((color,depth,offset))=best else {return 0;};
    // Constrain the color flood so an opening in the ink cannot drain a
    // similarly colored interior. Work in breadth-first distance layers.
    let mut edge = Vec::new();
    for &(i,step,len) in samples {
        let start = i.wrapping_add_signed(step*offset.min(len-1) as isize);
        if distance(p[start],color)>tolerance {continue;}
        for d in 0..=offset.min(len-1) {
            let j = i.wrapping_add_signed(step*d as isize);
            if mask[j]==STICKER {
                edge.push(j);
                mask[j]=RIM;
            }
        }
    }
    let mut next = Vec::new();
    let mut total = edge.len();
    for _ in 1..(depth*2+1).min(cap) {
        if edge.is_empty() {break;}
        for i in edge.drain(..) {
            for j in neighbors(i,w,mask.len()) {
                if mask[j]==STICKER && distance(p[j],color)<=tolerance {
                    mask[j] = RIM;
                    next.push(j);
                }
            }
        }
        total += next.len();
        std::mem::swap(&mut edge,&mut next);
    }
    total
}

fn detect(p: &mut [Pixel], w: usize, h: usize, mode: u32, aggression: u32) -> bool {
    if w<4 || h<4 {return false;}
    let n = p.len();
    let frame = (0..w).flat_map(|x| [x,n-w+x])
        .chain((1..h-1).flat_map(|y| [y*w,(y+1)*w-1]));
    let matte = median(frame.clone().map(|i| p[i]));
    let seed_alpha = threshold(20,64,120,aggression);
    let alpha = p.iter().any(|q| q[3]<seed_alpha);
    let flat = !alpha && frame.clone().filter(|&i| distance(matte,p[i])<20).count() >= w+h;
    let mut mask = vec![OPEN;n];
    let mut stack = Vec::new();
    let (cut,ceiling) = (threshold(96,184,241,aggression),threshold(140,224,250,aggression));
    let halo = |a:usize,b:usize| p[b][3]<cut ||
        (p[b][3]<ceiling && p[a][3].abs_diff(p[b][3])<16);
    let variation = threshold(7,24,46,aggression);
    let rise = threshold(4,12,12,aggression);
    let mut outside = 0;
    for i in frame {
        if mask[i]!=OPEN {continue;}
        if alpha {
            if p[i][3]<cut {
                outside += fill(&mut mask,w,i,OUTSIDE,halo,&mut stack,None);
            }
        } else if !flat || distance(matte,p[i])<32 {
            outside += fill(&mut mask,w,i,OUTSIDE,|a,b| {
                // A sudden return to light from a darkening shadow is the
                // boundary of a pale rim, even on a pale backdrop.
                p[a]==p[b] || (distance(p[a],p[b])<=variation && p[a][3].abs_diff(p[b][3])<36 &&
                    (0..3).all(|k| p[a][k].saturating_add(rise)>=p[b][k]))
            },&mut stack,None);
        }
    }
    let mut gap = FIRST_GAP;
    if alpha {
        // Seed transparent holes independently. Never infer a hole from a
        // white patch in the artwork; the patch may be a printed highlight.
        for i in 0..n {
            if mask[i]==OPEN && p[i][3]<seed_alpha {
                outside+=fill(&mut mask,w,i,gap,halo,&mut stack,None);
                // Keep independent profiles without expanding the mask past
                // one byte per pixel. Excess tiny holes share the last bin.
                gap=gap.saturating_add(1);
            }
        }
    }
    if outside==0 || n-outside<9 {return false;}

    // Ignore only tiny flecks. A sizeable detached island can be text,
    // a small emblem or another part of the same sticker.
    let noise = if alpha {4} else {(n/100_000).clamp(8,64)};
    let mut spans = Vec::new();
    let mut samples = vec![Vec::new();gap as usize+1];
    let mut active = Vec::new();
    let (mut found,mut shadow,mut border) = (false,false,false);
    for seed in 0..n {
        if mask[seed]!=OPEN {continue;}
        spans.clear();
        let area = fill(&mut mask,w,seed,STICKER,|_,_|true,&mut stack,Some(&mut spans));
        if area<noise {
            for &(a,b) in &spans {mask[a..b].fill(OUTSIDE);}
            continue;
        }
        let mut removed = 0;
        if mode==BACKGROUND && !alpha {
            found=true;
        } else {
            let complete = rays(&mask,w,&spans,&mut samples,&mut active);
            for label in active.drain(..) {
                let group = &mut samples[label];
                let (sharp,cast) = profile(p,group,w,h,alpha,aggression);
                if sharp {
                    found=true;
                    shadow|=cast;
                    if mode==SHADOW_BORDER && complete {
                        removed+=rim(p,&mut mask,w,h,group,aggression);
                    }
                }
                group.clear();
                if label!=OUTSIDE as usize && group.capacity()>4096 {group.shrink_to(256);}
            }
        }
        // Avoid deleting a whole island if the inferred rim was too deep.
        if removed==0 || removed*4>area*3 {
            for &(a,b) in &spans {mask[a..b].fill(KEEP);}
            continue;
        }
        border=true;
        // JPEG ringing sometimes leaves tiny disconnected fringes.
        for &(a,b) in &spans {
            for i in a..b {
                if mask[i]!=STICKER {continue;}
                let count=fill(&mut mask,w,i,KEEP,|_,_|true,&mut stack,None);
                if count<noise && neighbors(i,w,n).iter().any(|&j| mask[j]==OUTSIDE || mask[j]>=FIRST_GAP) {
                    fill(&mut mask,w,i,RIM,|_,_|true,&mut stack,None);
                }
            }
        }
    }
    if !found || (mode!=BACKGROUND && !shadow && !border) {return false;}
    let mut changed = false;
    for i in 0..n {
        if p[i][3]==0 || mask[i]==KEEP {continue;}
        // Keep a one-pixel antialiasing fringe when it matches the ink.
        if alpha && mask[i]!=RIM && neighbors(i,w,n).iter().any(|&j|
                mask[j]==KEEP && distance(p[i],p[j])<36) {continue;}
        p[i][3] = 0;
        changed = true;
    }
    changed
}

#[no_mangle]
pub extern "C" fn ssm_edge_abi() -> u32 {1}

/// # Safety
/// Caller supplies an exclusive RGBA8 buffer of len bytes. No pointer is
/// retained. Return 1 for changes, 0 for a clean or ambiguous image, -1 on error.
#[no_mangle]
pub unsafe extern "C" fn ssm_edge_aggression(buf: *mut Pixel, len: usize, w: usize, h: usize,
                                              mode: u32, aggression: u32) -> i32 {
    if buf.is_null() || len>isize::MAX as usize || len==0 || aggression>100 ||
        !(BACKGROUND..=SHADOW_BORDER).contains(&mode) ||
        w.checked_mul(h).and_then(|n| n.checked_mul(4))!=Some(len) {return -1;}
    catch_unwind(|| {
        let p = slice::from_raw_parts_mut(buf,len/4);
        detect(p,w,h,mode,aggression) as i32
    }).unwrap_or(-1)
}

/// Legacy callers use the middle of the range.
/// # Safety
/// Same buffer requirements as ssm_edge_aggression.
#[no_mangle]
pub unsafe extern "C" fn ssm_edge(buf: *mut Pixel, len: usize, w: usize, h: usize, mode: u32) -> i32 {
    ssm_edge_aggression(buf,len,w,h,mode,50)
}
