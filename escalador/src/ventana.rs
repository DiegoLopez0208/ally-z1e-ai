//! Captura la ventana del juego y muestra el resultado encima. No inyecta nada ni toca el juego.

use windows::core::{w, Error, Interface, Result};
use windows::Foundation::TypedEventHandler;
use windows::Graphics::Capture::*;
use windows::Graphics::DirectX::Direct3D11::IDirect3DDevice;
use windows::Graphics::DirectX::DirectXPixelFormat;
use windows::Graphics::SizeInt32;
use windows::Win32::Foundation::*;
use windows::Win32::Graphics::Direct3D11::*;
use windows::Win32::Graphics::Dwm::*;
use windows::Win32::Graphics::Dxgi::Common::*;
use windows::Win32::Graphics::Dxgi::*;
use windows::Win32::Graphics::Gdi::*;
use windows::Win32::System::LibraryLoader::GetModuleHandleW;
use windows::Win32::System::Threading::CreateEventW;
use windows::Win32::System::WinRT::Direct3D11::{CreateDirect3D11DeviceFromDXGIDevice, IDirect3DDxgiInterfaceAccess};
use windows::Win32::System::WinRT::Graphics::Capture::IGraphicsCaptureItemInterop;
use windows::Win32::UI::WindowsAndMessaging::*;

use crate::gpu::{dispositivo, Escalador, Modo};

pub struct Sesion {
    juego: HWND,
    capa: HWND,
    visible: bool,
    dev: ID3D11Device,
    ctx: ID3D11DeviceContext,
    winrt: IDirect3DDevice,
    cola: Direct3D11CaptureFramePool,
    captura: GraphicsCaptureSession,
    medida: SizeInt32,
    pub llego: HANDLE,
    cadena: IDXGISwapChain1,
    destino: ID3D11RenderTargetView,
    pantalla: (u32, u32),
    escalador: Option<Escalador>,
    pub modo: Modo,
    pub comparar: bool,
    pub cuadros: u64,
}

impl Sesion {
    pub fn nueva(juego: HWND, modo: Modo) -> Result<Self> {
        unsafe {
            let monitor = MonitorFromWindow(juego, MONITOR_DEFAULTTONEAREST);
            let mut info = MONITORINFO { cbSize: size_of::<MONITORINFO>() as u32, ..Default::default() };
            GetMonitorInfoW(monitor, &mut info).ok()?;
            let m = info.rcMonitor;
            let pantalla = ((m.right - m.left) as u32, (m.bottom - m.top) as u32);
            let mut cliente = RECT::default();
            GetClientRect(juego, &mut cliente)?;
            if cliente.right <= 0 || cliente.bottom <= 0 {
                return Err(Error::new(E_FAIL, "La ventana está minimizada."));
            }
            if cliente.right as u32 * 10 >= pantalla.0 * 9 {
                return Err(Error::new(E_FAIL, "El juego ya ocupa la pantalla. Ponelo en modo ventana a 1280x720."));
            }

            let (dev, ctx) = dispositivo(adaptador_de(monitor).as_ref(), false)?;
            let dxgi: IDXGIDevice1 = dev.cast()?;
            dxgi.SetMaximumFrameLatency(1)?;
            let winrt: IDirect3DDevice = CreateDirect3D11DeviceFromDXGIDevice(&dxgi)?.cast()?;

            let interop = windows::core::factory::<GraphicsCaptureItem, IGraphicsCaptureItemInterop>()?;
            let item: GraphicsCaptureItem = interop.CreateForWindow(juego)?;
            let medida = item.Size()?;
            let cola = Direct3D11CaptureFramePool::CreateFreeThreaded(&winrt, DirectXPixelFormat::B8G8R8A8UIntNormalized, 2, medida)?;
            let captura = cola.CreateCaptureSession(&item)?;
            let _ = captura.SetIsCursorCaptureEnabled(false);
            let _ = captura.SetIsBorderRequired(false);
            let llego = CreateEventW(None, false, false, None)?;
            let crudo = llego.0 as isize;
            cola.FrameArrived(&TypedEventHandler::new(move |_, _| {
                let _ = windows::Win32::System::Threading::SetEvent(HANDLE(crudo as *mut _));
                Ok(())
            }))?;

            let modulo = GetModuleHandleW(None)?;
            let clase = w!("AllyZ1E_Escalador_Capa");
            RegisterClassW(&WNDCLASSW { lpfnWndProc: Some(proc_capa), hInstance: modulo.into(), lpszClassName: clase, ..Default::default() });
            // Transparente al mouse y sin foco: el juego sigue siendo la ventana activa.
            let capa = CreateWindowExW(
                WS_EX_TOPMOST | WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW,
                clase, w!("Ally Z1E Escalador"), WS_POPUP,
                m.left, m.top, pantalla.0 as i32, pantalla.1 as i32, None, None, modulo, None,
            )?;
            SetLayeredWindowAttributes(capa, COLORREF(0), 255, LWA_ALPHA)?;
            let fabrica: IDXGIFactory2 = dxgi.GetAdapter()?.GetParent()?;
            let cadena = fabrica.CreateSwapChainForHwnd(&dev, capa, &DXGI_SWAP_CHAIN_DESC1 {
                Width: pantalla.0, Height: pantalla.1, Format: DXGI_FORMAT_B8G8R8A8_UNORM,
                SampleDesc: DXGI_SAMPLE_DESC { Count: 1, Quality: 0 },
                BufferUsage: DXGI_USAGE_RENDER_TARGET_OUTPUT, BufferCount: 2,
                SwapEffect: DXGI_SWAP_EFFECT_FLIP_DISCARD, ..Default::default()
            }, None, None)?;
            let fondo: ID3D11Texture2D = cadena.GetBuffer(0)?;
            let mut destino = None;
            dev.CreateRenderTargetView(&fondo, None, Some(&mut destino))?;
            captura.StartCapture()?;
            Ok(Self {
                juego, capa, visible: false, dev, ctx, winrt, cola, captura, medida, llego, cadena,
                destino: destino.unwrap(), pantalla, escalador: None, modo, comparar: false, cuadros: 0,
            })
        }
    }

