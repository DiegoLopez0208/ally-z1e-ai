"""Compara la red contra FSR 1 (EASU + RCAS) en los cuadros de validación.

uv run --with torch --with numpy --with pillow python comparar.py <carpeta-con-png> <carpeta-de-modelos>

FSR 1 está portado de ffx_fsr1.h (AMD, MIT) y corre solo sobre el brillo, igual que la red.
"""
import struct, sys
from pathlib import Path

import numpy as np
import torch
import torch.nn.functional as F

sys.path.insert(0, str(Path(__file__).parent))
from entrenar import Red, achicar, ampliar, cargar, psnr


EQUIPO = "cuda" if torch.cuda.is_available() else "cpu"


def leer(archivo):
    b = Path(archivo).read_bytes()
    n, p, capas = struct.unpack_from("<I", b)[0], 4, []
    for _ in range(n):
        e, s = struct.unpack_from("<II", b, p); p += 8
        w = np.frombuffer(b, "<f4", s * e * 9, p).reshape(s, e, 3, 3); p += w.nbytes
        v = np.frombuffer(b, "<f4", s, p); p += v.nbytes
        capas.append((w, v))
    red = Red(capas[0][0].shape[0], n - 2)
    for c, (w, v) in zip(red.capas, capas):
        c.weight.data = torch.from_numpy(w.copy()); c.bias.data = torch.from_numpy(v.copy())
    return red.to(EQUIPO)


def easu(lr, medida):
    x = lr[0, 0]
    (h, w), (H, W) = x.shape, medida
    py = (torch.arange(H, device=x.device) + 0.5) * h / H - 0.5
    px = (torch.arange(W, device=x.device) + 0.5) * w / W - 0.5
    fy, fx = py.floor(), px.floor()
    ppy, ppx = (py - fy)[:, None].expand(H, W), (px - fx)[None].expand(H, W)
    iy, ix = fy.long(), fx.long()
    t = lambda dx, dy: x[(iy + dy).clamp(0, h - 1)][:, (ix + dx).clamp(0, w - 1)]
    b, c = t(0, -1), t(1, -1)
    e, f, g, hh = t(-1, 0), t(0, 0), t(1, 0), t(2, 0)
    i, j, k, l = t(-1, 1), t(0, 1), t(1, 1), t(2, 1)
    n, o = t(0, 2), t(1, 2)
    dx = dy = largo = 0
    for peso, (A, B, C, D, E) in (
        ((1 - ppx) * (1 - ppy), (b, e, f, g, j)), (ppx * (1 - ppy), (c, f, g, hh, k)),
        ((1 - ppx) * ppy, (f, i, j, k, n)), (ppx * ppy, (g, j, k, l, o))):
        for eje, (p, q, r) in enumerate(((B, C, D), (A, C, E))):
            m = torch.maximum((r - q).abs(), (q - p).abs())
            d = r - p
            s = (d.abs() / m.clamp_min(1e-8)).clamp(0, 1) ** 2
            if eje == 0: dx = dx + d * peso
            else: dy = dy + d * peso
            largo = largo + s * peso
    r2 = dx * dx + dy * dy
    cero = r2 < 1 / 32768
    inv = torch.where(cero, torch.ones_like(r2), r2.clamp_min(1e-12).rsqrt())
    dx, dy = torch.where(cero, torch.ones_like(dx), dx) * inv, dy * inv
    largo = (largo * 0.5) ** 2
    estira = (dx * dx + dy * dy) / torch.maximum(dx.abs(), dy.abs())
    l2x, l2y = 1 + (estira - 1) * largo, 1 - 0.5 * largo
    lob = 0.5 + (1 / 4 - 0.04 - 0.5) * largo
    corte = 1 / lob
    suma = total = 0
    for v, ox, oy in ((b, 0, -1), (c, 1, -1), (i, -1, 1), (j, 0, 1), (f, 0, 0), (e, -1, 0),
                      (k, 1, 1), (l, 2, 1), (hh, 2, 0), (g, 1, 0), (o, 1, 2), (n, 0, 2)):
        qx, qy = ox - ppx, oy - ppy
        d2 = torch.minimum(((qx * dx + qy * dy) * l2x) ** 2 + ((-qx * dy + qy * dx) * l2y) ** 2, corte)
        peso = (25 / 16 * (0.4 * d2 - 1) ** 2 - (25 / 16 - 1)) * (lob * d2 - 1) ** 2
        suma, total = suma + v * peso, total + peso
    mn = torch.minimum(torch.minimum(f, g), torch.minimum(j, k))
    mx = torch.maximum(torch.maximum(f, g), torch.maximum(j, k))
    return torch.minimum(torch.maximum(suma / total, mn), mx)[None, None]


def rcas(y, paradas=0.2):
    p = F.pad(y, (1, 1, 1, 1), mode="replicate")
    b, d, f, h = p[..., :-2, 1:-1], p[..., 1:-1, :-2], p[..., 1:-1, 2:], p[..., 2:, 1:-1]
    mn, mx = torch.stack((b, d, f, h)).amin(0), torch.stack((b, d, f, h)).amax(0)
    lob = torch.maximum(-mn / (4 * mx).clamp_min(1e-8), (1 - mx) / (4 * mn - 4).clamp_max(-1e-8))
    lob = lob.clamp(-(0.25 - 1 / 16), 0) * 2 ** -paradas
    return ((b + d + f + h) * lob + y) / (4 * lob + 1)


def ssim(a, b):
    m = lambda v: F.avg_pool2d(v, 8, 4)
    ma, mb = m(a), m(b)
    va, vb, vab = m(a * a) - ma ** 2, m(b * b) - mb ** 2, m(a * b) - ma * mb
    c1, c2 = 0.01 ** 2, 0.03 ** 2
    return (((2 * ma * mb + c1) * (2 * vab + c2)) / ((ma ** 2 + mb ** 2 + c1) * (va + vb + c2))).mean().item()


if __name__ == "__main__":
    _, prueba = cargar(sys.argv[1])
    redes = {n: leer(Path(sys.argv[2]) / f"{n}.bin") for n in ("rapida", "calidad")}
    print(f"{len(prueba)} cuadros de validación")
    with torch.no_grad():
        for factor in (1.5, 2):
            suma = {}
            for y in prueba:
                hr = y.to(EQUIPO).float()[None, None] / 255
                lr = (achicar(hr, factor) * 255).round() / 255
                m = hr.shape[-2:]
                fsr = easu(lr, m)
                casos = {"bilineal": F.interpolate(lr, size=m, mode="bilinear", align_corners=False),
                         "bicubico": F.interpolate(lr, size=m, mode="bicubic", align_corners=False).clamp(0, 1),
                         "FSR 1 sin nitidez": fsr, "FSR 1": rcas(fsr).clamp(0, 1)}
                casos |= {f"red {n}": ampliar(r, lr, m) for n, r in redes.items()}
                for n, s in casos.items():
                    suma.setdefault(n, []).append((psnr(s, hr), ssim(s, hr)))
            print(f"x{factor}")
            for n, v in suma.items():
                gana = sum(a[0] > b[0] for a, b in zip(v, suma["FSR 1 sin nitidez"]))
                print(f"  {n:18} PSNR {np.mean([a[0] for a in v]):.2f}  SSIM {np.mean([a[1] for a in v]):.4f}  gana a FSR 1 sin nitidez en {gana}/{len(v)}")
