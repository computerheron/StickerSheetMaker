//! Periodic filters for the equal-arclength samples of a closed cut.
use std::{panic::catch_unwind, slice};

type Point = [f64;2];

/// # Safety
/// points and out are disjoint n-by-2 arrays of doubles, owned by the worker.
#[no_mangle]
pub unsafe extern "C" fn ssm_soften(points: *const Point, n: usize,
                                    rounds: usize, out: *mut Point) -> i32 {
    if points.is_null() || out.is_null() || !(3..=1_000_000).contains(&n)
        || !(1..=10).contains(&rounds) { return 0; }
    catch_unwind(|| {
        let input = slice::from_raw_parts(points,n);
        let output = slice::from_raw_parts_mut(out,n);
        let mut previous = input.to_vec();
        for k in 0..rounds {
            for (i,p) in output.iter_mut().enumerate() {
                let a = previous[if i==0 { n-1 } else { i-1 }];
                let b = previous[i];
                let c = previous[if i==n-1 { 0 } else { i+1 }];
                for j in 0..2 { p[j] = (a[j]+b[j]*2.+c[j])*0.25; }
            }
            if k+1<rounds { previous.copy_from_slice(output); }
        }
        1
    }).unwrap_or(0)
}

/// # Safety
/// points and out are disjoint n-by-2 arrays, kernel contains m normalized
/// f64 weights. The wrap is over the original contour, including the last
/// to first segment. The same displacement limit protects narrow bridges.
#[no_mangle]
pub unsafe extern "C" fn ssm_smooth(points: *const Point, n: usize, kernel: *const f64,
                                    m: usize, limit: f64, out: *mut Point) -> i32 {
    if points.is_null() || out.is_null() || kernel.is_null() || !(3..=1_000_000).contains(&n)
        || m==0 || m%2==0 || m>n || !limit.is_finite() || limit<=0. { return 0; }
    catch_unwind(|| {
        let p = slice::from_raw_parts(points,n);
        let weights = slice::from_raw_parts(kernel,m);
        let dst = slice::from_raw_parts_mut(out,n);
        let mut wrapped = Vec::with_capacity(n+m-1);
        wrapped.extend_from_slice(&p[n-m/2..]);
        wrapped.extend_from_slice(p);
        wrapped.extend_from_slice(&p[..m/2]);
        for (i,window) in wrapped.windows(m).enumerate() {
            let (mut x,mut y) = (0.,0.);
            for (&[a,b],&w) in window.iter().zip(weights.iter().rev()) {
                x+=a*w;
                y+=b*w;
            }
            let (dx,dy) = (x-p[i][0],y-p[i][1]);
            let ratio = dx.hypot(dy)/limit;
            let d = (1.+ratio*ratio).sqrt();
            dst[i] = [p[i][0]+dx/d,p[i][1]+dy/d];
        }
        1
    }).unwrap_or(0)
}
