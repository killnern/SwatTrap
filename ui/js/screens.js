// Экраны SwatTrap. Вся работа — через мост (bridge.call), логика осталась в C#.

import { call, on } from './bridge.js';
import * as audio from './audio.js';
import {
  $, $$, esc, decorate, toast, modal, toggleHtml, flipToggle, segHtml, placeSeg, selectSeg, scramble, roll, moveIndicator, reduced,
} from './ui.js';

let S = null;               // последнее состояние от C#
let current = null;         // id экрана
let ctx = null;             // { fx, bg, prefs, exit, onRects }
let launching = false;
let flagsDirty = false;

const TITLES = {
  home: ['Запуск', 'Один клик — и Roblox открыт с твоими флагами, модами и шрифтами.'],
  history: ['История', 'Последние игры. Можно вернуться на тот же сервер, пока он жив.'],
  stats: ['Статистика', 'Сколько ты играешь: по дням и по играм. Считается, пока Roblox запущен через SwatTrap.'],
  flags: ['FastFlags', 'Скрытые настройки движка. Применяются при следующем запуске Roblox.'],
  mods: ['Моды', 'Паки файлов поверх клиента. Оригиналы сохраняются и возвращаются сами.'],
  textures: ['Текстуры', 'Своя картинка — SwatTrap сам сожмёт её в DDS с мипмапами.'],
  media: ['Шрифт и звуки', 'Шрифт интерфейса Roblox, курсоры и игровые звуки.'],
  fonts: ['Каталог шрифтов', 'Google Fonts прямо здесь: найди шрифт, посмотри вживую и поставь в Roblox в один клик.'],
  settings: ['Настройки', 'Поведение SwatTrap, Discord, интерфейс и папки.'],
  about: ['О программе', ''],
};

export function init(c) {
  ctx = c;
  on('progress', (p) => onProgress(p));

  // Делегирование действий
  document.addEventListener('click', (e) => {
    const a = e.target.closest('[data-act]');
    if (a && !a.disabled) act(a.dataset.act, a, e);
    const n = e.target.closest('.nav-item');
    if (n) show(n.dataset.screen);
  });
  document.addEventListener('change', (e) => {
    const a = e.target.closest('[data-change]');
    if (a) act(a.dataset.change, a, e);
  });
  document.addEventListener('input', (e) => {
    const a = e.target.closest('[data-input]');
    if (a) act(a.dataset.input, a, e);
  });
}

export async function refresh(rerender = true) {
  S = await call('getState');
  updateNavFoot();
  if (rerender && current) renderInto(current, false);
  return S;
}

export function state() { return S; }

function updateNavFoot() {
  const f = $('#nav-foot');
  if (!f || !S) return;
  f.innerHTML = S.client.version
    ? `Клиент <b>${esc(S.client.version.replace('version-', '').slice(0, 10))}</b><br>${S.multi.running ? `Открыто Roblox: <b>${S.multi.running}</b>` : 'Roblox не запущен'}`
    : 'Клиент скачается<br>при первом запуске';
  const ts = $('#title-status');
  if (ts) ts.textContent = S.protocol.ours ? 'Игры с сайта открывает SwatTrap' : 'SwatTrap не открывает игры с сайта — см. Настройки';
}

// ───────────── Переключение экранов ─────────────

export function show(id, opts = {}) {
  if (!S) return;
  if (id === current && !opts.force) return;
  const prev = current;
  current = id;
  for (const n of $$('.nav-item')) {
    const on = n.dataset.screen === id;
    n.classList.toggle('active', on);
    if (on) { n.setAttribute('aria-current', 'page'); moveIndicator(n, opts.instant); } else n.removeAttribute('aria-current');
  }
  document.body.classList.toggle('logo-elsewhere', id === 'about');
  renderInto(id, !!prev && !opts.instant);
  if (prev && !opts.instant) {
    audio.play('switch');
    const m = $('#main').getBoundingClientRect();
    if (ctx.fx && !reduced()) {
      ctx.fx.flare(m.left + m.width / 2, m.top + 1, m.width * 0.8, 0.5, 0.22);
    }
    if (ctx.bg) ctx.bg.st.pulse = 0.5;
    const wm = $('#main .watermark');
    wm.animate([{ opacity: 0.05 }, { opacity: 0.14 }, { opacity: 0.05 }], { duration: 450, easing: 'ease-out' });
  }
  if (!opts.warm) localStorage.setItem('st.screen', id);
}

function renderInto(id, animate) {
  const host = $('#screens');
  // Прерываемо: если старый экран ещё уходит — убираем его сразу
  for (const old of $$('.screen.leaving', host)) old.remove();
  const old = $('.screen', host);
  const keepScroll = !animate && old ? old.scrollTop : 0;
  const el = document.createElement('div');
  el.className = 'screen';
  el.dataset.id = id;
  el.innerHTML = head(id) + (SCREENS[id] || (() => ''))();
  if (!animate) {
    for (const f of el.querySelectorAll('.fly')) f.classList.remove('fly');
  } else {
    let i = 0;
    for (const f of el.querySelectorAll('.fly')) f.style.setProperty('--i', String(i++));
  }
  decorate(el);
  if (old) {
    if (animate) {
      old.classList.add('leaving');
      setTimeout(() => old.remove(), 230);
    } else old.remove();
  }
  host.appendChild(el);
  el.scrollTop = keepScroll;
  for (const s of $$('.seg', el)) placeSeg(s);
  after(id, el, animate);
  if (animate) {
    const t = $('h2.title', el);
    if (t) scramble(t, TITLES[id][0].toUpperCase(), 480);
  }
  ctx.onRects();
}

function head(id) {
  const [t, sub] = TITLES[id];
  const actions = {
    stats: `<button class="btn small" data-act="refresh">Обновить</button><button class="btn small ghost" data-act="stats-clear" ${S.stats && S.stats.total ? '' : 'disabled'}>Сбросить</button>`,
    history: `<button class="btn small" data-act="refresh">Обновить</button><button class="btn small" data-act="history-clear" ${S.history.length ? '' : 'disabled'}>Очистить</button>`,
    mods: `<button class="btn small" data-act="mods-import">${ic('plus')}Импорт пака</button><button class="btn small" data-act="open" data-what="mods">Папка модов</button><button class="btn small ghost" data-act="refresh">Обновить</button>`,
  }[id] || '';
  return `<div class="screen-head fly"><div class="grow"><h2 class="title chrome-text" data-text="${esc(t.toUpperCase())}">${esc(t.toUpperCase())}</h2>${sub ? `<p class="subtitle">${esc(sub)}</p>` : ''}</div><div class="actions">${actions}</div></div>`;
}

const ICONS = {
  plus: '<svg viewBox="0 0 24 24"><path d="M12 5v14M5 12h14"/></svg>',
  play: '<svg viewBox="0 0 24 24"><path d="M8 5.5v13l10.5-6.5z"/></svg>',
  back: '<svg viewBox="0 0 24 24"><path d="M4 12a8 8 0 1 0 2.3-5.6M4 4v4h4"/></svg>',
  folder: '<svg viewBox="0 0 24 24"><path d="M3.5 7.5v10a1.5 1.5 0 0 0 1.5 1.5h14a1.5 1.5 0 0 0 1.5-1.5V9a1.5 1.5 0 0 0-1.5-1.5h-7l-2-2.5H5a1.5 1.5 0 0 0-1.5 1.5z"/></svg>',
  search: '<svg viewBox="0 0 24 24"><circle cx="11" cy="11" r="6.5"/><path d="M16 16l4.5 4.5"/></svg>',
  file: '<svg viewBox="0 0 24 24"><path d="M14 3.5H7A1.5 1.5 0 0 0 5.5 5v14A1.5 1.5 0 0 0 7 20.5h10a1.5 1.5 0 0 0 1.5-1.5V8z"/><path d="M14 3.5V8h4.5"/></svg>',
};
const ic = (n) => ICONS[n] || '';

function empty(text, extra = '') {
  return `<div class="empty"><img src="assets/logo.png" alt=""><div>${esc(text)}</div>${extra}</div>`;
}

