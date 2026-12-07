// Мост к C# (WebView2 postMessage). В обычном браузере — демо-бэкенд с теми же методами,
// чтобы интерфейс можно было открыть и проверить без программы.

const wv = window.chrome && window.chrome.webview;
export const isNative = !!wv;

const pending = new Map();
const listeners = new Map();
let nextId = 1;

export function on(ev, fn) {
  if (!listeners.has(ev)) listeners.set(ev, new Set());
  listeners.get(ev).add(fn);
}

function emit(ev, d) {
  const set = listeners.get(ev);
  if (set) for (const fn of set) fn(d);
}

if (wv) {
  wv.addEventListener('message', (e) => {
    const msg = e.data;
    if (msg && msg.ev) { emit(msg.ev, msg.d); return; }
    const p = pending.get(msg.id);
    if (!p) return;
    pending.delete(msg.id);
    msg.ok ? p.resolve(msg.r) : p.reject(new Error(msg.e || 'Ошибка'));
  });
}

export function call(m, p) {
  if (!wv) return mock(m, p || {});
  const id = nextId++;
  return new Promise((resolve, reject) => {
    pending.set(id, { resolve, reject });
    wv.postMessage({ id, m, p: p || {} });
  });
}

// ───────────── Демо-бэкенд ─────────────

const presets = [
  { title: 'Без ограничения FPS', description: 'Снимает лимит 60 кадров в секунду', flags: { DFIntTaskSchedulerTargetFps: '9999' } },
  { title: 'Vulkan', description: 'Рендер через Vulkan вместо Direct3D', flags: { FFlagDebugGraphicsPreferVulkan: 'true' } },
  { title: 'Direct3D 11', description: 'Принудительно D3D11', flags: { FFlagDebugGraphicsPreferD3D11: 'true' } },
  { title: 'Сглаживание MSAA ×8', description: 'Более гладкие края', flags: { FIntDebugForceMSAASamples: '8' } },
  { title: 'Максимальные текстуры', description: 'Не снижать качество текстур', flags: { DFIntTextureQualityOverride: '3', DFFlagTextureQualityOverrideEnabled: 'true' } },
  { title: 'Максимальная графика', description: 'Дальность прорисовки и детали на максимум', flags: { DFIntDebugFRMQualityLevelOverride: '21' } },
  { title: 'Без пост-эффектов', description: 'Отключает блюр, блум и цветокоррекцию игр', flags: { FFlagDisablePostFx: 'true' } },
];

