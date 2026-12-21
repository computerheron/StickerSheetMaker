//! Sheet Maker rear layout and rendering, ABI 1, Windows x64. Every FFI
//! call is synchronous. No pointers, threads or pixel data outlive a call.
mod geo;
mod mask;
mod raster;

use self::geo::Pt;
use self::raster::{Shape,Target,Source,Layout};
use std::{slice, panic::catch_unwind};

#[no_mangle]
pub extern "C" fn ssm_rear_abi() -> i32 { 1 }

fn valid(x: f64) -> bool { x.abs() <= 1e7 }
fn status(f: impl FnOnce() -> Option<()> + std::panic::UnwindSafe) -> i32 {
    if let Ok(Some(())) = catch_unwind(f) {1} else {0}
}

unsafe fn polygon(points: *const [f32;2], n: i32) -> Option<Vec<Pt>> {
    if points.is_null() || !(3..=1_000_000).contains(&n) { return None; }
    slice::from_raw_parts(points,n as usize).iter().map(|&[x,y]| {
        if x.abs() <= 10000. && y.abs() <= 10000. {
            Some(Pt(x as f64,y as f64))
        } else { None }
    }).collect()
}

/// # Safety
/// `points` references n PointF values, out references one writable RectangleF.
#[no_mangle]
pub unsafe extern "C" fn ssm_rear_fit(points: *const [f32;2], n: i32, aspect: f64,
    degrees: f64, clearance: f64, out: *mut [f32;4]) -> i32 {
    status(|| {
        if out.is_null() || !(1e-7..=1e7).contains(&aspect) || !valid(degrees) || !valid(clearance) {
            return None;
        }
        let points = polygon(points,n)?;
        let (center,size) = geo::fit(&points,aspect,degrees,clearance);
        let origin = center-size*0.5;
        out.write([origin.0 as f32,origin.1 as f32,size.0 as f32,size.1 as f32]);
        Some(())
    })
}

/// # Safety
/// `points` references n PointF values, out references four writable PointF values.
#[no_mangle]
pub unsafe extern "C" fn ssm_rear_cuts(points: *const [f32;2], n: i32, base: f64,
    degrees: f64, dx: f64, dy: f64, overrun: f64, out: *mut [[f32;2];4]) -> i32 {
    status(|| {
        if out.is_null() || ![base,degrees,dx,dy,overrun].into_iter().all(valid) { return None; }
        let points = polygon(points,n)?;
        let lines = geo::cuts(&points,base,degrees,Pt(dx,dy),overrun)?;
        out.write(lines.map(|Pt(x,y)| [x as f32,y as f32]));
        Some(())
    })
}

/// # Safety
/// `a` and `b` reference na and nb contiguous PointF values, respectively.
#[no_mangle]
pub unsafe extern "C" fn ssm_rear_spaced(a: *const [f32;2], na: i32,
    b: *const [f32;2], nb: i32, gap: f64) -> i32 {
    catch_unwind(|| {
        if !valid(gap) || gap<0. { return None; }
        let p = polygon(a,na)?;
        let q = polygon(b,nb)?;
        Some(geo::spaced(&p,&q,gap) as i32)
    }).ok().flatten().unwrap_or(-1)
}

#[repr(C)]
#[derive(Clone,Copy)]
pub struct Surface { pixels: *mut u8, width: i32, height: i32, stride: i32 }

impl Surface {
    unsafe fn checked(self) -> Option<(Shape,*mut u8,usize)> {
        if self.pixels.is_null() || !(1..=65536).contains(&self.width) ||
            !(1..=65536).contains(&self.height) { return None; }
        let stride = self.stride.unsigned_abs() as usize;
        let (w,h) = (self.width as usize,self.height as usize);
        if stride < 4*w || stride*h > 1_073_741_824 { return None; }
        let reversed = self.stride<0;
        let first = if reversed { self.pixels.sub(stride*(h-1)) } else { self.pixels };
        Some((Shape{w,h,stride,reversed},first,stride*(h-1)+4*w))
    }
}

unsafe fn with_buffers(dst: *const Surface, src: *const Surface,
    f: impl FnOnce(&mut Target,&Source) -> bool) -> Option<()> {
    let (d,dp,dlen) = dst.as_ref()?.checked()?;
    let (s,sp,slen) = src.as_ref()?.checked()?;
    if (dp as usize) < (sp as usize).checked_add(slen)? &&
        (sp as usize) < (dp as usize).checked_add(dlen)? { return None; }
    let mut target = Target{shape:d,bytes:slice::from_raw_parts_mut(dp,dlen)};
    let image = Source{shape:s,bytes:slice::from_raw_parts(sp,slen)};
    f(&mut target,&image).then_some(())
}

/// # Safety
/// Both descriptors reference distinct locked Format32bppPArgb bitmaps.
/// The destination is writable, source readable. `points` and `rect` are
/// pointers to n PointF values and one RectangleF, in sheet inches.
#[no_mangle]
pub unsafe extern "C" fn ssm_rear_draw(dst: *const Surface, src: *const Surface,
    points: *const [f32;2], n: i32, rect: *const [f32;4], degrees: f64, tile: i32,
    dpi: f64, clearance: f64) -> i32 {
    status(|| {
        if !(dpi > 0. && dpi <= 9600.) || !valid(degrees) || !valid(clearance) { return None; }
        let [x,y,w,h] = rect.as_ref()?.map(f64::from);
        if ![x,y,w,h].into_iter().all(valid) || w<=0. || h<=0. { return None; }
        let polygon = polygon(points,n)?.into_iter().map(|p|p*dpi).collect::<Vec<_>>();
        let size = Pt(w,h)*dpi;
        let center = Pt(x,y)*dpi + size*0.5;
        let layout = Layout{center,size,axis:Pt::angle(degrees),clearance:clearance*dpi};
        with_buffers(dst,src,|target,image| {
            if tile != 0 { raster::draw::<true>(target,image,&polygon,layout); }
            else { raster::draw::<false>(target,image,&polygon,layout); }
            true
        })
    })
}

/// # Safety
/// The buffers satisfy the same non-overlapping bitmap contract as draw.
/// The destination dimensions must be half the source dimensions, rounded up.
#[no_mangle]
pub unsafe extern "C" fn ssm_rear_reduce(dst: *const Surface, src: *const Surface) -> i32 {
    status(|| with_buffers(dst,src,raster::reduce))
}