// ───────────── Шаблоны экранов ─────────────

const SCREENS = {
  home() {
    const enabledMods = S.mods.filter((m) => m.enabled).length;
    const flags = Object.keys(S.flags).length;
    const prof = S.profiles;
    const sel = localStorage.getItem('st.profile');
    const selected = prof.find((p) => p.name === sel) ? sel : prof[0]?.name;
    return `
    <section class="card hero fly">
      <div>
        <h1 class="chrome-text" data-text="SWAT TRAP">SWAT TRAP</h1>
        <p class="tag">Свой загрузчик Roblox: FastFlags, моды, текстуры, шрифты, история серверов и несколько клиентов сразу.</p>
        <div class="chips">
          <span class="badge ${S.client.version ? 'on' : ''}">${S.client.version ? 'Клиент установлен' : 'Клиент не установлен'}</span>
          <span class="badge ${S.settings.multiInstance ? 'on' : ''}">Несколько Roblox: ${S.settings.multiInstance ? 'вкл' : 'выкл'}</span>
          <span class="badge ${S.font ? 'on' : ''}">${S.font ? 'Шрифт: ' + esc(S.font.name) : 'Шрифт стандартный'}</span>
        </div>
      </div>
      <div class="launch-box">
        <button class="btn primary big" data-act="launch" id="play-btn">ИГРАТЬ</button>
        <div class="progress" id="home-progress" hidden><i></i></div>
        <div class="status"><span id="home-status">${S.client.version ? esc('Готов. Версия ' + S.client.version.replace('version-', '')) : 'Первый запуск скачает Roblox (~100 МБ)'}</span><b id="home-pct"></b></div>
      </div>
    </section>
    <div class="stats">
      <div class="card stat fly"><div class="num" data-roll="${flags}">0</div><div class="lbl">FastFlags</div></div>
      <div class="card stat fly"><div class="num" data-roll="${enabledMods}">0</div><div class="lbl">Модов включено</div></div>
      <div class="card stat fly"><div class="num" data-roll="${S.history.length}">0</div><div class="lbl">Игр в истории</div></div>
      <div class="card stat fly"><div class="num" data-roll="${S.multi.running}">0</div><div class="lbl">Roblox открыто</div></div>
    </div>
    <section class="card fly">
      <h3>Профили</h3>
      <p class="muted" style="margin:-4px 0 14px">Профиль хранит FastFlags, включённые моды и шрифт. Применённый профиль сработает при следующем запуске.</p>
      ${prof.length ? `<div class="chips" id="profile-chips">${prof.map((p) => `<button class="chip ${p.name === selected ? 'on' : ''}" data-act="profile-pick" data-name="${esc(p.name)}" title="${p.flags} флагов · ${p.mods} модов${p.font ? ' · ' + esc(p.font) : ''}">${esc(p.name)}</button>`).join('')}</div>` : '<p class="muted">Профилей пока нет. Сохрани текущие настройки — и переключайся одним кликом.</p>'}
      <div class="actions" style="margin-top:16px">
        <button class="btn small" data-act="profile-apply" ${prof.length ? '' : 'disabled'}>Применить</button>
        <button class="btn small" data-act="profile-save">${ic('plus')}Сохранить текущие</button>
        <button class="btn small ghost" data-act="profile-delete" ${prof.length ? '' : 'disabled'}>Удалить</button>
      </div>
    </section>`;
  },

  history() {
    if (!S.history.length) {
      return `<section class="card fly">${empty(S.settings.keepHistory ? 'Пока пусто. Зайди в игру через SwatTrap — она появится здесь.' : 'История выключена в «Настройках».')}</section>`;
    }
    return `<section class="card fly no-tilt">${S.history.map((h, i) => `
      <div class="row fly" style="--i:${i + 1}">
        <div class="game-icon">${esc((h.name || '?').trim()[0] || '?')}</div>
        <div class="grow">
          <div class="name">${esc(h.name)}</div>
          <div class="meta">${esc(h.joined)}${h.minutes != null ? ' · ' + dur(h.minutes) : ' · идёт сейчас'}${h.location ? ' · ' + esc(h.location) : ''}</div>
        </div>
        <div class="actions">
          <button class="btn small" data-act="rejoin" data-i="${i}" title="Работает, пока сервер ещё не закрылся">${ic('back')}На тот же сервер</button>
          <button class="btn small" data-act="play-game" data-i="${i}">${ic('play')}Играть</button>
        </div>
      </div>`).join('')}</section>`;
  },

  stats() {
    const st = S.stats;
    if (!S.settings.trackPlaytime) return `<section class="card fly">${empty('Учёт времени выключен в «Настройках» → «Режим игры».')}</section>`;
    if (!st || !st.total) return `<section class="card fly">${empty('Пока пусто. Зайди в игру через SwatTrap — время начнёт считаться.')}</section>`;
    const max = Math.max(30, ...st.days.map((d) => d.minutes));
    const bars = st.days.map((d, i) => `
      <div class="bar ${i === st.days.length - 1 ? 'today' : ''}" title="${esc(d.date)} · ${dur(d.minutes)}">
        <div class="bar-fill" style="--h:${(d.minutes / max * 100).toFixed(1)}%;--d:${i * 25}ms"><span>${d.minutes ? hm(d.minutes) : ''}</span></div>
        <div class="bar-lbl">${esc(d.label)}</div>
      </div>`).join('');
    const top = (list) => {
      if (!list.length) return '<p class="muted">Нет игр за этот период.</p>';
      const m = list[0].minutes || 1;
      return list.map((g) => `
        <div class="top-row">
          <div class="grow">
            <div class="name">${esc(g.name)}</div>
            <div class="top-bar"><i style="--w:${(g.minutes / m * 100).toFixed(1)}%"></i></div>
          </div>
          <div class="top-time">${dur(g.minutes)}</div>
          <button class="btn small icon-only" data-act="play-place" data-place="${g.placeId}" title="Играть" aria-label="Играть в ${esc(g.name)}">${ic('play')}</button>
        </div>`).join('');
    };
    return `
    <div class="stats">
      ${statCard(st.today, 'Сегодня')}
      ${statCard(st.week, 'За 7 дней')}
      ${statCard(st.month, 'За 30 дней')}
      ${statCard(st.total, 'Всего')}
    </div>
    <section class="card fly no-tilt chart-card">
      <div class="chart-head"><h3>Последние 14 дней</h3><div class="chips"><span class="badge on">Серия: ${st.streak} ${plural(st.streak, 'день', 'дня', 'дней')}</span><span class="badge">Дней с игрой: ${st.daysPlayed}</span></div></div>
      <div class="chart">${bars}</div>
    </section>
    <div class="grid two" style="margin-top:16px">
      <section class="card fly no-tilt"><h3>Топ за неделю</h3>${top(st.topWeek)}</section>
      <section class="card fly no-tilt"><h3>Топ за всё время</h3>${top(st.topAll)}</section>
    </div>`;
  },

  flags() {
    const g = gfxActive(S.flags);
    return `
    <section class="card fly gfx-card">
      <h3>Графика в один клик</h3>
      <p class="muted" style="margin:-4px 0 14px">Меняет только флаги графики, остальные твои флаги не трогает. Применится при следующем запуске Roblox.</p>
      <div class="gfx">${Object.entries(GFX).map(([id, p]) => `
        <button class="gfx-btn ${g === id ? 'on' : ''}" data-act="gfx" data-id="${id}">
          <b>${esc(p.title)}</b><span>${esc(p.desc)}</span>
        </button>`).join('')}
      </div>
    </section>
    <div class="flags-layout">
      <section class="card editor-card fly no-tilt">
        <h3 style="margin:0">Свои флаги (JSON)</h3>
        <label class="field"><textarea id="flags-editor" spellcheck="false" data-input="flags-edit" aria-label="FastFlags в формате JSON">${esc(flagsText(S.flags))}</textarea></label>
        <div class="actions"><button class="btn primary" data-act="flags-save">Сохранить</button><button class="btn ghost" data-act="flags-reset">Отменить изменения</button><span class="flag-status" id="flag-status">${Object.keys(S.flags).length} флагов сохранено</span></div>
      </section>
    </div>`;
  },

  mods() {
    if (!S.mods.length) return `<section class="card fly">${empty('Модов пока нет. Нажми «Импорт пака» или положи папку с паком в папку модов.')}</section>`;
    return `<section class="card fly no-tilt">${S.mods.map((m, i) => `
      <div class="row fly" style="--i:${i + 1}">
        <div class="grow"><div class="name">${esc(m.name)}</div><div class="meta">${m.custom ? 'Твои текстуры, курсоры, звуки и шрифт' : 'Пак файлов клиента'}</div></div>
        ${m.custom ? '<span class="badge">Мои файлы</span>' : ''}
        ${toggleHtml(m.enabled, `data-act="mod" data-name="${esc(m.name)}" aria-label="${esc(m.name)}"`)}
      </div>`).join('')}</section>`;
  },

  textures() {
    return `<section class="card fly no-tilt">${S.textures.map((t, i) => `
      <div class="row fly" style="--i:${i + 1}">
        <div class="grow"><div class="name">${esc(t.title)}</div><div class="meta">${esc(t.description)}</div></div>
        <span class="badge ${t.custom ? 'on' : ''}">${t.custom ? 'Своя' : 'Стандартная'}</span>
        <div class="actions">
          <button class="btn small" data-act="tex-pick" data-id="${esc(t.id)}">${ic('file')}Выбрать…</button>
          ${t.custom ? `<button class="btn small ghost" data-act="tex-reset" data-id="${esc(t.id)}">Сбросить</button>` : ''}
        </div>
      </div>`).join('')}</section>`;
  },

  fonts() {
    const f = S.font;
    return `
    <section class="card fly font-bar">
      <div class="font-tools">
        <label class="field font-search">${ic('search')}<input type="text" id="font-q" value="${esc(FS.q)}" placeholder="Поиск: Montserrat, Rubik, Pixel…" data-input="font-q" aria-label="Поиск шрифта" autocomplete="off" spellcheck="false"></label>
        <label class="field font-sample"><input type="text" id="font-text" value="${esc(FS.text)}" maxlength="60" data-input="font-text" aria-label="Текст для превью" spellcheck="false"></label>
      </div>
      <div class="chips font-cats">${FONT_CATS.map(([v, n]) => `<button class="chip ${FS.cat === v ? 'on' : ''}" data-act="font-cat" data-v="${v}">${n}</button>`).join('')}
        <span class="font-sep"></span><button class="chip ${FS.cy ? 'on' : ''}" data-act="font-cy" title="Только шрифты с русскими буквами">Кириллица</button></div>
      <div class="font-now-row"><p class="muted font-now">${fontNow()}</p><button class="btn small" data-act="font-original" ${S.font ? '' : 'hidden'}>Вернуть оригинальный шрифт Roblox</button></div>
    </section>
    <div id="font-grid" class="font-grid"></div>
    <div id="font-more" class="font-more muted"></div>`;
  },

  media() {
    const f = S.font;
    return `
    <div class="grid two">
      <section class="card fly">
        <h3>Шрифт</h3>
        <p class="muted" style="margin:-4px 0 14px">${f ? `Свой шрифт: <b style="color:var(--fg)">${esc(f.name)}</b>` : 'Стандартные шрифты Roblox.'}</p>
        <div class="set-row"><div class="grow"><div class="name">Где заменить</div><div class="meta">Китайские и японские символы не трогаются.</div></div>
          ${segHtml([['interface', 'Интерфейс'], ['all', 'Все шрифты']], f ? f.scope : (localStorage.getItem('st.fontScope') || 'interface'), 'data-seg="font-scope"')}</div>
        <div class="actions" style="margin-top:12px"><button class="btn" data-act="font-pick">${ic('file')}Выбрать .ttf / .otf…</button>${f ? '<button class="btn ghost" data-act="font-reset">Сбросить</button>' : ''}</div>
      </section>
      <section class="card fly">
        <h3>Курсор</h3>
        <div class="chips" style="margin-bottom:10px">${S.cursorSets.map((c) => `<button class="chip" data-act="cursor-set" data-name="${esc(c)}">${esc(c)}</button>`).join('') || '<span class="muted">Встроенных наборов нет.</span>'}</div>
        ${S.cursors.map(slotRow).join('')}
      </section>
    </div>
    ${S.loadingScreen && S.loadingScreen.available ? `
    <section class="card fly loading-card" style="margin-top:16px">
      <div class="loading-preview" aria-hidden="true"><img src="assets/logo.png" alt=""><i></i></div>
      <div class="grow">
        <h3>Экран загрузки Roblox</h3>
        <p class="muted" style="margin:-4px 0 12px">Логотип SwatTrap вместо логотипа Roblox, белые крутилки и тёмный фон при входе в игру. Если у игры свой экран загрузки — Roblox покажет его.</p>
        ${segHtml([['off', 'Стандартный'], ['on', 'SwatTrap']], S.loadingScreen.on ? 'on' : 'off', 'data-seg="loading"')}
      </div>
    </section>` : ''}
    <section class="card fly no-tilt" style="margin-top:16px">
      <h3>Звуки игры</h3>
      ${S.sounds.map(slotRow).join('')}
    </section>`;
  },

  settings() {
    const s = S.settings, p = S.protocol, pr = ctx.prefs;
    return `
    <div class="grid two">
      <section class="card fly">
        <h3>Игры с сайта</h3>
        <p class="muted" style="margin:-4px 0 12px">${p.ours ? 'Кнопку «Играть» на roblox.com обрабатывает SwatTrap.' : 'Сейчас игры с сайта открывает другая программа.'}</p>
        <div class="code">${esc(p.current || 'Обработчик не задан')}</div>
        ${p.previous ? `<div class="meta muted" style="margin-top:8px;font-size:12.5px">До SwatTrap: <span class="code">${esc(p.previous)}</span></div>` : ''}
        <div class="actions" style="margin-top:14px">
          <button class="btn ${p.ours ? '' : 'primary'}" data-act="protocol-register" ${p.ours ? 'disabled' : ''}>Сделать SwatTrap основным</button>
          <button class="btn ghost" data-act="protocol-restore" ${p.canRestore ? '' : 'disabled'}>Вернуть прежний</button>
        </div>
      </section>
      <section class="card fly">
        <h3>Поведение</h3>
        ${setRow('Закрывать SwatTrap после запуска', s.hideToTray ? 'Не действует, пока включён режим игры.' : 'Окно закроется, когда Roblox откроется.', 'closeOnLaunch', s.closeOnLaunch)}
        ${setRow('Город сервера', 'Уведомление, где находится сервер игры.', 'showServerLocation', s.showServerLocation)}
        ${setRow('История игр', 'Нужна для «На тот же сервер».', 'keepHistory', s.keepHistory)}
        ${setRow('Несколько Roblox сразу', S.multi.running ? `Сейчас открыто: ${S.multi.running}` : 'Можно открыть 2, 3, 4 клиента.', 'multiInstance', s.multiInstance)}
      </section>
      <section class="card fly">
        <h3>Режим игры</h3>
        ${setRow('Прятать SwatTrap в трей', 'После запуска Roblox окно уходит в трей и засыпает — почти ноль нагрузки. Клик по значку возвращает окно.', 'hideToTray', s.hideToTray)}
        ${setRow('Повышенный приоритет Roblox', 'Windows отдаёт игре процессор в первую очередь.', 'boostPriority', s.boostPriority)}
        ${setRow('Считать время в игре', 'Для экрана «Статистика».', 'trackPlaytime', s.trackPlaytime)}
      </section>
      <section class="card fly">
        <h3>Макрос клавиш</h3>
        ${setRow('Включить макрос', 'Пока в окне Roblox зажата клавиша — по кругу нажимаются нужные клавиши (i, o, i, o…). В других окнах не срабатывает. SwatTrap на время игры остаётся в трее.', 'macroEnabled', s.macroEnabled)}
        <div class="macro-grid">
          <div><div class="name">Зажимать</div><button class="btn macro-key" data-act="macro-trigger" data-vk="${s.macroTriggerKey}">${esc(vkName(s.macroTriggerKey))}</button></div>
          <div><div class="name">Нажимать по кругу</div><label class="field"><input type="text" maxlength="16" value="${esc(s.macroKeys)}" data-change="macro-keys" aria-label="Клавиши макроса" spellcheck="false"></label></div>
          <div><div class="name">Пауза, мс</div><label class="field"><input type="number" min="0" max="1000" step="1" value="${s.macroDelayMs}" data-change="macro-delay" aria-label="Пауза макроса в миллисекундах"></label></div>
        </div>
        <p class="muted macro-hint">Пауза — после каждого нажатия и отпускания. 0 — максимально быстро, но Roblox может пропускать нажатия; 5–15 мс — надёжно.</p>
      </section>
      <section class="card fly">
        <h3>Discord</h3>
        ${setRow('Показывать игру в Discord', 'В профиле: «Играет в <название игры>», иконка, время и кнопки «Открыть игру» и «Присоединиться». Если игра сообщает режим или раунд — он тоже будет виден. В меню Roblox — «В меню».', 'discordRpcEnabled', s.discordRpcEnabled)}
        ${s.discordBuiltIn ? `<details class="disclose"><summary>Своё приложение Discord (необязательно)</summary>${discordIdRow(s)}</details>` : discordIdRow(s)}
      </section>
      <section class="card fly">
        <h3>Интерфейс</h3>
        <div class="set-row"><div class="grow"><div class="name">Громкость</div></div></div>
        <div class="slider"><input type="range" min="0" max="100" step="1" value="${Math.round(audio.getVolume() * 100)}" data-input="volume" aria-label="Громкость"><output id="vol-out">${Math.round(audio.getVolume() * 100)}%</output></div>
        ${prefRow('Без звука', '', 'mute', audio.isMuted())}
        <div class="set-row"><div class="grow"><div class="name">Bloom</div><div class="meta">Сила свечения.</div></div></div>
        <div class="slider"><input type="range" min="0" max="200" step="5" value="${pr.bloom}" data-input="bloom" aria-label="Bloom"><output id="bloom-out">${pr.bloom}%</output></div>
        <div class="set-row"><div class="grow"><div class="name">Интро</div></div>${segHtml([['full', 'Полное'], ['short', 'Короткое'], ['off', 'Выкл']], pr.intro, 'data-seg="intro"')}</div>
        <div class="set-row"><div class="grow"><div class="name">Стиль интро</div></div>${segHtml([['chrome', 'Хром'], ['horror', 'Хоррор']], pr.introStyle, 'data-seg="introStyle"')}</div>
        <div class="set-row"><div class="grow"><div class="name">Качество эффектов</div><div class="meta">Авто держит частоту кадров.</div></div>${segHtml([['auto', 'Авто'], ['4', 'Высокое'], ['2', 'Среднее'], ['0', 'Низкое']], pr.quality, 'data-seg="quality"')}</div>
        ${prefRow('Счётчик FPS', 'Клавиша F3.', 'fps', pr.fps)}
      </section>
    </div>
    <div class="grid two" style="margin-top:16px">
      <section class="card fly">
        <h3>Тема</h3>
        <div class="set-row"><div class="grow"><div class="name">Фон</div></div>${segHtml([['demon', 'Демон'], ['dark', 'Тьма'], ['custom', 'Своя картинка']], pr.themeBg, 'data-seg="themeBg"')}</div>
        <div class="actions" style="margin:4px 0 12px"><button class="btn small" data-act="theme-pick">${ic('file')}Выбрать картинку…</button></div>
        <div class="set-row"><div class="grow"><div class="name">Цвет свечения</div><div class="meta">Свечение, блики и стекло. Текст остаётся белым.</div></div></div>
        <div class="swatches">${Object.entries(ctx.accents).map(([id, [name, rgb]]) => `<button class="swatch ${pr.accent === id ? 'on' : ''}" data-act="accent" data-id="${id}" style="--c:${rgb.join(',')}" title="${esc(name)}" aria-label="${esc(name)}"><i></i><span>${esc(name)}</span></button>`).join('')}</div>
      </section>
      <section class="card fly no-tilt">
        <h3>Очистка</h3>
        <div id="clean-list"><p class="muted">Считаю…</p></div>
        <div class="actions" style="margin-top:12px"><button class="btn" data-act="clean-all" id="clean-all" disabled>Очистить всё</button></div>
      </section>
    </div>
    <section class="card fly" style="margin-top:16px">
      <h3>Папки</h3>
      <div class="actions">
        <button class="btn" data-act="open" data-what="base">${ic('folder')}Папка SwatTrap</button>
        <button class="btn" data-act="open" data-what="mods">${ic('folder')}Моды</button>
        <button class="btn" data-act="open" data-what="logs">${ic('folder')}Логи</button>
      </div>
    </section>`;
  },

  about() {
    return `
    <section class="card about fly no-tilt">
      <img class="about-logo" src="assets/logo.png" alt="Логотип SwatTrap">
      <div>
        <h1 class="chrome-text" data-text="SWAT TRAP" style="font-size:46px;letter-spacing:.22em;word-spacing:.35em">SWAT TRAP</h1>
        <p class="muted" style="margin:8px 0 18px">Версия ${esc(S.appVersion || '—')} · свой загрузчик Roblox</p>
        <p>Скачивает и обновляет клиент Roblox, применяет FastFlags, моды, текстуры, шрифты, курсоры и звуки, помнит серверы и открывает несколько клиентов сразу.</p>
        <p class="muted">Только визуальные изменения клиента. Не связан с Roblox Corporation.</p>
        <p style="margin-top:18px"><span class="kbd">F3</span> счётчик FPS &nbsp; <span class="kbd">Ctrl</span>+<span class="kbd">1…9</span> разделы</p>
      </div>
    </section>`;
  },
};

