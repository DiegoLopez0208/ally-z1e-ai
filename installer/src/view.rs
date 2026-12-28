//! Everything the window draws, in 96 DPI units scaled to the screen.

use windows::core::{w, PCWSTR};
use windows::Win32::Foundation::*;
use windows::Win32::Graphics::Gdi::*;

use crate::scene::{mix, pack, rgb, Scene, CENTRE};

pub const WIDTH: f32 = 880.0;
pub const HEIGHT: f32 = 500.0;
pub const ACCEPT: Area = Area(48.0, 402.0, 188.0, 56.0);
pub const CLOSE: Area = Area(248.0, 402.0, 136.0, 56.0);

const TEXT: u32 = 0xF3F5F9;
const MUTED: u32 = 0xC9D0DE;
const ACCENT: u32 = 0x86B0FF;
const ON_ACCENT: u32 = 0x0B1020;

/// x, y, width, height.
#[derive(Clone, Copy)]
pub struct Area(pub f32, pub f32, pub f32, pub f32);

impl Area {
    pub fn contains(&self, (x, y): (f32, f32)) -> bool {
        x >= self.0 && x < self.0 + self.2 && y >= self.1 && y < self.1 + self.3
    }
}

#[derive(Clone, Copy, PartialEq, Debug)]
pub enum State { Ready, Installing, Done, Failed }

impl State {
    pub fn parse(name: &str) -> Self {
        [State::Ready, State::Installing, State::Done, State::Failed].into_iter()
            .find(|s| format!("{s:?}").eq_ignore_ascii_case(name)).expect("unknown state")
    }

    /// Where the picture changes from large pixels to sharp: all sharp once installed.
    pub fn split(self, tick: u32) -> f32 {
        match self {
            State::Ready => CENTRE,
            // Velopack reports no progress in silent mode: sweep back and forth, not a made-up percentage.
            State::Installing => CENTRE + 210.0 * (tick as f32 * 0.035).sin(),
            State::Done => -30.0,
            State::Failed => WIDTH + 30.0,
        }
    }
}

/// What changes from one frame to the next.
pub struct Frame<'a> {
    pub state: State,
    pub error: &'a str,
    pub split: f32,
    pub pointer: (f32, f32),
}

pub struct View {
    pub scale: f32,
    width: usize,
    height: usize,
    scene: Scene,
    dc: HDC,
    bitmap: HBITMAP,
    pixels: *mut u32,
    title: HFONT,
    body: HFONT,
    strong: HFONT,
}

fn color(rgb: u32) -> COLORREF {
    COLORREF((rgb & 0xFF) << 16 | rgb & 0xFF00 | rgb >> 16)
}

fn header(width: usize, height: usize) -> BITMAPINFOHEADER {
    BITMAPINFOHEADER { biSize: 40, biWidth: width as i32, biHeight: -(height as i32), biPlanes: 1, biBitCount: 32, ..Default::default() }
}

impl View {
    pub fn new(scale: f32) -> Self {
        unsafe {
            for font in [
                include_bytes!("../../assets/fonts/SofiaSans-Regular.ttf").as_slice(),
                include_bytes!("../../assets/fonts/SofiaSans-Bold.ttf"),
                include_bytes!("../../assets/fonts/SofiaSansExtraCondensed-ExtraBold.ttf"),
            ] {
                let added = 0;
                AddFontMemResourceEx(font.as_ptr().cast(), font.len() as u32, None, &added);
            }
            let font = |name: PCWSTR, size: f32, weight: i32| CreateFontW(
                -(size * scale) as i32, 0, 0, 0, weight, 0, 0, 0, DEFAULT_CHARSET.0 as u32, OUT_TT_PRECIS.0 as u32,
                CLIP_DEFAULT_PRECIS.0 as u32, ANTIALIASED_QUALITY.0 as u32, 0, name);
            let (width, height) = ((WIDTH * scale) as usize, (HEIGHT * scale) as usize);
            let info = BITMAPINFO { bmiHeader: header(width, height), ..Default::default() };
            let mut pixels = std::ptr::null_mut();
            let dc = CreateCompatibleDC(None);
            let bitmap = CreateDIBSection(dc, &info, DIB_RGB_COLORS, &mut pixels, None, 0).unwrap();
            SelectObject(dc, bitmap);
            SetBkMode(dc, TRANSPARENT);
            Self {
                scale, width, height, dc, bitmap,
                scene: Scene::new(width, height, scale),
                pixels: pixels.cast(),
                title: font(w!("Sofia Sans Extra Condensed ExtraBold"), 104.0, 800),
                body: font(w!("Sofia Sans"), 19.0, 400),
                strong: font(w!("Sofia Sans"), 20.0, 700),
            }
        }
    }

    /// The frame being drawn. GDI may still have text pending on it.
    #[allow(clippy::mut_from_ref)]
    unsafe fn canvas(&self) -> &mut [u32] {
        let _ = GdiFlush();
        std::slice::from_raw_parts_mut(self.pixels, self.width * self.height)
    }

