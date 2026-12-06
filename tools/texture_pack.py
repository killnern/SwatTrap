"""
Генератор текстурных паков для SwatBlox.

Делает DDS в том же формате, что у родных текстур Roblox (DXT1/DXT5 + мип-уровни),
и раскладывает их по папкам пака с той же структурой, что у клиента.

    python -I tools/texture_pack.py            # собрать все паки в packs/
    python -I tools/texture_pack.py --preview  # плюс PNG-превью в packs/_preview

Нужны: Pillow (с поддержкой записи DXT), numpy.
"""
from __future__ import annotations

import argparse
import io
import struct
from pathlib import Path

import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parent.parent
PACKS = ROOT / "packs"
TEX = Path("PlatformContent/pc/textures")

# ───────────────────────── DDS ─────────────────────────

DDS_FLAGS = 0x000A1007   # CAPS | HEIGHT | WIDTH | PIXELFORMAT | MIPMAPCOUNT | LINEARSIZE
DDS_CAPS = 0x00401008    # COMPLEX | TEXTURE | MIPMAP


def _encode_level(rgba: np.ndarray, fmt: str) -> bytes:
    """Сжимает один уровень через Pillow и возвращает только данные блоков (без заголовка)."""
    buf = io.BytesIO()
    Image.fromarray(rgba, "RGBA").save(buf, "DDS", pixel_format=fmt)
    data = buf.getvalue()
    header = 128 + (20 if data[84:88] == b"DX10" else 0)
    return data[header:]


def _half(rgba: np.ndarray) -> np.ndarray:
    h, w = rgba.shape[:2]
    if h == 1 and w == 1:
        return rgba
    a = rgba.astype(np.float32)
    if h > 1:
        a = (a[0::2] + a[1::2]) / 2
    if w > 1:
        a = (a[:, 0::2] + a[:, 1::2]) / 2
    return np.clip(a + 0.5, 0, 255).astype(np.uint8)