function discordIdRow(s) {
  return `<div class="set-row"><div class="grow"><div class="name">Application ID</div><div class="meta">${s.discordBuiltIn ? 'Пусто — встроенное приложение SwatTrap. Свой ID нужен, только если хочешь другое имя в «Играет в …».' : 'Пока нужен свой: discord.com/developers/applications → New Application → назови «Roblox» → скопируй Application ID сюда.'}</div></div></div>
        <label class="field"><input type="text" inputmode="numeric" id="discord-id" value="${esc(s.discordClientId)}" placeholder="${s.discordBuiltIn ? 'встроенный' : 'например 1234567890123456789'}" data-change="discord-id" aria-label="Discord Application ID"></label>`;
}

function slotRow(c) {
  return `<div class="row">
    <div class="grow"><div class="name">${esc(c.title)}</div><div class="meta">${c.custom ? 'Свой' : 'Стандартный'}</div></div>
    <div class="actions">
      ${c.preset ? `<button class="btn small" data-act="slot-preset" data-id="${esc(c.id)}">${esc(c.preset)}</button>` : ''}
      <button class="btn small" data-act="slot-pick" data-id="${esc(c.id)}">${ic('file')}Выбрать…</button>
      ${c.custom ? `<button class="btn small ghost" data-act="slot-reset" data-id="${esc(c.id)}">Сбросить</button>` : ''}
    </div></div>`;
}

