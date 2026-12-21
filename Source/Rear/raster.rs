//! Premultiplied BGRA compositing. Source and destination are locked by
//! the C# caller. All scoped workers are joined before the bitmap unlocks.
use super::{geo::{Pt,bounds},mask};
use std::thread;

#[derive(Clone,Copy)]
pub struct Shape {
    pub w: usize, pub h: usize, pub stride: usize, pub reversed: bool,
}

pub struct Source<'a> { pub shape: Shape, pub bytes: &'a [u8] }
pub struct Target<'a> { pub shape: Shape, pub bytes: &'a mut [u8] }

impl Shape {
    fn raw_row(self, y: usize) -> usize { if self.reversed {self.h-1-y} else {y} }
}

impl Source<'_> {
    #[inline]
    fn row(&self, y: usize) -> &[u8] {
        let start = self.shape.raw_row(y)*self.shape.stride;
        &self.bytes[start..start+self.shape.w*4]
    }
}

impl Target<'_> {
    fn paint<F: Fn(usize,&mut [u8])+Sync>(&mut self, left: usize, top: usize, right: usize, bottom: usize, f: F) {
        let shape = self.shape;
        let w = right-left;
        let h = bottom-top;
        let workers = (w*h/180_000).clamp(1,8);
        let start = if shape.reversed {shape.h-bottom} else {top};
        let len = (h-1)*shape.stride + 4*shape.w;
        let slice = &mut self.bytes[start*shape.stride..][..len];
        let paint = |base: usize, rows: &mut [u8]| {
            for (dy,row) in rows.chunks_mut(shape.stride).enumerate() {
                f(shape.raw_row(start+base+dy), &mut row[4*left..4*right]);
            }
        };
        if workers == 1 {
            paint(0,slice);
        } else {
            let per = h.div_ceil(workers);
            thread::scope(|scope| {
                let mut chunks = slice.chunks_mut(per*shape.stride);
                let first = chunks.next().unwrap();
                for (i,rows) in chunks.enumerate() {
                    let task = &paint;
                    scope.spawn(move || task((i+1)*per,rows));
                }
                paint(0,first);
            });
        }
    }
}

// Four 8-bit premultiplied components in four 16-bit lanes (B,R,G,A).
const LANE: u64 = 0x00ff00ff00ff00ff;
const HALF: u64 = 0x0080008000800080;

#[inline(always)]
fn unpack(bytes: &[u8]) -> u64 {
    let raw = u32::from_le_bytes(bytes[..4].try_into().unwrap()) as u64;
    (raw & 0x00ff00ff) | ((raw & 0xff00ff00)<<24)
}

#[inline(always)]
fn pack(bytes: &mut [u8], p: u64) {
    let raw = ((p & 0x00ff00ff) | ((p>>24)&0xff00ff00)) as u32;
    bytes[..4].copy_from_slice(&raw.to_le_bytes());
}

#[inline(always)]
fn mix(a: u64, b: u64, t: u64) -> u64 { ((a*(256-t) + b*t + HALF)>>8) & LANE }

#[inline(always)]
fn opacity(p: u64, fraction: u64) -> u64 {
    let value = p*fraction+HALF;
    ((value+((value>>8)&LANE))>>8)&LANE
}

#[inline]
fn coordinate<const TILE: bool>(uv: f64, size: usize) -> (usize,usize,u64) {
    let t = if TILE { (uv-uv.floor())*size as f64 - 0.5 }
            else { (uv*size as f64 - 0.5).clamp(0.,(size-1) as f64) };
    let whole = t.floor();
    let left = if whole < 0. {size-1} else {whole as usize};
    let right = if left+1 == size {if TILE {0} else {left}} else {left+1};
    (left,right, ((t-whole)*256.+0.5) as u64)
}

impl Source<'_> {
    #[inline]
    fn sample<const TILE: bool>(&self, uv: Pt) -> u64 {
        let (x0,x1,fx) = coordinate::<TILE>(uv.0,self.shape.w);
        let (y0,y1,fy) = coordinate::<TILE>(uv.1,self.shape.h);
        let interp = |row: &[u8]| mix(unpack(&row[4*x0..]), unpack(&row[4*x1..]), fx);
        mix(interp(self.row(y0)),interp(self.row(y1)),fy)
    }
}

pub struct Layout {
    pub center: Pt, pub size: Pt, pub axis: Pt, pub clearance: f64,
}

