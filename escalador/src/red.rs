//! Lee los pesos entrenados y los convierte en compute shaders.

use std::fmt::Write;

pub struct Capa {
    pub entrada: usize,
    pub salida: usize,
    /// [salida][entrada][fila][columna]
    pub pesos: Vec<f32>,
    pub sesgos: Vec<f32>,
}

impl Capa {
    pub fn peso(&self, s: usize, e: usize, y: usize, x: usize) -> f32 {
        // Los canales que completan el grupo de 4 no existen en la red: valen cero.
        if s >= self.salida || e >= self.entrada { 0.0 } else { self.pesos[((s * self.entrada + e) * 3 + y) * 3 + x] }
    }
}

pub fn leer(datos: &[u8]) -> Vec<Capa> {
    let mut palabras = datos.chunks_exact(4).map(|b| [b[0], b[1], b[2], b[3]]);
    let entero = |p: &mut dyn Iterator<Item = [u8; 4]>| u32::from_le_bytes(p.next().expect("modelo cortado")) as usize;
    let cantidad = entero(&mut palabras);
    let capas = (0..cantidad)
        .map(|_| {
            let (entrada, salida) = (entero(&mut palabras), entero(&mut palabras));
            let mut tomar = |n: usize| -> Vec<f32> {
                (0..n).map(|_| f32::from_le_bytes(palabras.next().expect("modelo cortado"))).collect()
            };
            Capa { entrada, salida, pesos: tomar(entrada * salida * 9), sesgos: tomar(salida) }
        })
        .collect();
    assert!(palabras.next().is_none(), "sobran datos en el modelo");
    capas
}

/// Shader de una capa. La primera lee color y calcula el brillo; la última escribe el residuo x2.
pub fn shader(capa: &Capa, primera: bool, ultima: bool) -> String {
    let (ge, gs) = (capa.entrada.div_ceil(4), capa.salida.div_ceil(4));
    let mut h = String::new();
    h += if primera { "Texture2D<float4> Ent : register(t0);\n" } else { "Texture2DArray<float4> Ent : register(t0);\n" };
    h += if ultima { "RWTexture2D<float> Sal : register(u0);\n" } else { "RWTexture2DArray<float4> Sal : register(u0);\n" };
    h += "[numthreads(8,8,1)] void main(uint3 id : SV_DispatchThreadID) {\n int w, h, n;\n";
    h += if primera { " Ent.GetDimensions(w, h);\n" } else { " Ent.GetDimensions(w, h, n);\n" };
    h += " int2 p = id.xy; if (p.x >= w || p.y >= h) return; int2 m = int2(w, h) - 1;\n";
    for s in 0..gs {
        let b: Vec<String> = (0..4).map(|i| numero(capa.sesgos.get(s * 4 + i).copied().unwrap_or(0.0))).collect();
        let _ = writeln!(h, " min16float4 s{s} = min16float4({});", b.join(","));
    }
    for y in 0..3 {
        for x in 0..3 {
            let pos = format!("clamp(p + int2({},{}), 0, m)", x as i32 - 1, y as i32 - 1);
            for e in 0..ge {
                if primera {
                    let _ = writeln!(h, " {{ min16float v = dot(Ent.Load(int3({pos}, 0)).rgb, float3(0.299,0.587,0.114));");
                } else {
                    let _ = writeln!(h, " {{ min16float4 v = Ent.Load(int4({pos}, {e}, 0));");
                }
                for s in 0..gs {
                    let columnas = if primera { 1 } else { 4 };
                    let valores: Vec<String> = (0..4)
                        .flat_map(|i| (0..columnas).map(move |j| (i, j)))
                        .map(|(i, j)| numero(capa.peso(s * 4 + i, e * 4 + j, y, x)))
                        .collect();
                    let v = valores.join(",");
                    let _ = if primera {
                        writeln!(h, "  s{s} += min16float4({v}) * v;")
                    } else {
                        writeln!(h, "  s{s} += mul(min16float4x4({v}), v);")
                    };
                }
                h += " }\n";
            }
        }
    }
    if ultima {
        h += " Sal[p*2] = s0.x; Sal[p*2+int2(1,0)] = s0.y; Sal[p*2+int2(0,1)] = s0.z; Sal[p*2+int2(1,1)] = s0.w;\n";
    } else {
        for s in 0..gs {
            let _ = writeln!(h, " Sal[int3(p,{s})] = max(s{s}, 0);");
        }
    }
    h + "}\n"
}

fn numero(v: f32) -> String {
    format!("{v:.6}")
}
