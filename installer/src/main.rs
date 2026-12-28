#![windows_subsystem = "windows"]
//! Our own window around Velopack's silent setup, which does the real work (see pack.sh).
//! `--silent` installs without a window; `--render out.bmp state` draws one state to a file.

mod scene;
mod view;

use std::io::{Error, ErrorKind, Read, Result, Seek, SeekFrom};
use std::os::windows::process::CommandExt;
use std::path::PathBuf;
use std::process::Command;
use std::time::Duration;

use view::{Frame, State, View, HEIGHT, WIDTH};
use windows::core::{w, PCWSTR};
use windows::Win32::Foundation::*;
use windows::Win32::Graphics::Dwm::*;
use windows::Win32::Graphics::Gdi::*;
use windows::Win32::System::LibraryLoader::GetModuleHandleW;
use windows::Win32::UI::HiDpi::*;
use windows::Win32::UI::Input::KeyboardAndMouse::*;
use windows::Win32::UI::Input::XboxController::*;
use windows::Win32::UI::WindowsAndMessaging::*;

const FINISHED: u32 = WM_APP + 1;
const TIMER: usize = 1;
const TRAILER: u64 = 16;

fn main() {
    let args: Vec<String> = std::env::args().skip(1).collect();
    match args.first().map(String::as_str) {
        Some("--silent") => std::process::exit(install().is_err() as i32),
        Some("--render") => View::new(1.5).render_to_file(State::parse(&args[2]), &args[1]).unwrap(),
        _ => unsafe { window().unwrap() },
    }
}

/// Velopack always installs here, without administrator rights.
fn app_path() -> PathBuf {
    PathBuf::from(std::env::var_os("LOCALAPPDATA").unwrap_or_default()).join(r"AllyZ1EAI\current\OptiscalerClient.exe")
}

/// Where the carried setup starts and how long it is, from the size written at the end.
fn payload(total: u64, trailer: &str) -> Option<(u64, u64)> {
    let size = u64::from_str_radix(trailer, 16).ok()?;
    let start = total.checked_sub(TRAILER)?.checked_sub(size)?;
    (size > 0 && start > 0).then_some((start, size))
}

fn install() -> Result<()> {
    let mut me = std::fs::File::open(std::env::current_exe()?)?;
    let total = me.metadata()?.len();
    let mut trailer = [0u8; TRAILER as usize];
    me.seek(SeekFrom::End(-(TRAILER as i64)))?;
    me.read_exact(&mut trailer)?;
    let (start, size) = std::str::from_utf8(&trailer).ok().and_then(|t| payload(total, t))
        .ok_or_else(|| Error::new(ErrorKind::InvalidData, "The download is incomplete. Download the installer again."))?;

    // create_dir fails if the name exists, so nobody else can have prepared this folder.
    let folder = std::env::temp_dir().join(format!("AllyZ1E-{}-{}", std::process::id(), total));
    std::fs::create_dir(&folder)?;
    let result = run_setup(&mut me, start, size, folder.join("setup.exe"));
    let _ = std::fs::remove_dir_all(&folder);
    result
}

fn run_setup(me: &mut std::fs::File, start: u64, size: u64, setup: PathBuf) -> Result<()> {
    me.seek(SeekFrom::Start(start))?;
    let mut out = std::fs::File::create(&setup)?;
    std::io::copy(&mut me.take(size), &mut out)?;
    drop(out);
    let status = Command::new(&setup).arg("--silent").creation_flags(0x0800_0000).status()?;
    if !status.success() {
        return Err(Error::other(format!("The setup stopped with code {}.", status.code().unwrap_or(-1))));
    }
    if !app_path().exists() {
        return Err(Error::other("The setup finished but the app is missing."));
    }
    Ok(())
}

struct Installer {
    view: View,
    state: State,
    error: String,
    tick: u32,
    split: f32,
    pointer: (f32, f32),
    /// Windows' "Animation effects" setting.
    animate: bool,
    pad: u16,
}

