// Точка входа: фон, эффекты, звук, интро, экраны и главный цикл (rAF + дельта времени).

import { call, on, isNative } from './bridge.js';
import * as audio from './audio.js';
import { createBackground } from './bg.js';
import { createFx } from './fx.js';
import * as ui from './ui.js';
import * as screens from './screens.js';
import * as intro from './intro.js';
import * as perf from './perf.js';

const { $, $$ } = ui;
const body = document.body;
const params = new URLSearchParams(location.search);
const launchMode = params.get('mode') === 'launch';
const reducedMq = matchMedia('(prefers-reduced-motion: reduce)');
let reducedMotion = reducedMq.matches;

// ───────────── Настройки интерфейса (хранятся в WebView) ─────────────

const prefs = {
  bloom: +(localStorage.getItem('st.bloom') ?? 150),
  intro: localStorage.getItem('st.intro') || 'full',
  introStyle: localStorage.getItem('st.introStyle') || 'chrome',
  quality: localStorage.getItem('st.quality') || 'auto',
  fps: localStorage.getItem('st.fps') === '1',
  themeBg: localStorage.getItem('st.themeBg') || 'demon',
  accent: localStorage.getItem('st.accent') || 'white',
};

let bg = null, fx = null, demonImg = null;

// ───────────── Тема: фон и цвет свечения ─────────────

export const ACCENTS = {
  white: ['Белое', [255, 255, 255]],
  ice: ['Лёд', [165, 212, 255]],
  blood: ['Кровь', [255, 72, 72]],
  toxic: ['Яд', [130, 255, 120]],
  amethyst: ['Аметист', [196, 140, 255]],
  gold: ['Золото', [255, 204, 110]],
};

function applyAccent() {
  const [, rgb] = ACCENTS[prefs.accent] || ACCENTS.white;
  document.documentElement.style.setProperty('--acc', rgb.join(', '));
  if (bg) bg.st.tint.set(rgb.map((c) => c / 255));
  if (fx && fx.setTint) fx.setTint(rgb[0] / 255, rgb[1] / 255, rgb[2] / 255);
}

/** Тёмный дымный фон без картинки. */
function darkImage() {
  const c = document.createElement('canvas');
  c.width = 1280; c.height = 720;
  const g = c.getContext('2d');
  g.fillStyle = '#050505'; g.fillRect(0, 0, c.width, c.height);
  for (let i = 0; i < 14; i++) {
    const x = Math.random() * c.width, y = Math.random() * c.height, r = 180 + Math.random() * 420;
    const grd = g.createRadialGradient(x, y, 0, x, y, r);
    grd.addColorStop(0, `rgba(255,255,255,${0.025 + Math.random() * 0.035})`);
    grd.addColorStop(1, 'rgba(255,255,255,0)');
    g.fillStyle = grd; g.fillRect(0, 0, c.width, c.height);
  }
  return c;
}

/** Ставит фон темы. Своя картинка хранится в папке SwatTrap и приходит из программы как data: URL. */
async function applyBackground() {
  let img = demonImg, eyes = 1;
  if (prefs.themeBg === 'dark') { img = darkImage(); eyes = 0; }
  else if (prefs.themeBg === 'custom') {
    try {
      const url = await call('theme.bg');
      if (url) { img = await loadImage(url); eyes = 0; } else ui.toast('Своя картинка', 'Нажми «Выбрать картинку…» — пока стоит демон.');
    } catch (e) { console.error(e); }
  }
  if (bg && img) { bg.setImage(img); bg.st.eyes = eyes; }
  const fb = $('#bg-fallback');
  if (fb) fb.style.backgroundImage = img === demonImg ? '' : img instanceof HTMLCanvasElement ? `url(${img.toDataURL('image/jpeg', 0.8)})` : `url(${img.src})`;
}

function applyBloom() {
  document.documentElement.style.setProperty('--b', (prefs.bloom / 100).toFixed(2));
  if (bg) bg.st.bloom = prefs.bloom / 100;
}

function setPref(key, v) {
  switch (key) {
    case 'bloom': prefs.bloom = v; localStorage.setItem('st.bloom', String(v)); applyBloom(); break;
    case 'intro': prefs.intro = v; localStorage.setItem('st.intro', v); break;
    case 'introStyle': prefs.introStyle = v; localStorage.setItem('st.introStyle', v); break;
    case 'quality': prefs.quality = v; localStorage.setItem('st.quality', v); perf.setMode(v); break;
    case 'fps': prefs.fps = !!v; localStorage.setItem('st.fps', v ? '1' : '0'); perf.setVisible(!!v); break;
    case 'mute': audio.setMuted(v); break;
    case 'accent': prefs.accent = v; localStorage.setItem('st.accent', v); applyAccent(); break;
    case 'themeBg': prefs.themeBg = v; localStorage.setItem('st.themeBg', v); return applyBackground();
    default: break;
  }
}

