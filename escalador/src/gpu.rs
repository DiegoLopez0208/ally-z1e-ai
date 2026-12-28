//! Direct3D 11: corre la red y dibuja el resultado.

use windows::core::{s, Interface, Result, PCSTR};
use windows::Win32::Foundation::{E_FAIL, HMODULE};
use windows::Win32::Graphics::Direct3D::Fxc::{D3DCompile, D3DCOMPILE_OPTIMIZATION_LEVEL3};
use windows::Win32::Graphics::Direct3D::*;
use windows::Win32::Graphics::Direct3D11::*;
use windows::Win32::Graphics::Dxgi::Common::*;
use windows::Win32::Graphics::Dxgi::IDXGIAdapter;

use crate::red;

#[derive(Clone, Copy, PartialEq, Debug)]
pub enum Modo {
    Bilineal,
    Rapida,
    Calidad,
}

impl Modo {
    pub const TODOS: [Modo; 3] = [Modo::Bilineal, Modo::Rapida, Modo::Calidad];

    /// Name shown to the user.
    pub fn nombre(self) -> &'static str {
        match self {
            Modo::Bilineal => "Bilinear (no AI)",
            Modo::Rapida => "Fast AI",
            Modo::Calidad => "Quality AI",
        }
    }

    pub fn pesos(self) -> Option<&'static [u8]> {
        match self {
            Modo::Bilineal => None,
            Modo::Rapida => Some(include_bytes!("../modelos/rapida.bin")),
            Modo::Calidad => Some(include_bytes!("../modelos/calidad.bin")),
        }
    }
}

const DIBUJO: &str = r#"
Texture2D<float4> Color : register(t0);
Texture2D<float> Residuo : register(t1);
SamplerState Lin : register(s0);
cbuffer C : register(b0) { float usarRed; float comparar; float2 nada; };
struct V { float4 pos : SV_Position; float2 uv : TEXCOORD; };
V vs(uint i : SV_VertexID) {
    V v; v.uv = float2((i << 1) & 2, i & 2);
    v.pos = float4(v.uv * float2(2, -2) + float2(-1, 1), 0, 1); return v;
}
float4 ps(V v) : SV_Target {
    float3 c = Color.SampleLevel(Lin, v.uv, 0).rgb;
    if (comparar > 0 && abs(v.uv.x - 0.5) < 0.001) return float4(1, 1, 1, 1);
    if (usarRed > 0 && (comparar == 0 || v.uv.x > 0.5)) c = saturate(c + Residuo.SampleLevel(Lin, v.uv, 0));
    return float4(c, 1);
}"#;

fn compilar(codigo: &str, entrada: PCSTR, perfil: PCSTR) -> Result<Vec<u8>> {
    unsafe {
        let (mut salida, mut error) = (None, None);
        let r = D3DCompile(codigo.as_ptr().cast(), codigo.len(), None, None, None, entrada, perfil, D3DCOMPILE_OPTIMIZATION_LEVEL3, 0, &mut salida, Some(&mut error));
        if let Err(e) = r {
            let texto = error.map(|b| String::from_utf8_lossy(std::slice::from_raw_parts(b.GetBufferPointer() as *const u8, b.GetBufferSize())).into_owned());
            return Err(windows::core::Error::new(e.code(), texto.unwrap_or_default()));
        }
        let b = salida.unwrap();
        Ok(std::slice::from_raw_parts(b.GetBufferPointer() as *const u8, b.GetBufferSize()).to_vec())
    }
}

pub fn dispositivo(adaptador: Option<&IDXGIAdapter>, software: bool) -> Result<(ID3D11Device, ID3D11DeviceContext)> {
    let tipo = if software { D3D_DRIVER_TYPE_WARP } else if adaptador.is_some() { D3D_DRIVER_TYPE_UNKNOWN } else { D3D_DRIVER_TYPE_HARDWARE };
    let (mut d, mut c) = (None, None);
    unsafe {
        D3D11CreateDevice(adaptador, tipo, HMODULE::default(), D3D11_CREATE_DEVICE_BGRA_SUPPORT, Some(&[D3D_FEATURE_LEVEL_11_0]), D3D11_SDK_VERSION, Some(&mut d), None, Some(&mut c))?;
    }
    Ok((d.unwrap(), c.unwrap()))
}

struct Paso {
    shader: ID3D11ComputeShader,
    salida: ID3D11UnorderedAccessView,
    lectura: ID3D11ShaderResourceView,
}

/// Todo lo que depende del tamaño de entrada y del modo.
pub struct Escalador {
    dev: ID3D11Device,
    ctx: ID3D11DeviceContext,
    pub ancho: u32,
    pub alto: u32,
    pub color: ID3D11Texture2D,
    color_srv: ID3D11ShaderResourceView,
    pasos: Vec<Paso>,
    vs: ID3D11VertexShader,
    ps: ID3D11PixelShader,
    muestreo: ID3D11SamplerState,
    constantes: ID3D11Buffer,
}

