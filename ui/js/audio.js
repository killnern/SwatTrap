// Звук: всё синтезируется Web Audio. Если есть ui/sounds/<имя>.wav — играет файл.
// Список и описание каждого звука — SOUNDS.md в корне проекта.

const NAMES = [
  'intro_drone', 'intro_heartbeat', 'intro_sweep', 'intro_eyes', 'intro_reveal', 'intro_boom', 'intro_flicker',
  'intro_whoosh', 'intro_ticks', 'hover', 'click', 'switch', 'open', 'close',
  'toggle_on', 'toggle_off', 'slider', 'success', 'error', 'notify', 'launch',
  'exit',
];

// Громкость каждого звука (tools/sound_prompts.json, SOUNDS.md)
const LEVEL = {
  intro_drone: 0.6, intro_heartbeat: 0.7, intro_sweep: 0.55, intro_eyes: 0.6, intro_reveal: 0.6, intro_boom: 0.65,
  intro_flicker: 0.5, intro_whoosh: 0.55, intro_ticks: 0.3, hover: 0.15, click: 0.4, switch: 0.22,
  open: 0.4, close: 0.4, toggle_on: 0.32, toggle_off: 0.32, slider: 0.14, success: 0.4,
  error: 0.4, notify: 0.38, launch: 0.5, exit: 0.55,
};

let ctx = null;
let master, comp, reverb, reverbIn, noiseBuf;
const files = {};
let volume = +(localStorage.getItem('st.volume') ?? 0.4);
let muted = localStorage.getItem('st.mute') === '1';
let lastHover = 0;

export function context() { return ctx; }
export function getVolume() { return volume; }
export function isMuted() { return muted; }

export function init() {
  if (ctx) return ctx;
  const AC = window.AudioContext || window.webkitAudioContext;
  if (!AC) return null;
  ctx = new AC({ latencyHint: 'interactive' });

  master = ctx.createGain();
  comp = ctx.createDynamicsCompressor();
  comp.threshold.value = -14; comp.knee.value = 10; comp.ratio.value = 4; comp.attack.value = 0.003; comp.release.value = 0.2;
  master.connect(comp).connect(ctx.destination);
  applyVolume();

  // Шум на 2 с, один на все звуки
  noiseBuf = ctx.createBuffer(1, ctx.sampleRate * 2, ctx.sampleRate);
  const d = noiseBuf.getChannelData(0);
  for (let i = 0; i < d.length; i++) d[i] = Math.random() * 2 - 1;

  // Реверберация: синтезированный импульс (затухающий шум), стерео
  reverb = ctx.createConvolver();
  const len = Math.floor(ctx.sampleRate * 2.6);
  const ir = ctx.createBuffer(2, len, ctx.sampleRate);
  for (let ch = 0; ch < 2; ch++) {
    const x = ir.getChannelData(ch);
    for (let i = 0; i < len; i++) x[i] = (Math.random() * 2 - 1) * Math.pow(1 - i / len, 3.2);
  }
  reverb.buffer = ir;
  reverbIn = ctx.createGain();
  reverbIn.gain.value = 0.32;
  reverbIn.connect(reverb).connect(master);

  return ctx;
}

/** Готовые файлы из ui/sounds (список даёт программа, чтобы не запрашивать отсутствующие). */
export async function loadFiles(available) {
  if (!ctx || !available) return;
  const want = available.map((f) => f.replace(/\.wav$/i, '')).filter((n) => NAMES.includes(n));
  await Promise.all(want.map(async (n) => {
    try {
      const r = await fetch(`sounds/${n}.wav`, { cache: 'force-cache' });
      if (!r.ok) return;
      files[n] = await ctx.decodeAudioData(await r.arrayBuffer());
    } catch { /* файла нет — синтез */ }
  }));
}

function applyVolume() {
  if (!master) return;
  const v = muted ? 0 : volume;
  master.gain.setTargetAtTime(v * 1.6, ctx.currentTime, 0.03);
}

export function setVolume(v) { volume = Math.max(0, Math.min(1, v)); localStorage.setItem('st.volume', String(volume)); applyVolume(); }
export function setMuted(m) { muted = !!m; localStorage.setItem('st.mute', muted ? '1' : '0'); applyVolume(); }

export async function resume() {
  if (!ctx) init();
  if (ctx && ctx.state === 'suspended') { try { await ctx.resume(); } catch { /* нет жеста */ } }
  return ctx && ctx.state === 'running';
}

// ───────────── Примитивы ─────────────

