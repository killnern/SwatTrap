// Фон: один WebGL2-холст. Демон за мокрым стеклом, капли со следами и преломлением,
// курсор как источник света, протирка запотевшего стекла, лучи, каустика, боке, пыль, молния.
// Стекло панелей (размытие под ними) тоже рисуется здесь — без backdrop-filter.
// Блум: полуразрешение, цепочка 1/2 → 1/4 → 1/8 и обратно + анаморфная полоса.

const VS = `#version 300 es
out vec2 vUv;
void main() {
  vec2 p = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2);
  vUv = p;
  gl_Position = vec4(p * 2.0 - 1.0, 0.0, 1.0);
}`;

const COMMON = `#version 300 es
precision highp float;
in vec2 vUv;
out vec4 o;
`;

// Маска протирки: 1 — стекло протёрто, 0 — запотело. Медленно запотевает обратно.
const FS_MASK = COMMON + `
uniform sampler2D uPrev;
uniform vec2 uA, uB;      // отрезок движения курсора, в пикселях маски
uniform float uR, uOn, uDecay;
void main() {
  float c = texture(uPrev, vUv).r * uDecay;
  vec2 p = gl_FragCoord.xy;
  vec2 ab = uB - uA;
  float h = clamp(dot(p - uA, ab) / max(dot(ab, ab), 1e-4), 0.0, 1.0);
  float d = length(p - uA - ab * h);
  c = max(c, uOn * smoothstep(uR, uR * 0.35, d));
  o = vec4(c, 0.0, 0.0, 1.0);
}`;