impl Escalador {
    pub fn nuevo(dev: &ID3D11Device, ctx: &ID3D11DeviceContext, ancho: u32, alto: u32, modo: Modo) -> Result<Self> {
        unsafe {
            let color = textura(dev, ancho, alto, 1, DXGI_FORMAT_B8G8R8A8_UNORM, D3D11_BIND_SHADER_RESOURCE.0 as u32)?;
            let color_srv = vista(dev, &color)?;
            let mut pasos = Vec::new();
            if let Some(datos) = modo.pesos() {
                let capas = red::leer(datos);
                for (i, capa) in capas.iter().enumerate() {
                    let ultima = i + 1 == capas.len();
                    let codigo = compilar(&red::shader(capa, i == 0, ultima), s!("main"), s!("cs_5_0"))?;
                    let mut shader = None;
                    dev.CreateComputeShader(&codigo, None, Some(&mut shader))?;
                    let uso = (D3D11_BIND_SHADER_RESOURCE | D3D11_BIND_UNORDERED_ACCESS).0 as u32;
                    let tex = if ultima {
                        textura(dev, ancho * 2, alto * 2, 1, DXGI_FORMAT_R16_FLOAT, uso)?
                    } else {
                        textura(dev, ancho, alto, capa.salida.div_ceil(4) as u32, DXGI_FORMAT_R16G16B16A16_FLOAT, uso)?
                    };
                    let mut salida = None;
                    dev.CreateUnorderedAccessView(&tex, None, Some(&mut salida))?;
                    pasos.push(Paso { shader: shader.unwrap(), salida: salida.unwrap(), lectura: vista(dev, &tex)? });
                }
            }
            let (mut vs, mut ps, mut muestreo, mut constantes) = (None, None, None, None);
            dev.CreateVertexShader(&compilar(DIBUJO, s!("vs"), s!("vs_5_0"))?, None, Some(&mut vs))?;
            dev.CreatePixelShader(&compilar(DIBUJO, s!("ps"), s!("ps_5_0"))?, None, Some(&mut ps))?;
            dev.CreateSamplerState(&D3D11_SAMPLER_DESC {
                Filter: D3D11_FILTER_MIN_MAG_MIP_LINEAR,
                AddressU: D3D11_TEXTURE_ADDRESS_CLAMP,
                AddressV: D3D11_TEXTURE_ADDRESS_CLAMP,
                AddressW: D3D11_TEXTURE_ADDRESS_CLAMP,
                ..Default::default()
            }, Some(&mut muestreo))?;
            dev.CreateBuffer(&D3D11_BUFFER_DESC { ByteWidth: 16, BindFlags: D3D11_BIND_CONSTANT_BUFFER.0 as u32, ..Default::default() }, None, Some(&mut constantes))?;
            Ok(Self {
                dev: dev.clone(), ctx: ctx.clone(), ancho, alto, color, color_srv, pasos,
                vs: vs.unwrap(), ps: ps.unwrap(), muestreo: muestreo.unwrap(), constantes: constantes.unwrap(),
            })
        }
    }

    /// Escala `color` y lo dibuja centrado en `destino`, sin deformar la imagen.
    pub fn dibujar(&self, destino: &ID3D11RenderTargetView, ancho: u32, alto: u32, comparar: bool) {
        unsafe {
            let c = &self.ctx;
            let mut entrada = self.color_srv.clone();
            for p in &self.pasos {
                c.CSSetShader(&p.shader, None);
                c.CSSetUnorderedAccessViews(0, 1, Some(&Some(p.salida.clone())), None);
                c.CSSetShaderResources(0, Some(&[Some(entrada)]));
                c.Dispatch(self.ancho.div_ceil(8), self.alto.div_ceil(8), 1);
                // Sin soltar las vistas, D3D11 anula la lectura del paso siguiente.
                c.CSSetUnorderedAccessViews(0, 1, Some(&None), None);
                c.CSSetShaderResources(0, Some(&[None]));
                entrada = p.lectura.clone();
            }
            let datos = [!self.pasos.is_empty() as u32 as f32, comparar as u32 as f32, 0.0, 0.0];
            c.UpdateSubresource(&self.constantes, 0, None, datos.as_ptr().cast(), 0, 0);
            let escala = (ancho as f32 / self.ancho as f32).min(alto as f32 / self.alto as f32);
            let (w, h) = ((self.ancho as f32 * escala).round(), (self.alto as f32 * escala).round());
            c.ClearRenderTargetView(destino, &[0.0, 0.0, 0.0, 1.0]);
            c.OMSetRenderTargets(Some(&[Some(destino.clone())]), None);
            c.RSSetViewports(Some(&[D3D11_VIEWPORT {
                TopLeftX: ((ancho as f32 - w) / 2.0).floor(), TopLeftY: ((alto as f32 - h) / 2.0).floor(),
                Width: w, Height: h, MinDepth: 0.0, MaxDepth: 1.0,
            }]));
            c.IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
            c.VSSetShader(&self.vs, None);
            c.PSSetShader(&self.ps, None);
            c.PSSetSamplers(0, Some(&[Some(self.muestreo.clone())]));
            c.PSSetConstantBuffers(0, Some(&[Some(self.constantes.clone())]));
            let residuo = self.pasos.last().map(|p| p.lectura.clone());
            c.PSSetShaderResources(0, Some(&[Some(self.color_srv.clone()), residuo]));
            c.Draw(3, 0);
            c.PSSetShaderResources(0, Some(&[None, None]));
            c.OMSetRenderTargets(None, None);
        }
    }

