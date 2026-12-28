//! Everything the window draws, in 96 DPI units scaled to the screen.

use windows::core::{w, PCWSTR};
use windows::Win32::Foundation::*;
use windows::Win32::Graphics::Gdi::*;
use windows::Win32::System::LibraryLoader::GetModuleHandleW;
use windows::Win32::UI::WindowsAndMessaging::*;

pub const WIDTH: f32 = 760.0;
pub const HEIGHT: f32 = 400.0;
pub const ACCEPT: Area = Area(300.0, 296.0, 200.0, 56.0);
pub const CLOSE: Area = Area(516.0, 296.0, 130.0, 56.0);

const GROUND: u32 = 0x0F2B30;
const PANEL: u32 = 0x16373D;
const RAISED: u32 = 0x22515A;
const TEXT: u32 = 0xF2F5EC;
const MUTED: u32 = 0xA3C0BF;
const ACCENT: u32 = 0xFFB938;
const ON_ACCENT: u32 = 0x10292D;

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
}

pub struct View {
    pub scale: f32,
    title: HFONT,
    body: HFONT,
    strong: HFONT,
    icon: HICON,
}

fn color(rgb: u32) -> COLORREF {
    COLORREF((rgb & 0xFF) << 16 | rgb & 0xFF00 | rgb >> 16)
}

impl View {
    pub fn new(scale: f32) -> Self {
        unsafe {
            for font in [
                include_bytes!("../../assets/fonts/SofiaSans-Regular.ttf").as_slice(),
                include_bytes!("../../assets/fonts/SofiaSans-Bold.ttf"),
                include_bytes!("../../assets/fonts/SofiaSansExtraCondensed-ExtraBold.ttf"),
            ] {
                let mut added = 0;
                AddFontMemResourceEx(font.as_ptr().cast(), font.len() as u32, None, &mut added);
            }
            let font = |name: PCWSTR, size: f32, weight: i32| CreateFontW(
                -(size * scale) as i32, 0, 0, 0, weight, 0, 0, 0, DEFAULT_CHARSET.0 as u32, OUT_TT_PRECIS.0 as u32,
                CLIP_DEFAULT_PRECIS.0 as u32, ANTIALIASED_QUALITY.0 as u32, 0, name);
            let side = (168.0 * scale) as i32;
            let icon = LoadImageW(GetModuleHandleW(None).unwrap(), PCWSTR(1 as _), IMAGE_ICON, side, side, LR_DEFAULTCOLOR).unwrap();
            Self {
                scale,
                title: font(w!("Sofia Sans Extra Condensed ExtraBold"), 76.0, 800),
                body: font(w!("Sofia Sans"), 18.0, 400),
                strong: font(w!("Sofia Sans"), 19.0, 700),
                icon: HICON(icon.0),
            }
        }
    }

    fn rect(&self, a: Area) -> RECT {
        let s = |v: f32| (v * self.scale).round() as i32;
        RECT { left: s(a.0), top: s(a.1), right: s(a.0 + a.2), bottom: s(a.1 + a.3) }
    }

    unsafe fn fill(&self, dc: HDC, a: Area, rgb: u32) {
        let brush = CreateSolidBrush(color(rgb));
        FillRect(dc, &self.rect(a), brush);
        let _ = DeleteObject(brush);
    }

    unsafe fn text(&self, dc: HDC, text: &str, a: Area, font: HFONT, rgb: u32, format: DRAW_TEXT_FORMAT) {
        let old = SelectObject(dc, font);
        SetTextColor(dc, color(rgb));
        let mut utf16: Vec<u16> = text.encode_utf16().collect();
        DrawTextW(dc, &mut utf16, &mut self.rect(a), format | DT_NOPREFIX);
        SelectObject(dc, old);
    }