const FS_SCENE = COMMON + `
uniform sampler2D uBg, uBlurA, uBlurB, uMask;
uniform vec2 uRes, uBgSize, uPar, uMouse;
uniform float uTime, uScale, uMouseOn, uDrops, uRays, uDust, uPulse, uLight, uBlink, uRectN, uRadius, uPanelFx, uEyes;
uniform vec4 uRects[6];

vec3 hash3(vec2 p) {
  vec3 q = fract(vec3(p.xyx) * vec3(.1031, .1030, .0973));
  q += dot(q, q.yxz + 33.33);
  return fract((q.xxy + q.yxx) * q.zyx);
}

// Капля-купол: высота и градиент (безразмерный)
vec3 drop(vec2 p, vec2 c, vec2 r) {
  vec2 q = (p - c) / r;
  float d2 = dot(q, q);
  if (d2 >= 1.0) return vec3(0.0);
  float k = 1.0 - d2;
  return vec3(k * k, -4.0 * k * q);
}

// Неподвижные капли: появляются, живут, высыхают
vec3 staticDrops(vec2 px, float S, float t, float seed) {
  vec2 cell = floor(px / S);
  vec3 n = hash3(cell + seed);
  if (n.z < 0.5) return vec3(0.0);
  float z = fract(n.z * 7.31);
  float r = S * (0.06 + 0.2 * z * z);
  vec2 c = (cell + 0.5 + (n.xy - 0.5) * (0.9 - 2.0 * r / S)) * S;
  float life = fract(t * (0.02 + 0.05 * n.x) + n.y);
  float vis = smoothstep(0.0, 0.04, life) * smoothstep(1.0, 0.75, life);
  return drop(px, c, vec2(r)) * vis;
}

// Стекающие капли со следом; tr — насколько след протёр туман
vec3 slideDrops(vec2 px, float W, float t, float seed, inout float tr) {
  float col = floor(px.x / W);
  vec3 n = hash3(vec2(col, seed));
  float H = W * 5.0;
  float speed = 0.06 + 0.16 * n.x;
  // Рывки: капля то замирает, то срывается
  float tt = t * speed + n.y * 10.0;
  tt += 0.35 * sin(tt * 6.2831 * 1.7 + n.z * 6.0) / 6.2831;
  float u = px.y / H + tt;
  float cy = floor(u);
  vec3 m = hash3(vec2(col * 1.7 + seed, cy));
  if (m.z < 0.45) return vec3(0.0);
  float fy = fract(u);
  float local = (fy - 0.18) * H;                 // пикселей выше центра капли
  float r = W * (0.16 + 0.1 * m.y);
  float x0 = (col + 0.5 + (m.x - 0.5) * 0.45) * W;
  float wob = sin(px.y * 0.045 + m.y * 6.28) * W * 0.05;
  vec3 res = drop(px, vec2(x0 + wob, px.y - local), vec2(r * 0.82, r * 1.12));
  // След: тонкая дорожка и бисер мелких капель
  float L = H * 0.7;
  if (local > 0.0 && local < L) {
    float k = 1.0 - local / L;
    float w = r * 0.32 * k;
    float dx = abs(px.x - x0 - wob);
    tr = max(tr, smoothstep(w * 2.2, w * 0.6, dx) * k);
    float sp = r * 1.35;
    float j = floor(local / sp);
    vec3 b = hash3(vec2(col + j * 3.1, cy + seed));
    if (b.x > 0.35) {
      float br = r * (0.12 + 0.2 * b.y) * k;
      vec2 bc = vec2(x0 + wob + (b.z - 0.5) * r * 0.5, px.y - local + (j + 0.5) * sp);
      res += drop(px, bc, vec2(br)) * 0.9;
    }
  }
  return res;
}

float sdRect(vec2 p, vec4 r, float rad) {
  vec2 c = r.xy + r.zw * 0.5;
  vec2 q = abs(p - c) - r.zw * 0.5 + rad;
  return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - rad;
}

float lum(vec3 c) { return dot(c, vec3(0.299, 0.587, 0.114)); }

void main() {
  vec2 px = gl_FragCoord.xy;
  float s = uScale;                        // 1.0 на 1080p
  float t = uTime;

  // Панели: внутри — сильное размытие и 30 % эффектов
  float panel = 0.0;
  for (int i = 0; i < 6; i++) {
    if (float(i) >= uRectN) break;
    panel = max(panel, 1.0 - smoothstep(-1.0, 1.0, sdRect(px, uRects[i], uRadius)));
  }
  float fx = mix(1.0, uPanelFx, panel);

  // Курсор раздвигает капли
  vec2 dm = px - uMouse;
  float md = length(dm);
  float push = uMouseOn * exp(-md * md / (14000.0 * s * s)) * 38.0 * s;
  vec2 pg = px - (md > 0.5 ? dm / md : vec2(0.0)) * push;

  // Капли
  vec3 h = vec3(0.0);
  float tr = 0.0;
  if (uDrops > 0.5) {
    h += staticDrops(pg, 46.0 * s, t, 1.0);
    h += staticDrops(pg + 17.0, 23.0 * s, t, 7.0) * 0.8;
    h += slideDrops(pg, 64.0 * s, t, 3.0, tr);
    h += slideDrops(pg + vec2(31.0 * s, 0.0), 92.0 * s, t * 0.8, 11.0, tr);
  } else {
    h += staticDrops(pg, 46.0 * s, t, 1.0) * 0.6;
  }
  h *= fx;
  tr *= fx;
  float dropM = smoothstep(0.0, 0.12, h.x) * fx;

  // Протирка
  float wipe = texture(uMask, vUv).r;
  dropM *= 1.0 - wipe * 0.85;

  // Картинка: cover + параллакс + пульс
  float sc = max(uRes.x / uBgSize.x, uRes.y / uBgSize.y) * (1.07 + uPulse * 0.012);
  vec2 bp = (px - uRes * 0.5 - uPar) / sc + uBgSize * 0.5;
  vec2 uv = bp / uBgSize;
  vec2 refr = h.yz * 16.0 * s / sc / uBgSize;

  vec3 fog = texture(uBlurA, uv).rgb;
  vec3 sharp = texture(uBg, uv).rgb;
  vec3 heavy = texture(uBlurB, uv).rgb;
  vec3 lens = texture(uBg, uv - refr * 1.6).rgb;

  float clearA = clamp(wipe * 0.9 + tr * 0.55, 0.0, 1.0) * (1.0 - panel);
  vec3 col = mix(fog * 0.92, sharp, clearA);
  // В капле — перевёрнутое, более резкое и светлое изображение
  col = mix(col, lens * 1.35 + 0.045, dropM);
  // Тёмный ободок капли
  float rim = smoothstep(0.0, 0.05, h.x) * (1.0 - smoothstep(0.05, 0.35, h.x));
  col += rim * 0.07 * (1.0 - panel * 0.7);
  col = mix(col, mix(heavy, fog, 0.35) * 1.15, panel * 0.8);

  // Затемнение, ч/б, виньетка
  col = vec3(lum(col));
  col *= 0.78;
  vec2 vq = (vUv - 0.5) * vec2(1.05, 1.25);
  col *= 1.0 - 0.55 * pow(length(vq) * 1.35, 2.4);

  // Глаза демона: свечение и моргание
  vec2 eyeL = vec2(0.4655, 0.461), eyeR = vec2(0.5355, 0.460);
  vec2 ea = (uv - eyeL) * vec2(1.0 / 0.016, 1.0 / 0.010);
  vec2 eb = (uv - eyeR) * vec2(1.0 / 0.016, 1.0 / 0.010);
  float eyes = (exp(-dot(ea, ea)) + exp(-dot(eb, eb))) * uEyes;  // только у фона-демона
  float glow = (0.18 + 0.08 * sin(t * 1.7)) * (1.0 - uBlink);
  col += eyes * glow * (1.0 - panel * 0.8);
  col *= 1.0 - uBlink * min(eyes * 1.6, 1.0) * 0.95;

  // Курсор — источник света
  float ml = uMouseOn * exp(-md * md / (90000.0 * s * s));
  col += lum(sharp) * ml * 0.35 * (1.0 - panel * 0.6) + ml * 0.02;

  // Блик на каплях от курсора и от верхнего света
  vec3 N = normalize(vec3(-h.yz * 0.9, 1.0));
  vec3 Lc = normalize(vec3(uMouse - px, 260.0 * s));
  vec3 Lt = normalize(vec3(0.25, 1.0, 1.4));
  float spec = pow(max(dot(reflect(-Lc, N), vec3(0, 0, 1)), 0.0), 60.0) * (0.35 + uMouseOn * 0.9);
  spec += pow(max(dot(reflect(-Lt, N), vec3(0, 0, 1)), 0.0), 90.0) * 0.6;
  col += spec * dropM * 2.2;

  // Лучи сверху + каустика
  if (uRays > 0.5) {
    vec2 src = vec2(uRes.x * 0.5 + uPar.x * 0.6, uRes.y * 1.18);
    vec2 dv = px - src;
    float ang = atan(dv.x, -dv.y);
    float r1 = 0.5 + 0.5 * sin(ang * 13.0 + t * 0.21) * sin(ang * 7.3 - t * 0.13 + 1.3);
    float r2 = 0.5 + 0.5 * sin(ang * 29.0 - t * 0.17 + 4.0);
    float rays = pow(r1 * r2, 2.2);
    float fall = exp(-length(dv) / (uRes.y * 0.75));
    float rl = rays * fall * 0.16;
    vec2 cp = px / s;
    float c1 = sin(cp.x * 0.021 + sin(cp.y * 0.027 + t * 0.55) * 2.1) * sin(cp.y * 0.024 + sin(cp.x * 0.017 - t * 0.47) * 2.3);
    float caus = pow(abs(c1), 7.0) * 0.12 * fall;
    col += (rl + caus) * (1.0 - panel * 0.75);

    // Боке: мягкие диски, ближний план — сильнее параллакс
    vec2 bpx = px + uPar * 1.8 + vec2(0.0, t * 9.0 * s);
    float S = 210.0 * s;
    vec2 bc = floor(bpx / S);
    vec3 bn = hash3(bc + 41.0);
    if (bn.x < 0.32) {
      vec2 cc = (bc + 0.3 + bn.yz * 0.4) * S;
      float rr = S * (0.1 + 0.16 * bn.y);
      float d = length(bpx - cc);
      float disk = smoothstep(rr, rr * 0.88, d) * (0.55 + 0.45 * smoothstep(rr * 0.5, rr, d));
      col += disk * (0.025 + 0.04 * bn.z) * (1.0 - panel * 0.6);
    }
  }

  // Пыль в воздухе
  if (uDust > 0.5) {
    vec2 dp = px + uPar * 1.3 + vec2(sin(t * 0.1) * 30.0, t * 14.0) * s;
    float S = 54.0 * s;
    vec2 dc = floor(dp / S);
    vec3 dn = hash3(dc + 91.0);
    if (dn.z < 0.16) {
      vec2 cc = (dc + 0.15 + dn.xy * 0.7) * S + vec2(sin(t * 0.7 + dn.x * 6.0), cos(t * 0.5 + dn.y * 6.0)) * 6.0 * s;
      float d = length(dp - cc);
      float tw = 0.4 + 0.6 * sin(t * (1.0 + dn.x * 2.0) + dn.y * 6.28);
      col += smoothstep(1.6 * s, 0.0, d) * tw * 0.4 * (1.0 - panel * 0.9);
    }
  }

  // Молния: на мгновение видно резкую картинку
  col += (lum(sharp) * 0.75 + 0.05 * vUv.y) * uLight * (1.0 - panel * 0.5);
  col *= 1.0 + uPulse * 0.45;

  o = vec4(col, 1.0);
}`;