    pub fn subir(&self, bgra: &[u8]) {
        assert_eq!(bgra.len(), (self.ancho * self.alto * 4) as usize);
        unsafe { self.ctx.UpdateSubresource(&self.color, 0, None, bgra.as_ptr().cast(), self.ancho * 4, 0) }
    }

    /// Escala una imagen suelta. Lo usan las pruebas y `--imagen`.
    pub fn imagen(&self, bgra: &[u8], ancho: u32, alto: u32) -> Result<Vec<u8>> {
        self.subir(bgra);
        let (_tex, rtv) = lienzo(&self.dev, ancho, alto)?;
        self.dibujar(&rtv, ancho, alto, false);
        leer_textura(&self.dev, &self.ctx, &_tex, ancho, alto)
    }

    /// Mediana en milisegundos de GPU por cuadro.
    pub fn medir(&self, ancho: u32, alto: u32, cuadros: usize) -> Result<f64> {
        let ruido: Vec<u8> = (0..self.ancho * self.alto * 4).map(|i| (i.wrapping_mul(2654435761) >> 24) as u8).collect();
        self.subir(&ruido);
        let (_tex, rtv) = lienzo(&self.dev, ancho, alto)?;
        let consulta = |tipo| unsafe {
            let mut q = None;
            self.dev.CreateQuery(&D3D11_QUERY_DESC { Query: tipo, MiscFlags: 0 }, Some(&mut q)).map(|_| q.unwrap())
        };
        let (disjunta, a, b) = (consulta(D3D11_QUERY_TIMESTAMP_DISJOINT)?, consulta(D3D11_QUERY_TIMESTAMP)?, consulta(D3D11_QUERY_TIMESTAMP)?);
        let mut tiempos = Vec::new();
        for _ in 0..cuadros {
            unsafe {
                self.ctx.Begin(&disjunta);
                self.ctx.End(&a);
                self.dibujar(&rtv, ancho, alto, false);
                self.ctx.End(&b);
                self.ctx.End(&disjunta);
                self.ctx.Flush();
                let mut info = D3D11_QUERY_DATA_TIMESTAMP_DISJOINT::default();
                let (mut ta, mut tb) = (0u64, 0u64);
                self.esperar(&disjunta, &mut info)?;
                self.esperar(&a, &mut ta)?;
                self.esperar(&b, &mut tb)?;
                if !info.Disjoint.as_bool() {
                    tiempos.push((tb - ta) as f64 * 1000.0 / info.Frequency as f64);
                }
            }
        }
        if tiempos.is_empty() {
            return Err(windows::core::Error::new(E_FAIL, "the GPU returned no valid timings"));
        }
        tiempos.sort_by(f64::total_cmp);
        Ok(tiempos[tiempos.len() / 2])
    }

    unsafe fn esperar<T>(&self, q: &ID3D11Query, destino: &mut T) -> Result<()> {
        // GetData devuelve S_FALSE mientras no terminó: hay que mirar el código crudo.
        loop {
            let q: ID3D11Asynchronous = q.cast()?;
            let r = (Interface::vtable(&self.ctx).GetData)(self.ctx.as_raw(), q.as_raw(), (destino as *mut T).cast(), size_of::<T>() as u32, 0);
            if r.0 == 0 { return Ok(()); }
            r.ok()?;
            std::thread::yield_now();
        }
    }
}

fn textura(dev: &ID3D11Device, w: u32, h: u32, capas: u32, formato: DXGI_FORMAT, uso: u32) -> Result<ID3D11Texture2D> {
    let mut t = None;
    let d = D3D11_TEXTURE2D_DESC {
        Width: w, Height: h, MipLevels: 1, ArraySize: capas, Format: formato,
        SampleDesc: DXGI_SAMPLE_DESC { Count: 1, Quality: 0 }, Usage: D3D11_USAGE_DEFAULT, BindFlags: uso, ..Default::default()
    };
    unsafe { dev.CreateTexture2D(&d, None, Some(&mut t))? };
    Ok(t.unwrap())
}

