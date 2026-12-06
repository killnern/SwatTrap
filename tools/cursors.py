"""
Наборы курсоров для SwatBlox: packs/_cursors/<набор>/{ArrowCursor,ArrowFarCursor,IBeamCursor}.png

Формат как у Roblox: PNG 64×64, точка нажатия — центр картинки (32, 32).
    python -I tools/cursors.py
"""
from pathlib import Path

from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "packs" / "_cursors"
SIZE = 64
SS = 4                       # суперсэмплинг для гладких краёв
C = SIZE * SS // 2           # центр в увеличенных координатах


def canvas():
    img = Image.new("RGBA", (SIZE * SS, SIZE * SS), (0, 0, 0, 0))
    return img, ImageDraw.Draw(img)


def finish(img: Image.Image, alpha: float = 1.0) -> Image.Image:
    small = img.resize((SIZE, SIZE), Image.LANCZOS)
    if alpha < 1:
        r, g, b, a = small.split()
        a = a.point(lambda v: int(v * alpha))
        small = Image.merge("RGBA", (r, g, b, a))
    return small


def s(v: float) -> int:
    return int(round(v * SS))


def dot(fill=(255, 255, 255, 255), outline=(0, 0, 0, 220)):
    img, d = canvas()
    r = s(4)
    d.ellipse((C - r - s(1.5), C - r - s(1.5), C + r + s(1.5), C + r + s(1.5)), fill=outline)
    d.ellipse((C - r, C - r, C + r, C + r), fill=fill)
    return img


def crosshair(color=(255, 255, 255, 255), outline=(0, 0, 0, 220)):
    img, d = canvas()
    gap, length, w = s(3), s(8), s(2)
    for col, extra in ((outline, s(1.2)), (color, 0)):
        for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            x0 = C + dx * gap
            y0 = C + dy * gap
            x1 = C + dx * (gap + length)
            y1 = C + dy * (gap + length)
            d.line((x0 - dx * extra, y0 - dy * extra, x1 + dx * extra, y1 + dy * extra), fill=col, width=w + 2 * extra)
        rr = s(1.2) + extra
        d.ellipse((C - rr, C - rr, C + rr, C + rr), fill=col)
    return img


def arrow(fill=(255, 255, 255, 255), outline=(20, 20, 24, 255)):
    """Аккуратная стрелка, острие ровно в центре картинки."""
    img, d = canvas()
    pts = [(0, 0), (0, 22), (5.5, 17), (9.5, 26), (13, 24.5), (9, 16), (16, 16)]
    poly = [(C + s(x), C + s(y)) for x, y in pts]
    d.polygon(poly, fill=outline)
    # Внутренняя заливка — та же фигура, чуть ужатая к центру масс.
    cx = sum(p[0] for p in poly) / len(poly)
    cy = sum(p[1] for p in poly) / len(poly)
    inner = [(cx + (x - cx) * 0.78, cy + (y - cy) * 0.80) for x, y in poly]
    shift = (s(0.9), s(1.6))
    d.polygon([(x + shift[0], y + shift[1]) for x, y in inner], fill=fill)
    return img


def ibeam(color=(255, 255, 255, 255), outline=(0, 0, 0, 220)):
    img, d = canvas()
    h, serif = s(10), s(3)
    for col, extra in ((outline, s(1.2)), (color, 0)):
        w = s(1.6) + 2 * extra
        d.line((C, C - h - extra, C, C + h + extra), fill=col, width=w)
        d.line((C - serif - extra, C - h, C + serif + extra, C - h), fill=col, width=w)
        d.line((C - serif - extra, C + h, C + serif + extra, C + h), fill=col, width=w)
    return img


SETS = {
    "Точка": dot,
    "Прицел": crosshair,
    "Стрелка": arrow,
    "Красный прицел": lambda: crosshair(color=(255, 60, 60, 255)),
}


def main():
    beam = finish(ibeam())
    for name, make in SETS.items():
        folder = OUT / name
        folder.mkdir(parents=True, exist_ok=True)
        img = make()
        finish(img).save(folder / "ArrowCursor.png")
        finish(img, alpha=0.6).save(folder / "ArrowFarCursor.png")
        beam.save(folder / "IBeamCursor.png")
        print(f"{name}: готов")


if __name__ == "__main__":
    main()