    /// Falso cuando el juego se cerró y hay que terminar la sesión.
    pub fn sigue(&mut self) -> bool {
        unsafe {
            if !IsWindow(self.juego).as_bool() { return false; }
            // Si se pasa a otra ventana, la capa no debe taparla.
            if self.visible && GetForegroundWindow() != self.juego { self.mostrar(false); }
            true
        }
    }

    fn mostrar(&mut self, si: bool) {
        unsafe { let _ = ShowWindow(self.capa, if si { SW_SHOWNOACTIVATE } else { SW_HIDE }); }
        self.visible = si;
    }

    pub fn cambiar(&mut self, modo: Modo) {
        self.modo = modo;
        self.escalador = None;
    }

    pub fn cuadro(&mut self) -> Result<()> {
        // Sin el juego adelante no se dibuja nada: la capa taparía otra ventana.
        let adelante = unsafe { GetForegroundWindow() } == self.juego;
        if self.preparar(adelante)? {
            unsafe { self.cadena.Present(1, DXGI_PRESENT(0)).ok()? };
            self.cuadros += 1;
            if !self.visible { self.mostrar(true); }
        }
        Ok(())
    }

    /// Escala el último cuadro capturado en el buffer de salida, sin mostrarlo.
    fn preparar(&mut self, dibujar: bool) -> Result<bool> {
        // Solo interesa el último: mostrar los atrasados suma latencia.
        let mut ultimo = None;
        while let Ok(c) = self.cola.TryGetNextFrame() { ultimo = Some(c); }
        let Some(cuadro) = ultimo else { return Ok(false) };
        let medida = cuadro.ContentSize()?;
        if medida != self.medida {
            self.medida = medida;
            drop(cuadro);
            self.cola.Recreate(&self.winrt, DirectXPixelFormat::B8G8R8A8UIntNormalized, 2, medida)?;
            return Ok(false);
        }
        if !dibujar { return Ok(false); }
        unsafe {
            let acceso: IDirect3DDxgiInterfaceAccess = cuadro.Surface()?.cast()?;
            let origen: ID3D11Texture2D = acceso.GetInterface()?;
            let Some(zona) = self.zona_del_juego() else { return Ok(false) };
            let (w, h) = (zona.right - zona.left, zona.bottom - zona.top);
            if self.escalador.as_ref().is_none_or(|e| (e.ancho, e.alto) != (w, h)) {
                self.escalador = Some(Escalador::nuevo(&self.dev, &self.ctx, w, h, self.modo)?);
            }
            let e = self.escalador.as_ref().unwrap();
            self.ctx.CopySubresourceRegion(&e.color, 0, 0, 0, 0, &origen, 0, Some(&zona));
            e.dibujar(&self.destino, self.pantalla.0, self.pantalla.1, self.comparar);
        }
        Ok(true)
    }

    /// La captura incluye barra de título y bordes: esto deja solo la imagen del juego.
    unsafe fn zona_del_juego(&self) -> Option<D3D11_BOX> {
        let (mut marco, mut cliente, mut origen) = (RECT::default(), RECT::default(), POINT::default());
        DwmGetWindowAttribute(self.juego, DWMWA_EXTENDED_FRAME_BOUNDS, (&mut marco as *mut RECT).cast(), size_of::<RECT>() as u32).ok()?;
        GetClientRect(self.juego, &mut cliente).ok()?;
        ClientToScreen(self.juego, &mut origen).as_bool().then_some(())?;
        recorte((origen.x - marco.left, origen.y - marco.top), (cliente.right, cliente.bottom), (self.medida.Width, self.medida.Height))
    }
}

