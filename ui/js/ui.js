// Компоненты и «сок» интерфейса: магнитные кнопки, блик под курсором, наклон карточек,
// рябь и искры, звуки наведения, жидкие индикаторы, перемешивание заголовков, цифры-барабаны,
// уведомления и модальные окна (открываются из кнопки, разбиваются при закрытии).

import * as audio from './audio.js';

export const $ = (s, r = document) => r.querySelector(s);
export const $$ = (s, r = document) => Array.from(r.querySelectorAll(s));
export const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
export const reduced = () => document.body.classList.contains('reduced');

let fx = null;
let onRects = () => {};
export function setup(o) { fx = o.fx; onRects = o.onRects; }

/** Добавляет служебные слои: блик к кнопкам и карточкам, проход света и отражение к стеклу. */
export function decorate(root) {
  for (const el of root.querySelectorAll('.btn, .card')) {
    if (!el.querySelector(':scope > .spec')) el.insertAdjacentHTML('beforeend', '<span class="spec"></span>');
  }
  for (const el of root.querySelectorAll('.glass')) {
    if (!el.querySelector(':scope > .sweep')) {
      el.insertAdjacentHTML('beforeend', '<span class="sweep"></span><span class="reflect"></span>');
      el.style.setProperty('--sweep', (4 + Math.random() * 2).toFixed(2) + 's');
      el.style.setProperty('--sweep-delay', (Math.random() * 3).toFixed(2) + 's');
    }
  }
}

// ───────────── Взаимодействие ─────────────

const INTERACTIVE = '.btn, .nav-item, .chip, .toggle, .seg button, .win-btn';
let magnet = null, tilt = null, spec = null;

export function initInteractions() {
  document.addEventListener('pointerover', (e) => {
    const el = e.target.closest(INTERACTIVE);
    if (el && !el.contains(e.relatedTarget) && !el.disabled && el.dataset.sound !== 'none') audio.play('hover');
  });

  document.addEventListener('pointermove', (e) => {
    if (e.pointerType === 'touch') return;
    const b = e.target.closest('.btn');
    if (magnet && magnet !== b) release(magnet);
    if (b && !b.disabled && !reduced()) {
      magnet = b;
      const r = b.getBoundingClientRect();
      const dx = e.clientX - (r.left + r.width / 2), dy = e.clientY - (r.top + r.height / 2);
      b.style.setProperty('--tx', (Math.max(-1, Math.min(1, dx / r.width)) * 7).toFixed(1) + 'px');
      b.style.setProperty('--ty', (Math.max(-1, Math.min(1, dy / r.height)) * 5).toFixed(1) + 'px');
    }
    const s = e.target.closest('.btn, .card');
    if (s) {
      spec = s;
      const r = s.getBoundingClientRect();
      s.style.setProperty('--mx', (e.clientX - r.left).toFixed(0) + 'px');
      s.style.setProperty('--my', (e.clientY - r.top).toFixed(0) + 'px');
    }
    const c = e.target.closest('.card');
    if (tilt && tilt !== c) untilt(tilt);
    if (c && !reduced() && !c.classList.contains('no-tilt')) {
      tilt = c;
      const r = c.getBoundingClientRect();
      const nx = (e.clientX - r.left) / r.width - 0.5, ny = (e.clientY - r.top) / r.height - 0.5;
      // Чем больше карточка, тем меньше наклон (до 4°)
      const k = Math.min(1, 380 / Math.max(r.width, r.height));
      c.classList.add('tilting');
      c.style.setProperty('--rx', (-ny * 4 * k).toFixed(2) + 'deg');
      c.style.setProperty('--ry', (nx * 4 * k).toFixed(2) + 'deg');
    }
  }, { passive: true });

  document.addEventListener('pointerleave', () => { if (magnet) release(magnet); if (tilt) untilt(tilt); });

  document.addEventListener('pointerdown', (e) => {
    const el = e.target.closest(INTERACTIVE);
    if (!el || el.disabled) return;
    if (el.classList.contains('btn')) {
      const r = el.getBoundingClientRect();
      const rip = document.createElement('span');
      rip.className = 'ripple';
      rip.style.left = (e.clientX - r.left) + 'px';
      rip.style.top = (e.clientY - r.top) + 'px';
      rip.style.setProperty('--s', String(Math.ceil(Math.max(r.width, r.height) / 4)));
      el.appendChild(rip);
      setTimeout(() => rip.remove(), 650);
    }
  });

  document.addEventListener('click', (e) => {
    const el = e.target.closest(INTERACTIVE);
    if (!el || el.disabled) return;
    if (el.dataset.sound !== 'none' && !el.classList.contains('toggle')) audio.play('click');
    // Обычный клик — только рябь внутри кнопки; волна лишь у большой кнопки «Играть», и та тихая.
    if (fx && !reduced() && el.classList.contains('big')) fx.ring(e.clientX, e.clientY, 220, 0.4, 0.35);
  });
}