impl Installer {
    unsafe fn accept(&mut self, h: HWND) {
        match self.state {
            State::Ready | State::Failed => {
                self.state = State::Installing;
                self.error.clear();
                let target = h.0 as isize;
                std::thread::spawn(move || {
                    let error = install().err().map(|e| Box::into_raw(Box::new(e.to_string())) as isize);
                    unsafe { let _ = PostMessageW(HWND(target as _), FINISHED, WPARAM(0), LPARAM(error.unwrap_or(0))); }
                });
            }
            State::Done => {
                let app = app_path();
                match Command::new(&app).current_dir(app.parent().unwrap()).spawn() {
                    Ok(_) => { let _ = DestroyWindow(h); }
                    Err(e) => self.error = e.to_string(),
                }
            }
            State::Installing => {}
        }
        let _ = InvalidateRect(h, None, false);
    }

    /// Closing halfway would leave the app half installed.
    unsafe fn close(&self, h: HWND) {
        if self.state != State::Installing { let _ = DestroyWindow(h); }
    }

    /// Moves the picture and the pointer highlight; draws only if something changed.
    unsafe fn step(&mut self, h: HWND) {
        if self.state == State::Installing && self.animate { self.tick += 1 } else { self.tick = 0 }
        let target = self.state.split(self.tick);
        let mut split = self.split + (target - self.split) * 0.12;
        if !self.animate || (target - split).abs() < 0.5 { split = target }

        let mut p = POINT::default();
        let _ = GetCursorPos(&mut p);
        let over = WindowFromPoint(p) == h;
        let _ = ScreenToClient(h, &mut p);
        let pointer = if over { (p.x as f32 / self.view.scale, p.y as f32 / self.view.scale) } else { (-1.0, -1.0) };
        let hover = |p| (view::ACCEPT.contains(p), view::CLOSE.contains(p));
        if split != self.split || hover(pointer) != hover(self.pointer) {
            let _ = InvalidateRect(h, None, false);
        }
        (self.split, self.pointer) = (split, pointer);
    }

    unsafe fn poll_pad(&mut self, h: HWND) {
        let mut buttons = 0;
        for i in 0..4 {
            let mut s = XINPUT_STATE::default();
            if XInputGetState(i, &mut s) == 0 { buttons |= s.Gamepad.wButtons.0; }
        }
        let pressed = buttons & !std::mem::replace(&mut self.pad, buttons);
        if GetForegroundWindow() != h { return; }
        if pressed & XINPUT_GAMEPAD_A.0 != 0 { self.accept(h) }
        else if pressed & XINPUT_GAMEPAD_B.0 != 0 { self.close(h) }
    }
}

unsafe fn window() -> windows::core::Result<()> {
    let _ = SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
    let module = GetModuleHandleW(None)?;
    let class = w!("AllyZ1E_Installer");
    RegisterClassW(&WNDCLASSW {
        lpfnWndProc: Some(proc), hInstance: module.into(), lpszClassName: class,
        hIcon: LoadIconW(module, PCWSTR(1 as _))?, hCursor: LoadCursorW(None, IDC_ARROW)?, ..Default::default()
    });
    // With large text the window could be bigger than a handheld's screen.
    let fits = (GetSystemMetrics(SM_CXSCREEN) as f32 / WIDTH).min(GetSystemMetrics(SM_CYSCREEN) as f32 / HEIGHT) * 0.92;
    let scale = (GetDpiForSystem() as f32 / 96.0).min(fits);
    let (width, height) = ((WIDTH * scale) as i32, (HEIGHT * scale) as i32);
    let (x, y) = ((GetSystemMetrics(SM_CXSCREEN) - width) / 2, (GetSystemMetrics(SM_CYSCREEN) - height) / 2);
    let h = CreateWindowExW(WINDOW_EX_STYLE(0), class, w!("Ally Z1E AI installer"), WS_POPUP | WS_MINIMIZEBOX | WS_SYSMENU, x, y, width, height, None, None, module, None)?;
    let corners = DWMWCP_ROUND;
    let _ = DwmSetWindowAttribute(h, DWMWA_WINDOW_CORNER_PREFERENCE, (&corners as *const DWM_WINDOW_CORNER_PREFERENCE).cast(), 4);
    let mut animate = BOOL(1);
    let _ = SystemParametersInfoW(SPI_GETCLIENTAREAANIMATION, 0, Some((&mut animate as *mut BOOL).cast()), SYSTEM_PARAMETERS_INFO_UPDATE_FLAGS(0));
    let me = Box::new(Installer {
        view: View::new(scale), state: State::Ready, error: String::new(), tick: 0,
        split: State::Ready.split(0), pointer: (-1.0, -1.0), animate: animate.as_bool(), pad: u16::MAX,
    });
    SetWindowLongPtrW(h, GWLP_USERDATA, Box::into_raw(me) as isize);
    SetTimer(h, TIMER, Duration::from_millis(16).as_millis() as u32, None);
    let _ = ShowWindow(h, SW_SHOW);
    let _ = SetForegroundWindow(h);
    let mut m = MSG::default();
    while GetMessageW(&mut m, None, 0, 0).as_bool() {
        let _ = TranslateMessage(&m);
        DispatchMessageW(&m);
    }
    Ok(())
}