impl Drop for Sesion {
    fn drop(&mut self) {
        unsafe {
            let _ = self.captura.Close();
            let _ = self.cola.Close();
            let _ = DestroyWindow(self.capa);
            let _ = CloseHandle(self.llego);
        }
    }
}

fn recorte(origen: (i32, i32), cliente: (i32, i32), captura: (i32, i32)) -> Option<D3D11_BOX> {
    let (x, y) = (origen.0.max(0), origen.1.max(0));
    let (der, aba) = ((origen.0 + cliente.0).min(captura.0), (origen.1 + cliente.1).min(captura.1));
    (der > x && aba > y).then_some(D3D11_BOX { left: x as u32, top: y as u32, front: 0, right: der as u32, bottom: aba as u32, back: 1 })
}

/// La GPU que maneja el monitor. En equipos con dos, evita copiar cada cuadro entre ellas.
fn adaptador_de(monitor: HMONITOR) -> Option<IDXGIAdapter> {
    unsafe {
        let fabrica: IDXGIFactory1 = CreateDXGIFactory1().ok()?;
        (0..).map_while(|i| fabrica.EnumAdapters(i).ok()).find(|a| {
            (0..).map_while(|j| a.EnumOutputs(j).ok()).any(|s| s.GetDesc().is_ok_and(|d| d.Monitor == monitor))
        })
    }
}

extern "system" fn proc_capa(h: HWND, m: u32, w: WPARAM, l: LPARAM) -> LRESULT {
    unsafe { DefWindowProcW(h, m, w, l) }
}

#[cfg(test)]
mod pruebas {
    use super::*;

    /// Captura real de una ventana propia, al fondo y sin foco. Necesita escritorio: no corre en CI.
    #[test]
    #[ignore]
    fn captura_y_escala_una_ventana() {
        unsafe {
            let _ = windows::Win32::UI::HiDpi::SetProcessDpiAwarenessContext(windows::Win32::UI::HiDpi::DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
            let clase = w!("AllyZ1E_Prueba");
            RegisterClassW(&WNDCLASSW { lpfnWndProc: Some(proc_capa), lpszClassName: clase, hbrBackground: CreateSolidBrush(COLORREF(0x00C86432)), ..Default::default() });
            let v = CreateWindowExW(WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW, clase, w!("Prueba"), WS_POPUP, 50, 50, 1280, 720, None, None, None, None).unwrap();
            SetWindowPos(v, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW).unwrap();
            let dc = GetDC(v);
            let mut s = Sesion::nueva(v, Modo::Rapida).unwrap();
            let mut hechos = 0;
            for i in 0..100 {
                let blanco = CreateSolidBrush(COLORREF(0x00FFFFFF));
                FillRect(dc, &RECT { left: 640, top: 0, right: 1280, bottom: 720 - i % 2 }, blanco);
                let _ = DeleteObject(blanco);
                let mut m = MSG::default();
                while PeekMessageW(&mut m, None, 0, 0, PM_REMOVE).as_bool() { DispatchMessageW(&m); }
                std::thread::sleep(std::time::Duration::from_millis(16));
                hechos += s.preparar(true).unwrap() as u32;
            }
            let fondo: ID3D11Texture2D = s.cadena.GetBuffer(0).unwrap();
            let (w, h) = s.pantalla;
            let img = crate::gpu::leer_textura(&s.dev, &s.ctx, &fondo, w, h).unwrap();
            let color = |x: u32, y: u32| { let i = ((y * w + x) * 4) as usize; [img[i], img[i + 1], img[i + 2]] };
            let cerca = |a: [u8; 3], b: [u8; 3]| a.iter().zip(b).all(|(a, b)| a.abs_diff(b) <= 3);
            let (izq, der) = (color(w / 4, h / 2), color(w * 3 / 4, h / 2));
            drop(s);
            ReleaseDC(v, dc);
            DestroyWindow(v).unwrap();
            println!("{hechos} cuadros, izquierda {izq:?}, derecha {der:?}");
            assert!(hechos > 20);
            assert!(cerca(izq, [0xC8, 0x64, 0x32]) && cerca(der, [255, 255, 255]));
        }
    }

    #[test]
    fn recorta_titulo_y_bordes() {
        let z = recorte((1, 31), (1280, 720), (1282, 752)).unwrap();
        assert_eq!((z.left, z.top, z.right, z.bottom), (1, 31, 1281, 751));
        assert!(recorte((1, 31), (1280, 720), (1, 1)).is_none());
        let sin_borde = recorte((0, 0), (1280, 720), (1280, 720)).unwrap();
        assert_eq!((sin_borde.right, sin_borde.bottom), (1280, 720));
    }
}
