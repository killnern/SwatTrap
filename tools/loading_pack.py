"""Собирает экран загрузки Roblox в стиле SwatTrap: packs/_loading/SwatTrap/<путь как в клиенте>.

Заменяет логотип и крутилки загрузки клиента на логотип SwatTrap и белые/серые дуги, фон — на тёмную текстуру.
Размеры совпадают с оригиналами клиента. Запуск: python tools/loading_pack.py
"""
import math
import pathlib
import random

from PIL import Image, ImageDraw, ImageFilter

ROOT = pathlib.Path(__file__).resolve().parent.parent
OUT = ROOT / "packs" / "_loading" / "SwatTrap"
LOGO = Image.open(ROOT / "ui" / "assets" / "logo.png").convert("RGBA")


def save(img, rel):
    path = OUT / rel
    path.parent.mkdir(parents=True, exist_ok=True)
    img.save(path)


def logo(size, fill=0.9):
    """Логотип по центру квадрата size×size с лёгким свечением."""
    canvas = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    lw, lh = LOGO.size
    k = size * fill / max(lw, lh)
    im = LOGO.resize((round(lw * k), round(lh * k)), Image.LANCZOS)
    glow = im.copy().filter(ImageFilter.GaussianBlur(size / 40))
    pos = ((size - im.width) // 2, (size - im.height) // 2)
    canvas.alpha_composite(glow, pos)
    canvas.alpha_composite(im, pos)
    return canvas


def arc(size, width, color=(255, 255, 255), sweep=300, ss=4):
    """Дуга загрузки: яркая голова и тающий хвост. Рисуется с запасом и уменьшается для сглаживания."""
    S = size * ss
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    pad = width * ss / 2 + ss
    box = (pad, pad, S - pad, S - pad)
    steps = 120
    for i in range(steps):
        a0 = -90 + sweep * i / steps
        a1 = -90 + sweep * (i + 1) / steps + 0.6
        alpha = int(255 * (i / steps) ** 1.6)
        d.arc(box, a0, a1, fill=color + (alpha,), width=int(width * ss))
    return img.resize((size, size), Image.LANCZOS)


def dark_texture(size):
    random.seed(7)
    img = Image.new("L", (size, size), 10)
    px = img.load()
    for y in range(size):
        for x in range(size):
            px[x, y] = 9 + int(random.random() * 6)
    img = img.filter(ImageFilter.GaussianBlur(1.2))
    # Мягкая виньетка-пятно, как дымка
    v = Image.new("L", (size, size), 0)
    dv = ImageDraw.Draw(v)
    for r in range(size // 2, 0, -4):
        c = int(14 * (1 - r / (size / 2)))
        dv.ellipse((size / 2 - r, size / 2 - r, size / 2 + r, size / 2 + r), fill=c)
    return Image.merge("RGB", [Image.composite(img, img, v)] * 3)


def main():
    for rel in ("content/textures/loading/robloxTilt.png", "content/textures/loading/robloxTiltRed.png",
                "content/textures/loading/robloxlogo.png"):
        save(logo(256), rel)
    save(arc(256, 14), "content/textures/loading/loadingCircle.png")
    save(arc(100, 7), "content/textures/ui/LoadingScreen/LoadingSpinner.png")
    save(arc(80, 5, (200, 200, 200)), "content/textures/DarkThemeLoadingCircle.png")
    save(arc(80, 5, (90, 90, 90)), "content/textures/LightThemeLoadingCircle.png")
    save(dark_texture(512), "content/textures/loading/darkLoadingTexture.png")
    save(dark_texture(512), "content/textures/loading/loadingTexture.png")
    print("Готово:", sum(1 for _ in OUT.rglob("*.png")), "файлов в", OUT)


if __name__ == "__main__":
    main()
