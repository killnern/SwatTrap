// Интро ~4,6 с, без пропуска. Время берётся из часов AudioContext, поэтому звук и картинка не расходятся.
// Два стиля:
//  chrome — «Хром во тьме»: полосы света пробегают по краям логотипа и проявляют его по частям,
//           потом загораются глаза и вспышка открывает логотип целиком.
//  horror — «Хоррор-вспышки»: тьма, рваные вспышки света, в каждой демон ближе;
//           потом в темноте загораются только глаза, удар — и логотип виден.
// В конце логотип летит в шапку по чёрному экрану и только потом появляется интерфейс.

import * as audio from './audio.js';
import { $ } from './ui.js';

const EYE_L = [0.39, 0.545], EYE_R = [0.61, 0.545];

let running = null;

export function isRunning() { return !!running; }
/** Только для закрытия программы во время интро. Пользователь интро не пропускает. */
export function abort() { if (running) running.finish(true); }

const clamp01 = (x) => Math.max(0, Math.min(1, x));
const easeOut3 = (x) => 1 - Math.pow(1 - x, 3);
const easeInOut = (x) => (x < 0.5 ? 4 * x * x * x : 1 - Math.pow(-2 * x + 2, 3) / 2);
const beat = (t, at) => { const d = t - at; return d < 0 ? 0 : Math.exp(-d * 9) + (d > 0.17 ? Math.exp(-(d - 0.17) * 9) * 0.7 : 0); };

/** Ждёт клика, если браузер не дал звук без жеста (в программе звук разрешён сразу). */
async function gate() {
  if (await audio.resume()) return;
  const g = $('#intro-gate');
  g.hidden = false;
  await new Promise((r) => g.addEventListener('click', r, { once: true }));
  g.hidden = true;
  await audio.resume();
}

// Сценарии. Время в секундах от начала.
const SCRIPTS = {
  chrome: {
    full: {
      // t — начало прохода, d — длительность, a — угол полосы, rev — справа налево, rest — сколько логотипа остаётся видно после
      sweeps: [{ t: 0.45, d: 0.8, a: 118, rest: 0.06 }, { t: 1.3, d: 0.8, a: 62, rev: true, rest: 0.12 }, { t: 2.1, d: 0.75, a: 96, rest: 0.18 }],
      eyes: [2.8, 3.15], reveal: 3.15, fly: 3.75, flyDur: 0.5, end: 4.65, drone: true,
    },
    short: {
      sweeps: [{ t: 0.05, d: 0.5, a: 110, rest: 0.15 }],
      eyes: [0.45, 0.65], reveal: 0.7, fly: 1.05, flyDur: 0.4, end: 1.8, drone: false,
    },
  },
  horror: {
    full: {
      flashes: [{ t: 0.75, s: 0.6, a: 0.32 }, { t: 1.4, s: 0.72, a: 0.45 }, { t: 1.95, s: 0.84, a: 0.6 }, { t: 2.4, s: 0.95, a: 0.75 }],
      eyes: [2.75, 3.2], reveal: 3.2, fly: 3.8, flyDur: 0.5, end: 4.7, drone: true,
    },
    short: {
      flashes: [{ t: 0.08, s: 0.8, a: 0.5 }, { t: 0.32, s: 0.92, a: 0.7 }],
      eyes: [0.45, 0.7], reveal: 0.75, fly: 1.1, flyDur: 0.4, end: 1.85, drone: false,
    },
  },
};

/**
 * @param {{mode:'full'|'short'|'off', style:'chrome'|'horror', fx, bg, reveal:Function, onDone:Function}} o
 * reveal() показывает интерфейс (панели поднимаются).
 */
