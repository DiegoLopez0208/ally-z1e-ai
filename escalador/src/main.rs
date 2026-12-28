#![windows_subsystem = "windows"]
//! Escalador universal: ver README.md de esta carpeta.

mod gpu;
mod red;
mod ventana;

use std::time::{Duration, Instant};

use gpu::{dispositivo, Escalador, Modo};
use ventana::Sesion;
use windows::core::{w, Result, PCWSTR};
use windows::Win32::Foundation::*;
use windows::Win32::Graphics::Dxgi::{CreateDXGIFactory1, IDXGIFactory1};
use windows::Win32::System::Console::{AttachConsole, ATTACH_PARENT_PROCESS};
use windows::Win32::System::LibraryLoader::GetModuleHandleW;
use windows::Win32::System::Threading::CreateMutexW;
use windows::Win32::System::WinRT::{RoInitialize, RO_INIT_MULTITHREADED};
use windows::Win32::UI::HiDpi::{SetProcessDpiAwarenessContext, DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2};
use windows::Win32::UI::Input::KeyboardAndMouse::*;
use windows::Win32::UI::Input::XboxController::*;
use windows::Win32::UI::Shell::*;
use windows::Win32::UI::WindowsAndMessaging::*;

const AVISO_BANDEJA: u32 = WM_APP + 1;
const ABRIR_MENU: u32 = WM_APP + 2;
const ALTERNAR: usize = 1;
const COMPARAR: usize = 2;
const SALIR: usize = 3;
const MODOS: usize = 10;

fn main() -> Result<()> {
    unsafe {
        let _ = AttachConsole(ATTACH_PARENT_PROCESS);
        let _ = SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        let _ = RoInitialize(RO_INIT_MULTITHREADED);
    }
    let args: Vec<String> = std::env::args().skip(1).collect();
    match args.first().map(String::as_str) {
        Some("--medir") => medir(),
        Some("--imagen") => imagen(&args[1..]),
        Some("--ventana") => residente(args.get(1).and_then(|n| n.parse::<isize>().ok()).map(|n| HWND(n as *mut _))),
        _ => residente(None),
    }
}

/// Costo en GPU por cuadro, para decidir si conviene en este equipo.
fn medir() -> Result<()> {
    let fabrica: IDXGIFactory1 = unsafe { CreateDXGIFactory1()? };
    println!("1280x720 a 1920x1080, milisegundos de GPU por cuadro (a 60 FPS hay 16,7)");
    for a in (0..).map_while(|i| unsafe { fabrica.EnumAdapters(i).ok() }) {
        let d = unsafe { a.GetDesc()? };
        if d.VendorId == 0x1414 { continue; } // Adaptador por software de Microsoft
        println!("{}", String::from_utf16_lossy(&d.Description).trim_end_matches('\0'));
        let (dev, ctx) = dispositivo(Some(&a), false)?;
        for modo in Modo::TODOS {
            let e = Escalador::nuevo(&dev, &ctx, 1280, 720, modo)?;
            e.medir(1920, 1080, 60)?; // La GPU arranca con el reloj bajo
            println!("  {:<10} {:.2} ms", format!("{modo:?}"), e.medir(1920, 1080, 300)?);
        }
    }
    Ok(())
}

/// `--imagen entrada.bgra ancho alto salida.bgra ancho alto modo`: para comparar calidad.
fn imagen(a: &[String]) -> Result<()> {
    let n = |i: usize| a[i].parse::<u32>().expect("medida inválida");
    let modo = Modo::TODOS.into_iter().find(|m| format!("{m:?}").eq_ignore_ascii_case(&a[6])).expect("modo desconocido");
    let (dev, ctx) = dispositivo(None, false)?;
    let e = Escalador::nuevo(&dev, &ctx, n(1), n(2), modo)?;
    let salida = e.imagen(&std::fs::read(&a[0]).expect("no pude leer la entrada"), n(4), n(5))?;
    std::fs::write(&a[3], salida).expect("no pude escribir la salida");
    Ok(())
}