    unsafe fn button(&self, dc: HDC, a: Area, pad: &str, label: &str, back: u32, front: u32) {
        self.fill(dc, a, back);
        self.text(dc, pad, Area(a.0, a.1, 48.0, a.3), self.strong, front, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
        self.fill(dc, Area(a.0 + 48.0, a.1 + 14.0, 1.0, a.3 - 28.0), front);
        self.text(dc, label, Area(a.0 + 64.0, a.1, a.2 - 72.0, a.3), self.strong, front, DT_VCENTER | DT_SINGLELINE);
    }

    unsafe fn draw(&self, dc: HDC, state: State, error: &str, tick: u32) {
        SetBkMode(dc, TRANSPARENT);
        self.fill(dc, Area(0.0, 0.0, WIDTH, HEIGHT), GROUND);
        self.fill(dc, Area(0.0, 0.0, 252.0, HEIGHT), PANEL);
        let side = (168.0 * self.scale) as i32;
        let _ = DrawIconEx(dc, (42.0 * self.scale) as i32, (116.0 * self.scale) as i32, self.icon, side, side, 0, None, DI_NORMAL);

        self.text(dc, "Ally Z1E AI", Area(300.0, 52.0, 440.0, 86.0), self.title, TEXT, DT_SINGLELINE);
        let message = match state {
            State::Ready => "Play, tune and measure your games from one place.\nInstalls for your user, without administrator rights.\nUpdates itself.",
            State::Installing => "Installing. This takes under a minute.",
            State::Done => "Installed. It is also in the Start menu.",
            State::Failed => error,
        };
        self.text(dc, message, Area(300.0, 156.0, 420.0, 120.0), self.body, MUTED, DT_WORDBREAK);

        if state == State::Installing {
            let bar = Area(300.0, 316.0, 412.0, 10.0);
            self.fill(dc, bar, RAISED);
            // Velopack reports no progress in silent mode: show activity, not a made-up percentage.
            let x = (tick as f32 * 7.0) % (bar.2 + 120.0) - 120.0;
            let (from, to) = (x.max(0.0), (x + 120.0).min(bar.2));
            self.fill(dc, Area(bar.0 + from, bar.1, (to - from).max(0.0), bar.3), ACCENT);
            return;
        }
        let label = match state { State::Ready => "Install", State::Done => "Open", _ => "Try again" };
        self.button(dc, ACCEPT, "A", label, ACCENT, ON_ACCENT);
        self.button(dc, CLOSE, "B", "Close", RAISED, TEXT);
    }

    /// Draws to memory first so the progress bar does not flicker.
    pub unsafe fn paint(&self, dc: HDC, state: State, error: &str, tick: u32) {
        let r = self.rect(Area(0.0, 0.0, WIDTH, HEIGHT));
        let memory = CreateCompatibleDC(dc);
        let bitmap = CreateCompatibleBitmap(dc, r.right, r.bottom);
        let old = SelectObject(memory, bitmap);
        self.draw(memory, state, error, tick);
        let _ = BitBlt(dc, 0, 0, r.right, r.bottom, memory, 0, 0, SRCCOPY);
        SelectObject(memory, old);
        let _ = DeleteObject(bitmap);
        let _ = DeleteDC(memory);
    }

    pub fn render_to_file(&self, state: State, path: &str) -> std::io::Result<()> {
        unsafe {
            let r = self.rect(Area(0.0, 0.0, WIDTH, HEIGHT));
            let header = BITMAPINFOHEADER { biSize: 40, biWidth: r.right, biHeight: -r.bottom, biPlanes: 1, biBitCount: 32, ..Default::default() };
            let mut pixels = std::ptr::null_mut();
            let dc = CreateCompatibleDC(None);
            let bitmap = CreateDIBSection(dc, &BITMAPINFO { bmiHeader: header, ..Default::default() }, DIB_RGB_COLORS, &mut pixels, None, 0)?;
            SelectObject(dc, bitmap);
            self.draw(dc, state, "The download is incomplete. Download the installer again.", 40);
            let _ = GdiFlush();
            let size = (r.right * r.bottom * 4) as usize;
            let mut file = b"BM".to_vec();
            file.extend((54 + size as u32).to_le_bytes());
            file.extend([0; 4]);
            file.extend(54u32.to_le_bytes());
            file.extend(std::slice::from_raw_parts((&header as *const BITMAPINFOHEADER).cast::<u8>(), 40));
            // GDI leaves the unused fourth byte at zero, which viewers take for transparent.
            file.extend(std::slice::from_raw_parts(pixels.cast::<u8>(), size).chunks_exact(4).flat_map(|p| [p[0], p[1], p[2], 255]));
            std::fs::write(path, file)
        }
    }
}