function release(b) { b.style.setProperty('--tx', '0px'); b.style.setProperty('--ty', '0px'); magnet = null; }
function untilt(c) { c.classList.remove('tilting'); c.style.setProperty('--rx', '0deg'); c.style.setProperty('--ry', '0deg'); tilt = null; }

// ───────────── Переключатели и сегменты ─────────────

export function toggleHtml(on, attrs = '') {
  return `<button class="toggle${on ? ' on' : ''}" role="switch" aria-checked="${on}" ${attrs}><i></i></button>`;
}

/** Переключает визуально (жидкое растяжение) и играет звук. Возвращает новое значение. */
export function flipToggle(el, value) {
  const on = value ?? !el.classList.contains('on');
  el.classList.add('stretch');
  el.classList.toggle('on', on);
  el.setAttribute('aria-checked', String(on));
  setTimeout(() => el.classList.remove('stretch'), 170);
  audio.play(on ? 'toggle_on' : 'toggle_off');
  return on;
}

export function segHtml(options, value, attrs = '') {
  return `<div class="seg" ${attrs}><span class="seg-ind"></span>${options
    .map(([v, label]) => `<button data-v="${esc(v)}" class="${v === value ? 'on' : ''}">${esc(label)}</button>`).join('')}</div>`;
}

export function placeSeg(seg) {
  const on = seg.querySelector('button.on');
  const ind = seg.querySelector('.seg-ind');
  if (!on || !ind) return;
  ind.style.width = on.offsetWidth + 'px';
  ind.style.transform = `translateX(${on.offsetLeft}px)`;
}

export function selectSeg(seg, v) {
  for (const b of seg.querySelectorAll('button')) b.classList.toggle('on', b.dataset.v === v);
  placeSeg(seg);
}

// ───────────── Жидкий индикатор навигации ─────────────

const ind = { el: null, a: 0, b: 44, va: 0, vb: 0, ta: 0, tb: 44, horiz: false, active: false };

export function navIndicator(el) { ind.el = el; }

export function moveIndicator(target, instant) {
  if (!ind.el || !target) return;
  const nav = ind.el.parentElement;
  ind.horiz = getComputedStyle(nav).flexDirection === 'row';
  const a = ind.horiz ? target.offsetLeft : target.offsetTop;
  const len = ind.horiz ? target.offsetWidth : target.offsetHeight;
  ind.ta = a; ind.tb = a + len;
  if (instant || reduced()) { ind.a = ind.ta; ind.b = ind.tb; ind.va = ind.vb = 0; }
  ind.active = true;
}