/** Код клавиши Windows → подпись на кнопке. */
function vkName(vk) {
  if ((vk >= 0x30 && vk <= 0x39) || (vk >= 0x41 && vk <= 0x5a)) return String.fromCharCode(vk);
  if (vk >= 0x70 && vk <= 0x87) return 'F' + (vk - 0x6f);
  return ({ 0x20: 'Пробел', 0x10: 'Shift', 0x11: 'Ctrl', 0x12: 'Alt', 0x09: 'Tab', 0x14: 'Caps Lock', 0x05: 'Мышь 4', 0x06: 'Мышь 5',
    0xc0: '`', 0xbd: '-', 0xbb: '=', 0xdb: '[', 0xdd: ']', 0xba: ';', 0xde: "'", 0xbc: ',', 0xbe: '.', 0xbf: '/' })[vk] || `Клавиша ${vk}`;
}

function setRow(name, meta, key, on) {
  return `<div class="set-row"><div class="grow"><div class="name">${esc(name)}</div>${meta ? `<div class="meta">${esc(meta)}</div>` : ''}</div>${toggleHtml(on, `data-act="setting" data-key="${key}" aria-label="${esc(name)}"`)}</div>`;
}
function prefRow(name, meta, key, on) {
  return `<div class="set-row"><div class="grow"><div class="name">${esc(name)}</div>${meta ? `<div class="meta">${esc(meta)}</div>` : ''}</div>${toggleHtml(on, `data-act="pref" data-key="${key}" aria-label="${esc(name)}"`)}</div>`;
}

