"""Draws the app icon: an A that is pixelated on the left and sharp on the right.

uv run --with pillow python icon.py <output-folder>
"""
import sys
from pathlib import Path

from PIL import Image, ImageDraw

GROUND, AMBER, PALE = "#0F2B30", "#FFB938", "#FFF1CF"
# Left half, one row per line: filled cells counted from the centre line outwards.
PIXELS = [(0, 1), (0, 2), (0, 2), (1, 3), (1, 3), (0, 4), (2, 4), (3, 5)]


def draw(size):
    s = 8 * size
    img = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    d.rounded_rectangle((0, 0, s - 1, s - 1), 0.2 * s, fill=GROUND)
    # Small sizes get a bigger letter and whole-pixel cells.
    cell = s * 0.083 if size > 48 else 8 * max(1, round(size * 0.088 * 2) / 2)
    cx, top = s / 2, (s - 8 * cell) / 2
    at = lambda x, y: (cx + x * cell, top + y * cell)
    for y, (a, b) in enumerate(PIXELS):
        (x0, y0), (x1, y1) = at(-b, y), at(-a, y + 1)
        d.rectangle((x0, y0, x1 - 1, y1 - 1), fill=PALE)
    d.polygon([at(0, 0), at(1, 0), at(5, 8), at(2.9, 8), at(2.15, 6), at(0, 6)], fill=AMBER)
    d.polygon([at(0, 2.2), at(1.4, 5), at(0, 5)], fill=GROUND)
    return img.resize((size, size), Image.LANCZOS)


if __name__ == "__main__":
    out = Path(sys.argv[1])
    draw(512).save(out / "icon.png", optimize=True)
    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    images = [draw(n) for n in sizes]
    images[-1].save(out / "icon.ico", sizes=[(n, n) for n in sizes], append_images=images[:-1])