/** Две пружины: передний край быстрее заднего — индикатор вытягивается, как капля. */
export function tickIndicator(dt) {
  if (!ind.active || !ind.el) return;
  const down = ind.ta > ind.a;
  const kLead = 420, kTail = 150, damp = 2 * Math.sqrt(kLead) * 0.82, dampT = 2 * Math.sqrt(kTail) * 0.9;
  const ka = down ? kTail : kLead, kb = down ? kLead : kTail;
  const da = down ? dampT : damp, db = down ? damp : dampT;
  const h = Math.min(dt, 1 / 30);
  ind.va += ((ind.ta - ind.a) * ka - ind.va * da) * h;
  ind.vb += ((ind.tb - ind.b) * kb - ind.vb * db) * h;
  ind.a += ind.va * h; ind.b += ind.vb * h;
  const len = Math.max(8, ind.b - ind.a);
  if (ind.horiz) { ind.el.style.transform = `translateX(${ind.a.toFixed(2)}px)`; ind.el.style.width = len.toFixed(2) + 'px'; ind.el.style.height = ''; }
  else { ind.el.style.transform = `translateY(${ind.a.toFixed(2)}px)`; ind.el.style.height = len.toFixed(2) + 'px'; ind.el.style.width = ''; }
  if (Math.abs(ind.ta - ind.a) < 0.05 && Math.abs(ind.tb - ind.b) < 0.05 && Math.abs(ind.va) + Math.abs(ind.vb) < 0.05) ind.active = false;
}

// ───────────── Текст ─────────────

const GLYPHS = '█▓▒░#%&@$*+=<>/\\|ABCDEFGHXYZ0123456789';

/** Заголовок «перебирает» символы и проявляется слева направо. */
export function scramble(el, text, dur = 520) {
  if (!el) return;
  const token = {};
  el._scr = token;
  if (reduced()) { setText(el, text); return; }
  const t0 = performance.now();
  const step = (now) => {
    if (el._scr !== token) return;
    const p = Math.min(1, (now - t0) / dur);
    const shown = Math.floor(text.length * p);
    let s = text.slice(0, shown);
    for (let i = shown; i < text.length; i++) s += text[i] === ' ' ? ' ' : GLYPHS[(Math.random() * GLYPHS.length) | 0];
    setText(el, s);
    if (p < 1) requestAnimationFrame(step); else setText(el, text);
  };
  requestAnimationFrame(step);
}
function setText(el, s) { el.textContent = s; if (el.dataset.text !== undefined) el.dataset.text = s; }

/** Число-барабан: каждая цифра прокручивается к новому значению. */
export function roll(el, value) {
  if (!el) return;
  const str = String(value);
  if (el._len !== str.length) {
    el.classList.add('roll');
    el.innerHTML = [...str].map(() => `<span><span>${[...'0123456789'].map((d) => `<b>${d}</b>`).join('')}</span></span>`).join('');
    el._len = str.length;
    // Стартуем с нуля, чтобы цифры прокрутились при первом показе
    for (const col of el.querySelectorAll(':scope > span > span')) col.style.transform = 'translateY(0)';
    el.offsetWidth; // eslint-disable-line no-unused-expressions
  }
  const cols = el.querySelectorAll(':scope > span > span');
  [...str].forEach((ch, i) => {
    const d = /\d/.test(ch) ? +ch : 0;
    cols[i].style.transitionDelay = (i * 60) + 'ms';
    cols[i].style.transform = `translateY(${-d * 1.15}em)`;
  });
  el.setAttribute('aria-label', str);
}

// ───────────── Уведомления ─────────────

export function toast(title, body = '', kind = 'info', { silent = false } = {}) {
  const root = $('#toasts');
  const el = document.createElement('div');
  el.className = 'toast glass' + (kind === 'error' ? ' err' : '');
  el.setAttribute('role', kind === 'error' ? 'alert' : 'status');
  el.innerHTML = `<img src="assets/logo.png" alt=""><div><b>${esc(title)}</b>${body ? `<span>${esc(body)}</span>` : ''}</div>`;
  root.prepend(el);
  decorate(root);
  if (!silent) audio.play(kind === 'error' ? 'error' : kind === 'success' ? 'success' : 'notify');
  const r = el.getBoundingClientRect();
  if (fx && !reduced()) fx.glint(r.left + 28, r.top + 28, 90, 0.8);
  const t = setTimeout(close, kind === 'error' ? 6500 : 4500);
  el.addEventListener('click', () => { clearTimeout(t); close(); });
  function close() {
    el.classList.add('out');
    setTimeout(() => el.remove(), 360);
  }
}

