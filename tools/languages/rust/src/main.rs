use std::{hint::black_box, time::Instant};

/// BGRA8 to planar RGB f32.
#[inline(never)]
fn planar(src: &[u8], dst: &mut [f32], n: usize) {
    for i in 0..n {
        dst[i] = src[i * 4 + 2] as f32 / 255.0;
        dst[n + i] = src[i * 4 + 1] as f32 / 255.0;
        dst[2 * n + i] = src[i * 4] as f32 / 255.0;
    }
}

/// Sum of absolute differences between two frames.
#[inline(never)]
fn sad(a: &[u8], b: &[u8]) -> u64 {
    let mut t = 0u64;
    for i in 0..a.len() {
        let (x, y) = (a[i] as u64, b[i] as u64);
        t += if x > y { x - y } else { y - x };
    }
    t
}

/// One 3x3 convolution with ReLU, one channel in and one out: the inner step of the upscaler network.
#[inline(never)]
fn conv(src: &[f32], dst: &mut [f32], k: &[f32], w: usize, h: usize) {
    for y in 1..h - 1 {
        let (a, b, c) = ((y - 1) * w, y * w, (y + 1) * w);
        for x in 1..w - 1 {
            let s = src[a + x - 1] * k[0] + src[a + x] * k[1] + src[a + x + 1] * k[2]
                + src[b + x - 1] * k[3] + src[b + x] * k[4] + src[b + x + 1] * k[5]
                + src[c + x - 1] * k[6] + src[c + x] * k[7] + src[c + x + 1] * k[8];
            dst[b + x] = if s > 0.0 { s } else { 0.0 };
        }
    }
}

/// Same three kernels written so the compiler can prove every index is in range: one slice per row.
mod slices {
    #[inline(never)]
    pub fn planar(src: &[u8], dst: &mut [f32], n: usize) {
        let (r, rest) = dst.split_at_mut(n);
        let (g, b) = rest.split_at_mut(n);
        for (((p, r), g), b) in src.chunks_exact(4).zip(r).zip(g).zip(b) {
            *r = p[2] as f32 / 255.0;
            *g = p[1] as f32 / 255.0;
            *b = p[0] as f32 / 255.0;
        }
    }

    #[inline(never)]
    pub fn sad(a: &[u8], b: &[u8]) -> u64 {
        a.iter().zip(b).map(|(&x, &y)| x.abs_diff(y) as u64).sum()
    }

    #[inline(never)]
    pub fn conv(src: &[f32], dst: &mut [f32], k: &[f32], w: usize, h: usize) {
        let k: &[f32; 9] = k.try_into().unwrap();
        for y in 1..h - 1 {
            let (a, b, c) = (&src[(y - 1) * w..][..w], &src[y * w..][..w], &src[(y + 1) * w..][..w]);
            let out = &mut dst[y * w..][..w];
            for x in 1..w - 1 {
                let s = a[x - 1] * k[0] + a[x] * k[1] + a[x + 1] * k[2]
                    + b[x - 1] * k[3] + b[x] * k[4] + b[x + 1] * k[5]
                    + c[x - 1] * k[6] + c[x] * k[7] + c[x + 1] * k[8];
                out[x] = if s > 0.0 { s } else { 0.0 };
            }
        }
    }
}

type Planar = fn(&[u8], &mut [f32], usize);
type Sad = fn(&[u8], &[u8]) -> u64;
type Conv = fn(&[f32], &mut [f32], &[f32], usize, usize);

/// `kern` runs the direct translation of the Blood code; `kern slices` runs the idiomatic version.
fn main() {
    let (planar, sad, conv): (Planar, Sad, Conv) = if std::env::args().nth(1).as_deref() == Some("slices") {
        (slices::planar, slices::sad, slices::conv)
    } else {
        (planar, sad, conv)
    };
    let (w, h) = (384usize, 224usize);
    let n = w * h;
    let a: Vec<u8> = (0..n * 4).map(|i| (i * 31 % 251) as u8).collect();
    let b: Vec<u8> = (0..n * 4).map(|i| (i * 17 % 241) as u8).collect();
    let (mut d, mut e) = (vec![0f32; n * 3], vec![0f32; n]);
    let k: Vec<f32> = (0..9).map(|i| (i + 1) as f32 / 45.0).collect();
    let (mut best, mut s) = ([u128::MAX; 3], 0);
    for _ in 0..1000 {
        let t0 = Instant::now();
        planar(black_box(&a), black_box(&mut d), n);
        let t1 = Instant::now();
        s = black_box(sad(black_box(&a), black_box(&b)));
        let t2 = Instant::now();
        conv(black_box(&d), black_box(&mut e), black_box(&k), w, h);
        let t3 = Instant::now();
        for (m, t) in best.iter_mut().zip([t1 - t0, t2 - t1, t3 - t2]) {
            *m = (*m).min(t.as_nanos());
        }
    }
    println!("{} {} {} {s} {} {}", best[0], best[1], best[2], (d[1000] * 1e6) as u64, (e[5000] * 1e6) as u64);
}
