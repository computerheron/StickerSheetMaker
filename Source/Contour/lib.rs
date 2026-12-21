//! Sheet Maker contour kernels. All borrowed input and output arrays belong
//! to the calling Python worker. Scoped searches join before it resumes.
use std::thread;

mod raster;
mod smooth;
mod fit;
mod level;
mod contact;

#[no_mangle]
pub extern "C" fn ssm_contour_abi() -> u32 { 1 }

fn threads(jobs: usize) -> usize {
    thread::available_parallelism().map_or(1, |n| n.get()).min(8).min(jobs).max(1)
}