const demo = {
  appVersion: '0.2.0',
  launchMode: new URLSearchParams(location.search).get('mode') === 'launch',
  client: { version: 'version-7d1f0c4ba2a64f9e' },
  settings: { closeOnLaunch: true, showServerLocation: true, discordRpcEnabled: false, discordClientId: '', multiInstance: true, keepHistory: true, trackPlaytime: true, hideToTray: true, boostPriority: true, macroEnabled: true, macroTriggerKey: 88, macroKeys: 'io', macroDelayMs: 5, discordBuiltIn: true },
  loadingScreen: { available: true, on: false },
  stats: {
    today: 74, week: 742, month: 2310, total: 5875, streak: 5, daysPlayed: 23,
    days: [0, 35, 120, 0, 64, 210, 95, 0, 48, 133, 180, 56, 92, 74].map((m, i) => ({ date: `2026-11-${24 + i}`, label: i === 13 ? 'сег' : ['пн', 'вт', 'ср', 'чт', 'пт', 'сб', 'вс'][i % 7], minutes: m })),
    topWeek: [{ name: 'Hood Customs', placeId: 9825515356, minutes: 412 }, { name: 'Blox Fruits', placeId: 2753915549, minutes: 188 }, { name: 'Doors', placeId: 6516141723, minutes: 96 }, { name: 'Arsenal', placeId: 286090429, minutes: 46 }],
    topAll: [{ name: 'Hood Customs', placeId: 9825515356, minutes: 2930 }, { name: 'Blox Fruits', placeId: 2753915549, minutes: 1650 }, { name: 'Doors', placeId: 6516141723, minutes: 702 }, { name: 'Arsenal', placeId: 286090429, minutes: 410 }, { name: 'Natural Disaster Survival', placeId: 189707, minutes: 183 }],
  },
  flags: { DFIntTaskSchedulerTargetFps: '9999', FIntDebugForceMSAASamples: '8' },
  presets,
  mods: [
    { name: 'HD-Plastic', enabled: true },
    { name: 'Realistic-Water', enabled: true },
    { name: 'Мои моды', enabled: true, custom: true },
    { name: 'Old-Sky', enabled: false },
  ],
  textures: [
    { id: 'plastic-detail', title: 'Пластик (детали)', description: 'Мелкая фактура пластика, карта нормалей 1024×1024', custom: true },
    { id: 'sky-bk', title: 'Небо — сзади', description: 'Грань скайбокса', custom: false },
    { id: 'sky-dn', title: 'Небо — низ', description: 'Грань скайбокса', custom: false },
    { id: 'sky-ft', title: 'Небо — спереди', description: 'Грань скайбокса', custom: false },
    { id: 'sky-lf', title: 'Небо — слева', description: 'Грань скайбокса', custom: false },
    { id: 'sky-rt', title: 'Небо — справа', description: 'Грань скайбокса', custom: false },
    { id: 'sky-up', title: 'Небо — верх', description: 'Грань скайбокса', custom: false },
  ],
  history: [
    { name: 'Doors', placeId: 6516141723, joined: '07.12 21:14', minutes: 48, location: 'Frankfurt, Hesse, Germany', rejoinUri: 'roblox://x', gameUri: 'roblox://y' },
    { name: 'Blox Fruits', placeId: 2753915549, joined: '07.12 19:02', minutes: 126, location: 'Amsterdam, Netherlands', rejoinUri: 'roblox://x', gameUri: 'roblox://y' },
    { name: 'Natural Disaster Survival', placeId: 189707, joined: '06.12 23:40', minutes: 17, location: 'Warsaw, Poland', rejoinUri: 'roblox://x', gameUri: 'roblox://y' },
    { name: 'Arsenal', placeId: 286090429, joined: '06.12 22:11', minutes: null, location: null, rejoinUri: 'roblox://x', gameUri: 'roblox://y' },
  ],
  profiles: [
    { name: 'Турнир', flags: 2, mods: 1, font: null },
    { name: 'Красиво', flags: 5, mods: 3, font: 'Montserrat' },
  ],
  font: { name: 'Montserrat-Bold', scope: 'interface' },
  cursorSets: ['Красный прицел', 'Прицел', 'Стрелка', 'Точка'],
  cursors: [
    { id: 'cursor-arrow', title: 'Курсор', custom: true },
    { id: 'cursor-far', title: 'Курсор (вдали от объектов)', custom: true },
    { id: 'cursor-ibeam', title: 'Курсор в поле ввода', custom: false },
  ],
  sounds: [
    { id: 'sound-death', title: 'Звук смерти', custom: true, preset: 'Классический «oof»' },
    { id: 'sound-jump', title: 'Прыжок', custom: false },
    { id: 'sound-land', title: 'Приземление', custom: false },
    { id: 'sound-steps', title: 'Шаги', custom: false },
    { id: 'sound-fall', title: 'Падение', custom: false },
    { id: 'sound-getup', title: 'Подъём', custom: false },
    { id: 'sound-swim', title: 'Плавание', custom: false },
    { id: 'sound-explosion', title: 'Взрыв', custom: false },
    { id: 'sound-water', title: 'Удар о воду', custom: false },
  ],
  protocol: { ours: true, current: '"C:\\SwatTrap\\SwatTrap.exe" -player "%1"', previous: '"C:\\Roblox\\RobloxPlayerBeta.exe" %1', canRestore: true },
  multi: { running: 0, holder: false },
};

