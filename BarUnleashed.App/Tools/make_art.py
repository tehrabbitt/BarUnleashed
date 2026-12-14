# SPDX-License-Identifier: GPL-3.0-or-later
# Draws the original BarUnleashed window and tray icons. Usage: python3 make_art.py <Assets/Icons dir>
import sys
from PIL import Image, ImageDraw

OUT = sys.argv[1]
SS = 8

BG = {
    "app": ((255, 120, 52), (230, 70, 10)),
    "work": ((236, 40, 24), (150, 8, 8)),
    "rest": ((40, 200, 90), (10, 120, 40)),
    "paused": ((150, 150, 150), (90, 90, 90)),
}


def gradient(size, top, bottom):
    img = Image.new("RGBA", (size, size))
    d = ImageDraw.Draw(img)
    for y in range(size):
        t = y / max(1, size - 1)
        c = tuple(int(top[i] + (bottom[i] - top[i]) * t) for i in range(3)) + (255,)
        d.line([(0, y), (size, y)], fill=c)
    return img


def draw(size, palette, simple=False):
    s = size * SS
    top, bottom = BG[palette]
    mask = Image.new("L", (s, s), 0)
    r = int(s * 0.24)
    ImageDraw.Draw(mask).rounded_rectangle([0, 0, s - 1, s - 1], radius=r, fill=255)
    img = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    img.paste(gradient(s, top, bottom), (0, 0), mask)
    d = ImageDraw.Draw(img)
    # the bar body
    bx0, bx1 = s * 0.12, s * 0.88
    by0, by1 = s * 0.36, s * 0.66
    d.rounded_rectangle([bx0, by0, bx1, by1], radius=(by1 - by0) * 0.32, fill=(18, 18, 18, 255))
    if not simple:
        # two little ears on top: a nod to the rabbit, also the bar's top controls
        ew = s * 0.07
        for cx in (s * 0.34, s * 0.46):
            d.rounded_rectangle([cx - ew / 2, s * 0.24, cx + ew / 2, by0 + 2], radius=ew / 2, fill=(18, 18, 18, 255))
        # pixel row on the display
        cols, rows = 9, 2
        px0, px1 = bx0 + s * 0.07, bx1 - s * 0.07
        py0, py1 = by0 + s * 0.075, by1 - s * 0.075
        cw = (px1 - px0) / cols
        ch = (py1 - py0) / rows
        lit = {(0, 0), (1, 0), (2, 0), (1, 1), (4, 0), (4, 1), (6, 0), (7, 0), (8, 0), (6, 1), (8, 1)}
        for cx in range(cols):
            for cy in range(rows):
                on = (cx, cy) in lit
                col = (255, 92, 22, 255) if on else (60, 60, 60, 255)
                g = min(cw, ch) * 0.18
                d.rounded_rectangle([px0 + cx * cw + g, py0 + cy * ch + g, px0 + (cx + 1) * cw - g, py0 + (cy + 1) * ch - g],
                                    radius=min(cw, ch) * 0.2, fill=col)
    else:
        d.rounded_rectangle([bx0 + s * 0.1, (by0 + by1) / 2 - s * 0.04, bx1 - s * 0.1, (by0 + by1) / 2 + s * 0.04],
                            radius=s * 0.04, fill=(255, 255, 255, 255))
    return img.resize((size, size), Image.LANCZOS)


sizes = [16, 20, 24, 32, 48, 64, 128, 256]
imgs = [draw(n, "app", simple=n <= 20) for n in sizes]
imgs[-1].save(f"{OUT}/app.ico", sizes=[(n, n) for n in sizes], append_images=imgs[:-1])
draw(256, "app").save(f"{OUT}/app-256.png")
for p in BG:
    draw(32, p, simple=False).save(f"{OUT}/tray-{'idle' if p == 'app' else p}.png")