fn residente(inicial: Option<HWND>) -> Result<()> {
    unsafe {
        let _unico = CreateMutexW(None, false, w!("AllyZ1E-Escalador"))?;
        if GetLastError() == ERROR_ALREADY_EXISTS { return Ok(()); }

        let modulo = GetModuleHandleW(None)?;
        let clase = w!("AllyZ1E_Escalador");
        RegisterClassW(&WNDCLASSW { lpfnWndProc: Some(proc_principal), hInstance: modulo.into(), lpszClassName: clase, ..Default::default() });
        let principal = CreateWindowExW(WINDOW_EX_STYLE(0), clase, w!("Ally Z1E Escalador"), WS_POPUP, 0, 0, 0, 0, None, None, modulo, None)?;
        let mut icono = NOTIFYICONDATAW {
            cbSize: size_of::<NOTIFYICONDATAW>() as u32, hWnd: principal, uID: 1,
            uFlags: NIF_ICON | NIF_MESSAGE | NIF_TIP, uCallbackMessage: AVISO_BANDEJA,
            hIcon: LoadIconW(None, IDI_APPLICATION)?, ..Default::default()
        };
        copiar(&mut icono.szTip, "Ally Z1E Escalador");
        let _ = Shell_NotifyIconW(NIM_ADD, &icono);
        let atajo = RegisterHotKey(principal, ALTERNAR as i32, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, 'U' as u32).is_ok();
        let _ = RegisterHotKey(principal, COMPARAR as i32, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, 'C' as u32);
        avisar(&mut icono, if atajo {
            "Con el juego en ventana a 1280x720: Vista + R3 en el mando, o Ctrl+Alt+U."
        } else {
            "Con el juego en ventana a 1280x720: Vista + R3 en el mando. Ctrl+Alt+U está ocupado por otro programa."
        });

        let mut modo = Modo::Rapida;
        let mut sesion: Option<Sesion> = None;
        let mut mando = Mando::default();
        if let Some(j) = inicial { sesion = abrir(j, modo, &mut icono); }
        loop {
            // Sin sesión solo se mira el mando 20 veces por segundo.
            let espera = [sesion.as_ref().map_or(HANDLE::default(), |s| s.llego)];
            MsgWaitForMultipleObjects(Some(&espera[..sesion.is_some() as usize]), false, 50, QS_ALLINPUT);
            let mut orden = if mando.pulsado() { ALTERNAR } else { 0 };
            let mut m = MSG::default();
            while PeekMessageW(&mut m, None, 0, 0, PM_REMOVE).as_bool() {
                match m.message {
                    WM_HOTKEY => orden = m.wParam.0,
                    ABRIR_MENU => orden = menu(principal, modo),
                    WM_QUIT => orden = SALIR,
                    _ => { let _ = TranslateMessage(&m); DispatchMessageW(&m); }
                }
            }
            match orden {
                ALTERNAR if sesion.is_some() => sesion = None,
                ALTERNAR => sesion = abrir(GetForegroundWindow(), modo, &mut icono),
                COMPARAR => if let Some(s) = &mut sesion { s.comparar = !s.comparar },
                SALIR => break,
                o if o >= MODOS => {
                    modo = Modo::TODOS[o - MODOS];
                    if let Some(s) = &mut sesion { s.cambiar(modo) }
                }
                _ => {}
            }
            if let Some(s) = &mut sesion {
                if !s.sigue() {
                    sesion = None;
                } else if let Err(e) = s.cuadro() {
                    sesion = None;
                    avisar(&mut icono, &format!("Se detuvo: {}", e.message()));
                }
            }
        }
        drop(sesion);
        let _ = Shell_NotifyIconW(NIM_DELETE, &icono);
        Ok(())
    }
}

fn abrir(juego: HWND, modo: Modo, icono: &mut NOTIFYICONDATAW) -> Option<Sesion> {
    match Sesion::nueva(juego, modo) {
        Ok(s) => Some(s),
        Err(e) => { avisar(icono, &e.message()); None }
    }
}

/// Vista + R3 mantenidos medio segundo, para no chocar con los controles del juego.
#[derive(Default)]
struct Mando { desde: Option<Instant>, usado: bool }