// Яркая часть + уменьшение в 2 раза (мягкий порог)
const FS_BRIGHT = COMMON + `
uniform sampler2D uSrc;
uniform vec2 uTexel;
uniform float uThr;
vec3 f(vec2 uv) {
  vec3 c = texture(uSrc, uv).rgb;
  float l = max(c.r, max(c.g, c.b));
  float k = clamp((l - uThr) / 0.3, 0.0, 1.0);
  return c * k * k;
}
void main() {
  vec2 d = uTexel;
  vec3 c = f(vUv) * 0.5 + (f(vUv + vec2(-d.x, -d.y)) + f(vUv + vec2(d.x, -d.y)) + f(vUv + vec2(-d.x, d.y)) + f(vUv + d)) * 0.125;
  o = vec4(c, 1.0);
}`;

// Dual-filter: уменьшение
const FS_DOWN = COMMON + `
uniform sampler2D uSrc;
uniform vec2 uTexel;
void main() {
  vec2 d = uTexel;
  vec3 c = texture(uSrc, vUv).rgb * 4.0;
  c += texture(uSrc, vUv - d).rgb + texture(uSrc, vUv + d).rgb;
  c += texture(uSrc, vUv + vec2(d.x, -d.y)).rgb + texture(uSrc, vUv - vec2(d.x, -d.y)).rgb;
  o = vec4(c / 8.0, 1.0);
}`;