// ───────────── Модальные окна ─────────────

let openModal = null;

export function modalOpen() { return !!openModal; }

/**
 * Окно-вопрос. from — элемент, из которого окно «вырастает».
 * Возвращает строку (для поля ввода), true (ОК) или null (отмена).
 */
export function modal({ title, text = '', input = null, ok = 'ОК', cancel = 'Отмена', from = null }) {
  if (openModal) openModal.close(null, true);
  return new Promise((resolve) => {
    const root = $('#modal-root');
    const back = document.createElement('div');
    back.className = 'modal-back';
    const box = document.createElement('div');
    box.className = 'modal glass';
    box.setAttribute('role', 'dialog');
    box.setAttribute('aria-modal', 'true');
    box.innerHTML = `<h3>${esc(title)}</h3>${text ? `<p>${esc(text)}</p>` : ''}
      ${input !== null ? `<label class="field"><input type="text" maxlength="60" value="${esc(input)}" aria-label="${esc(title)}"></label>` : ''}
      <div class="actions">${cancel ? `<button class="btn ghost" data-r="cancel">${esc(cancel)}</button>` : ''}<button class="btn primary" data-r="ok">${esc(ok)}</button></div>`;
    root.append(back, box);
    decorate(root);

    // Окно стоит по центру; анимация — из прямоугольника кнопки
    const fr = box.getBoundingClientRect();
    box.style.left = `${(innerWidth - fr.width) / 2}px`;
    box.style.top = `${(innerHeight - fr.height) / 2}px`;
    const final = box.getBoundingClientRect();
    const src = from ? from.getBoundingClientRect() : { left: final.left + final.width / 2 - 20, top: final.top + final.height / 2 - 10, width: 40, height: 20 };
    const anim = box.animate([
      { transform: `translate(${src.left - final.left}px, ${src.top - final.top}px) scale(${src.width / final.width}, ${src.height / final.height})`, opacity: 0.2, borderRadius: '12px' },
      { transform: 'none', opacity: 1, borderRadius: '20px' },
    ], { duration: reduced() ? 1 : 420, easing: 'cubic-bezier(.2,.9,.25,1.08)' });
    anim.onfinish = () => onRects();
    requestAnimationFrame(() => back.classList.add('show'));
    audio.play('open');
    onRects();

    const field = box.querySelector('input');
    setTimeout(() => (field || box.querySelector('[data-r="ok"]')).focus(), 60);

    const state = {
      rect: () => box.getBoundingClientRect(),
      close(result, silent) {
        if (openModal !== state) return;
        openModal = null;
        anim.cancel();
        const r = box.getBoundingClientRect();
        box.remove();
        back.classList.remove('show');
        setTimeout(() => back.remove(), 320);
        if (!silent) {
          audio.play('close');
          if (fx && !reduced()) fx.shatter({ x: r.left, y: r.top, w: r.width, h: r.height }, 0.9);
        }
        document.removeEventListener('keydown', onKey, true);
        onRects();
        resolve(result);
      },
    };
    openModal = state;

    const onKey = (e) => {
      if (e.key === 'Escape') { e.stopPropagation(); state.close(null); }
      if (e.key === 'Enter') { e.preventDefault(); state.close(field ? field.value : true); }
      if (e.key === 'Tab') {
        const f = [...box.querySelectorAll('button, input')];
        const i = f.indexOf(document.activeElement);
        e.preventDefault();
        f[(i + (e.shiftKey ? -1 : 1) + f.length) % f.length].focus();
      }
    };
    document.addEventListener('keydown', onKey, true);
    back.addEventListener('click', () => state.close(null));
    box.addEventListener('click', (e) => {
      const b = e.target.closest('[data-r]');
      if (!b) return;
      state.close(b.dataset.r === 'ok' ? (field ? field.value : true) : null);
    });
  });
}

export function modalRect() { return openModal ? openModal.rect() : null; }