const dur = (m) => (m >= 60 ? `${Math.floor(m / 60)} ч ${m % 60} мин` : `${m} мин`);
const hm = (m) => (m >= 60 ? `${(m / 60).toFixed(m >= 600 ? 0 : 1).replace('.', ',')} ч` : `${m} м`);
const plural = (n, one, few, many) => {
  const a = n % 10, b = n % 100;
  return a === 1 && b !== 11 ? one : a >= 2 && a <= 4 && (b < 12 || b > 14) ? few : many;
};
const fmtSize = (b) => (b >= 1073741824 ? (b / 1073741824).toFixed(1) + ' ГБ' : b >= 1048576 ? Math.round(b / 1048576) + ' МБ' : b >= 1024 ? Math.round(b / 1024) + ' КБ' : b + ' Б');

/** Карточка «часы + минуты» с прокруткой цифр. */
function statCard(min, label) {
  const h = Math.floor(min / 60), m = min % 60;
  return `<div class="card stat fly"><div class="num">${h ? `<span data-roll="${h}">0</span><small>ч</small> ` : ''}<span data-roll="${m}">0</span><small>мин</small></div><div class="lbl">${esc(label)}</div></div>`;
}

// Пресеты графики: меняют только эти ключи
// Только флаги из официального списка Roblox (allowlist, сент. 2025): остальные клиент молча игнорирует.
const LOD = ['DFIntCSGLevelOfDetailSwitchingDistance', 'DFIntCSGLevelOfDetailSwitchingDistanceL12', 'DFIntCSGLevelOfDetailSwitchingDistanceL23', 'DFIntCSGLevelOfDetailSwitchingDistanceL34'];
const lod = (...v) => Object.fromEntries(LOD.map((k, i) => [k, String(v[i])]));
const GFX_KEYS = ['DFIntDebugFRMQualityLevelOverride', 'DFFlagTextureQualityOverrideEnabled', 'DFIntTextureQualityOverride',
  'FIntDebugForceMSAASamples', 'FIntFRMMinGrassDistance', 'FIntFRMMaxGrassDistance', 'FIntGrassMovementReducedMotionFactor',
  'FFlagDebugSkyGray', 'DFFlagDebugPauseVoxelizer', 'DFFlagDisableDPIScale', ...LOD,
  // Старые ключи прошлых пресетов: при переключении убираются (Roblox их всё равно не читает)
  'FFlagDisablePostFx', 'FIntRenderShadowIntensity'];
const GFX = {
  game: { title: 'Как в игре', desc: 'Графику решает ползунок в Roblox', flags: {} },
  low: {
    title: 'Слабый ПК', desc: 'Уровень 1, простые текстуры, без травы и сглаживания, серое небо, ранний LOD',
    flags: {
      DFIntDebugFRMQualityLevelOverride: '1', DFFlagTextureQualityOverrideEnabled: 'true', DFIntTextureQualityOverride: '0',
      FIntDebugForceMSAASamples: '1', FIntFRMMinGrassDistance: '0', FIntFRMMaxGrassDistance: '0', FIntGrassMovementReducedMotionFactor: '0',
      FFlagDebugSkyGray: 'true', DFFlagDebugPauseVoxelizer: 'true', DFFlagDisableDPIScale: 'true', ...lod(1, 1, 1, 1),
    },
  },
  balance: {
    title: 'Баланс', desc: 'Уровень 10, хорошие текстуры, MSAA x2',
    flags: { DFIntDebugFRMQualityLevelOverride: '10', DFFlagTextureQualityOverrideEnabled: 'true', DFIntTextureQualityOverride: '2', FIntDebugForceMSAASamples: '2' },
  },
  max: {
    title: 'Максимум', desc: 'Уровень 21, лучшие текстуры, MSAA x4, дальняя трава, детали издалека',
    flags: {
      DFIntDebugFRMQualityLevelOverride: '21', DFFlagTextureQualityOverrideEnabled: 'true', DFIntTextureQualityOverride: '3',
      FIntDebugForceMSAASamples: '4', FIntFRMMinGrassDistance: '200', FIntFRMMaxGrassDistance: '500', ...lod(10000, 10000, 10000, 10000),
    },
  },
};

function gfxActive(flags) {
  for (const [id, p] of Object.entries(GFX)) {
    const want = p.flags;
    if (GFX_KEYS.every((k) => (want[k] == null ? flags[k] == null : String(flags[k]).toLowerCase() === want[k]))) return id;
  }
  return null;
}

/** Список очистки: размеры считает программа. */
async function loadClean() {
  const box = $('#clean-list');
  if (!box) return;
  try {
    const r = await call('clean.scan');
    if (!$('#clean-list')) return;
    const total = r.items.reduce((a, x) => a + (x.needsClosedRoblox && r.robloxRunning ? 0 : x.bytes), 0);
    $('#clean-list').innerHTML = r.items.map((x) => {
      const blocked = x.needsClosedRoblox && r.robloxRunning;
      return `<div class="row clean-row">
        <div class="grow"><div class="name">${esc(x.title)}</div><div class="meta">${esc(blocked ? 'Закрой Roblox, чтобы очистить.' : x.description)}</div></div>
        <span class="badge ${x.bytes ? 'on' : ''}">${fmtSize(x.bytes)}</span>
        <button class="btn small" data-act="clean-one" data-id="${esc(x.id)}" ${x.bytes && !blocked ? '' : 'disabled'}>Очистить</button>
      </div>`;
    }).join('');
    const all = $('#clean-all');
    all.disabled = !total;
    all.dataset.ids = r.items.filter((x) => x.bytes && !(x.needsClosedRoblox && r.robloxRunning)).map((x) => x.id).join(',');
    all.textContent = total ? `Очистить всё · ${fmtSize(total)}` : 'Нечего чистить';
    decorate($('#clean-list'));
  } catch (e) {
    box.innerHTML = `<p class="muted">${esc(e.message)}</p>`;
  }
}

async function runClean(ids, el) {
  el.classList.add('loading');
  try {
    const r = await call('clean.run', { ids });
    toast('Очищено', `Освобождено ${fmtSize(r.freed)}.`, 'success');
  } finally {
    el.classList.remove('loading');
    loadClean();
  }
}
// ───────────── Каталог шрифтов ─────────────

const FONT_CATS = [['all', 'Все'], ['roblox', 'Шрифты Roblox'], ['sans', 'Без засечек'], ['serif', 'С засечками'], ['display', 'Заголовочные'], ['hand', 'Рукописные'], ['mono', 'Моноширинные']];
const FONT_CAT_NAME = { roblox: 'Шрифт Roblox', sans: 'Без засечек', serif: 'С засечками', display: 'Заголовочный', hand: 'Рукописный', mono: 'Моноширинный', other: 'Другое' };
const WEIGHT_NAME = { 100: 'Thin', 200: 'ExtraLight', 300: 'Light', 400: 'Regular', 500: 'Medium', 600: 'SemiBold', 700: 'Bold', 800: 'ExtraBold', 900: 'Black' };
const FONT_PAGE = 36;
const FS = { list: null, error: null, loading: null, q: '', cat: 'all', cy: true, text: 'Привет, Roblox! 123', shown: 0, weight: {}, css: new Set(), io: null, more: null };