// Dual-filter: увеличение с добавлением слоя
const FS_UP = COMMON + `
uniform sampler2D uSrc, uAdd;
uniform vec2 uTexel;
uniform float uAddW;
void main() {
  vec2 d = uTexel;
  vec3 c = texture(uSrc, vUv + vec2(-d.x * 2.0, 0.0)).rgb;
  c += texture(uSrc, vUv + vec2(-d.x, d.y)).rgb * 2.0;
  c += texture(uSrc, vUv + vec2(0.0, d.y * 2.0)).rgb;
  c += texture(uSrc, vUv + vec2(d.x, d.y)).rgb * 2.0;
  c += texture(uSrc, vUv + vec2(d.x * 2.0, 0.0)).rgb;
  c += texture(uSrc, vUv + vec2(d.x, -d.y)).rgb * 2.0;
  c += texture(uSrc, vUv + vec2(0.0, -d.y * 2.0)).rgb;
  c += texture(uSrc, vUv + vec2(-d.x, -d.y)).rgb * 2.0;
  o = vec4(c / 12.0 + texture(uAdd, vUv).rgb * uAddW, 1.0);
}`;

// Анаморфная полоса: сильное горизонтальное размытие
const FS_STREAK = COMMON + `
uniform sampler2D uSrc;
uniform vec2 uTexel;
void main() {
  vec3 c = vec3(0.0);
  float w = 0.0;
  for (int i = -12; i <= 12; i++) {
    float k = exp(-float(i * i) / 60.0);
    c += texture(uSrc, vUv + vec2(float(i) * uTexel.x * 3.0, 0.0)).rgb * k;
    w += k;
  }
  o = vec4(c / w, 1.0);
}`;

// Гауссово размытие (для заготовок фона)
const FS_BLUR = COMMON + `
uniform sampler2D uSrc;
uniform vec2 uDir;
void main() {
  vec3 c = texture(uSrc, vUv).rgb * 0.2270270270;
  c += (texture(uSrc, vUv + uDir * 1.3846153846).rgb + texture(uSrc, vUv - uDir * 1.3846153846).rgb) * 0.3162162162;
  c += (texture(uSrc, vUv + uDir * 3.2307692308).rgb + texture(uSrc, vUv - uDir * 3.2307692308).rgb) * 0.0702702703;
  o = vec4(c, 1.0);
}`;

const FS_COPY = COMMON + `
uniform sampler2D uSrc;
void main() { o = vec4(texture(uSrc, vUv).rgb, 1.0); }`;

