//! The picture behind the window: the app's A over mountains at dusk, sharp and in large pixels.
//! It is computed here, so the installer carries no image files.

use crate::view::{HEIGHT, WIDTH};

/// Centre line of the A, where the icon changes from pixels to sharp.
pub const CENTRE: f32 = 640.0;
const TOP: f32 = 78.0;
const CELL: f32 = 36.0;
/// Side of the large pixels.
const BLOCK: f32 = 18.0;

type Rgb = [f32; 3];

pub fn rgb(hex: u32) -> Rgb {
    [(hex >> 16 & 0xFF) as f32, (hex >> 8 & 0xFF) as f32, (hex & 0xFF) as f32]
}

pub fn mix(a: Rgb, b: Rgb, t: f32) -> Rgb {
    let t = t.clamp(0.0, 1.0);
    std::array::from_fn(|i| a[i] + (b[i] - a[i]) * t)
}

pub fn pack(c: Rgb) -> u32 {
    let byte = |v: f32| v.round().clamp(0.0, 255.0) as u32;
    byte(c[0]) << 16 | byte(c[1]) << 8 | byte(c[2])
}

fn smooth(from: f32, to: f32, v: f32) -> f32 {
    let t = ((v - from) / (to - from)).clamp(0.0, 1.0);
    t * t * (3.0 - 2.0 * t)
}

/// Repeatable value from 0 to 1.
fn hash(n: i32, seed: i32) -> f32 {
    let mut h = (n.wrapping_mul(374_761_393) ^ seed.wrapping_mul(668_265_263)) as u32;
    h = (h ^ h >> 13).wrapping_mul(1_274_126_177);
    ((h ^ h >> 16) & 0xFFFF) as f32 / 65535.0
}

struct Ridge { base: f32, height: f32, width: f32, seed: i32, colour: u32 }

/// From far to near.
const RIDGES: [Ridge; 4] = [
    Ridge { base: 322.0, height: 96.0, width: 150.0, seed: 3, colour: 0x7583BD },
    Ridge { base: 358.0, height: 92.0, width: 120.0, seed: 11, colour: 0x46548F },
    Ridge { base: 372.0, height: 76.0, width: 170.0, seed: 23, colour: 0x232C57 },
    Ridge { base: 468.0, height: 66.0, width: 130.0, seed: 37, colour: 0x0D1124 },
];
/// The A stands behind this many of the nearest ridges.
const IN_FRONT: usize = 2;

impl Ridge {
    /// Straight slopes between random points, with smaller ones on top.
    fn top(&self, x: f32) -> f32 {
        let (mut sum, mut size, mut width) = (0.0, 1.0, self.width);
        for octave in 0..5 {
            let at = x / width + 50.0;
            let i = at.floor() as i32;
            let (a, b) = (hash(i, self.seed + octave), hash(i + 1, self.seed + octave));
            sum += (a + (b - a) * at.fract()) * size;
            size *= 0.46;
            width *= 0.45;
        }
        self.base - self.height * (sum / 1.8 - 0.25)
    }
}

/// Distance to the edge of the A, positive inside. Same shape as tools/icon/icon.py.
fn letter(x: f32, y: f32) -> f32 {
    let (x, y) = ((x - CENTRE).abs() / CELL, (y - TOP) / CELL);
    let outside = (1.0 + y * 0.5 - x).min(y).min(8.0 - y);
    let feet = (y - 6.0).min(2.15 + (y - 6.0) * 0.375 - x);
    let hole = (5.0 - y).min((y - 2.2) * 0.5 - x);
    outside.min(-feet).min(-hole) * CELL
}

fn sky(x: f32, y: f32) -> Rgb {
    let stops = [(0.0, 0x0C1230), (130.0, 0x232F6E), (235.0, 0x6470B4), (300.0, 0xD79AA8), (345.0, 0xFFC79A)];
    let mut c = rgb(stops[0].1);
    for pair in stops.windows(2) {
        c = mix(c, rgb(pair[1].1), (y - pair[0].0) / (pair[1].0 - pair[0].0));
    }
    let far = ((x - CENTRE).powi(2) + ((y - 300.0) * 1.25).powi(2)).sqrt();
    mix(c, rgb(0xFFE3C2), 0.6 * (1.0 - far / 330.0).max(0.0).powi(2))
}

pub struct Scene {
    pub sharp: Vec<u32>,
    pub blocks: Vec<u32>,
}

impl Scene {
    pub fn new(width: usize, height: usize, scale: f32) -> Self {
        let tops: Vec<[f32; 4]> = (0..width)
            .map(|x| std::array::from_fn(|i| RIDGES[i].top((x as f32 + 0.5) / scale))).collect();
        let mut image = Vec::with_capacity(width * height);
        for py in 0..height {
            for (px, tops) in tops.iter().enumerate() {
                let (x, y) = ((px as f32 + 0.5) / scale, (py as f32 + 0.5) / scale);
                let mut c = sky(x, y);
                for (i, ridge) in RIDGES.iter().enumerate() {
                    if i == RIDGES.len() - IN_FRONT {
                        let inside = letter(x, y);
                        c = mix(c, rgb(0x86B0FF), 0.28 * (1.0 + inside / 30.0).clamp(0.0, 1.0).powi(2));
                        let face = mix(rgb(0xFFFFFF), rgb(0x86B0FF), (y - TOP) / (CELL * 8.0));
                        c = mix(c, face, inside * scale + 0.5);
                    }
                    // Haze gathers at the foot of each ridge.
                    let depth = y - tops[i];
                    let next = RIDGES.get(i + 1).map_or(0x090C18, |r| r.colour);
                    let ground = mix(rgb(ridge.colour), mix(rgb(next), rgb(0xB9A6C8), 0.22), depth / 150.0);
                    c = mix(c, ground, depth * scale + 0.5);
                }
                // The text goes on the left and the buttons at the bottom.
                let shade = 0.8 * (1.0 - smooth(120.0, 560.0, x)) * smooth(60.0, 300.0, y);
                image.push(mix(c, rgb(0x0A0D18), shade));
            }
        }
        Self { blocks: blocks(&image, width, height, scale), sharp: image.into_iter().map(pack).collect() }
    }
}

/// Averages squares, lined up with the centre of the A.
fn blocks(image: &[Rgb], width: usize, height: usize, scale: f32) -> Vec<u32> {
    let columns = |x: usize| (((x as f32 + 0.5) / scale - CENTRE) / BLOCK).floor() as i32 + (CENTRE / BLOCK).ceil() as i32;
    let rows = |y: usize| ((y as f32 + 0.5) / scale / BLOCK) as usize;
    let across = (WIDTH / BLOCK) as usize + 3;
    let mut sums = vec![([0.0f32; 3], 0.0f32); across * ((HEIGHT / BLOCK) as usize + 2)];
    let cell: Vec<usize> = (0..width).map(|x| columns(x) as usize).collect();
    for (i, c) in image.iter().enumerate() {
        let sum = &mut sums[rows(i / width) * across + cell[i % width]];
        for (total, v) in sum.0.iter_mut().zip(c) { *total += v }
        sum.1 += 1.0;
    }
    (0..width * height).map(|i| {
        let (total, count) = sums[rows(i / width) * across + cell[i % width]];
        pack(total.map(|v| v / count))
    }).collect()
}