export async function play(o) {
  const body = document.body;
  if (o.mode === 'off') {
    audio.resume(); // не ждём: без жеста браузер может не включить звук вовсе
    o.reveal(false);
    o.onDone();
    return;
  }
  body.classList.add('intro');
  await gate();

  const ctx = audio.context();
  // Источник времени выбирается один раз: часы звука, если звук идёт, иначе обычный таймер.
  const audioClock = !!(ctx && ctx.state === 'running');
  let now = audioClock ? () => ctx.currentTime : () => performance.now() / 1000;
  const t0 = now() + 0.08;
  // Для проверки кадров: ?introAt=2.84 держит интро в этой секунде (звук при этом не играет)
  const frozen = parseFloat(new URLSearchParams(location.search).get('introAt'));
  if (frozen >= 0) now = () => t0 + frozen;

  const style = o.style === 'horror' ? 'horror' : 'chrome';
  const short = o.mode === 'short';
  const S = SCRIPTS[style][short ? 'short' : 'full'];
  const bus = audio.bus();
  const fx = o.fx;

  const intro = $('#intro'), stage = $('#intro-stage'), logo = $('#intro-logo'), sweep = $('#intro-sweep'), shine = $('#intro-shine');
  const eyeL = $('#eye-l'), eyeR = $('#eye-r'), header = $('#header-logo');
  const W = innerWidth, H = innerHeight, cx = W / 2, cy = H / 2;
  for (const el of [logo, sweep, shine]) el.style.opacity = '0';
  const lw = logo.offsetWidth, lh = logo.offsetHeight;
  const ex = (p) => (p[0] - 0.5) * lw, ey = (p) => (p[1] - 0.5) * lh;
  const eLx = ex(EYE_L), eLy = ey(EYE_L), eRx = ex(EYE_R), eRy = ey(EYE_R);

  // ── Звук: всё расписано заранее по часам аудио ──
  const at = (name, t, gain = 1) => (frozen >= 0 ? 0 : audio.play(name, { at: t0 + t, out: bus, gain }));
  if (S.drone) { at('intro_drone', 0.0); at('intro_heartbeat', 0.2, 0.8); }
  if (S.sweeps) S.sweeps.forEach((w, i) => at('intro_sweep', w.t, 0.8 + i * 0.1));
  if (S.flashes) S.flashes.forEach((f, i) => at('intro_flicker', f.t, 0.7 + i * 0.12));
  at('intro_eyes', S.eyes[0] - 0.05);
  at('intro_reveal', S.reveal);
  at('intro_boom', S.reveal, style === 'horror' ? 0.9 : 0.6);
  at('intro_whoosh', S.fly);
  for (let i = 0; i < 4; i++) at('intro_ticks', S.fly + S.flyDur + 0.05 + i * 0.09);

  const fired = new Set();
  const once = (key, t, T, fn) => { if (T >= t && !fired.has(key)) { fired.add(key); fn(); } };
  let raf = 0, done = false, flown = false;

  function flyToHeader(dur) {
    if (flown) return;
    flown = true;
    header.style.opacity = '0';
    // Шапку нужно знать заранее: интерфейс уже свёрстан под заставкой, просто не виден.
    const hr = header.getBoundingClientRect();
    const lr = logo.getBoundingClientRect();
    const sx = hr.width / lr.width, sy = hr.height / lr.height;
    const dx = hr.left + hr.width / 2 - (lr.left + lr.width / 2), dy = hr.top + hr.height / 2 - (lr.top + lr.height / 2);
    logo.style.opacity = '1';
    for (const el of [sweep, shine, eyeL, eyeR]) el.style.opacity = '0';
    stage.style.transform = '';
    logo.animate([
      { transform: 'translate(-50%, -50%)' },
      { transform: `translate(calc(-50% + ${dx}px), calc(-50% + ${dy}px)) scale(${sx}, ${sy})` },
    ], { duration: dur * 1000, easing: 'cubic-bezier(.6,0,.2,1)', fill: 'forwards' });
    // Экран остаётся чёрным, пока логотип не сядет в шапку; потом тьма уходит и поднимаются панели.
    setTimeout(() => {
      header.style.opacity = '';
      logo.style.visibility = 'hidden';
      o.reveal(true);
      intro.animate([{ backgroundColor: '#000' }, { backgroundColor: 'rgba(0,0,0,0)' }], { duration: 380, easing: 'ease-out', fill: 'forwards' });
      header.animate([{ filter: 'brightness(3) drop-shadow(0 0 14px #fff)' }, { filter: '' }], { duration: 450 });
      if (fx) { const r = header.getBoundingClientRect(); fx.glint(r.left + r.width / 2, r.top + r.height / 2, 80, 0.9, 0.5); }
    }, dur * 1000);
  }

  function revealBurst(strong) {
    shine.style.opacity = '1';
    shine.animate([
      { opacity: 0, backgroundPosition: '0 0, 130% 0' },
      { opacity: 1, offset: 0.08 },
      { opacity: 0.8, backgroundPosition: '0 0, -30% 0', offset: 0.55 },
      { opacity: 0, backgroundPosition: '0 0, -30% 0' },
    ], { duration: short ? 650 : 1100, easing: 'cubic-bezier(.2,.7,.3,1)', fill: 'forwards' });
    logo.animate([
      { filter: `brightness(${strong ? 2.8 : 2.2}) drop-shadow(0 0 24px rgba(255,255,255,.9))` },
      { filter: 'brightness(1) drop-shadow(0 0 6px rgba(255,255,255,.45))' },
    ], { duration: 1000, easing: 'ease-out', fill: 'forwards' });
    if (fx) {
      fx.glint(cx + lw * 0.27, cy - lh * 0.43, Math.min(W, H) * 0.22, 1, 0.9);
      fx.glint(cx + eLx, cy + eLy, 70, 0.9, 0.5);
      fx.glint(cx + eRx, cy + eRy, 70, 0.9, 0.5);
      fx.flare(cx, cy + eLy, Math.min(W * 1.2, 1700), 0.9, 0.9);
      fx.ring(cx, cy, Math.max(W, H) * 0.7, 0.8, strong ? 0.5 : 0.3);
      if (strong) fx.sparks(cx, cy, 26, 1.1);
    }
    if (strong) {
      body.classList.add('shake');
      setTimeout(() => body.classList.remove('shake'), 430);
    }
  }

  function frame() {
    if (done) return;
    step(now() - t0);
    raf = requestAnimationFrame(frame);
  }

  function step(T) {
    let op = 0, scale = 1, sweepOp = 0, mask = null, dx = 0;
    const hb = S.drone ? beat(T, 0.2) : 0;

    if (S.sweeps) {
      // Остаток после пройденных полос + текущая полоса света
      for (const w of S.sweeps) {
        const k = (T - w.t) / w.d;
        if (k >= 1) op = Math.max(op, w.rest);
        else if (k >= 0) {
          op = Math.max(op, w.rest * easeOut3(k));
          const p = easeInOut(k);
          const pos = (w.rev ? p : 1 - p) * 100;
          mask = { a: w.a, pos };
          sweepOp = Math.min(1, k * 6, (1 - k) * 6);
        }
      }
      scale = 1 + hb * 0.008 + clamp01(T / S.reveal) * 0.03;
    }

    if (S.flashes) {
      // Рваная вспышка: вкл — выкл — вкл с затуханием, между вспышками полная тьма
      for (const f of S.flashes) {
        const d = T - f.t;
        if (d >= 0 && d < 0.2) {
          const on = d < 0.035 ? 1 : d < 0.065 ? 0.15 : d < 0.09 ? 0.9 : Math.max(0, 1 - (d - 0.09) / 0.11);
          op = f.a * on;
          scale = f.s;
          dx = Math.sin(f.t * 91) * 6;
        }
      }
      S.flashes.forEach((f, i) => once('flash' + i, f.t, T, () => {
        if (fx) fx.glow(cx, cy, Math.min(W, H) * 0.9 * f.s, 0.22 + i * 0.05, 0.25);
      }));
    }

    // Глаза
    const e = easeInOut(clamp01((T - S.eyes[0]) / (S.eyes[1] - S.eyes[0])));
    const flick = e > 0 && e < 1 ? 0.85 + 0.15 * Math.sin(T * 53) * Math.sin(T * 17) : 1;
    let eyeA = e * flick, eyeS = 0.4 + 0.6 * e;
    if (S.flashes && T >= S.eyes[0] && T < S.reveal) { op = 0; scale = 1.04; }

    once('reveal', S.reveal, T, () => revealBurst(style === 'horror'));
    if (T >= S.reveal) {
      const k = clamp01((T - S.reveal) / 0.35);
      op = 1;
      scale = style === 'horror' ? 1.06 - 0.06 * easeOut3(k) : 1.03 - 0.03 * easeOut3(k);
      eyeA = 1 + (1 - k) * 0.7;
      eyeS = 1 + (1 - k) * 0.5;
      sweepOp = 0;
    }

    once('fly', S.fly, T, () => flyToHeader(S.flyDur));
    once('end', S.end, T, () => finish(false));

    if (!flown) {
      logo.style.opacity = String(op);
      stage.style.transform = `translateX(${dx}px) scale(${scale})`;
      sweep.style.opacity = String(sweepOp);
      if (mask) {
        sweep.style.setProperty('--ang', mask.a + 'deg');
        sweep.style.webkitMaskPosition = sweep.style.maskPosition = `${mask.pos}% ${mask.pos}%`;
      }
      eyeL.style.opacity = eyeR.style.opacity = String(Math.min(1.7, eyeA));
      eyeL.style.transform = `translate(${eLx}px, ${eLy}px) scale(${eyeS})`;
      eyeR.style.transform = `translate(${eRx}px, ${eRy}px) scale(${eyeS})`;
    }
  }

  function finish(aborted) {
    if (done) return;
    done = true;
    cancelAnimationFrame(raf);
    running = null;
    if (aborted) {
      audio.fadeBus(bus, 0.1);
      if (fx) fx.clearAll();
      if (!flown) { flown = true; o.reveal(true); }
      header.style.opacity = '';
    }
    for (const el of [logo, intro, shine]) for (const a of el.getAnimations()) a.cancel();
    body.classList.remove('intro', 'shake');
    for (const el of [logo, sweep, shine, stage]) el.style.cssText = '';
    eyeL.style.opacity = eyeR.style.opacity = '0';
    if (o.bg) o.bg.st.pulse = 0.5;
    o.onDone();
  }

  running = { finish };
  raf = requestAnimationFrame(frame);
}