function applyQuality(q) {
  if (bg) bg.st.quality = q;
  if (fx) fx.setBudget(q >= 3 ? 1 : q >= 1 ? 0.6 : 0.35);
  body.classList.toggle('low-q', q <= 1);
}

function applyReduced() {
  body.classList.toggle('reduced', reducedMotion);
}

// ───────────── Прямоугольники стеклянных панелей для шейдера ─────────────

let rectsLiveUntil = 0;
const rectEls = [];

function markRects(ms = 0) {
  rectsLiveUntil = Math.max(rectsLiveUntil, performance.now() + ms);
  collectRects();
}

function collectRects() {
  if (!bg) return;
  const st = bg.st;
  let n = 0;
  const modal = document.querySelector('.modal');
  rectEls.length = 0;
  rectEls.push($('#nav'), $('#main'), $('#launch-view'), modal);
  for (const t of document.querySelectorAll('.toast')) rectEls.push(t);
  for (const el of rectEls) {
    if (!el || n >= 6) continue;
    const r = el.getBoundingClientRect();
    if (r.width < 2 || r.height < 2) continue;
    st.rects[n * 4] = r.left; st.rects[n * 4 + 1] = r.top; st.rects[n * 4 + 2] = r.width; st.rects[n * 4 + 3] = r.height;
    n++;
  }
  // В шейдер — в пикселях холста, ось Y вверх
  const sx = bg.gl.canvas.width / innerWidth, sy = bg.gl.canvas.height / innerHeight;
  for (let i = 0; i < n; i++) {
    const x = st.rects[i * 4], y = st.rects[i * 4 + 1], w = st.rects[i * 4 + 2], h = st.rects[i * 4 + 3];
    st.rects[i * 4] = x * sx;
    st.rects[i * 4 + 1] = (innerHeight - y - h) * sy;
    st.rects[i * 4 + 2] = w * sx;
    st.rects[i * 4 + 3] = h * sy;
  }
  st.rectN = n;
}

// ───────────── Ввод ─────────────

const ptr = { x: innerWidth / 2, y: innerHeight / 2, fx: innerWidth / 2, fy: innerHeight / 2, inside: false, fine: matchMedia('(pointer: fine)').matches, last: performance.now() };
const par = { x: 0, y: 0 };
let mouseOn = 0;

addEventListener('pointermove', (e) => {
  ptr.x = e.clientX; ptr.y = e.clientY;
  ptr.inside = e.pointerType === 'mouse' || e.pointerType === 'pen';
  ptr.last = performance.now();
}, { passive: true });
document.addEventListener('pointerleave', () => { ptr.inside = false; });
addEventListener('pointerdown', () => { ptr.last = performance.now(); }, { passive: true });
addEventListener('keydown', () => { ptr.last = performance.now(); });

// ───────────── Окно ─────────────

let exiting = false;
function exit(opts = {}) {
  if (exiting) return;
  exiting = true;
  if (intro.isRunning()) intro.abort();
  intro.outro({ fx, bg }, () => call('win.close'), { silent: !!opts.silent });
}

function wireWindow() {
  $('#btn-min').addEventListener('click', () => call('win.min'));
  $('#btn-max').addEventListener('click', () => call('win.max'));
  $('#btn-close').addEventListener('click', () => exit());
  $('#launch-close').addEventListener('click', () => exit());
  const tb = $('#titlebar');
  tb.addEventListener('mousedown', (e) => {
    if (e.button !== 0 || e.target.closest('button') || e.detail > 1) return;
    call('win.drag');
  });
  tb.addEventListener('dblclick', (e) => { if (!e.target.closest('button') && !launchMode) call('win.max'); });
  for (const edge of $$('.edge')) {
    edge.addEventListener('mousedown', (e) => { if (e.button === 0) call('win.resize', { hit: +edge.dataset.hit }); });
  }
  on('window', (d) => {
    body.classList.toggle('maximized', !!d.maximized);
    $('#btn-max').setAttribute('aria-label', d.maximized ? 'Восстановить' : 'Развернуть');
  });
  on('exitRequest', () => exit());
}