// Итог: сцена + блум + полоса, серое хроматическое расслоение по краям, зерно
const FS_FINAL = COMMON + `
uniform sampler2D uScene, uBloom, uStreak;
uniform float uBloomK, uTime, uHasBloom, uFade;
uniform vec2 uRes;
uniform vec3 uTint;
float h(vec2 p) { return fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453); }
void main() {
  vec2 c = vUv - 0.5;
  float e = dot(c, c);
  vec2 off = c * e * 0.018;
  vec3 col = texture(uScene, vUv).rgb;
  vec3 ga = texture(uScene, vUv + off).rgb;
  vec3 gb = texture(uScene, vUv - off).rgb;
  col = mix(col, (ga * 1.08 + gb * 0.92) * 0.5, clamp(e * 3.0, 0.0, 0.7));
  // Цвет темы: картинка окрашивается слегка, свечение — полностью
  float lum = dot(col, vec3(0.299, 0.587, 0.114));
  col = mix(col, lum * uTint * 1.15, 0.38 * step(0.001, distance(uTint, vec3(1.0))));
  if (uHasBloom > 0.5) {
    vec3 b = texture(uBloom, vUv).rgb;
    vec3 s = texture(uStreak, vUv).rgb;
    col += (b * 0.9 + s * 0.55) * uBloomK * uTint;
  }
  col = col / (1.0 + col * 0.18);
  col += (h(gl_FragCoord.xy + fract(uTime) * 91.0) - 0.5) * 0.028;
  o = vec4(col * uFade, 1.0);
}`;

function compile(gl, type, src) {
  const s = gl.createShader(type);
  gl.shaderSource(s, src);
  gl.compileShader(s);
  if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) throw new Error(gl.getShaderInfoLog(s) || 'shader');
  return s;
}

