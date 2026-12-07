"""Генерирует звуки SwatTrap через ElevenLabs Sound Effects API.

Ключ берётся из строки ELEVENLABS_API_KEY=... в файле .env в корне проекта и нигде не выводится.
Промпты и длительности — tools/sound_prompts.json. Результат — ui/sounds/<имя>.wav (44.1 кГц, 16 бит).

Запуск:  python tools/gen_sounds.py            — все звуки
         python tools/gen_sounds.py click hover — только указанные
Нужен ffmpeg в PATH (обрезка тишины, длина, плавный хвост, нормализация пика).
"""
import json
import pathlib
import re
import subprocess
import sys
import tempfile
import urllib.error
import urllib.request

ROOT = pathlib.Path(__file__).resolve().parent.parent
API = "https://api.elevenlabs.io/v1/sound-generation?output_format=mp3_44100_192"


def read_key():
    env = ROOT / ".env"
    if not env.exists():
        sys.exit("Нет файла .env в корне проекта.")
    for line in env.read_text(encoding="utf-8-sig").splitlines():
        m = re.match(r"\s*ELEVENLABS_API_KEY\s*=\s*(.*)\s*$", line)
        if m:
            key = m.group(1).strip().strip('"').strip("'")
            if key:
                return key
    sys.exit("Строка ELEVENLABS_API_KEY в .env пустая.")


def generate(key, prompt, seconds):
    body = json.dumps({
        "text": prompt,
        "duration_seconds": max(0.5, min(22.0, seconds)),
        "prompt_influence": 0.6,
    }).encode()
    req = urllib.request.Request(API, data=body, method="POST", headers={
        "xi-api-key": key,
        "Content-Type": "application/json",
        "Accept": "audio/mpeg",
    })
    try:
        with urllib.request.urlopen(req, timeout=120) as r:
            return r.read()
    except urllib.error.HTTPError as e:
        detail = e.read().decode("utf-8", "replace")[:400]
        raise RuntimeError(f"HTTP {e.code}: {detail}") from None


def peak_db(path):
    out = subprocess.run(["ffmpeg", "-hide_banner", "-i", str(path), "-af", "volumedetect", "-f", "null", "-"],
                         capture_output=True, text=True).stderr
    m = re.search(r"max_volume:\s*(-?[\d.]+) dB", out)
    return float(m.group(1)) if m else 0.0


def finish(mp3, wav, dur):
    """Срезает тишину в начале, обрезает до нужной длины с плавным хвостом и выводит пик на -1 dBFS."""
    fade = max(0.01, dur * 0.25)
    with tempfile.TemporaryDirectory() as tmp:
        raw = pathlib.Path(tmp) / "raw.wav"
        subprocess.run([
            "ffmpeg", "-hide_banner", "-loglevel", "error", "-y", "-i", str(mp3),
            "-af", f"silenceremove=start_periods=1:start_threshold=-48dB:start_silence=0.004,"
                   f"atrim=0:{dur},afade=t=in:d=0.002,afade=t=out:st={max(0.0, dur - fade)}:d={fade}",
            "-ar", "44100", "-c:a", "pcm_s16le", str(raw),
        ], check=True)
        gain = -1.0 - peak_db(raw)
        subprocess.run([
            "ffmpeg", "-hide_banner", "-loglevel", "error", "-y", "-i", str(raw),
            "-af", f"volume={gain:.2f}dB", "-c:a", "pcm_s16le", str(wav),
        ], check=True)


def main():
    spec = json.loads((ROOT / "tools" / "sound_prompts.json").read_text(encoding="utf-8"))["sounds"]
    only = set(sys.argv[1:])
    key = read_key()
    out_dir = ROOT / "ui" / "sounds"
    out_dir.mkdir(parents=True, exist_ok=True)
    raw_dir = ROOT / "build" / "sounds_raw"
    raw_dir.mkdir(parents=True, exist_ok=True)
    failed = []
    for s in spec:
        name = s["file"].removesuffix(".wav")
        if only and name not in only:
            continue
        if len(s["prompt"]) > 450:
            print(f"{name}: промпт длиннее 450 символов, пропуск")
            failed.append(name)
            continue
        try:
            mp3 = raw_dir / f"{name}.mp3"
            mp3.write_bytes(generate(key, s["prompt"], s["gen"]))
            finish(mp3, out_dir / s["file"], s["duration"])
            print(f"{name}: готово ({s['duration']} с)")
        except Exception as e:  # noqa: BLE001 — продолжаем с остальными звуками
            print(f"{name}: ошибка — {e}")
            failed.append(name)
    if failed:
        print("Не получилось:", ", ".join(failed))
        sys.exit(1)


if __name__ == "__main__":
    main()