function wireKeys() {
  const order = ['home', 'history', 'stats', 'flags', 'mods', 'textures', 'media', 'fonts', 'settings', 'about'];
  addEventListener('keydown', (e) => {
    if (e.key === 'F3') { e.preventDefault(); setPref('fps', !perf.isVisible()); return; }
    // Интро не пропускается: пока оно идёт, клавиши интерфейса не работают
    if (intro.isRunning()) { if (e.key !== 'F3') e.preventDefault(); return; }
    if (e.ctrlKey && !e.altKey && /^[1-9]$/.test(e.key) && !launchMode && !ui.modalOpen()) {
      e.preventDefault();
      screens.show(order[+e.key - 1]);
    }
  });
}

// ───────────── Главный цикл ─────────────

let last = performance.now();
let time = 0;
let raf = 0;
let nextLightning = 18 + Math.random() * 20, lightT = -1;
let nextBlink = 6, blinkT = -1;
const fxInfo = () => (fx ? fx.stats() : { sprites: 0, shards: 0 });

function loop(now) {
  raf = requestAnimationFrame(loop);
  let dtMs = now - last;
  last = now;
  if (dtMs > 250) dtMs = 16.7;          // после паузы
  const dt = dtMs / 1000;
  time += dt * (reducedMotion ? 0.3 : 1);

  perf.frame(dtMs, fxInfo);
  ui.tickIndicator(dt);

  // Параллакс с инерцией: до 30 px за курсором, на сенсорных экранах — медленный дрейф
  let tx, ty;
  if (reducedMotion) { tx = 0; ty = 0; }
  else if (ptr.fine) {
    tx = ((ptr.x / innerWidth) - 0.5) * -60;
    ty = ((ptr.y / innerHeight) - 0.5) * -60;
  } else {
    tx = Math.sin(time * 0.13) * 18; ty = Math.cos(time * 0.11) * 12;
  }
  const k = 1 - Math.exp(-dt * 2.6);
  par.x += (tx - par.x) * k; par.y += (ty - par.y) * k;

  const moving = now - ptr.last < 1800;
  mouseOn += ((ptr.inside ? (moving ? 1 : 0.55) : 0) - mouseOn) * (1 - Math.exp(-dt * 4));

  if (bg) {
    const st = bg.st;
    st.par[0] = par.x; st.par[1] = par.y;
    st.mouse[0] = ptr.x; st.mouse[1] = ptr.y;
    st.mouseOn = mouseOn;
    // Быстрое движение протирает стекло
    const dx = ptr.x - ptr.fx, dy = ptr.y - ptr.fy;
    const speed = Math.hypot(dx, dy) / Math.max(dt, 0.001);
    if (speed > 1300 && ptr.inside) {
      st.wipeA[0] = ptr.fx; st.wipeA[1] = ptr.fy; st.wipeB[0] = ptr.x; st.wipeB[1] = ptr.y; st.wipeOn = 1;
    }
    st.pulse *= Math.exp(-dt * 4.5);

    // Редкая тусклая молния
    if (!reducedMotion && !intro.isRunning()) {
      nextLightning -= dt;
      if (nextLightning <= 0) { lightT = 0; nextLightning = 20 + Math.random() * 25; }
    }
    if (lightT >= 0) {
      lightT += dt;
      const a = Math.exp(-Math.pow((lightT - 0.04) / 0.03, 2)) * 0.32 + Math.exp(-Math.pow((lightT - 0.2) / 0.05, 2)) * 0.2;
      st.light = a;
      if (lightT > 0.5) { lightT = -1; st.light = 0; }
    }

    // Демон моргает, когда пользователь ничего не делает
    const idle = now - ptr.last > 5000;
    if (idle && !reducedMotion) {
      nextBlink -= dt;
      if (nextBlink <= 0 && blinkT < 0) { blinkT = 0; nextBlink = 3.5 + Math.random() * 4; }
    }
    if (blinkT >= 0) {
      blinkT += dt;
      st.blink = Math.sin(Math.PI * Math.min(1, blinkT / 0.22));
      if (blinkT >= 0.22) { blinkT = -1; st.blink = 0; }
    }

    if (now < rectsLiveUntil) collectRects();
    bg.render(time, dt);
  } else {
    const fb = $('#bg-fallback');
    fb.style.setProperty('--px', par.x.toFixed(1) + 'px');
    fb.style.setProperty('--py', par.y.toFixed(1) + 'px');
  }
  ptr.fx = ptr.x; ptr.fy = ptr.y;

  if (fx) {
    fx.pointer(ptr.x, ptr.y, reducedMotion ? 0 : mouseOn);
    fx.render(dt);
  }
}