    unsafe fn background(&self, split: f32) {
        let canvas = self.canvas();
        let at = ((split * self.scale).round() as i32).clamp(0, self.width as i32) as usize;
        for y in 0..self.height {
            let row = y * self.width;
            canvas[row..row + at].copy_from_slice(&self.scene.blocks[row..row + at]);
            canvas[row + at..row + self.width].copy_from_slice(&self.scene.sharp[row + at..row + self.width]);
        }
        // The line that does the work, with a soft glow.
        let reach = 26.0;
        let from = ((split - reach) * self.scale).max(0.0) as usize;
        let to = (((split + reach) * self.scale).max(0.0) as usize).min(self.width);
        for x in from..to {
            let away = ((x as f32 + 0.5) / self.scale - split).abs();
            let light = if away < 1.0 { 0.95 } else { 0.4 * (1.0 - away / reach).max(0.0).powi(2) };
            for y in 0..self.height {
                let p = &mut canvas[y * self.width + x];
                *p = pack(mix(rgb(*p), rgb(0xE6EEFF), light));
            }
        }
    }

    unsafe fn rounded(&self, a: Area, radius: f32, fill: u32, opacity: f32) {
        let canvas = self.canvas();
        let s = self.scale;
        let (half_w, half_h) = (a.2 / 2.0, a.3 / 2.0);
        for y in (a.1 * s) as usize..(((a.1 + a.3) * s).ceil() as usize).min(self.height) {
            for x in (a.0 * s) as usize..(((a.0 + a.2) * s).ceil() as usize).min(self.width) {
                let dx = (((x as f32 + 0.5) / s - a.0 - half_w).abs() - half_w + radius).max(0.0);
                let dy = (((y as f32 + 0.5) / s - a.1 - half_h).abs() - half_h + radius).max(0.0);
                let inside = ((radius - dx.hypot(dy)) * s + 0.5).clamp(0.0, 1.0);
                let p = &mut canvas[y * self.width + x];
                *p = pack(mix(rgb(*p), rgb(fill), inside * opacity));
            }
        }
    }

    unsafe fn text(&self, text: &str, a: Area, font: HFONT, rgb: u32, format: DRAW_TEXT_FORMAT) {
        let s = |v: f32| (v * self.scale).round() as i32;
        let mut r = RECT { left: s(a.0), top: s(a.1), right: s(a.0 + a.2), bottom: s(a.1 + a.3) };
        SelectObject(self.dc, font);
        SetTextColor(self.dc, color(rgb));
        let mut utf16: Vec<u16> = text.encode_utf16().collect();
        DrawTextW(self.dc, &mut utf16, &mut r, format | DT_NOPREFIX);
    }

    /// `pad` is the gamepad button that does the same.
    unsafe fn button(&self, a: Area, pad: &str, label: &str, main: bool, hover: bool) {
        let (back, opacity, front, on_badge) = if main {
            (if hover { 0xA9C7FF } else { ACCENT }, 1.0, ON_ACCENT, ACCENT)
        } else {
            (0xFFFFFF, if hover { 0.26 } else { 0.15 }, TEXT, ON_ACCENT)
        };
        self.rounded(a, 14.0, back, opacity);
        let badge = Area(a.0 + 14.0, a.1 + 14.0, 28.0, 28.0);
        self.rounded(badge, 14.0, front, 1.0);
        self.text(pad, badge, self.strong, on_badge, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
        self.text(label, Area(a.0 + 54.0, a.1, a.2 - 62.0, a.3), self.strong, front, DT_VCENTER | DT_SINGLELINE);
    }

    unsafe fn draw(&self, frame: &Frame) {
        self.background(frame.split);
        let (title, message) = match frame.state {
            State::Ready => ("Ally Z1E AI", "Play, tune and measure your games."),
            State::Installing => ("Installing", "This takes under a minute."),
            State::Done if !frame.error.is_empty() => ("Installed", frame.error),
            State::Done => ("Installed", "Open it now, or later from the Start menu."),
            State::Failed => ("Not installed", frame.error),
        };
        self.text(title, Area(46.0, 208.0, 480.0, 112.0), self.title, TEXT, DT_BOTTOM | DT_SINGLELINE);
        self.text(message, Area(48.0, 324.0, 380.0, 72.0), self.body, MUTED, DT_WORDBREAK);
        if frame.state == State::Installing { return; }
        let label = match frame.state { State::Ready => "Install", State::Done => "Open", _ => "Try again" };
        self.button(ACCEPT, "A", label, true, ACCEPT.contains(frame.pointer));
        self.button(CLOSE, "B", "Close", false, CLOSE.contains(frame.pointer));
    }

    pub unsafe fn paint(&self, dc: HDC, frame: &Frame) {
        self.draw(frame);
        let _ = BitBlt(dc, 0, 0, self.width as i32, self.height as i32, self.dc, 0, 0, SRCCOPY);
    }

    pub fn render_to_file(&self, state: State, path: &str) -> std::io::Result<()> {
        unsafe {
            let error = if state == State::Failed { "The download is incomplete. Download the installer again." } else { "" };
            self.draw(&Frame { state, error, split: state.split(20), pointer: (-1.0, -1.0) });
            let header = header(self.width, self.height);
            let canvas = self.canvas();
            let mut file = b"BM".to_vec();
            file.extend((54 + canvas.len() as u32 * 4).to_le_bytes());
            file.extend([0; 4]);
            file.extend(54u32.to_le_bytes());
            file.extend(std::slice::from_raw_parts((&header as *const BITMAPINFOHEADER).cast::<u8>(), 40));
            // GDI leaves the unused fourth byte at zero, which viewers take for transparent.
            file.extend(canvas.iter().flat_map(|p| (p | 0xFF00_0000).to_le_bytes()));
            std::fs::write(path, file)
        }
    }
}

impl Drop for View {
    fn drop(&mut self) {
        unsafe {
            let _ = DeleteDC(self.dc);
            let _ = DeleteObject(self.bitmap);
        }
    }
}