const wait = (ms) => new Promise((r) => setTimeout(r, ms));
const clone = (o) => JSON.parse(JSON.stringify(o));

async function mock(m, p) {
  await wait(30);
  switch (m) {
    case 'getState': return clone(demo);
    case 'launch':
    case 'launchFromSite': {
      const steps = ['Проверяю версию Roblox…', 'Скачиваю пакеты: 6 из 21', 'Скачиваю пакеты: 14 из 21', 'Распаковка…', 'Применяю FastFlags и моды…', 'Запускаю Roblox…'];
      for (let i = 0; i < steps.length; i++) {
        emit('progress', { status: steps[i], percent: Math.round(((i + 1) / steps.length) * 100) });
        await wait(420);
      }
      return { warning: null, closeOnLaunch: false };
    }
    case 'flags.save': {
      let obj;
      try { obj = p.json.trim() ? JSON.parse(p.json) : {}; } catch (e) { throw new Error('Ошибка в JSON: ' + e.message); }
      if (typeof obj !== 'object' || Array.isArray(obj) || obj === null) throw new Error('Ошибка в JSON: нужен объект { "Флаг": значение }');
      demo.flags = {};
      for (const [k, v] of Object.entries(obj)) demo.flags[k] = typeof v === 'string' ? v : JSON.stringify(v);
      return { count: Object.keys(demo.flags).length };
    }
    case 'mods.set': { const x = demo.mods.find((q) => q.name === p.name); if (x) x.enabled = !!p.on; return null; }
    case 'mods.import': await wait(300); demo.mods.push({ name: 'Импорт ' + demo.mods.length, enabled: true }); return 'Импорт';
    case 'tex.pick': await wait(1200); demo.textures.find((t) => t.id === p.id).custom = true; return true;
    case 'tex.reset': demo.textures.find((t) => t.id === p.id).custom = false; return null;
    case 'history.clear': demo.history = []; return null;
    case 'stats.clear': demo.stats.total = 0; return null;
    case 'clean.scan': await wait(200); return { robloxRunning: false, items: [
      { id: 'roblox-logs', title: 'Логи Roblox', description: 'Текстовые логи клиента.', bytes: 873000, needsClosedRoblox: true },
      { id: 'roblox-cache', title: 'Кэш Roblox', description: 'Временные файлы клиента.', bytes: 26200000, needsClosedRoblox: true },
      { id: 'old-versions', title: 'Старые версии клиента', description: 'Папки прошлых версий.', bytes: 0, needsClosedRoblox: false },
      { id: 'downloads', title: 'Загрузки SwatTrap', description: 'Скачанные пакеты.', bytes: 8192, needsClosedRoblox: false },
      { id: 'swattrap-logs', title: 'Старые логи SwatTrap', description: 'Остаются пять последних.', bytes: 912000, needsClosedRoblox: false }] };
    case 'clean.run': await wait(400); return { freed: 27985000, robloxRunning: false };
    case 'loading.set': demo.loadingScreen.on = !!p.on; return null;
    case 'theme.bg': case 'theme.pick': return null;
    case 'win.tray': return null;
    case 'settings.set':
      if (p.key === 'discordClientId' && p.value && !/^\d+$/.test(p.value)) throw new Error('Application ID состоит только из цифр.');
      demo.settings[p.key] = p.value;
      return { warning: null };
    case 'profile.save':
      if (!p.name.trim()) throw new Error('Пустое название');
      demo.profiles = demo.profiles.filter((x) => x.name.toLowerCase() !== p.name.trim().toLowerCase());
      demo.profiles.push({ name: p.name.trim(), flags: Object.keys(demo.flags).length, mods: demo.mods.filter((x) => x.enabled).length, font: demo.font && demo.font.name });
      return null;
    case 'profile.apply': return null;
    case 'profile.delete': demo.profiles = demo.profiles.filter((x) => x.name !== p.name); return null;
    case 'font.pick': await wait(200); demo.font = { name: 'Inter-Black', scope: p.scope }; return true;
    case 'font.scope': if (demo.font) demo.font.scope = p.scope; return null;
    case 'font.reset': demo.font = null; return null;
    case 'fonts.catalog': {
      await wait(500);
      const W = [100, 200, 300, 400, 500, 600, 700, 800, 900];
      return [
        ['Roboto', 'sans', W, 1], ['Montserrat', 'sans', W, 1], ['Open Sans', 'sans', [300, 400, 500, 600, 700, 800], 1],
        ['Rubik', 'sans', [300, 400, 500, 600, 700, 800, 900], 1], ['Russo One', 'sans', [400], 1], ['Unbounded', 'display', W.slice(1), 1],
        ['Press Start 2P', 'display', [400], 1], ['Rubik Mono One', 'sans', [400], 1], ['Playfair Display', 'serif', [400, 500, 600, 700, 800, 900], 1],
        ['Lobster', 'display', [400], 1], ['Caveat', 'hand', [400, 500, 600, 700], 1], ['JetBrains Mono', 'mono', W.slice(0, 8), 1],
        ['Oswald', 'sans', [200, 300, 400, 500, 600, 700], 1], ['Comfortaa', 'display', [300, 400, 500, 600, 700], 1],
        ['Bebas Neue', 'sans', [400], 0], ['Anton', 'sans', [400], 0], ['Pacifico', 'hand', [400], 1], ['Exo 2', 'sans', W, 1],
      ].map(([f, c, w, cy], i) => ({ f, c, w, cy: !!cy, p: i + 1 }));
    }
    case 'fonts.roblox': return [
      { f: 'Builder Sans', c: 'roblox', w: [400, 500, 700, 800], cy: true, p: 0, note: 'Оригинал — сейчас в Roblox', files: { 400: 'BuilderSans-Regular.otf', 500: 'BuilderSans-Medium.otf', 700: 'BuilderSans-Bold.otf', 800: 'BuilderSans-ExtraBold.otf' } },
      { f: 'Source Sans Pro', c: 'roblox', w: [300, 400, 600, 700], cy: true, p: 1, note: 'Классический Roblox 2016–2022', files: { 300: 'SourceSansPro-Light.ttf', 400: 'SourceSansPro-Regular.ttf', 600: 'SourceSansPro-Semibold.ttf', 700: 'SourceSansPro-Bold.ttf' } },
    ];
    case 'fonts.robloxData': throw new Error('нет в браузере');
    case 'fonts.robloxInstall': await wait(300); demo.font = { name: p.file.replace(/\.(ttf|otf)$/, ''), scope: p.scope }; return demo.font.name;
    case 'fonts.install': await wait(900); demo.font = { name: p.family.replace(/ /g, '') + '-' + ({ 100: 'Thin', 200: 'ExtraLight', 300: 'Light', 400: 'Regular', 500: 'Medium', 600: 'SemiBold', 700: 'Bold', 800: 'ExtraBold', 900: 'Black' }[p.weight]), scope: p.scope }; return demo.font.name;
    case 'cursor.set': demo.cursors.forEach((c) => (c.custom = c.id !== 'cursor-ibeam' || c.custom)); return null;
    case 'slot.pick': { const s = [...demo.sounds, ...demo.cursors].find((x) => x.id === p.id); s.custom = true; return true; }
    case 'slot.preset': demo.sounds[0].custom = true; return null;
    case 'slot.reset': { const s = [...demo.sounds, ...demo.cursors].find((x) => x.id === p.id); s.custom = false; return null; }
    case 'protocol.register': demo.protocol.ours = true; demo.protocol.asked = true; return null;
    case 'protocol.decline': demo.protocol.asked = true; return null;
    case 'protocol.restore': demo.protocol.ours = false; demo.protocol.canRestore = false; return null;
    case 'open': case 'log': case 'win.drag': case 'win.resize': case 'win.min': case 'win.max': return null;
    case 'win.close': document.body.innerHTML = ''; document.body.style.background = '#000'; return null;
    default: throw new Error('Неизвестный метод ' + m);
  }
}