function onVisibility() {
  if (document.hidden) {
    cancelAnimationFrame(raf);
    raf = 0;
    audio.suspendAll(true);
  } else if (!raf) {
    last = performance.now();
    raf = requestAnimationFrame(loop);
    audio.suspendAll(false);
  }
}

function onResize() {
  if (bg) bg.resize(innerWidth, innerHeight, devicePixelRatio || 1, 1);
  if (fx) fx.resize(innerWidth, innerHeight, devicePixelRatio || 1);
  const active = $('.nav-item.active');
  if (active) ui.moveIndicator(active, true);
  for (const s of $$('.seg')) ui.placeSeg(s);
  markRects(300);
}

// ───────────── Запуск ─────────────

function loadImage(src) {
  return new Promise((res, rej) => {
    const i = new Image();
    i.onload = () => (i.decode ? i.decode().then(() => res(i), () => res(i)) : res(i));
    i.onerror = rej;
    i.src = src;
  });
}

function reveal(animate) {
  body.classList.remove('booting');
  $('#app').removeAttribute('aria-hidden');
  if (animate && !reducedMotion) {
    body.classList.add('rise');
    setTimeout(() => body.classList.remove('rise'), 1000);
    markRects(1000);
  } else markRects(100);
  const active = $('.nav-item.active');
  if (active) ui.moveIndicator(active, true);
}

async function boot() {
  applyReduced();
  reducedMq.addEventListener('change', () => { reducedMotion = reducedMq.matches; applyReduced(); });
  if (launchMode) body.classList.add('launch');
  if (!isNative) body.classList.add('browser');

  const [bgImg, logoImg] = await Promise.all([loadImage('assets/bg.png'), loadImage('assets/logo.png')]);
  demonImg = bgImg;

  try { bg = createBackground($('#bg'), bgImg); } catch (e) { console.error(e); bg = null; }
  if (!bg) body.classList.add('no-gl');
  try { fx = createFx($('#fx')); if (fx) fx.setLogo(logoImg); } catch (e) { console.error(e); fx = null; }

  audio.init();
  applyBloom();
  applyAccent();
  if (prefs.themeBg !== 'demon') await applyBackground();
  perf.init({ el: $('#fps'), onQuality: applyQuality });
  perf.setMode(prefs.quality);
  perf.setVisible(prefs.fps);
  applyQuality(perf.getQuality());

  ui.setup({ fx, onRects: () => markRects(450) });
  ui.navIndicator($('#nav-indicator'));
  ui.initInteractions();
  ui.decorate(document);
  screens.init({ fx, bg, prefs, setPref, exit, accents: ACCENTS, onRects: () => markRects(500) });
  wireWindow();
  wireKeys();

  addEventListener('resize', onResize);
  document.addEventListener('visibilitychange', onVisibility);
  onResize();
  raf = requestAnimationFrame(loop);

  if (!launchMode) {
    try {
      const st = await screens.refresh(false);
      audio.loadFiles(st.uiSounds);
    } catch (e) {
      ui.toast('Ошибка', e.message, 'error');
    }
    // Прогрев: каждый экран рисуется один раз под заставкой, чтобы первый показ не дёргался
    for (const id of ['history', 'stats', 'flags', 'mods', 'textures', 'media', 'fonts', 'settings', 'about', 'home']) {
      screens.show(id, { instant: true, warm: true });
      await new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r)));
    }
    const saved = localStorage.getItem('st.screen');
    screens.show(saved && document.querySelector(`.nav-item[data-screen="${saved}"]`) ? saved : 'home', { instant: true });
  }

  let mode = params.get('intro') || prefs.intro;
  if (reducedMotion) mode = 'off';
  if (launchMode && mode === 'full') mode = 'short';
  await intro.play({
    mode, fx, bg,
    style: params.get('introStyle') || prefs.introStyle,
    reveal,
    onDone: () => {
      markRects(200);
      if (launchMode) screens.runSiteLaunch();
      else if (params.get('bench') == null) setTimeout(askDefault, 450);
    },
  });
}

/** Первый запуск: спросить, сделать ли SwatTrap основным Roblox (кнопка «Играть» на сайте). */
async function askDefault() {
  const S = screens.state();
  if (!S || !S.protocol || S.protocol.asked || ui.modalOpen()) return;
  const yes = await ui.modal({
    title: 'Сделать SwatTrap основным?',
    text: 'Кнопка «Играть» на roblox.com будет запускать игру через SwatTrap — с твоими FastFlags, модами, шрифтом и статусом в Discord. Вернуть прежний лаунчер можно в Настройках.',
    ok: 'Да, сделать основным',
    cancel: 'Не сейчас',
  });
  try {
    if (yes) {
      await call('protocol.register');
      await screens.refresh();
      ui.toast('SwatTrap — основной Roblox', 'Игры с сайта теперь открываются через него.', 'success');
    } else {
      await call('protocol.decline');
      await screens.refresh();
    }
  } catch (err) {
    ui.toast('Не получилось', err.message, 'error');
  }
}