fn vista(dev: &ID3D11Device, t: &ID3D11Texture2D) -> Result<ID3D11ShaderResourceView> {
    let mut v = None;
    unsafe { dev.CreateShaderResourceView(t, None, Some(&mut v))? };
    Ok(v.unwrap())
}

fn lienzo(dev: &ID3D11Device, w: u32, h: u32) -> Result<(ID3D11Texture2D, ID3D11RenderTargetView)> {
    let t = textura(dev, w, h, 1, DXGI_FORMAT_B8G8R8A8_UNORM, D3D11_BIND_RENDER_TARGET.0 as u32)?;
    let mut v = None;
    unsafe { dev.CreateRenderTargetView(&t, None, Some(&mut v))? };
    Ok((t, v.unwrap()))
}

pub fn leer_textura(dev: &ID3D11Device, ctx: &ID3D11DeviceContext, t: &ID3D11Texture2D, w: u32, h: u32) -> Result<Vec<u8>> {
    unsafe {
        let mut d = D3D11_TEXTURE2D_DESC::default();
        t.GetDesc(&mut d);
        d.Usage = D3D11_USAGE_STAGING;
        d.BindFlags = 0;
        d.CPUAccessFlags = D3D11_CPU_ACCESS_READ.0 as u32;
        let mut copia = None;
        dev.CreateTexture2D(&d, None, Some(&mut copia))?;
        let copia = copia.unwrap();
        ctx.CopyResource(&copia, t);
        let mut m = D3D11_MAPPED_SUBRESOURCE::default();
        ctx.Map(&copia, 0, D3D11_MAP_READ, 0, Some(&mut m))?;
        let filas = (0..h).flat_map(|y| std::slice::from_raw_parts((m.pData as *const u8).add((y * m.RowPitch) as usize), (w * 4) as usize).to_vec()).collect();
        ctx.Unmap(&copia, 0);
        Ok(filas)
    }
}

#[cfg(test)]
mod pruebas {
    use super::*;

    /// La misma red calculada en la CPU, sin shaders, contra lo que dibuja Direct3D por software.
    #[test]
    fn la_gpu_calcula_lo_mismo_que_la_red() {
        let (w, h) = (40usize, 24usize);
        let img: Vec<u8> = (0..w * h * 4).map(|i| ((i / 4 % w * 6 + i / 4 / w * 4) as u8) ^ if i / 4 % 7 < 2 { 90 } else { 0 }).collect();
        let (dev, ctx) = dispositivo(None, true).unwrap();
        for modo in [Modo::Rapida, Modo::Calidad] {
            let capas = red::leer(modo.pesos().unwrap());
            let gris = |p: usize| (0.114 * img[p * 4] as f32 + 0.587 * img[p * 4 + 1] as f32 + 0.299 * img[p * 4 + 2] as f32) / 255.0;
            let mut x: Vec<Vec<f32>> = vec![(0..w * h).map(gris).collect()];
            for (i, c) in capas.iter().enumerate() {
                x = (0..c.salida).map(|s| (0..w * h).map(|p| {
                    let mut suma = c.sesgos[s];
                    for (e, plano) in x.iter().enumerate() { for dy in 0..3 { for dx in 0..3 {
                        let px = (p % w + dx).saturating_sub(1).min(w - 1);
                        let py = (p / w + dy).saturating_sub(1).min(h - 1);
                        suma += c.peso(s, e, dy, dx) * plano[py * w + px];
                    }}}
                    if i + 1 < capas.len() { suma.max(0.0) } else { suma }
                }).collect()).collect();
            }
            let normal = Escalador::nuevo(&dev, &ctx, w as u32, h as u32, Modo::Bilineal).unwrap().imagen(&img, w as u32 * 2, h as u32 * 2).unwrap();
            let salida = Escalador::nuevo(&dev, &ctx, w as u32, h as u32, modo).unwrap().imagen(&img, w as u32 * 2, h as u32 * 2).unwrap();
            let mut distintos = 0;
            for y in 0..h * 2 { for px in 0..w * 2 { for canal in 0..3 {
                let i = (y * w * 2 + px) * 4 + canal;
                let residuo = x[y % 2 * 2 + px % 2][y / 2 * w + px / 2];
                let esperado = (normal[i] as f32 + residuo * 255.0).clamp(0.0, 255.0);
                assert!((salida[i] as f32 - esperado).abs() <= 2.0, "{modo:?} en {px},{y}: {} y esperaba {esperado}", salida[i]);
                distintos += (salida[i] != normal[i]) as usize;
            }}}
            assert!(distintos > 500, "la red no cambió la imagen");
        }
    }
}