const rnd = (a, b) => a + Math.random() * (b - a);
const pitchVar = (amount = 0.045) => 1 + rnd(-amount, amount);

function env(g, t, a, peak, dec, end = 0.0001) {
  g.gain.setValueAtTime(0.0001, t);
  g.gain.exponentialRampToValueAtTime(peak, t + a);
  g.gain.exponentialRampToValueAtTime(end, t + a + dec);
}

function osc(type, f, t, dur, out, peak, a = 0.004, r = 1) {
  const o = ctx.createOscillator();
  const g = ctx.createGain();
  o.type = type;
  o.frequency.setValueAtTime(f * r, t);
  env(g, t, a, peak, dur);
  o.connect(g).connect(out);
  o.start(t); o.stop(t + a + dur + 0.05);
  return o;
}

function noise(t, dur, out, peak, filterType, freq, q = 1, a = 0.002) {
  const s = ctx.createBufferSource();
  s.buffer = noiseBuf;
  s.loop = true;
  const f = ctx.createBiquadFilter();
  f.type = filterType; f.frequency.setValueAtTime(freq, t); f.Q.value = q;
  const g = ctx.createGain();
  env(g, t, a, peak, dur);
  s.connect(f).connect(g).connect(out);
  s.start(t, Math.random() * 1.5); s.stop(t + a + dur + 0.05);
  return { s, f, g };
}

function shaper(amount) {
  const ws = ctx.createWaveShaper();
  const n = 1024, c = new Float32Array(n);
  for (let i = 0; i < n; i++) { const x = (i / n) * 2 - 1; c[i] = Math.tanh(x * amount); }
  ws.curve = c;
  return ws;
}

function bell(f, t, out, peak, dur, r) {
  // Звон стекла: основной тон и негармоничные обертоны
  [1, 2.76, 5.4, 8.93].forEach((m, i) => osc('sine', f * m, t, dur / (1 + i * 0.8), out, peak / (1 + i * 1.6), 0.002, r));
}

// ───────────── Рецепты ─────────────
// Каждая функция: (t — время старта, out — узел, r — множитель высоты)