extern "system" fn proc(h: HWND, m: u32, w: WPARAM, l: LPARAM) -> LRESULT {
    unsafe {
        let pointer = GetWindowLongPtrW(h, GWLP_USERDATA) as *mut Installer;
        let Some(me) = pointer.as_mut() else { return DefWindowProcW(h, m, w, l) };
        let point = || ((l.0 & 0xFFFF) as i16 as f32 / me.view.scale, ((l.0 >> 16) & 0xFFFF) as i16 as f32 / me.view.scale);
        match m {
            WM_PAINT => {
                let mut paint = PAINTSTRUCT::default();
                let dc = BeginPaint(h, &mut paint);
                me.view.paint(dc, &Frame { state: me.state, error: &me.error, split: me.split, pointer: me.pointer });
                let _ = EndPaint(h, &paint);
            }
            WM_ERASEBKGND => return LRESULT(1),
            WM_TIMER => {
                me.step(h);
                // Last: closing from the gamepad frees `me`.
                me.poll_pad(h);
            }
            WM_LBUTTONDOWN => {
                let p = point();
                if view::ACCEPT.contains(p) { me.accept(h) }
                else if view::CLOSE.contains(p) { me.close(h) }
                else {
                    let _ = ReleaseCapture();
                    SendMessageW(h, WM_NCLBUTTONDOWN, WPARAM(HTCAPTION as usize), LPARAM(0));
                }
            }
            WM_KEYDOWN if w.0 == VK_RETURN.0 as usize || w.0 == VK_SPACE.0 as usize => me.accept(h),
            WM_KEYDOWN if w.0 == VK_ESCAPE.0 as usize => me.close(h),
            WM_CLOSE => me.close(h),
            FINISHED => {
                me.state = State::Done;
                if l.0 != 0 {
                    me.error = *Box::from_raw(l.0 as *mut String);
                    me.state = State::Failed;
                }
                let _ = InvalidateRect(h, None, false);
            }
            WM_DESTROY => {
                SetWindowLongPtrW(h, GWLP_USERDATA, 0);
                drop(Box::from_raw(pointer));
                PostQuitMessage(0);
            }
            _ => return DefWindowProcW(h, m, w, l),
        }
        LRESULT(0)
    }
}

#[cfg(test)]
mod tests {
    use super::payload;

    #[test]
    fn finds_the_carried_setup() {
        assert_eq!(payload(1000 + 500 + 16, "00000000000001f4"), Some((1000, 500)));
    }

    #[test]
    fn rejects_a_cut_or_bare_download() {
        assert_eq!(payload(300, "00000000000001f4"), None);
        assert_eq!(payload(300, "0000000000000000"), None);
        assert_eq!(payload(300, "not a size at al"), None);
    }
}
