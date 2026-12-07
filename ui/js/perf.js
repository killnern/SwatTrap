// Производительность: счётчик F3, замеры (средний FPS и 1 % худших кадров), адаптивное качество.
// Качество 4 → 0: сначала убирается пыль, потом лучи, потом капли, потом блум.

const N = 1024;
const ring = new Float32Array(N);     // последние интервалы кадров, мс
let head = 0, filled = 0;
const sortBuf = new Float32Array(8192);

// Записи замеров: label → { buf, n }
const recs = new Map();

let el = null, visible = false, lastText = 0;
let quality = 4, auto = true, onQuality = () => {};
let windowSum = 0, windowN = 0, windowT = 0, lowStreak = 0, highStreak = 0, cooldown = 0;
let hz = 0;
const hzSamples = new Float32Array(240);
let hzN = 0;

export function init(o) {
  el = o.el;
  onQuality = o.onQuality;
}

export function setVisible(v) { visible = v; el.hidden = !v; }
export function isVisible() { return visible; }
export function setMode(m) {
  auto = m === 'auto';
  if (!auto) { quality = +m; onQuality(quality); }
  lowStreak = highStreak = 0;
}
export function getQuality() { return quality; }
export function refreshRate() { return hz; }

/** Порог «тормозит»: 110 FPS на мониторах 120+ Гц, иначе 90 % от частоты экрана. */
function target() {
  if (!hz) return 0;
  return hz >= 118 ? 110 : hz * 0.9;
}

function stats(buf, n) {
  if (!n) return { avg: 0, low1: 0, frames: 0 };
  let sum = 0;
  for (let i = 0; i < n; i++) { sum += buf[i]; sortBuf[i] = buf[i]; }
  const s = sortBuf.subarray(0, n).sort();
  // 1 % low: средний FPS по 1 % самых долгих кадров
  const k = Math.max(1, Math.floor(n * 0.01));
  let worst = 0;
  for (let i = n - k; i < n; i++) worst += s[i];
  return { avg: 1000 / (sum / n), low1: 1000 / (worst / k), frames: n };
}

export function frame(ms, info) {
  ring[head] = ms; head = (head + 1) % N; filled = Math.min(N, filled + 1);
  for (const r of recs.values()) if (r.n < r.buf.length) r.buf[r.n++] = ms;

  // Частота экрана: медиана первых 240 кадров
  if (!hz && ms > 2 && ms < 60) {
    hzSamples[hzN++] = ms;
    if (hzN === hzSamples.length) {
      const s = hzSamples.slice().sort();
      hz = Math.round(1000 / s[hzN >> 1]);
    }
  }

  // Адаптивное качество: окна по 2 с
  windowSum += ms; windowN++; windowT += ms;
  if (cooldown > 0) cooldown -= ms;
  if (windowT >= 2000) {
    const fps = 1000 / (windowSum / windowN);
    const tg = target();
    if (auto && tg && cooldown <= 0 && !document.hidden) {
      if (fps < tg) { lowStreak++; highStreak = 0; } else if (fps > tg + 6) { highStreak++; lowStreak = 0; } else { lowStreak = highStreak = 0; }
      if (lowStreak >= 2 && quality > 0) { quality--; onQuality(quality); lowStreak = 0; cooldown = 3000; }
      if (highStreak >= 8 && quality < 4) { quality++; onQuality(quality); highStreak = 0; cooldown = 6000; }
    }
    windowSum = windowN = windowT = 0;
  }

  if (visible && performance.now() - lastText > 250) {
    lastText = performance.now();
    const st = stats(ring, filled);
    const inf = info();
    const names = ['низкое: без блума', 'без капель', 'без лучей', 'без пыли', 'полное'];
    el.textContent =
      `FPS      ${st.avg.toFixed(0)}\n1% low   ${st.low1.toFixed(0)}\nкадр     ${ms.toFixed(2)} мс\nэкран    ${hz ? hz + ' Гц' : '…'}\nкачество ${quality} (${names[quality]})${auto ? ' авто' : ''}\nчастицы  ${inf.sprites} / осколки ${inf.shards}`;
  }
}

/** Начать запись кадров под меткой (интро, покой, переключение). */
export function start(label, max = 8192) { recs.set(label, { buf: new Float32Array(max), n: 0 }); }
export function stop(label) {
  const r = recs.get(label);
  if (!r) return null;
  recs.delete(label);
  const s = stats(r.buf, r.n);
  return { label, avg: +s.avg.toFixed(1), low1: +s.low1.toFixed(1), frames: s.frames, hz };
}