const SYN = {
  intro_drone(t, out) {
    const lp = ctx.createBiquadFilter(); lp.type = 'lowpass'; lp.frequency.value = 140;
    const g = ctx.createGain();
    g.gain.setValueAtTime(0.0001, t);
    g.gain.exponentialRampToValueAtTime(0.9, t + 0.9);
    g.gain.setValueAtTime(0.9, t + 2.0);
    g.gain.exponentialRampToValueAtTime(0.6, t + 2.28);
    lp.connect(g).connect(out);
    [[38, 'sawtooth', .5], [38.7, 'sawtooth', .5], [76.3, 'sine', .3], [19, 'sine', .6]].forEach(([f, type, v]) => {
      const o = ctx.createOscillator(); o.type = type; o.frequency.value = f;
      const og = ctx.createGain(); og.gain.value = v;
      o.connect(og).connect(lp); o.start(t); o.stop(t + 2.4);
    });
    const n = noise(t, 2.3, out, 0.25, 'lowpass', 220, 0.7, 0.8);
    n.g.gain.setValueAtTime(0.25, t + 2.1);
  },
  intro_heartbeat(t, out, r) {
    const thump = (tt, v) => {
      const o = ctx.createOscillator(); const g = ctx.createGain();
      o.frequency.setValueAtTime(78 * r, tt); o.frequency.exponentialRampToValueAtTime(38, tt + 0.13);
      env(g, tt, 0.006, v, 0.24);
      o.connect(g).connect(out); o.start(tt); o.stop(tt + 0.32);
      noise(tt, 0.05, out, v * 0.25, 'lowpass', 500, 0.8);
    };
    thump(t, 1); thump(t + 0.17, 0.7);
  },
  intro_eyes(t, out, r) {
    // Глаза разгораются: тёмный гул поднимается и раскрывается в холодный стеклянный тон
    const d = 1.3;
    const wet = ctx.createGain(); wet.connect(out); wet.connect(reverbIn);
    const lp = ctx.createBiquadFilter(); lp.type = 'lowpass'; lp.Q.value = 3;
    lp.frequency.setValueAtTime(160, t); lp.frequency.exponentialRampToValueAtTime(3800, t + d);
    const g = ctx.createGain();
    g.gain.setValueAtTime(0.0001, t); g.gain.exponentialRampToValueAtTime(0.55, t + d * 0.9); g.gain.exponentialRampToValueAtTime(0.0001, t + d + 0.9);
    lp.connect(g).connect(wet);
    [[55, 'sawtooth'], [55.4, 'sawtooth'], [110.2, 'triangle'], [220 * r, 'sine'], [660 * r, 'sine']].forEach(([f, type]) => {
      const o = ctx.createOscillator(); o.type = type; o.frequency.setValueAtTime(f, t); o.frequency.exponentialRampToValueAtTime(f * 1.06, t + d);
      o.connect(lp); o.start(t); o.stop(t + d + 1);
    });
    const n = noise(t, d, wet, 0.2, 'bandpass', 900, 2, d * 0.9);
    n.f.frequency.exponentialRampToValueAtTime(6000, t + d);
    osc('sine', 1760 * r, t + d * 0.82, 0.9, wet, 0.08, 0.15);
  },
  intro_sweep(t, out, r) {
    // Мягкий проход луча света слева направо
    const d = 0.75;
    const s = ctx.createBufferSource(); s.buffer = noiseBuf; s.loop = true;
    const f = ctx.createBiquadFilter(); f.type = 'bandpass'; f.Q.value = 0.9;
    f.frequency.setValueAtTime(300 * r, t); f.frequency.exponentialRampToValueAtTime(1600 * r, t + d * 0.5); f.frequency.exponentialRampToValueAtTime(500, t + d);
    const g = ctx.createGain(); g.gain.setValueAtTime(0.0001, t); g.gain.exponentialRampToValueAtTime(0.7, t + d * 0.5); g.gain.exponentialRampToValueAtTime(0.0001, t + d);
    const p = ctx.createStereoPanner(); p.pan.setValueAtTime(-0.8, t); p.pan.linearRampToValueAtTime(0.8, t + d);
    s.connect(f).connect(g).connect(p).connect(out); p.connect(reverbIn); s.start(t); s.stop(t + d + 0.02);
  },
  intro_reveal(t, out, r) {
    // Раскрытие: мягкий бас и воздушное сияние
    const wet = ctx.createGain(); wet.connect(out); wet.connect(reverbIn);
    const o = ctx.createOscillator(); const g = ctx.createGain();
    o.frequency.setValueAtTime(70, t); o.frequency.exponentialRampToValueAtTime(42, t + 1.2);
    g.gain.setValueAtTime(0.0001, t); g.gain.exponentialRampToValueAtTime(0.8, t + 0.06); g.gain.exponentialRampToValueAtTime(0.0001, t + 1.6);
    o.connect(g).connect(out); o.start(t); o.stop(t + 1.7);
    const n = noise(t, 1.6, wet, 0.25, 'bandpass', 2500 * r, 0.6, 0.08);
    n.f.frequency.exponentialRampToValueAtTime(7000, t + 1.4);
    [523.3, 784, 1046.5].forEach((f, i) => osc('sine', f * r, t + i * 0.03, 1.4, wet, 0.06, 0.12));
  },
  intro_flicker(t, out, r) {
    // Мигание света: глухой электрический трепет и мягкий удар
    const o = ctx.createOscillator(); o.type = 'sawtooth'; o.frequency.value = 100 * r;
    const lp = ctx.createBiquadFilter(); lp.type = 'lowpass'; lp.frequency.value = 700;
    const g = ctx.createGain(); g.gain.setValueAtTime(0.0001, t);
    for (let i = 0; i < 6; i++) { g.gain.setValueAtTime(i % 2 ? 0.02 : 0.25, t + i * 0.035); }
    g.gain.exponentialRampToValueAtTime(0.0001, t + 0.3);
    o.connect(lp).connect(g).connect(out); o.start(t); o.stop(t + 0.32);
    const b = ctx.createOscillator(); const bg = ctx.createGain();
    b.frequency.setValueAtTime(90, t); b.frequency.exponentialRampToValueAtTime(45, t + 0.15);
    env(bg, t, 0.004, 0.6, 0.2); b.connect(bg).connect(out); b.start(t); b.stop(t + 0.3);
  },
  intro_whoosh(t, out, r) {
    const d = 0.45;
    const s = ctx.createBufferSource(); s.buffer = noiseBuf; s.loop = true;
    const f = ctx.createBiquadFilter(); f.type = 'bandpass'; f.Q.value = 1.4;
    f.frequency.setValueAtTime(350 * r, t); f.frequency.exponentialRampToValueAtTime(3200 * r, t + d * 0.45); f.frequency.exponentialRampToValueAtTime(260, t + d);
    const g = ctx.createGain(); g.gain.setValueAtTime(0.001, t); g.gain.exponentialRampToValueAtTime(1.2, t + d * 0.45); g.gain.exponentialRampToValueAtTime(0.001, t + d);
    const p = ctx.createStereoPanner(); p.pan.setValueAtTime(-1, t); p.pan.linearRampToValueAtTime(1, t + d);
    s.connect(f).connect(g).connect(p).connect(out); s.start(t); s.stop(t + d + 0.02);
    p.connect(reverbIn);
  },
  intro_boom(t, out) {
    const ws = shaper(2.2); const g = ctx.createGain();
    const o = ctx.createOscillator();
    o.frequency.setValueAtTime(96, t); o.frequency.exponentialRampToValueAtTime(26, t + 1.3);
    env(g, t, 0.004, 1.1, 1.5);
    o.connect(ws).connect(g).connect(out); o.start(t); o.stop(t + 1.6);
    g.connect(reverbIn);
    noise(t, 0.35, out, 0.9, 'lowpass', 380, 0.8, 0.002);
    noise(t, 0.12, out, 0.5, 'highpass', 1800, 0.7, 0.001);
  },
  intro_ticks(t, out, r) {
    osc('square', 3200 * r, t, 0.012, out, 0.25, 0.0005);
    noise(t, 0.01, out, 0.4, 'highpass', 5000, 0.8, 0.0005);
  },
  hover(t, out, r) { osc('sine', 4200 * r, t, 0.05, out, 0.5, 0.002); osc('sine', 6300 * r, t, 0.03, out, 0.15, 0.002); },
  click(t, out, r) {
    noise(t, 0.012, out, 0.9, 'highpass', 3000, 0.8, 0.0005);
    osc('sine', 2600 * r, t + 0.004, 0.08, out, 0.35, 0.001);
    osc('sine', 120, t, 0.04, out, 0.4, 0.001);
  },
  switch(t, out, r) {
    const n = noise(t, 0.32, out, 0.7, 'bandpass', 2400 * r, 1.6, 0.03);
    n.f.frequency.exponentialRampToValueAtTime(420, t + 0.32);
  },
  open(t, out, r) {
    const n = noise(t, 0.24, out, 0.6, 'bandpass', 420 * r, 1.4, 0.15);
    n.f.frequency.exponentialRampToValueAtTime(2600 * r, t + 0.22);
    const o = ctx.createOscillator(); const g = ctx.createGain();
    o.frequency.setValueAtTime(150, t + 0.2); o.frequency.exponentialRampToValueAtTime(60, t + 0.32);
    env(g, t + 0.2, 0.004, 0.7, 0.12); o.connect(g).connect(out); o.start(t + 0.2); o.stop(t + 0.4);
  },
  close(t, out, r) {
    noise(t, 0.12, out, 0.7, 'highpass', 3000 * r, 0.8, 0.001);
    for (let i = 0; i < 14; i++) noise(t + Math.pow(Math.random(), 2) * 0.36, rnd(0.01, 0.04), out, rnd(0.1, 0.35), 'bandpass', rnd(3000, 9000) * r, 8, 0.0005);
  },
  toggle_on(t, out, r) { osc('sine', 1800 * r, t, 0.03, out, 0.5, 0.001); osc('sine', 2700 * r, t + 0.05, 0.05, out, 0.5, 0.001); },
  toggle_off(t, out, r) { osc('sine', 2700 * r, t, 0.03, out, 0.5, 0.001); osc('sine', 1800 * r, t + 0.05, 0.05, out, 0.5, 0.001); },
  slider(t, out, r) { osc('sine', 1400 * r, t, 0.02, out, 0.6, 0.0008); },
  success(t, out, r) {
    const wet = ctx.createGain(); wet.connect(out); wet.connect(reverbIn);
    bell(659.3, t, wet, 0.35, 0.6, r); bell(987.8, t + 0.11, wet, 0.35, 0.7, r);
  },
  error(t, out, r) {
    const ws = shaper(4); const lp = ctx.createBiquadFilter(); lp.type = 'lowpass'; lp.frequency.value = 900;
    const g = ctx.createGain(); env(g, t, 0.005, 0.6, 0.42);
    ws.connect(lp).connect(g).connect(out);
    [110 * r, 116.5 * r, 55 * r].forEach((f) => { const o = ctx.createOscillator(); o.type = 'sawtooth'; o.frequency.value = f; o.connect(ws); o.start(t); o.stop(t + 0.5); });
  },
  notify(t, out, r) {
    const wet = ctx.createGain(); wet.connect(out); wet.connect(reverbIn);
    bell(1318.5, t, wet, 0.25, 0.4, r); bell(1760, t + 0.13, wet, 0.25, 0.45, r);
  },
  launch(t, out, r) {
    const o = ctx.createOscillator(); const g = ctx.createGain(); o.type = 'sawtooth';
    o.frequency.setValueAtTime(70 * r, t); o.frequency.exponentialRampToValueAtTime(880 * r, t + 0.6);
    const lp = ctx.createBiquadFilter(); lp.type = 'lowpass'; lp.frequency.setValueAtTime(300, t); lp.frequency.exponentialRampToValueAtTime(4000, t + 0.6);
    g.gain.setValueAtTime(0.001, t); g.gain.exponentialRampToValueAtTime(0.3, t + 0.58); g.gain.linearRampToValueAtTime(0, t + 0.62);
    o.connect(lp).connect(g).connect(out); o.start(t); o.stop(t + 0.65);
    const n = noise(t, 0.6, out, 0.3, 'highpass', 600, 1, 0.55); n.f.frequency.exponentialRampToValueAtTime(7000, t + 0.6);
    SYN.intro_boom(t + 0.62, out);
  },
  exit(t, out) {
    const o = ctx.createOscillator(); const g = ctx.createGain(); const ws = shaper(2);
    o.frequency.setValueAtTime(26, t); o.frequency.exponentialRampToValueAtTime(110, t + 0.8);
    g.gain.setValueAtTime(0.001, t); g.gain.exponentialRampToValueAtTime(1, t + 0.8); g.gain.linearRampToValueAtTime(0, t + 0.82);
    o.connect(ws).connect(g).connect(out); o.start(t); o.stop(t + 0.85);
    const n = noise(t, 0.8, out, 0.4, 'bandpass', 3000, 1.2, 0.78); n.f.frequency.exponentialRampToValueAtTime(200, t + 0.8);
    n.g.gain.setValueAtTime(0.4, t + 0.79); n.g.gain.linearRampToValueAtTime(0, t + 0.81);
    osc('square', 2400, t + 0.84, 0.01, out, 0.4, 0.0005);
  },
};