def write_dds(path: Path, rgba: np.ndarray, fmt: str, pf_flags: int = 0x4, marker: int = 0,
              renormalize_dxt5nm: bool = False) -> None:
    """Пишет DDS с полной цепочкой мипов. fmt: 'DXT1' или 'DXT5'."""
    assert fmt in ("DXT1", "DXT5")
    levels = [rgba]
    while levels[-1].shape[0] > 1 or levels[-1].shape[1] > 1:
        nxt = _half(levels[-1])
        if renormalize_dxt5nm:
            nxt = _renormalize_dxt5nm(nxt)
        levels.append(nxt)

    h, w = rgba.shape[:2]
    block = 8 if fmt == "DXT1" else 16
    linear = max(1, (w + 3) // 4) * max(1, (h + 3) // 4) * block

    header = struct.pack(
        "<4sIIIIIII44sII4sIIIIIIIIII",
        b"DDS ", 124, DDS_FLAGS, h, w, linear, 0, len(levels), b"\0" * 44,
        32, pf_flags, fmt.encode(), marker, 0, 0, 0, 0,
        DDS_CAPS, 0, 0, 0, 0,
    )
    assert len(header) == 128

    path.parent.mkdir(parents=True, exist_ok=True)
    with open(path, "wb") as f:
        f.write(header)
        for level in levels:
            f.write(_encode_level(level, fmt))


# ───────────────────────── Нормали ─────────────────────────

def height_to_normals(height: np.ndarray, strength: float) -> np.ndarray:
    """Бесшовная карта высот → единичные нормали (x, y, z) в [-1, 1]. Y вверх (OpenGL)."""
    dx = (np.roll(height, -1, axis=1) - np.roll(height, 1, axis=1)) * 0.5
    dy = (np.roll(height, -1, axis=0) - np.roll(height, 1, axis=0)) * 0.5
    n = np.stack([-dx * strength, dy * strength, np.ones_like(height)], axis=-1)
    return n / np.linalg.norm(n, axis=-1, keepdims=True)


def to_dxt5nm(normals: np.ndarray, red: int = 255) -> np.ndarray:
    """Раскладка Roblox: R=константа, G=Y, B=0, A=X."""
    h, w = normals.shape[:2]
    out = np.zeros((h, w, 4), np.uint8)
    out[..., 0] = red
    out[..., 1] = np.clip((normals[..., 1] + 1) * 127.5 + 0.5, 0, 255)
    out[..., 3] = np.clip((normals[..., 0] + 1) * 127.5 + 0.5, 0, 255)
    return out


def _renormalize_dxt5nm(rgba: np.ndarray) -> np.ndarray:
    """После усреднения нормали укорачиваются — вытягиваем XY обратно к единичной длине."""
    x = rgba[..., 3].astype(np.float32) / 127.5 - 1
    y = rgba[..., 1].astype(np.float32) / 127.5 - 1
    length = np.sqrt(x * x + y * y)
    scale = np.where(length > 1, 1 / np.maximum(length, 1e-6), 1)
    out = rgba.copy()
    out[..., 3] = np.clip((x * scale + 1) * 127.5 + 0.5, 0, 255)
    out[..., 1] = np.clip((y * scale + 1) * 127.5 + 0.5, 0, 255)
    return out


def periodic_noise(size: int, rng: np.random.Generator, k_low: float, k_high: float, slope: float) -> np.ndarray:
    """Бесшовный шум: белый шум, отфильтрованный по частотам в пространстве Фурье."""
    white = rng.standard_normal((size, size))
    f = np.fft.fft2(white)
    ky = np.fft.fftfreq(size)[:, None] * size
    kx = np.fft.fftfreq(size)[None, :] * size
    k = np.sqrt(kx * kx + ky * ky)
    band = np.where((k >= k_low) & (k <= k_high), 1.0 / np.maximum(k, 1) ** slope, 0.0)
    h = np.real(np.fft.ifft2(f * band))
    return (h - h.mean()) / (h.std() + 1e-9)


# ───────────────────────── Паки ─────────────────────────

def make_hd_plastic(size: int = 1024, seed: int = 7) -> np.ndarray:
    """Тонкая «дорогая» фактура пластика: мелкое зерно + едва заметные крупные волны."""
    rng = np.random.default_rng(seed)
    fine = periodic_noise(size, rng, k_low=size / 16, k_high=size / 2.2, slope=0.6)
    medium = periodic_noise(size, rng, k_low=size / 64, k_high=size / 16, slope=1.2)
    height = fine * 0.55 + medium * 0.45
    return to_dxt5nm(height_to_normals(height, strength=0.55), red=255)


def make_water(frames: int = 25, size: int = 512, seed: int = 3,
               peak_waves: float = 8.0, slope_std: float = 0.33, ripple: float = 0.012) -> list[np.ndarray]:
    """
    Волны из спектра: основная энергия около `peak_waves` волн на тайл (масштаб как у оригинала Roblox,
    но в 512 px вместо 256 — вдвое детальнее) + мягкая направленность ветра + немного мелкой ряби.
    Частоты анимации квантованы, поэтому `frames` кадров зацикливаются без скачка, а текстура бесшовная.
    `slope_std` — средняя крутизна нормалей (у оригинала ~0.33).
    """
    rng = np.random.default_rng(seed)
    ky = np.fft.fftfreq(size)[:, None] * size
    kx = np.fft.fftfreq(size)[None, :] * size
    k = np.sqrt(kx * kx + ky * ky)
    k_safe = np.maximum(k, 1e-6)

    # Спектр наклонов — логнормальный горб вокруг peak_waves; высоты = наклон / k.
    slope_spec = (np.exp(-((np.log(k_safe) - np.log(peak_waves)) ** 2) / (2 * 0.45 ** 2))
                  + ripple * np.exp(-((np.log(k_safe) - np.log(peak_waves * 4)) ** 2) / (2 * 0.5 ** 2)))
    wind = np.array([0.8, 0.6])
    direction = ((1 + (kx * wind[0] + ky * wind[1]) / k_safe) / 2) ** 2 + 0.1
    amplitude = np.sqrt(slope_spec * direction) / k_safe
    amplitude[k == 0] = 0

    h0 = (rng.standard_normal(k.shape) + 1j * rng.standard_normal(k.shape)) * amplitude
    h0_neg = np.conj(np.roll(np.flip(h0), 1, axis=(0, 1)))   # h0(-k)

    # Дисперсия глубокой воды ω ~ sqrt(k); квантуем до целых оборотов за цикл → бесшовная петля.
    turns = np.maximum(1, np.round(np.sqrt(k_safe / peak_waves) * 2))
    out = []
    for i in range(frames):
        phase = 2 * np.pi * turns * i / frames
        height = np.real(np.fft.ifft2(h0 * np.exp(1j * phase) + h0_neg * np.exp(-1j * phase)))
        dx = (np.roll(height, -1, axis=1) - np.roll(height, 1, axis=1)) * 0.5
        dy = (np.roll(height, -1, axis=0) - np.roll(height, 1, axis=0)) * 0.5
        scale = slope_std / (np.sqrt((dx * dx + dy * dy).mean() / 2) + 1e-9)
        out.append(to_dxt5nm(height_to_normals(height, strength=scale), red=41))
    return out


def dxt5nm_preview(rgba: np.ndarray) -> Image.Image:
    """Превью нормалей в привычном сине-фиолетовом виде."""
    x = rgba[..., 3] / 127.5 - 1
    y = rgba[..., 1] / 127.5 - 1
    z = np.sqrt(np.clip(1 - x * x - y * y, 0, 1))
    rgb = np.stack([(x + 1) * 127.5, (y + 1) * 127.5, (z + 1) * 127.5], -1)
    return Image.fromarray(np.clip(rgb, 0, 255).astype(np.uint8))


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--preview", action="store_true", help="сохранить PNG-превью")
    args = parser.parse_args()

    plastic = make_hd_plastic()
    write_dds(PACKS / "HD-Plastic" / TEX / "plastic/normaldetail.dds", plastic, "DXT5",
              pf_flags=0x80000004, marker=893661761, renormalize_dxt5nm=True)
    print("HD-Plastic: готов")

    water = make_water()
    for i, frame in enumerate(water, start=1):
        write_dds(PACKS / "Realistic-Water" / TEX / f"water/normal_{i:02}.dds", frame, "DXT5",
                  renormalize_dxt5nm=True)
    print(f"Realistic-Water: готов ({len(water)} кадров)")

    if args.preview:
        prev = PACKS / "_preview"
        prev.mkdir(parents=True, exist_ok=True)
        dxt5nm_preview(plastic).save(prev / "hd_plastic.png")
        strip = np.concatenate([np.array(dxt5nm_preview(f)) for f in water[:5]], axis=1)
        Image.fromarray(strip).save(prev / "water_frames_1-5.png")
        print(f"Превью: {prev}")


if __name__ == "__main__":
    main()