impl Mando {
    fn pulsado(&mut self) -> bool {
        let combo = XINPUT_GAMEPAD_BACK | XINPUT_GAMEPAD_RIGHT_THUMB;
        let activo = (0..4).any(|i| {
            let mut e = XINPUT_STATE::default();
            unsafe { XInputGetState(i, &mut e) == 0 && e.Gamepad.wButtons.contains(combo) }
        });
        self.avanzar(activo, Instant::now())
    }

    fn avanzar(&mut self, activo: bool, ahora: Instant) -> bool {
        if !activo { *self = Self::default(); return false; }
        let listo = ahora - *self.desde.get_or_insert(ahora) >= Duration::from_millis(500);
        listo && !std::mem::replace(&mut self.usado, listo)
    }
}

unsafe fn menu(principal: HWND, actual: Modo) -> usize {
    let Ok(m) = CreatePopupMenu() else { return 0 };
    let nombres = [w!("Bilineal (sin IA)"), w!("IA rápida"), w!("IA calidad")];
    for (i, nombre) in nombres.into_iter().enumerate() {
        let marca = if Modo::TODOS[i] == actual { MF_CHECKED } else { MF_UNCHECKED };
        let _ = AppendMenuW(m, MF_STRING | marca, MODOS + i, nombre);
    }
    let _ = AppendMenuW(m, MF_SEPARATOR, 0, PCWSTR::null());
    let _ = AppendMenuW(m, MF_STRING, COMPARAR, w!("Comparar mitad y mitad\tCtrl+Alt+C"));
    let _ = AppendMenuW(m, MF_STRING, SALIR, w!("Salir"));
    let mut p = POINT::default();
    let _ = GetCursorPos(&mut p);
    let _ = SetForegroundWindow(principal); // Sin esto el menú no se cierra al tocar afuera
    let elegido = TrackPopupMenu(m, TPM_RETURNCMD | TPM_NONOTIFY, p.x, p.y, 0, principal, None);
    let _ = DestroyMenu(m);
    elegido.0 as usize
}

fn avisar(icono: &mut NOTIFYICONDATAW, texto: &str) {
    icono.uFlags |= NIF_INFO;
    copiar(&mut icono.szInfoTitle, "Ally Z1E Escalador");
    copiar(&mut icono.szInfo, texto);
    unsafe { let _ = Shell_NotifyIconW(NIM_MODIFY, icono); }
    icono.uFlags &= !NIF_INFO;
}

fn copiar(destino: &mut [u16], texto: &str) {
    destino.fill(0);
    let largo = destino.len() - 1;
    for (d, c) in destino[..largo].iter_mut().zip(texto.encode_utf16()) { *d = c; }
}

extern "system" fn proc_principal(h: HWND, m: u32, w: WPARAM, l: LPARAM) -> LRESULT {
    unsafe {
        // Windows puede entregar este aviso sin pasar por la cola: se reencola para el bucle.
        if m == AVISO_BANDEJA && (l.0 as u32 == WM_RBUTTONUP || l.0 as u32 == WM_LBUTTONUP) {
            let _ = PostMessageW(h, ABRIR_MENU, WPARAM(0), LPARAM(0));
            return LRESULT(0);
        }
        if m == WM_CLOSE { PostQuitMessage(0); return LRESULT(0); }
        DefWindowProcW(h, m, w, l)
    }
}

#[cfg(test)]
mod pruebas {
    use super::*;

    #[test]
    fn el_mando_dispara_una_vez_por_pulsacion() {
        let (mut m, t) = (Mando::default(), Instant::now());
        let ms = Duration::from_millis;
        assert!(!m.avanzar(true, t));
        assert!(!m.avanzar(true, t + ms(300)));
        assert!(m.avanzar(true, t + ms(600)));
        assert!(!m.avanzar(true, t + ms(900)));
        assert!(!m.avanzar(false, t + ms(950)));
        assert!(!m.avanzar(true, t + ms(1000)));
        assert!(m.avanzar(true, t + ms(1600)));
    }
}