const fontFileName = (family, w) => family.replace(/ /g, '') + '-' + (WEIGHT_NAME[w] || w);
/** Имя установленного шрифта для карточки: у шрифтов Roblox — имя файла клиента. */
const fontInstalledName = (f, w) => (f.files ? String(f.files[w] || '').replace(/\.(ttf|otf)$/i, '') : fontFileName(f.f, w));
/** Стоит ли эта карточка: свой шрифт совпал, или это оригинал Roblox и своего шрифта нет. */
const fontIsOn = (f, w) => (S.font ? S.font.name === fontInstalledName(f, w) : !!(f.files && f.f === 'Builder Sans' && w === 400));
const rbFace = (f, w) => `rbx ${f.f} ${w}`;
const fontWeight = (f) => FS.weight[f.f] ?? (f.w.includes(400) ? 400 : f.w[0]);
const fontNow = () => (S.font
  ? `Сейчас стоит <b>${esc(S.font.name)}</b> · ${S.font.scope === 'all' ? 'все шрифты' : 'интерфейс'}.`
  : 'Сейчас стандартный шрифт Roblox.') + ' Где заменять — на экране «Шрифт и звуки».';

function fontMatches() {
  const q = FS.q.trim().toLowerCase();
  return FS.list.filter((f) => (!FS.cy || f.cy) && (FS.cat === 'all' || f.c === FS.cat) && (!q || f.f.toLowerCase().includes(q)));
}

function fontCard(f) {
  const w = fontWeight(f);
  const on = fontIsOn(f, w);
  const face = f.files ? `font-family:'${esc(rbFace(f, w))}', var(--font)` : `font-family:'${esc(f.f)}', var(--font); font-weight:${w}`;
  return `<article class="font-card ${on ? 'on' : ''} ${f.files ? 'rbx' : ''}" data-family="${esc(f.f)}">
    <div class="font-top"><div class="font-name">${esc(f.f)}</div><div class="font-cat">${esc(f.note || FONT_CAT_NAME[f.c] || '')}${f.cy ? '' : ' · без кириллицы'}</div></div>
    <div class="font-preview" style="${face}">${esc(FS.text)}</div>
    <div class="font-foot">
      <div class="font-weights">${f.w.map((x) => `<button class="fw ${x === w ? 'on' : ''}" data-act="font-w" data-w="${x}" title="${WEIGHT_NAME[x] || x}">${x / 100}</button>`).join('')}</div>
      <button class="btn small ${on ? 'ghost' : ''}" data-act="font-install">${on ? 'Стоит' : 'Поставить'}</button>
    </div>
  </article>`;
}

/** Подгружает сам шрифт для превью, когда карточка подъезжает к экрану. */
function fontPreview(card) {
  const f = FS.list.find((x) => x.f === card.dataset.family);
  if (!f) return;
  const w = fontWeight(f);
  const key = f.f + ':' + w;
  const ready = () => card.classList.add('ready');
  if (f.files) {
    // Шрифт из клиента Roblox: файл отдаёт программа, браузер получает его как FontFace.
    if (!FS.css.has(key)) {
      FS.css.add(key);
      call('fonts.robloxData', { file: f.files[w] }).then((b64) => {
        const bytes = Uint8Array.from(atob(b64), (c) => c.charCodeAt(0));
        const face = new FontFace(rbFace(f, w), bytes.buffer);
        document.fonts.add(face);
        return face.load();
      }).then(ready, ready);
    } else document.fonts.load(`26px "${rbFace(f, w)}"`, FS.text).then(ready, ready);
    setTimeout(ready, 4000);
    return;
  }
  if (!FS.css.has(key)) {
    FS.css.add(key);
    const link = document.createElement('link');
    link.rel = 'stylesheet';
    link.href = `https://fonts.googleapis.com/css2?family=${encodeURIComponent(f.f).replace(/%20/g, '+')}:wght@${w}&display=swap`;
    document.head.appendChild(link);
  }
  document.fonts.load(`${w} 26px "${f.f}"`, FS.text).then(ready, ready);
  setTimeout(ready, 4000); // без сети превью покажется стандартным шрифтом
}

async function loadFonts(el) {
  const grid = $('#font-grid', el);
  if (!FS.list) {
    grid.innerHTML = '<div class="font-wait muted"><span class="spin"></span>Загружаю каталог Google Fonts…</div>';
    try {
      FS.loading ??= Promise.all([call('fonts.roblox').catch(() => []), call('fonts.catalog')]).then(([rb, gf]) => [...rb, ...gf]);
      FS.list = await FS.loading;
      FS.error = null;
    } catch (err) {
      FS.loading = null;
      FS.error = err.message;
    }
    if (!el.isConnected) return;
  }
  if (FS.error) {
    grid.innerHTML = empty(FS.error, '<button class="btn small" data-act="font-retry">Ещё раз</button>');
    return;
  }
  renderFonts(true);
}

function renderFonts(reset) {
  const grid = $('#font-grid');
  if (!grid || !FS.list) return;
  const all = fontMatches();
  if (reset) {
    grid.innerHTML = '';
    FS.shown = 0;
    if (FS.io) FS.io.disconnect();
    if (FS.more) FS.more.disconnect();
    FS.io = new IntersectionObserver((es) => {
      for (const e of es) if (e.isIntersecting) { FS.io.unobserve(e.target); fontPreview(e.target); }
    }, { rootMargin: '400px 0px' });
    FS.more = new IntersectionObserver((es) => { if (es.some((e) => e.isIntersecting)) renderFonts(false); }, { rootMargin: '600px 0px' });
  }
  const more = $('#font-more');
  if (!all.length) {
    grid.innerHTML = empty(FS.q ? `Ничего не нашлось по «${FS.q}».` : 'В этой категории пусто.');
    more.textContent = '';
    return;
  }
  const next = all.slice(FS.shown, FS.shown + FONT_PAGE);
  const tmp = document.createElement('div');
  tmp.innerHTML = next.map(fontCard).join('');
  const cards = [...tmp.children];
  grid.append(...cards);
  decorate(grid);
  for (const c of cards) FS.io.observe(c);
  FS.shown += next.length;
  more.textContent = FS.shown < all.length ? `Показано ${FS.shown} из ${all.length}` : `${all.length} ${plural(all.length, 'шрифт', 'шрифта', 'шрифтов')}`;
  FS.more.disconnect();
  if (FS.shown < all.length) FS.more.observe(more);
}

function markInstalled() {
  for (const card of $$('.font-card')) {
    const f = FS.list.find((x) => x.f === card.dataset.family);
    const on = !!(f && fontIsOn(f, fontWeight(f)));
    card.classList.toggle('on', on);
    const b = $('[data-act="font-install"]', card);
    b.textContent = on ? 'Стоит' : 'Поставить';
    b.classList.toggle('ghost', on);
  }
  const now = $('.font-now');
  if (now) now.innerHTML = fontNow();
  const orig = $('[data-act="font-original"]');
  if (orig) orig.hidden = !S.font;
}

let fontTimer = 0;

const flagsText = (f) => JSON.stringify(f, null, 2);

function presetOn(p, flags) {
  return Object.entries(p.flags).every(([k, v]) => flags[k] != null && String(flags[k]).toLowerCase() === String(v).toLowerCase());
}

function after(id, el, animate) {
  for (const r of $$('input[type="range"]', el)) r.style.setProperty('--p', ((+r.value - +r.min) / (+r.max - +r.min) * 100) + '%');
  for (const n of $$('[data-roll]', el)) {
    const v = n.dataset.roll;
    if (animate) setTimeout(() => roll(n, v), 120); else roll(n, v);
  }
  if (id === 'settings') loadClean();
  if (id === 'fonts') loadFonts(el);
  if (id === 'home' && launching) {
    $('#play-btn').classList.add('loading');
    $('#home-progress').hidden = false;
  }
}

// ───────────── Запуск ─────────────

function onProgress(p) {
  const status = $('#home-status') || $('#launch-status');
  if (status) status.textContent = p.status;
  const bar = $('#home-progress i') || $('#launch-bar');
  if (bar) bar.style.width = Math.max(2, p.percent) + '%';
  const pct = $('#home-pct');
  if (pct) roll(pct, Math.round(p.percent));
}

