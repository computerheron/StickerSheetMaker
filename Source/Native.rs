//! Windows x64 worker and editor kernels. Keep each ABI versioned separately
//! while sharing the Rust runtime in a single library.
#[path = "Packing/lib.rs"]
mod packing;
#[path = "Contour/lib.rs"]
mod contour;
#[path = "Rear/lib.rs"]
mod rear;
#[path = "Edge.rs"]
mod edge;
