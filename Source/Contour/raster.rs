//! Offset a subpixel boundary in physical units. Rows are disjoint across
//! threads, including when the disk around a sample crosses a stripe boundary.
use std::{panic::catch_unwind, slice, thread};

struct Site {
    x: usize,
    y: usize,
    dx: f32,
    dy: f32,
}

// Keep the original precision of each axis. The inner outline normally
// uses float32 steps. Large offsets can supply a float64 pitch instead.
fn square<const WIDE: bool>(delta: f32, scale: f64) -> f64 {
    if WIDE {
        let d = delta as f64 * scale;
        d*d
    } else {
        let d = delta * scale as f32;
        (d*d) as f64
    }
}

struct Grid<'a> {
    sites: &'a [Site],
    width: usize,
    r: usize,
    sx: f64,
    sy: f64,
}

impl Grid<'_> {
    fn paint<const X64: bool, const Y64: bool>(&self, rows: &mut [f32], start: usize) {
        let end = start + rows.len()/self.width;
        let len = 2*self.r+1;
        let mut dx = vec![0.0;len];
        for site in self.sites {
            let top = (site.y-self.r).max(start);
            let bottom = (site.y+self.r+1).min(end);
            if top>=bottom { continue; }
            for (i,d) in dx.iter_mut().enumerate() {
                *d = square::<X64>(i as f32 - self.r as f32 + site.dx, self.sx);
            }
            for j in top..bottom {
                let dy = square::<Y64>(j as f32 - site.y as f32 + site.dy, self.sy);
                let k = (j-start)*self.width + site.x-self.r;
                for (v,&x) in rows[k..k+len].iter_mut().zip(&dx) {
                    // The sum of two f32 values here rounds exactly once, as
                    // does the conversion of the wide result to the f32 band.
                    let value = (x+dy) as f32;
                    if value < *v { *v = value; }
                }
            }
        }
    }
}

/// # Safety
/// The destination is an exclusive height x width f32 band. x and y are
/// separate contiguous arrays of count f64 coordinates. All lengths are
/// checked by the bridge. No pointer is retained after return.
#[no_mangle]
pub unsafe extern "C" fn ssm_scatter(
    band: *mut f32, height: usize, width: usize, x: *const f64, y: *const f64,
    count: usize, r: usize, sx: f64, sy: f64, precision: u32
) -> i32 {
    if band.is_null() || x.is_null() || y.is_null() || !(1..=32768).contains(&height)
        || !(1..=32768).contains(&width) || count>4_000_000 || r>2048 || precision>3
        || !sx.is_finite() || !sy.is_finite() || sx<=0. || sy<=0. { return 0; }
    catch_unwind(|| {
        let xs = slice::from_raw_parts(x,count);
        let ys = slice::from_raw_parts(y,count);
        let mut sites = Vec::with_capacity(count);
        for (&a,&b) in xs.iter().zip(ys) {
            let (i,j) = (a.round_ties_even(), b.round_ties_even());
            if !(i>=r as f64 && j>=r as f64 && i+(r as f64)<width as f64 && j+(r as f64)<height as f64) {
                return 0;
            }
            sites.push(Site { x:i as usize, y:j as usize, dx:(i-a) as f32, dy:(j-b) as f32 });
        }
        let grid = Grid { sites:&sites, width, r, sx, sy };
        let n = super::threads((count*(2*r+1).pow(2)/350_000).min(height/32));
        let chunk = height.div_ceil(n);
        let pixels = slice::from_raw_parts_mut(band,width*height);
        let draw = |rows: &mut [f32], start| match precision {
            0 => grid.paint::<false,false>(rows,start),
            1 => grid.paint::<true,false>(rows,start),
            2 => grid.paint::<false,true>(rows,start),
            _ => grid.paint::<true,true>(rows,start),
        };
        if n==1 { draw(pixels,0); }
        else {
            thread::scope(|scope| {
                for (k,rows) in pixels.chunks_mut(chunk*width).enumerate() {
                    scope.spawn(move || draw(rows,k*chunk));
                }
            });
        }
        height.div_ceil(chunk) as i32
    }).unwrap_or(0)
}

// Return horizontal and vertical edge indices separately, both in scanline
// order. Keep subpixel interpolation in the source data type in the caller.
fn crossings<T: Copy + PartialOrd + Sync>(
    field: &[T], width: usize, level: T, cap: usize,
    horizontal: &mut [usize], vertical: &mut [usize]
) -> Option<(usize,usize,usize)> {
    let height = field.len()/width;
    let chunk = height.div_ceil(super::threads(field.len()/750_000));
    let scan = |start: usize| {
        let mut h = Vec::new();
        let mut v = Vec::new();
        for y in start..(start+chunk).min(height) {
            let base = width*y;
            let row = &field[base..base+width];
            for (i,pair) in row.windows(2).enumerate() {
                if (pair[0]>=level) != (pair[1]>=level) {
                    if h.len() == cap { return None; }
                    h.push(base+i);
                }
            }
            if y+1<height {
                for (i,(&a,&b)) in row.iter().zip(&field[base+width..]).enumerate() {
                    if (a>=level) != (b>=level) {
                        if v.len() == cap { return None; }
                        v.push(base+i);
                    }
                }
            }
        }
        Some((h,v))
    };
    let parts = thread::scope(|scope| {
        let handles: Vec<_> = (chunk..height).step_by(chunk)
            .map(|y| scope.spawn(move || scan(y))).collect();
        let first = scan(0);
        std::iter::once(first).chain(handles.into_iter().map(|h| h.join().unwrap())).collect::<Vec<_>>()
    });
    let (mut x,mut y)=(0,0);
    for part in parts {
        let (h,v)=part?;
        if x+h.len()>cap || y+v.len()>cap { return None; }
        horizontal[x..x+h.len()].copy_from_slice(&h);
        vertical[y..y+v.len()].copy_from_slice(&v);
        x+=h.len();
        y+=v.len();
    }
    Some((x,y,height.div_ceil(chunk)))
}

/// # Safety
/// Field is height x width aligned f32 or f64 according to wide. The two
/// nonoverlapping output arrays hold cap indices each, and counts holds two.
#[no_mangle]
pub unsafe extern "C" fn ssm_crossings(
    field: *const u8, height: usize, width: usize, wide: u32, level: f64,
    cap: usize, horizontal: *mut usize, vertical: *mut usize, counts: *mut usize
) -> i32 {
    if field.is_null() || horizontal.is_null() || vertical.is_null() || counts.is_null()
        || !(2..=32768).contains(&width) || !(2..=32768).contains(&height)
        || cap>1_000_000 || wide>1 || !level.is_finite() { return 0; }
    catch_unwind(|| {
        let h = slice::from_raw_parts_mut(horizontal,cap);
        let v = slice::from_raw_parts_mut(vertical,cap);
        let len = width*height;
        let result = if wide==1 {
            crossings(slice::from_raw_parts(field.cast::<f64>(),len),width,level,cap,h,v)
        } else {
            crossings(slice::from_raw_parts(field.cast::<f32>(),len),width,level as f32,cap,h,v)
        };
        if let Some((a,b,n)) = result {
            *counts=a;
            *counts.add(1)=b;
            n as i32
        } else { 0 }
    }).unwrap_or(0)
}