pub fn draw<const TILE: bool>(dst: &mut Target, src: &Source, polygon: &[Pt], layout: Layout) {
    let Layout {center, size, axis, clearance} = layout;
    let half = size*0.5;
    let (lo,hi) = if TILE {
        let (p,q) = bounds(polygon);
        let bleed = (-clearance).max(0.);
        (p-Pt(bleed,bleed),q+Pt(bleed,bleed))
    } else {
        let (cos,sin) = (axis.0.abs(),axis.1.abs());
        let extent = Pt(half.0*cos+half.1*sin,half.0*sin+half.1*cos);
        (center-extent,center+extent)
    };
    let left = lo.0.floor() as usize;
    let top = lo.1.floor() as usize;
    let right = (hi.0.ceil() as usize).min(dst.shape.w);
    let bottom = (hi.1.ceil() as usize).min(dst.shape.h);
    if left>=right || top>=bottom { return; }
    let width = right-left;
    let mask = if TILE {
        let local: Vec<_> = polygon.iter().map(|&p| p-Pt(left as f64,top as f64)).collect();
        mask::mask(width,bottom-top,&local,clearance)
    } else { Vec::new() };
    let inv = Pt(1./size.0,1./size.1);
    dst.paint(left,top,right,bottom,|y,row| {
        let start = (Pt(left as f64+0.5,y as f64+0.5)-center).local(axis);
        let mask_x = (y-top)*width;
        for (i,pixel) in row.chunks_exact_mut(4).enumerate() {
            let p = start + Pt(axis.0,-axis.1)*(i as f64);
            let coverage = if TILE {
                mask[mask_x+i] as u64
            } else {
                // A one-pixel transition on rotated rectangle edges.
                let x = (half.0+0.5-p.0.abs()).clamp(0.,size.0.min(1.));
                let y = (half.1+0.5-p.1.abs()).clamp(0.,size.1.min(1.));
                (255.*x*y+0.5) as u64
            };
            if coverage == 0 { continue; }
            let uv = Pt(p.0*inv.0+0.5,p.1*inv.1+0.5);
            let mut color = src.sample::<TILE>(uv);
            if coverage < 255 { color = opacity(color,coverage); }
            let alpha = color>>48;
            if alpha == 0 { continue; }
            if alpha < 255 { color += opacity(unpack(pixel),255-alpha); }
            pack(pixel,color);
        }
    });
}

// Exact box filter to ceil(n/2) pixels. For odd dimensions each new pixel
// covers up to three source columns or rows, preserving the logo's center.
struct Kernel { indices: [usize;3], weights: [u64;3] }
fn kernel(i: usize, n: usize) -> Kernel {
    if n%2 == 0 {
        Kernel{indices:[2*i,2*i+1,2*i+1], weights:[1,1,0]}
    } else {
        let m = n.div_ceil(2);
        Kernel{indices:[(2*i).saturating_sub(1),2*i,(2*i+1).min(n-1)],
            weights:[i as u64,m as u64,(m-i-1) as u64]}
    }
}

pub fn reduce(dst: &mut Target, src: &Source) -> bool {
    let Shape{w,h,..} = src.shape;
    if dst.shape.w != w.div_ceil(2) || dst.shape.h != h.div_ceil(2) { return false; }
    let sw = dst.shape.w;
    let sh = dst.shape.h;
    if w%2 == 0 && h%2 == 0 {
        dst.paint(0,0,sw,sh,|j,row| {
            let a = src.row(2*j);
            let b = src.row(2*j+1);
            for (i,pixel) in row.chunks_exact_mut(4).enumerate() {
                let x = 8*i;
                let col = unpack(&a[x..])+unpack(&a[x+4..])+unpack(&b[x..])+unpack(&b[x+4..]);
                pack(pixel,((col+0x0002000200020002)>>2)&LANE);
            }
        });
    } else {
        let horizontal: Vec<_> = (0..sw).map(|x| kernel(x,w)).collect();
        let den = (if w%2==0 {2} else {w}) as u64 * (if h%2==0 {2} else {h}) as u64;
        dst.paint(0,0,sw,sh,|j,row| {
            let ver = kernel(j,h);
            let rows = ver.indices.map(|y| src.row(y));
            for (hor,pixel) in horizontal.iter().zip(row.chunks_exact_mut(4)) {
                let mut channels = [den/2;4];
                for (line,wy) in rows.iter().zip(ver.weights) {
                    if wy == 0 { continue; }
                    for (&sx,wx) in hor.indices.iter().zip(hor.weights) {
                        if wx==0 { continue; }
                        for k in 0..4 { channels[k] += line[4*sx+k] as u64 *wx*wy; }
                    }
                }
                for k in 0..4 { pixel[k]=(channels[k]/den) as u8; }
            }
        });
    }
    true
}
