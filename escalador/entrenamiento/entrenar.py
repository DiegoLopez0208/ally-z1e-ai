"""Entrena la red del escalador (x2, solo brillo).

uv run --with torch --with numpy --with pillow python entrenar.py <carpeta-con-png> <salida> [segundos]

La red predice lo que le falta a un escalado bilineal. Cuadros de validación: 1 de cada 8, nunca vistos.
"""
import math, random, struct, sys, time
from pathlib import Path

import numpy as np
import torch
import torch.nn.functional as F
from PIL import Image, ImageDraw, ImageFont
from torch import nn

LUMA = (0.299, 0.587, 0.114)


class Red(nn.Module):
    def __init__(self, canales, ocultas):
        super().__init__()
        medidas = [1] + [canales] * (ocultas + 1) + [4]
        self.capas = nn.ModuleList(nn.Conv2d(a, b, 3, padding=1, padding_mode="replicate") for a, b in zip(medidas, medidas[1:]))

    def forward(self, x):
        for capa in self.capas[:-1]:
            x = F.relu(capa(x))
        return F.pixel_shuffle(self.capas[-1](x), 2)


def con_texto(img, rng):
    """Interfaz de juego falsa: letras chicas y barras, que es donde más se nota el escalado."""
    d = ImageDraw.Draw(img)
    for _ in range(40):
        fuente = ImageFont.truetype(rng.choice(["segoeui.ttf", "arial.ttf", "georgia.ttf", "consola.ttf"]), rng.randint(14, 44))
        x, y = rng.randint(0, img.width - 200), rng.randint(0, img.height - 50)
        color = tuple(rng.choice([(255, 255, 255), (230, 200, 120), (20, 20, 20), (200, 40, 40)]))
        d.text((x, y), "".join(rng.choices("ABCDEFGHIKLMNOPRSTUVaeioulmnrst 0123456789", k=rng.randint(4, 22))), font=fuente, fill=color)
        if rng.random() < 0.3:
            d.rectangle((x, y + 48, x + rng.randint(40, 300), y + 48 + rng.randint(2, 14)), outline=color)
    return img


def cargar(carpeta):
    rng = random.Random(7)
    entreno, prueba = [], []
    for i, p in enumerate(sorted(Path(carpeta).glob("*.png"))):
        img = Image.open(p).convert("RGB")
        if img.height > 1080 or img.width > 1920:
            img = img.crop((0, 0, min(img.width, 1920), min(img.height, 1080)))
        if i % 3 == 0:
            img = con_texto(img, rng)
        img = img.crop((0, 0, img.width // 12 * 12, img.height // 12 * 12))
        y = (np.asarray(img, np.float32) @ np.array(LUMA, np.float32)).round().astype(np.uint8)
        if y.std() < 6:  # fundidos a negro y créditos
            continue
        (prueba if i % 8 == 0 else entreno).append(torch.from_numpy(y))
    return entreno, prueba


def achicar(hr, factor):
    h, w = round(hr.shape[-2] / factor), round(hr.shape[-1] / factor)
    return F.interpolate(hr, size=(h, w), mode="bicubic", antialias=True, align_corners=False).clamp(0, 1)


def ampliar(red, lr, medida):
    """Igual que el shader final: bilineal directo a la salida + residuo x2 muestreado con bilineal."""
    base = F.interpolate(lr, size=medida, mode="bilinear", align_corners=False)
    return (base + F.interpolate(red(lr), size=medida, mode="bilinear", align_corners=False)).clamp(0, 1)


def psnr(a, b):
    return -10 * math.log10(F.mse_loss(a, b).item())


@torch.no_grad()
def evaluar(redes, prueba, factor):
    suma = {}
    for y in prueba:
        hr = y.cuda().float()[None, None] / 255
        lr = (achicar(hr, factor) * 255).round() / 255
        casos = {m: F.interpolate(lr, size=hr.shape[-2:], mode=m, align_corners=False).clamp(0, 1) for m in ("bilinear", "bicubic")}
        casos |= {n: ampliar(r, lr, hr.shape[-2:]) for n, r in redes.items()}
        for n, s in casos.items():
            suma.setdefault(n, []).append(psnr(s, hr))
    return {n: sum(v) / len(v) for n, v in suma.items()}


def entrenar(canales, ocultas, datos, segundos):
    torch.manual_seed(1)
    red = Red(canales, ocultas).cuda()
    opt = torch.optim.Adam(red.parameters(), 2e-3)
    inicio, paso = time.time(), 0
    while (t := time.time() - inicio) < segundos:
        for g in opt.param_groups:
            g["lr"] = 2e-3 * (0.5 + 0.5 * math.cos(math.pi * t / segundos)) + 1e-5
        lote = []
        for _ in range(32):
            y = random.choice(datos)
            a, b = random.randint(0, y.shape[0] - 192), random.randint(0, y.shape[1] - 192)
            r = y[a:a + 192, b:b + 192]
            lote.append(r.flip(1) if random.random() < 0.5 else r)
        hr = torch.stack(lote)[:, None].float() / 255
        # Mitad suave (cine, TAA) y mitad dura (bordes de juego con dientes de sierra)
        lr = achicar(hr, 2) if random.random() < 0.5 else F.interpolate(hr, scale_factor=0.5, mode="area")
        perdida = F.l1_loss(F.interpolate(lr, scale_factor=2, mode="bilinear", align_corners=False) + red(lr), hr)
        opt.zero_grad(); perdida.backward(); opt.step(); paso += 1
    print(f"{canales} canales: {paso} pasos, L1 {perdida.item():.5f}", flush=True)
    return red


def guardar(red, destino):
    """Formato: cantidad de capas, y por capa entrada, salida, pesos [sal][ent][3][3] y sesgos (f32 LE)."""
    with open(destino, "wb") as f:
        f.write(struct.pack("<I", len(red.capas)))
        for c in red.capas:
            f.write(struct.pack("<II", c.in_channels, c.out_channels))
            f.write(c.weight.detach().cpu().numpy().astype("<f4").tobytes())
            f.write(c.bias.detach().cpu().numpy().astype("<f4").tobytes())


if __name__ == "__main__":
    carpeta, salida = sys.argv[1], Path(sys.argv[2])
    segundos = int(sys.argv[3]) if len(sys.argv) > 3 else 240
    random.seed(1)
    entreno, prueba = cargar(carpeta)
    print(f"{len(entreno)} cuadros de entrenamiento, {len(prueba)} de validación", flush=True)
    datos = [y.cuda() for y in entreno]
    redes = {"rapida": entrenar(8, 2, datos, segundos), "calidad": entrenar(16, 3, datos, segundos)}
    for nombre, red in redes.items():
        guardar(red, salida / f"{nombre}.bin")
    for factor in (1.5, 2):
        print(f"x{factor} PSNR", {n: round(v, 2) for n, v in evaluar(redes, prueba, factor).items()}, flush=True)