/** Обратное интро при выходе (~0,9 с), потом cb(). */
export function outro({ fx, bg }, cb, { silent = false } = {}) {
  const body = document.body;
  if (!silent) audio.play('exit');
  body.classList.add('sinking');
  const header = $('#header-logo');
  const hr = header.getBoundingClientRect();
  const intro = $('#intro'), logo = $('#intro-logo');
  body.classList.add('intro');
  intro.style.cursor = 'default';
  intro.animate([{ backgroundColor: 'rgba(0,0,0,0)' }, { backgroundColor: 'rgba(0,0,0,1)' }], { duration: 600, fill: 'forwards', delay: 150 });
  const lr = logo.getBoundingClientRect();
  const sx = hr.width / lr.width, sy = hr.height / lr.height;
  const dx = hr.left + hr.width / 2 - (lr.left + lr.width / 2), dy = hr.top + hr.height / 2 - (lr.top + lr.height / 2);
  header.style.opacity = '0';
  logo.style.opacity = '1';
  const a = logo.animate([
    { transform: `translate(calc(-50% + ${dx}px), calc(-50% + ${dy}px)) scale(${sx}, ${sy})` },
    { transform: 'translate(-50%, -50%)' },
  ], { duration: 380, easing: 'cubic-bezier(.6,0,.2,1)', fill: 'forwards' });
  a.onfinish = () => {
    const r = logo.getBoundingClientRect();
    logo.style.opacity = '0';
    if (fx) fx.logoShards({ x: r.left, y: r.top, w: r.width, h: r.height }, -1, 0.42);
    setTimeout(() => {
      if (fx) { fx.glint(innerWidth / 2, innerHeight / 2, 220, 1, 0.35); fx.ring(innerWidth / 2, innerHeight / 2, 260, 0.5, 0.3); }
    }, 380);
  };
  const t0 = performance.now();
  const fade = () => {
    const k = Math.min(1, (performance.now() - t0) / 850);
    if (bg) bg.st.fade = 1 - k;
    if (k < 1) requestAnimationFrame(fade);
  };
  requestAnimationFrame(fade);
  setTimeout(cb, 920);
}