// ───────────── Воспроизведение ─────────────

/**
 * @param {string} name имя звука из SOUNDS.md
 * @param {object} [o] { at: время AudioContext, out: узел, gain, pitch, vary }
 */
export function play(name, o = {}) {
  if (!ctx || ctx.state !== 'running' || (muted && !o.out)) return;
  if (name === 'hover') {
    const now = performance.now();
    if (now - lastHover < 60) return;
    lastHover = now;
  }
  const t = o.at ?? ctx.currentTime + 0.005;
  const r = (o.pitch ?? 1) * (o.vary === false ? 1 : pitchVar(name.startsWith('intro') ? 0.02 : 0.05));
  const g = ctx.createGain();
  g.gain.value = (LEVEL[name] ?? 0.4) * (o.gain ?? 1);
  g.connect(o.out || master);
  if (files[name]) {
    const s = ctx.createBufferSource(); s.buffer = files[name]; s.playbackRate.value = r;
    s.connect(g); s.start(t);
  } else if (SYN[name]) {
    SYN[name](t, g, r);
  }
  // Узлы освобождаются сами после остановки источников; гейн отключаем по таймеру.
  setTimeout(() => g.disconnect(), Math.max(0, (t - ctx.currentTime) * 1000) + 3500);
}

export function slider(v01) { play('slider', { pitch: 0.75 + v01 * 1.1, vary: false }); }

/** Шина для интро: все звуки интро идут через неё, чтобы пропуск мог их заглушить. */
export function bus() {
  if (!ctx) return null;
  const g = ctx.createGain();
  g.connect(master);
  return g;
}

export function fadeBus(g, sec = 0.12) {
  if (!g || !ctx) return;
  g.gain.cancelScheduledValues(ctx.currentTime);
  g.gain.setValueAtTime(g.gain.value, ctx.currentTime);
  g.gain.linearRampToValueAtTime(0, ctx.currentTime + sec);
  setTimeout(() => g.disconnect(), sec * 1000 + 3000);
}

/** Пауза фонового звука, когда окно скрыто. */
export function suspendAll(hidden) {
  if (!ctx) return;
  if (hidden) ctx.suspend(); else ctx.resume();
}