// Для замеров и автотестов
window.__st = { perf, screens, intro, get bg() { return bg; }, get fx() { return fx; }, exit };

/**
 * Замер (SwatTrap.exe --bench или ?bench=1): интро, 6 с покоя с движением курсора, 16 переключений экранов.
 * Результат — средний FPS и 1 % low по каждому этапу — пишется в лог SwatTrap.
 */
async function bench() {
  const wait = (ms) => new Promise((r) => setTimeout(r, ms));
  const results = [];
  // Что делает долгие кадры: Long Animation Frames (Chromium, кадры дольше 50 мс)
  const long = [];
  const tStart = performance.now();
  try {
    new PerformanceObserver((l) => {
      for (const e of l.getEntries()) {
        const end = e.startTime + e.duration;
        long.push(`${((e.startTime - tStart) / 1000).toFixed(2)}s ${e.duration.toFixed(0)}ms render ${(e.renderStart ? end - e.renderStart : 0).toFixed(0)} style ${(e.styleAndLayoutStart ? end - e.styleAndLayoutStart : 0).toFixed(0)} ${e.scripts.map((sc) => `${sc.invoker}@${(sc.sourceURL || '').split('/').pop()}:${sc.sourceCharPosition} ${sc.duration.toFixed(0)}ms`).join(',')}`);
      }
    }).observe({ type: 'long-animation-frame', buffered: false });
  } catch { /* нет LoAF */ }
  // Все кадры дольше 12 мс с меткой времени
  const slow = [];
  let lastT = performance.now();
  const watch = (t) => { const d = t - lastT; lastT = t; if (d > 12) slow.push(`${((t - tStart) / 1000).toFixed(2)}s:${d.toFixed(0)}`); if (!benchDone) requestAnimationFrame(watch); };
  let benchDone = false;
  requestAnimationFrame(watch);
  perf.start('intro');
  const ti = performance.now();
  await new Promise((r) => {
    const check = () => (intro.isRunning() || body.classList.contains('booting') ? setTimeout(check, 50) : r());
    setTimeout(check, 200);
  });
  results.push(perf.stop('intro'));
  results[0].label = `intro(${prefs.intro}, ${((performance.now() - ti) / 1000).toFixed(2)} с, звук ${audio.context() ? audio.context().state : 'нет'})`;
  await wait(800);
  perf.start('idle');
  const t0 = performance.now();
  // Имитация движения курсора: свет, параллакс, капли расступаются
  const move = setInterval(() => {
    const t = (performance.now() - t0) / 1000;
    ptr.x = innerWidth / 2 + Math.cos(t * 1.3) * innerWidth * 0.3;
    ptr.y = innerHeight / 2 + Math.sin(t * 1.7) * innerHeight * 0.3;
    ptr.inside = true; ptr.last = performance.now();
  }, 8);
  await wait(6000);
  clearInterval(move);
  results.push(perf.stop('idle'));
  const order = ['history', 'flags', 'mods', 'textures', 'media', 'settings', 'about', 'home'];
  perf.start('switch');
  for (let i = 0; i < 16; i++) { screens.show(order[i % order.length]); await wait(450); }
  results.push(perf.stop('switch'));
  const q = perf.getQuality();
  const line = results.map((r) => `${r.label}: avg ${r.avg} fps, 1% low ${r.low1} fps, ${r.frames} кадров`).join(' | ');
  call('log', { text: `BENCH ${innerWidth}x${innerHeight} dpr ${devicePixelRatio} экран ${perf.refreshRate()} Гц качество ${q} :: ${line}` });
  benchDone = true;
  call('log', { text: `SLOW FRAMES (${slow.length}): ${slow.slice(0, 80).join(' ')}` });
  if (long.length) call('log', { text: 'LONG FRAMES: ' + long.slice(0, 40).join(' || ') });
  console.log('BENCH', JSON.stringify(results));
  window.__benchResult = results;
  if (params.get('bench') === 'exit') setTimeout(() => call('win.close'), 500);
}

boot().then(() => { if (params.get('bench')) bench(); }).catch((e) => {
  console.error(e);
  body.classList.remove('booting', 'intro');
  call('log', { text: 'boot: ' + (e && e.stack || e) });
});