async function launch(uri, btn) {
  if (launching) return;
  launching = true;
  // При запуске Roblox звучит только клик по кнопке — никаких других звуков.
  if (btn) btn.classList.add('loading');
  const prog = $('#home-progress');
  if (prog) prog.hidden = false;
  if (ctx.fx && btn && !reduced()) {
    const r = btn.getBoundingClientRect();
    ctx.fx.flare(r.left + r.width / 2, r.top + r.height / 2, 480, 0.6, 0.35);
  }
  try {
    const r = await call('launch', uri ? { uri } : {});
    toast('Roblox запущен', r.warning || 'Хорошей игры.', 'success', { silent: true });
    if (r.afterLaunch === 'tray') { setTimeout(() => call('win.tray'), 900); }
    else if (r.closeOnLaunch) { setTimeout(() => ctx.exit({ silent: true }), 700); return; }
    await refresh(false);
  } catch (e) {
    toast('Не удалось запустить', e.message, 'error');
  } finally {
    launching = false;
    const b = $('#play-btn'); if (b) b.classList.remove('loading');
    const pg = $('#home-progress'); if (pg) pg.hidden = true;
    const st = $('#home-status'); if (st && S) st.textContent = S.client.version ? 'Готов. Версия ' + S.client.version.replace('version-', '') : 'Готов';
    const pct = $('#home-pct'); if (pct) pct.textContent = '';
    if (current === 'home') renderInto('home', false);
  }
}

// ───────────── Действия ─────────────

async function act(a, el, e) {
  try {
    switch (a) {
      case 'font-q':
        FS.q = el.value;
        clearTimeout(fontTimer);
        fontTimer = setTimeout(() => renderFonts(true), 160);
        return;
      case 'font-text':
        FS.text = el.value || 'Привет, Roblox! 123';
        for (const p of $$('.font-preview')) p.textContent = FS.text;
        return;
      case 'font-cat':
        FS.cat = el.dataset.v;
        for (const c of $$('.font-cats .chip[data-act="font-cat"]')) c.classList.toggle('on', c === el);
        renderFonts(true);
        return;
      case 'font-cy':
        FS.cy = !FS.cy;
        el.classList.toggle('on', FS.cy);
        renderFonts(true);
        return;
      case 'font-original':
        await call('font.reset');
        await refresh(false);
        markInstalled();
        toast('Оригинальный шрифт Roblox', 'Вернётся при следующем запуске Roblox.', 'success');
        return;
      case 'font-retry': return loadFonts(el.closest('.screen'));
      case 'font-w': {
        const card = el.closest('.font-card');
        FS.weight[card.dataset.family] = +el.dataset.w;
        for (const b of $$('.fw', card)) b.classList.toggle('on', b === el);
        const ff = FS.list.find((x) => x.f === card.dataset.family);
        if (ff && ff.files) $('.font-preview', card).style.fontFamily = `'${rbFace(ff, +el.dataset.w)}', var(--font)`;
        else $('.font-preview', card).style.fontWeight = el.dataset.w;
        card.classList.remove('ready');
        fontPreview(card);
        markInstalled();
        return;
      }
      case 'font-install': {
        const card = el.closest('.font-card');
        const family = card.dataset.family;
        const f = FS.list.find((x) => x.f === family);
        if (fontIsOn(f, fontWeight(f))) return;
        const scope = S.font ? S.font.scope : (localStorage.getItem('st.fontScope') || 'interface');
        el.classList.add('loading');
        try {
          if (f.files && f.f === 'Builder Sans' && fontWeight(f) === 400) {
            // Обычный Builder Sans — это и есть оригинал: просто убираем свой шрифт.
            await call('font.reset');
            await refresh(false);
            markInstalled();
            toast('Оригинальный шрифт Roblox', 'Вернётся при следующем запуске Roblox.', 'success');
            return;
          }
          const name = f.files
            ? await call('fonts.robloxInstall', { file: f.files[fontWeight(f)], scope })
            : await call('fonts.install', { family, weight: fontWeight(f), scope });
          await refresh(false);
          markInstalled();
          toast('Шрифт установлен', `${name} — применится при следующем запуске Roblox.`, 'success');
        } finally {
          el.classList.remove('loading');
        }
        return;
      }
      case 'launch': return launch(null, el);
      case 'rejoin': return launch(S.history[+el.dataset.i].rejoinUri, el);
      case 'play-game': return launch(S.history[+el.dataset.i].gameUri, el);
      case 'refresh': await refresh(); audio.play('success'); return;
      case 'open': return call('open', { what: el.dataset.what });

      case 'profile-pick':
        localStorage.setItem('st.profile', el.dataset.name);
        for (const c of $$('#profile-chips .chip')) c.classList.toggle('on', c === el);
        return;
      case 'profile-apply': {
        const name = $('#profile-chips .chip.on')?.dataset.name;
        if (!name) return;
        await call('profile.apply', { name });
        await refresh();
        toast(`Профиль «${name}» применён`, 'Сработает при следующем запуске Roblox.', 'success');
        return;
      }
      case 'profile-save': {
        const name = await modal({ title: 'Новый профиль', text: 'Сохранит текущие FastFlags, моды и шрифт.', input: $('#profile-chips .chip.on')?.dataset.name || '', ok: 'Сохранить', from: el });
        if (!name || !name.trim()) return;
        await call('profile.save', { name });
        localStorage.setItem('st.profile', name.trim());
        await refresh();
        toast('Профиль сохранён', name.trim(), 'success');
        return;
      }
      case 'profile-delete': {
        const name = $('#profile-chips .chip.on')?.dataset.name;
        if (!name) return;
        if (!(await modal({ title: 'Удалить профиль?', text: `«${name}» исчезнет навсегда.`, ok: 'Удалить', from: el }))) return;
        await call('profile.delete', { name });
        await refresh();
        return;
      }

      case 'play-place': return launch(`roblox://experiences/start?placeId=${el.dataset.place}`, el);
      case 'stats-clear':
        if (!(await modal({ title: 'Сбросить статистику?', text: 'Всё наигранное время будет удалено. История игр останется.', ok: 'Сбросить', from: el }))) return;
        await call('stats.clear');
        await refresh();
        return;
      case 'gfx': {
        const p = GFX[el.dataset.id];
        let flags;
        try { flags = JSON.parse($('#flags-editor').value || '{}'); } catch { flags = { ...S.flags }; }
        for (const k of GFX_KEYS) delete flags[k];
        Object.assign(flags, p.flags);
        await call('flags.save', { json: JSON.stringify(flags) });
        flagsDirty = false;
        await refresh();
        toast(`Графика: ${p.title}`, 'Применится при следующем запуске Roblox.', 'success');
        return;
      }
      case 'clean-one': return runClean([el.dataset.id], el);
      case 'clean-all': {
        const ids = (el.dataset.ids || '').split(',').filter(Boolean);
        if (!ids.length) return;
        if (!(await modal({ title: 'Очистить всё?', text: 'Логи, кэш, старые версии клиента и загрузки будут удалены. Твои моды, настройки и история не тронутся.', ok: 'Очистить', from: el }))) return;
        return runClean(ids, el);
      }
      case 'accent':
        ctx.setPref('accent', el.dataset.id);
        for (const b of $$('.swatch')) b.classList.toggle('on', b === el);
        return;
      case 'theme-pick': {
        const url = await call('theme.pick');
        if (!url) return;
        await ctx.setPref('themeBg', 'custom');
        const seg = $('[data-seg="themeBg"]');
        if (seg) selectSeg(seg, 'custom');
        toast('Фон изменён', 'Картинка сохранена в папке SwatTrap.', 'success');
        return;
      }

      case 'history-clear':
        if (!(await modal({ title: 'Очистить историю?', text: 'Все записи об играх будут удалены.', ok: 'Очистить', from: el }))) return;
        await call('history.clear');
        await refresh();
        return;

      case 'preset': {
        const ed = $('#flags-editor');
        let flags;
        try { flags = ed.value.trim() ? JSON.parse(ed.value) : {}; } catch (err) {
          toast('Сначала исправь JSON', err.message, 'error');
          return;
        }
        const on = flipToggle(el);
        const p = S.presets[+el.dataset.i];
        for (const [k, v] of Object.entries(p.flags)) { if (on) flags[k] = v; else delete flags[k]; }
        ed.value = flagsText(flags);
        markFlags();
        return;
      }
      case 'flags-edit': markFlags(); return;
      case 'flags-reset': $('#flags-editor').value = flagsText(S.flags); markFlags(false); return;
      case 'flags-save': {
        const status = $('#flag-status');
        el.classList.add('loading');
        try {
          const r = await call('flags.save', { json: $('#flags-editor').value });
          flagsDirty = false;
          S = await call('getState');
          $('#flags-editor').value = flagsText(S.flags);
          status.classList.remove('err');
          status.textContent = `Сохранено: ${r.count} флагов. Применится при следующем запуске.`;
          audio.play('success');
          syncPresets();
        } catch (err) {
          status.classList.add('err');
          status.textContent = err.message;
          audio.play('error');
        } finally { el.classList.remove('loading'); }
        return;
      }

      case 'mod': {
        const on = flipToggle(el);
        await call('mods.set', { name: el.dataset.name, on });
        S = await call('getState');
        return;
      }
      case 'mods-import': {
        const name = await call('mods.import');
        if (name) { await refresh(); toast('Пак импортирован', name, 'success'); }
        return;
      }

      case 'tex-pick': {
        el.classList.add('loading');
        try {
          if (await call('tex.pick', { id: el.dataset.id })) { await refresh(); toast('Текстура готова', 'Сжата в DDS и включена в «Мои моды».', 'success'); }
        } finally { el.classList.remove('loading'); }
        return;
      }
      case 'tex-reset': await call('tex.reset', { id: el.dataset.id }); await refresh(); return;

      case 'font-pick': {
        const scope = $('[data-seg="font-scope"] button.on')?.dataset.v || 'interface';
        if (await call('font.pick', { scope })) { await refresh(); toast('Шрифт установлен', 'Применится при следующем запуске Roblox.', 'success'); }
        return;
      }
      case 'font-reset': await call('font.reset'); await refresh(); return;
      case 'cursor-set':
        await call('cursor.set', { name: el.dataset.name });
        await refresh();
        toast('Курсор изменён', el.dataset.name, 'success');
        return;
      case 'slot-pick': if (await call('slot.pick', { id: el.dataset.id })) { await refresh(); audio.play('success'); } return;
      case 'slot-preset': await call('slot.preset', { id: el.dataset.id }); await refresh(); toast('Готово', el.textContent.trim(), 'success'); return;
      case 'slot-reset': await call('slot.reset', { id: el.dataset.id }); await refresh(); return;

      case 'protocol-register': await call('protocol.register'); await refresh(); toast('Готово', 'Теперь игры с сайта открывает SwatTrap.', 'success'); return;
      case 'protocol-restore': await call('protocol.restore'); await refresh(); toast('Возвращено', 'Игры с сайта снова открывает прежняя программа.'); return;

      case 'setting': {
        const on = flipToggle(el);
        const r = await call('settings.set', { key: el.dataset.key, value: on });
        S = await call('getState');
        if (r && r.warning) toast('Несколько Roblox', r.warning);
        if (el.dataset.key === 'keepHistory' || el.dataset.key === 'multiInstance') updateNavFoot();
        return;
      }
      case 'macro-trigger': {
        if (el.classList.contains('listening')) return;
        el.classList.add('listening');
        el.textContent = 'Нажми клавишу…';
        const vk = await new Promise((resolve) => {
          const onKey = (ev) => {
            ev.preventDefault();
            ev.stopPropagation();
            removeEventListener('keydown', onKey, true);
            resolve(ev.key === 'Escape' ? null : ev.keyCode);
          };
          addEventListener('keydown', onKey, true);
        });
        el.classList.remove('listening');
        if (vk) {
          try {
            await call('settings.set', { key: 'macroTriggerKey', value: vk });
            S = await call('getState');
          } catch (err) { toast('Макрос', err.message, 'error'); }
        }
        el.textContent = vkName(S.settings.macroTriggerKey);
        return;
      }
      case 'macro-keys':
      case 'macro-delay': {
        const key = a === 'macro-keys' ? 'macroKeys' : 'macroDelayMs';
        const value = a === 'macro-keys' ? el.value.trim() : Math.max(0, Math.min(1000, Math.round(+el.value || 0)));
        try {
          await call('settings.set', { key, value });
          S = await call('getState');
          audio.play('success');
        } catch (err) {
          toast('Макрос', err.message, 'error');
          el.value = S.settings[key];
        }
        return;
      }
      case 'discord-id': {
        try {
          await call('settings.set', { key: 'discordClientId', value: el.value });
          S = await call('getState');
          audio.play('success');
        } catch (err) {
          toast('Discord', err.message, 'error');
          el.value = S.settings.discordClientId;
        }
        return;
      }

      case 'pref': {
        const on = flipToggle(el);
        ctx.setPref(el.dataset.key, on);
        return;
      }
      case 'volume': {
        const v = +el.value;
        el.style.setProperty('--p', v + '%');
        $('#vol-out').textContent = v + '%';
        audio.setVolume(v / 100);
        audio.slider(v / 100);
        return;
      }
      case 'bloom': {
        const v = +el.value;
        el.style.setProperty('--p', (v / 2) + '%');
        $('#bloom-out').textContent = v + '%';
        ctx.setPref('bloom', v);
        audio.slider(v / 200);
        return;
      }
      default: break;
    }
  } catch (err) {
    toast('Ошибка', err.message, 'error');
  }
}