function program(gl, fs) {
  const p = gl.createProgram();
  gl.attachShader(p, compile(gl, gl.VERTEX_SHADER, VS));
  gl.attachShader(p, compile(gl, gl.FRAGMENT_SHADER, fs));
  gl.linkProgram(p);
  if (!gl.getProgramParameter(p, gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(p) || 'link');
  const u = {};
  const n = gl.getProgramParameter(p, gl.ACTIVE_UNIFORMS);
  for (let i = 0; i < n; i++) {
    const info = gl.getActiveUniform(p, i);
    const name = info.name.replace(/\[0\]$/, '');
    u[name] = gl.getUniformLocation(p, info.name);
  }
  return { p, u };
}

export function createBackground(canvas, image) {
  const gl = canvas.getContext('webgl2', {
    alpha: false, antialias: false, depth: false, stencil: false,
    premultipliedAlpha: false, preserveDrawingBuffer: false, powerPreference: 'high-performance',
  });
  if (!gl) return null;

  const hasFloat = !!gl.getExtension('EXT_color_buffer_float');
  gl.getExtension('OES_texture_float_linear');
  const HDR = hasFloat ? { internal: gl.RGBA16F, type: gl.HALF_FLOAT } : { internal: gl.RGBA8, type: gl.UNSIGNED_BYTE };

  const P = {
    mask: program(gl, FS_MASK), scene: program(gl, FS_SCENE), bright: program(gl, FS_BRIGHT),
    down: program(gl, FS_DOWN), up: program(gl, FS_UP), streak: program(gl, FS_STREAK),
    blur: program(gl, FS_BLUR), copy: program(gl, FS_COPY), fin: program(gl, FS_FINAL),
  };
  const vao = gl.createVertexArray();
  gl.bindVertexArray(vao);

  function tex(w, h, internal = HDR.internal, type = HDR.type, format = gl.RGBA) {
    const t = gl.createTexture();
    gl.bindTexture(gl.TEXTURE_2D, t);
    gl.texImage2D(gl.TEXTURE_2D, 0, internal, w, h, 0, format, type, null);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
    return t;
  }
  function target(w, h, internal, type, format) {
    const t = tex(w, h, internal, type, format);
    const f = gl.createFramebuffer();
    gl.bindFramebuffer(gl.FRAMEBUFFER, f);
    gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, t, 0);
    return { t, f, w, h };
  }
  function free(rt) { if (rt) { gl.deleteTexture(rt.t); gl.deleteFramebuffer(rt.f); } }

  // Без аллокаций: текстуры привязываются по одной перед drawArrays.
  function use(prog, rt) {
    gl.useProgram(prog.p);
    gl.bindFramebuffer(gl.FRAMEBUFFER, rt ? rt.f : null);
    gl.viewport(0, 0, rt ? rt.w : canvas.width, rt ? rt.h : canvas.height);
    return prog.u;
  }
  function bind(loc, unit, t) {
    if (loc == null) return;
    gl.activeTexture(gl.TEXTURE0 + unit);
    gl.bindTexture(gl.TEXTURE_2D, t);
    gl.uniform1i(loc, unit);
  }
  function go() { gl.drawArrays(gl.TRIANGLES, 0, 3); }

  // ── Картинка и её размытые копии (пересоздаются при смене фона темы) ──
  let bgTex = null, blurA = null, blurB = null, bgW = 1, bgH = 1;

  function blurred(width, passes, spread) {
    const w = width, h = Math.round(width * bgH / bgW);
    const a = target(w, h, gl.RGBA8, gl.UNSIGNED_BYTE), b = target(w, h, gl.RGBA8, gl.UNSIGNED_BYTE);
    let u = use(P.copy, a); bind(u.uSrc, 0, bgTex); go();
    for (let i = 0; i < passes; i++) {
      u = use(P.blur, b); gl.uniform2f(u.uDir, spread / w, 0); bind(u.uSrc, 0, a.t); go();
      u = use(P.blur, a); gl.uniform2f(u.uDir, 0, spread / h); bind(u.uSrc, 0, b.t); go();
    }
    free(b);
    gl.deleteFramebuffer(a.f);
    return a.t;
  }

  function setImage(image) {
    if (bgTex) { gl.deleteTexture(bgTex); gl.deleteTexture(blurA); gl.deleteTexture(blurB); }
    bgTex = gl.createTexture();
    gl.bindTexture(gl.TEXTURE_2D, bgTex);
    gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, true);
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA8, gl.RGBA, gl.UNSIGNED_BYTE, image);
    gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, false);
    gl.generateMipmap(gl.TEXTURE_2D);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
    bgW = image.naturalWidth || image.width; bgH = image.naturalHeight || image.height;
    blurA = blurred(800, 2, 1.1);
    blurB = blurred(320, 4, 2.0);
  }
  setImage(image);

  // ── Цели под размер окна ──
  let scene, half, q4, q8, up4, up2, streak, maskA, maskB;
  let W = 0, H = 0, scale = 1;

  function resize(cssW, cssH, dpr, resScale) {
    const r = Math.min(dpr, 1.5) * resScale;
    const w = Math.max(2, Math.round(cssW * r)), h = Math.max(2, Math.round(cssH * r));
    if (w === W && h === H) return;
    W = w; H = h;
    canvas.width = w; canvas.height = h;
    scale = Math.max(0.45, h / 1080);
    [scene, half, q4, q8, up4, up2, streak, maskA, maskB].forEach(free);
    scene = target(w, h);
    half = target(w >> 1, h >> 1);
    q4 = target(w >> 2, h >> 2);
    q8 = target(w >> 3, h >> 3);
    up4 = target(w >> 2, h >> 2);
    up2 = target(w >> 1, h >> 1);
    streak = target(w >> 3, h >> 2);
    const mw = Math.max(2, Math.round(cssW / 6)), mh = Math.max(2, Math.round(cssH / 6));
    maskA = target(mw, mh, gl.RGBA8, gl.UNSIGNED_BYTE);
    maskB = target(mw, mh, gl.RGBA8, gl.UNSIGNED_BYTE);
    gl.bindFramebuffer(gl.FRAMEBUFFER, maskA.f); gl.clearColor(0, 0, 0, 1); gl.clear(gl.COLOR_BUFFER_BIT);
    gl.bindFramebuffer(gl.FRAMEBUFFER, maskB.f); gl.clear(gl.COLOR_BUFFER_BIT);
    st.cssW = cssW; st.cssH = cssH;
  }

  // Состояние, которое меняют снаружи (без аллокаций в кадре)
  const st = {
    cssW: 1, cssH: 1,
    par: new Float32Array(2), mouse: new Float32Array(2), mouseOn: 0,
    wipeA: new Float32Array(2), wipeB: new Float32Array(2), wipeOn: 0,
    rects: new Float32Array(24), rectN: 0, radius: 20,
    quality: 4, bloom: 1.5, pulse: 0, light: 0, blink: 0, fade: 1, panelFx: 0.3,
    tint: new Float32Array([1, 1, 1]), eyes: 1,
  };

  function render(time, dt) {
    const sx = W / st.cssW, sy = H / st.cssH;
    let u;

    // 1. Маска протирки (CSS-пиксели → пиксели маски, ось Y вверх)
    const mx = maskA.w / st.cssW, my = maskA.h / st.cssH;
    u = use(P.mask, maskB);
    gl.uniform2f(u.uA, st.wipeA[0] * mx, (st.cssH - st.wipeA[1]) * my);
    gl.uniform2f(u.uB, st.wipeB[0] * mx, (st.cssH - st.wipeB[1]) * my);
    gl.uniform1f(u.uR, 9);
    gl.uniform1f(u.uOn, st.wipeOn);
    gl.uniform1f(u.uDecay, Math.exp(-dt / 2.8));
    bind(u.uPrev, 0, maskA.t); go();
    const sw = maskA; maskA = maskB; maskB = sw;
    st.wipeOn = 0;

    // 2. Сцена
    u = use(P.scene, scene);
    gl.uniform2f(u.uRes, W, H);
    gl.uniform2f(u.uBgSize, bgW, bgH);
    gl.uniform2f(u.uPar, st.par[0] * sx, -st.par[1] * sy);
    gl.uniform2f(u.uMouse, st.mouse[0] * sx, (st.cssH - st.mouse[1]) * sy);
    gl.uniform1f(u.uTime, time % 1000);
    gl.uniform1f(u.uScale, scale);
    gl.uniform1f(u.uMouseOn, st.mouseOn);
    gl.uniform1f(u.uDrops, st.quality >= 2 ? 1 : 0);
    gl.uniform1f(u.uRays, st.quality >= 3 ? 1 : 0);
    gl.uniform1f(u.uDust, st.quality >= 4 ? 1 : 0);
    gl.uniform1f(u.uPulse, st.pulse);
    gl.uniform1f(u.uLight, st.light);
    gl.uniform1f(u.uBlink, st.blink);
    gl.uniform1f(u.uEyes, st.eyes);
    gl.uniform1f(u.uRectN, st.rectN);
    gl.uniform1f(u.uRadius, st.radius * sx);
    gl.uniform1f(u.uPanelFx, st.panelFx);
    if (u.uRects) gl.uniform4fv(u.uRects, st.rects);
    bind(u.uBg, 0, bgTex); bind(u.uBlurA, 1, blurA); bind(u.uBlurB, 2, blurB); bind(u.uMask, 3, maskA.t);
    go();

    // 3. Блум на половинном разрешении: 1/2 → 1/4 → 1/8 → обратно, плюс анаморфная полоса
    const bloomOn = st.quality >= 1 && st.bloom > 0.01;
    if (bloomOn) {
      u = use(P.bright, half);
      gl.uniform2f(u.uTexel, 1 / W, 1 / H);
      gl.uniform1f(u.uThr, 0.32);
      bind(u.uSrc, 0, scene.t); go();

      u = use(P.down, q4); gl.uniform2f(u.uTexel, 1 / half.w, 1 / half.h); bind(u.uSrc, 0, half.t); go();
      u = use(P.down, q8); gl.uniform2f(u.uTexel, 1 / q4.w, 1 / q4.h); bind(u.uSrc, 0, q4.t); go();

      u = use(P.up, up4); gl.uniform2f(u.uTexel, 1 / q8.w, 1 / q8.h); gl.uniform1f(u.uAddW, 1);
      bind(u.uSrc, 0, q8.t); bind(u.uAdd, 1, q4.t); go();
      u = use(P.up, up2); gl.uniform2f(u.uTexel, 1 / up4.w, 1 / up4.h); gl.uniform1f(u.uAddW, 1);
      bind(u.uSrc, 0, up4.t); bind(u.uAdd, 1, half.t); go();

      u = use(P.streak, streak); gl.uniform2f(u.uTexel, 1 / q4.w, 1 / q4.h); bind(u.uSrc, 0, q4.t); go();
    }

    // 4. Итог на экран
    u = use(P.fin, null);
    gl.uniform1f(u.uBloomK, st.bloom);
    gl.uniform1f(u.uTime, time % 1000);
    gl.uniform1f(u.uHasBloom, bloomOn ? 1 : 0);
    gl.uniform1f(u.uFade, st.fade);
    gl.uniform3fv(u.uTint, st.tint);
    bind(u.uScene, 0, scene.t); bind(u.uBloom, 1, up2.t); bind(u.uStreak, 2, streak.t);
    go();
  }

  return { gl, st, resize, render, setImage };
}