function markFlags(dirty = true) {
  flagsDirty = dirty;
  const s = $('#flag-status');
  if (!s) return;
  let ok = true;
  try { const v = $('#flags-editor').value.trim(); if (v) { const o = JSON.parse(v); ok = o && typeof o === 'object' && !Array.isArray(o); } } catch { ok = false; }
  s.classList.toggle('err', !ok);
  s.textContent = !ok ? 'Ошибка в JSON' : dirty ? 'Не сохранено' : `${Object.keys(S.flags).length} флагов сохранено`;
  if (ok) syncPresets();
}

function syncPresets() {
  let flags;
  try { flags = JSON.parse($('#flags-editor').value || '{}'); } catch { return; }

  for (const t of $$('.toggle[data-act="preset"]')) {
    const on = presetOn(S.presets[+t.dataset.i], flags);
    t.classList.toggle('on', on);
    t.setAttribute('aria-checked', String(on));
  }
}

// Сегменты (интро, качество, область шрифта)
document.addEventListener('click', async (e) => {
  const b = e.target.closest('.seg button');
  if (!b) return;
  const seg = b.closest('.seg');
  if (b.classList.contains('on')) return;
  selectSeg(seg, b.dataset.v);
  audio.play('toggle_on');
  const kind = seg.dataset.seg;
  if (kind === 'intro' || kind === 'introStyle' || kind === 'quality' || kind === 'themeBg') ctx.setPref(kind, b.dataset.v);
  if (kind === 'loading') {
    try {
      await call('loading.set', { on: b.dataset.v === 'on' });
      S = await call('getState');
      toast('Экран загрузки', b.dataset.v === 'on' ? 'SwatTrap. Применится при следующем запуске Roblox.' : 'Стандартный.', 'success');
    } catch (err) { toast('Ошибка', err.message, 'error'); }
  }
  if (kind === 'font-scope') {
    localStorage.setItem('st.fontScope', b.dataset.v);
    if (S.font) { await call('font.scope', { scope: b.dataset.v }); S = await call('getState'); }
  }
});

export function currentScreen() { return current; }
export function hasUnsavedFlags() { return flagsDirty; }

/** Компактный режим: запуск игры со страницы сайта. */
export async function runSiteLaunch() {
  const status = $('#launch-status');
  try {
    await call('launchFromSite');
    status.textContent = 'Roblox запущен';
    $('#launch-bar').style.width = '100%';
    setTimeout(() => ctx.exit({ silent: true }), 600);
  } catch (e) {
    status.textContent = 'Ошибка: ' + e.message;
    audio.play('error');
    $('#launch-actions').hidden = false;
    $('#launch-close').focus();
  }
}
