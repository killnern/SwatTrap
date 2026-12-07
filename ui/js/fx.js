// Слой эффектов поверх интерфейса (WebGL2, инстансинг): искры, звёздные блики, ударные волны,
// дым, светящийся след курсора и 3D-осколки (стекло и логотип). Все буферы выделены заранее.

const SPRITE_VS = `#version 300 es
layout(location=0) in vec4 aA;   // x, y, size, alpha
layout(location=1) in vec4 aB;   // rot, aspect, type, bright
uniform vec2 uRes;
out vec2 vP; out float vA, vType, vBright;
void main() {
  vec2 q = vec2((gl_VertexID & 1) == 0 ? -1.0 : 1.0, (gl_VertexID & 2) == 0 ? -1.0 : 1.0);
  vP = q;
  float c = cos(aB.x), s = sin(aB.x);
  vec2 l = q * aA.z * vec2(aB.y, 1.0) * 0.5;
  vec2 p = aA.xy + vec2(c * l.x - s * l.y, s * l.x + c * l.y);
  vA = aA.w; vType = aB.z; vBright = aB.w;
  gl_Position = vec4(p / uRes * vec2(2.0, -2.0) + vec2(-1.0, 1.0), 0.0, 1.0);
}`;

const SPRITE_FS = `#version 300 es
precision mediump float;
in vec2 vP; in float vA, vType, vBright;
uniform vec3 uTint;
out vec4 o;
void main() {
  float r = length(vP);
  float v;
  if (vType < 0.5) {                       // мягкая светящаяся точка
    v = exp(-r * r * 4.5);
  } else if (vType < 1.5) {                // звёздный блик: 4 луча + ядро
    vec2 a = abs(vP);
    v = exp(-r * r * 30.0) + max(exp(-a.x * 26.0) * exp(-a.y * 3.0), exp(-a.y * 26.0) * exp(-a.x * 3.0)) * 0.9;
  } else if (vType < 2.5) {                // кольцо ударной волны
    v = exp(-pow((r - 0.86) * 13.0, 2.0)) + exp(-pow((r - 0.8) * 5.0, 2.0)) * 0.25;
  } else if (vType < 3.5) {                // искра-штрих (растянута aspect)
    v = exp(-r * r * 3.0) * smoothstep(1.0, 0.2, r);
  } else {                                 // дым
    v = smoothstep(1.0, 0.0, r) * 0.6 * (0.7 + 0.3 * sin(vP.x * 3.0 + vP.y * 2.0));
  }
  float a = clamp(v * vA, 0.0, 1.0);
  // Ядро вспышек остаётся белым, ореол окрашивается цветом темы
  vec3 tint = mix(uTint, vec3(1.0), clamp(v * 0.6, 0.0, 1.0));
  o = vec4(tint * (a * vBright), vType > 3.5 ? a * 0.5 : 0.0);
}`;

const SHARD_VS = `#version 300 es
layout(location=0) in vec4 aPos;    // x, y, z, scale
layout(location=1) in vec4 aRot;    // rx, ry, rz, alpha
layout(location=2) in vec4 aV01;
layout(location=3) in vec4 aV2Uv;   // v2.x, v2.y, uvC.x, uvC.y
layout(location=4) in vec4 aInfo;   // rectW, rectH, mode, light
uniform vec2 uRes;
out vec2 vUv; out vec3 vBary; out float vA, vMode, vLight, vSpec;
mat3 rot(vec3 a) {
  float cx = cos(a.x), sx = sin(a.x), cy = cos(a.y), sy = sin(a.y), cz = cos(a.z), sz = sin(a.z);
  return mat3(cy * cz, cy * sz, -sy,
              sx * sy * cz - cx * sz, sx * sy * sz + cx * cz, sx * cy,
              cx * sy * cz + sx * sz, cx * sy * sz - sx * cz, cx * cy);
}
void main() {
  int i = gl_VertexID;
  vec2 l = i == 0 ? aV01.xy : (i == 1 ? aV01.zw : aV2Uv.xy);
  vBary = i == 0 ? vec3(1, 0, 0) : (i == 1 ? vec3(0, 1, 0) : vec3(0, 0, 1));
  mat3 R = rot(aRot.xyz);
  vec3 p = R * vec3(l * aPos.w, 0.0);
  vec3 n = R * vec3(0.0, 0.0, 1.0);
  vec3 w = vec3(aPos.xy, aPos.z) + p;
  float f = 1100.0 / (1100.0 - w.z);
  vec2 c = uRes * 0.5;
  vec2 s = c + (w.xy - c) * f;
  vUv = aV2Uv.zw + l / aInfo.xy;
  vA = aRot.w; vMode = aInfo.z; vLight = aInfo.w;
  vSpec = pow(abs(n.z), 1.0) * 0.4 + pow(max(dot(n, normalize(vec3(-0.4, -0.6, 1.0))), 0.0), 24.0) * 1.6;
  gl_Position = vec4(s / uRes * vec2(2.0, -2.0) + vec2(-1.0, 1.0), 0.0, 1.0);
}`;

const SHARD_FS = `#version 300 es
precision mediump float;
uniform sampler2D uLogo;
in vec2 vUv; in vec3 vBary; in float vA, vMode, vLight, vSpec;
out vec4 o;
void main() {
  float e = min(vBary.x, min(vBary.y, vBary.z));
  float edge = smoothstep(0.045, 0.0, e);
  vec4 c;
  if (vMode < 0.5) {
    c = texture(uLogo, vUv);                       // кусок логотипа (премультиплицирован)
    c.rgb += edge * vLight * 0.6 * c.a + vSpec * 0.15 * vLight * c.a;
  } else {
    float a = 0.78;                                // тёмное стекло
    vec3 g = vec3(0.04) + vSpec * 0.55 + edge * 0.85;
    c = vec4(g * a, a);
  }
  o = c * vA;
}`;

const MAX_SPRITES = 1400;
const MAX_SHARDS = 200;

export function createFx(canvas) {
  const gl = canvas.getContext('webgl2', { alpha: true, premultipliedAlpha: true, antialias: true, depth: false, stencil: false });
  if (!gl) return null;

  function prog(vs, fs) {
    const p = gl.createProgram();
    for (const [type, src] of [[gl.VERTEX_SHADER, vs], [gl.FRAGMENT_SHADER, fs]]) {
      const s = gl.createShader(type);
      gl.shaderSource(s, src); gl.compileShader(s);
      if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) throw new Error(gl.getShaderInfoLog(s) || 'fx shader');
      gl.attachShader(p, s);
    }
    gl.linkProgram(p);
    if (!gl.getProgramParameter(p, gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(p) || 'fx link');
    return p;
  }

  const spProg = prog(SPRITE_VS, SPRITE_FS);
  const shProg = prog(SHARD_VS, SHARD_FS);
  const uSpRes = gl.getUniformLocation(spProg, 'uRes');
  const uSpTint = gl.getUniformLocation(spProg, 'uTint');
  const tint = new Float32Array([1, 1, 1]);
  const uShRes = gl.getUniformLocation(shProg, 'uRes');
  const uLogo = gl.getUniformLocation(shProg, 'uLogo');

  // ── Спрайты ──
  const spData = new Float32Array(MAX_SPRITES * 8);
  const spVao = gl.createVertexArray();
  gl.bindVertexArray(spVao);
  const spBuf = gl.createBuffer();
  gl.bindBuffer(gl.ARRAY_BUFFER, spBuf);
  gl.bufferData(gl.ARRAY_BUFFER, spData.byteLength, gl.DYNAMIC_DRAW);
  gl.enableVertexAttribArray(0); gl.vertexAttribPointer(0, 4, gl.FLOAT, false, 32, 0); gl.vertexAttribDivisor(0, 1);
  gl.enableVertexAttribArray(1); gl.vertexAttribPointer(1, 4, gl.FLOAT, false, 32, 16); gl.vertexAttribDivisor(1, 1);

  // Частицы на CPU: структура массивов
  const N = MAX_SPRITES;
  const px = new Float32Array(N), py = new Float32Array(N), vx = new Float32Array(N), vy = new Float32Array(N);
  const life = new Float32Array(N), maxLife = new Float32Array(N), size = new Float32Array(N), size1 = new Float32Array(N);
  const alpha = new Float32Array(N), type = new Float32Array(N), rot = new Float32Array(N), aspect = new Float32Array(N);
  const drag = new Float32Array(N), grav = new Float32Array(N), bright = new Float32Array(N), attract = new Float32Array(N);
  let count = 0;
  let ax = 0, ay = 0, attractK = 0;

  function spawn(x, y, vxx, vyy, lifeS, sz, a, t, o = 0) {
    if (count >= N) return -1;
    const i = count++;
    px[i] = x; py[i] = y; vx[i] = vxx; vy[i] = vyy; life[i] = lifeS; maxLife[i] = lifeS;
    size[i] = sz; size1[i] = sz; alpha[i] = a; type[i] = t; rot[i] = 0; aspect[i] = 1;
    drag[i] = 2; grav[i] = 0; bright[i] = 1; attract[i] = o;
    return i;
  }
  function kill(i) {
    const j = --count;
    if (i === j) return;
    px[i] = px[j]; py[i] = py[j]; vx[i] = vx[j]; vy[i] = vy[j]; life[i] = life[j]; maxLife[i] = maxLife[j];
    size[i] = size[j]; size1[i] = size1[j]; alpha[i] = alpha[j]; type[i] = type[j]; rot[i] = rot[j]; aspect[i] = aspect[j];
    drag[i] = drag[j]; grav[i] = grav[j]; bright[i] = bright[j]; attract[i] = attract[j];
  }

  // ── Осколки ──
  const SH = 20;
  const shData = new Float32Array(MAX_SHARDS * SH);
  const shVao = gl.createVertexArray();
  gl.bindVertexArray(shVao);
  const shBuf = gl.createBuffer();
  gl.bindBuffer(gl.ARRAY_BUFFER, shBuf);
  gl.bufferData(gl.ARRAY_BUFFER, shData.byteLength, gl.DYNAMIC_DRAW);
  for (let k = 0; k < 5; k++) {
    gl.enableVertexAttribArray(k);
    gl.vertexAttribPointer(k, 4, gl.FLOAT, false, SH * 4, k * 16);
    gl.vertexAttribDivisor(k, 1);
  }
  gl.bindVertexArray(null);

  // Состояние осколков на CPU
  const M = MAX_SHARDS;
  const sx = new Float32Array(M), sy = new Float32Array(M), sz = new Float32Array(M);
  const svx = new Float32Array(M), svy = new Float32Array(M), svz = new Float32Array(M);
  const rx = new Float32Array(M), ry = new Float32Array(M), rz = new Float32Array(M);
  const wx = new Float32Array(M), wy = new Float32Array(M), wz = new Float32Array(M);
  const sA = new Float32Array(M), sLife = new Float32Array(M), sMax = new Float32Array(M);
  const geo = new Float32Array(M * 10);      // v0, v1, v2, uvC, rectW, rectH
  const mode = new Float32Array(M), light = new Float32Array(M);
  // Анимация «по пути» (сборка/разборка логотипа)
  const tw = new Uint8Array(M), tFromX = new Float32Array(M), tFromY = new Float32Array(M), tFromZ = new Float32Array(M);
  const tToX = new Float32Array(M), tToY = new Float32Array(M), tFromR = new Float32Array(M * 3);
  const tDelay = new Float32Array(M), tDur = new Float32Array(M), tT = new Float32Array(M);
  let shCount = 0;

  // Текстура логотипа
  const logoTex = gl.createTexture();
  let logoReady = false;
  function setLogo(img) {
    gl.bindTexture(gl.TEXTURE_2D, logoTex);
    gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, true);
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA8, gl.RGBA, gl.UNSIGNED_BYTE, img);
    gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, false);
    gl.generateMipmap(gl.TEXTURE_2D);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
    logoReady = true;
  }

  /** Разбивает прямоугольник на треугольники (сетка со смещёнными узлами). */
  function triangulate(rect, cols, rows, m, lightK, cb) {
    const pts = [];
    for (let j = 0; j <= rows; j++) {
      for (let i = 0; i <= cols; i++) {
        const edgeX = i === 0 || i === cols, edgeY = j === 0 || j === rows;
        const jx = edgeX ? 0 : (Math.random() - 0.5) * 0.7, jy = edgeY ? 0 : (Math.random() - 0.5) * 0.7;
        pts.push([rect.x + ((i + jx) / cols) * rect.w, rect.y + ((j + jy) / rows) * rect.h]);
      }
    }
    const P = (i, j) => pts[j * (cols + 1) + i];
    for (let j = 0; j < rows; j++) {
      for (let i = 0; i < cols; i++) {
        const a = P(i, j), b = P(i + 1, j), c = P(i + 1, j + 1), d = P(i, j + 1);
        const tris = Math.random() < 0.5 ? [[a, b, c], [a, c, d]] : [[a, b, d], [b, c, d]];
        for (const t of tris) {
          if (shCount >= M) return;
          const k = shCount++;
          const cx = (t[0][0] + t[1][0] + t[2][0]) / 3, cy = (t[0][1] + t[1][1] + t[2][1]) / 3;
          const g = k * 10;
          geo[g] = t[0][0] - cx; geo[g + 1] = t[0][1] - cy;
          geo[g + 2] = t[1][0] - cx; geo[g + 3] = t[1][1] - cy;
          geo[g + 4] = t[2][0] - cx; geo[g + 5] = t[2][1] - cy;
          geo[g + 6] = (cx - rect.x) / rect.w; geo[g + 7] = (cy - rect.y) / rect.h;
          geo[g + 8] = rect.w; geo[g + 9] = rect.h;
          sx[k] = cx; sy[k] = cy; sz[k] = 0; rx[k] = ry[k] = rz[k] = 0;
          svx[k] = svy[k] = svz[k] = 0; wx[k] = wy[k] = wz[k] = 0;
          sA[k] = 1; mode[k] = m; light[k] = lightK; tw[k] = 0;
          cb(k, cx - (rect.x + rect.w / 2), cy - (rect.y + rect.h / 2));
        }
      }
    }
  }

  function shardKill(i) {
    const j = --shCount;
    if (i === j) return;
    sx[i] = sx[j]; sy[i] = sy[j]; sz[i] = sz[j]; svx[i] = svx[j]; svy[i] = svy[j]; svz[i] = svz[j];
    rx[i] = rx[j]; ry[i] = ry[j]; rz[i] = rz[j]; wx[i] = wx[j]; wy[i] = wy[j]; wz[i] = wz[j];
    sA[i] = sA[j]; sLife[i] = sLife[j]; sMax[i] = sMax[j]; mode[i] = mode[j]; light[i] = light[j];
    tw[i] = tw[j]; tFromX[i] = tFromX[j]; tFromY[i] = tFromY[j]; tFromZ[i] = tFromZ[j]; tToX[i] = tToX[j]; tToY[i] = tToY[j];
    tFromR[i * 3] = tFromR[j * 3]; tFromR[i * 3 + 1] = tFromR[j * 3 + 1]; tFromR[i * 3 + 2] = tFromR[j * 3 + 2];
    tDelay[i] = tDelay[j]; tDur[i] = tDur[j]; tT[i] = tT[j];
    for (let q = 0; q < 10; q++) geo[i * 10 + q] = geo[j * 10 + q];
  }

  // Прогрев шейдеров: драйвер компилирует их при первой отрисовке — делаем её сразу, невидимо
  function warm() {
    gl.enable(gl.BLEND);
    gl.blendFunc(gl.ONE, gl.ONE_MINUS_SRC_ALPHA);
    gl.useProgram(shProg);
    gl.uniform2f(uShRes, 1, 1);
    gl.bindVertexArray(shVao);
    gl.bindBuffer(gl.ARRAY_BUFFER, shBuf);
    gl.bufferSubData(gl.ARRAY_BUFFER, 0, shData, 0, SH);
    gl.drawArraysInstanced(gl.TRIANGLES, 0, 3, 1);
    gl.useProgram(spProg);
    gl.uniform2f(uSpRes, 1, 1);
    gl.bindVertexArray(spVao);
    gl.bindBuffer(gl.ARRAY_BUFFER, spBuf);
    gl.bufferSubData(gl.ARRAY_BUFFER, 0, spData, 0, 8);
    gl.drawArraysInstanced(gl.TRIANGLE_STRIP, 0, 4, 1);
    gl.bindVertexArray(null);
    gl.clearColor(0, 0, 0, 0);
    gl.clear(gl.COLOR_BUFFER_BIT);
  }
  warm();

  let W = 1, H = 1, dpr = 1;
  const mouse = { x: -999, y: -999, on: 0, lx: -999, ly: -999 };
  let drewLast = false;
  let budget = 1;   // адаптивное качество: множитель количества частиц

  const fx = {
    gl,
    /** Цвет свечения темы, 0–1 по каналам. */
    setTint(r, g, b) { tint[0] = r; tint[1] = g; tint[2] = b; },

    resize(cssW, cssH, ratio) {
      dpr = Math.min(ratio, 1.5);
      W = cssW; H = cssH;
      canvas.width = Math.round(cssW * dpr); canvas.height = Math.round(cssH * dpr);
    },
    setLogo,
    setBudget(b) { budget = b; },
    clearShards() { shCount = 0; },
    clearAll() { shCount = 0; count = 0; },
    pointer(x, y, on) { mouse.x = x; mouse.y = y; mouse.on = on; },
    attract(x, y, k) { ax = x; ay = y; attractK = k; },

    /** Искры при клике и ударе. */
    sparks(x, y, n = 16, power = 1) {
      n = Math.round(n * budget);
      for (let k = 0; k < n; k++) {
        const a = Math.random() * Math.PI * 2, sp = (180 + Math.random() * 520) * power;
        const i = spawn(x, y, Math.cos(a) * sp, Math.sin(a) * sp, 0.35 + Math.random() * 0.5, 7 + Math.random() * 9, 1, 3);
        if (i < 0) return;
        aspect[i] = 5; drag[i] = 3.2; grav[i] = 420; bright[i] = 1.2;
      }
      fx.glint(x, y, 70 * power);
    },
    glint(x, y, s = 60, a = 1, lifeS = 0.5) {
      const i = spawn(x, y, 0, 0, lifeS, s, a, 1);
      if (i >= 0) { rot[i] = Math.random() * 0.4 - 0.2; bright[i] = 1.4; drag[i] = 0; }
    },
    ring(x, y, s = 260, lifeS = 0.6, a = 0.9) {
      const i = spawn(x, y, 0, 0, lifeS, 10, a, 2);
      if (i >= 0) { size1[i] = s; drag[i] = 0; }
    },
    glow(x, y, s, a, lifeS) {
      const i = spawn(x, y, 0, 0, lifeS, s, a, 0);
      if (i >= 0) drag[i] = 0;
      return i;
    },
    /** Анаморфная вспышка: горизонтальная полоса. */
    flare(x, y, w = 900, a = 1, lifeS = 0.7) {
      const i = spawn(x, y, 0, 0, lifeS, 18, a, 0);
      if (i >= 0) { aspect[i] = w / 18; drag[i] = 0; bright[i] = 1.5; }
      fx.glint(x, y, 160, a, lifeS * 0.8);
    },
    /** Дым, который засасывает в точку. */
    smoke(cx, cy, n) {
      n = Math.round(n * budget);
      for (let k = 0; k < n; k++) {
        const a = Math.random() * Math.PI * 2, r = Math.max(W, H) * (0.35 + Math.random() * 0.4);
        const x = cx + Math.cos(a) * r, y = cy + Math.sin(a) * r;
        const i = spawn(x, y, -Math.sin(a) * 120, Math.cos(a) * 120, 1.1 + Math.random() * 0.5, 90 + Math.random() * 140, 0.16, 4, 1);
        if (i < 0) return;
        drag[i] = 0.6; bright[i] = 0.75;
      }
    },
    dust(x, y, n) {
      for (let k = 0; k < n; k++) {
        const i = spawn(x + (Math.random() - 0.5) * 40, y + (Math.random() - 0.5) * 40, (Math.random() - 0.5) * 120, (Math.random() - 0.5) * 120, 0.6 + Math.random() * 0.8, 4 + Math.random() * 5, 0.8, 0);
        if (i < 0) return;
        drag[i] = 1.5;
      }
    },

    /** Окно разбивается: осколки тёмного стекла из прямоугольника. */
    shatter(rect, power = 1) {
      const cols = Math.max(3, Math.round(rect.w / 70)), rows = Math.max(3, Math.round(rect.h / 70));
      triangulate(rect, cols, rows, 1, 1, (k, dx, dy) => {
        const d = Math.hypot(dx, dy) + 1;
        const sp = (260 + Math.random() * 420) * power;
        svx[k] = (dx / d) * sp + (Math.random() - 0.5) * 160;
        svy[k] = (dy / d) * sp - 120 + (Math.random() - 0.5) * 160;
        svz[k] = (Math.random() * 500 + 100) * power;
        wx[k] = (Math.random() - 0.5) * 14; wy[k] = (Math.random() - 0.5) * 14; wz[k] = (Math.random() - 0.5) * 8;
        sLife[k] = sMax[k] = 0.9 + Math.random() * 0.5;
      });
    },

    /** Взрыв стекла из центра (интро): осколки разлетаются в 3D. */
    explode(x, y, r = 260, power = 1) {
      const rect = { x: x - r, y: y - r, w: r * 2, h: r * 2 };
      triangulate(rect, 7, 7, 1, 1, (k, dx, dy) => {
        const d = Math.hypot(dx, dy) + 1;
        const sp = (500 + Math.random() * 1100) * power;
        sx[k] = x + dx * 0.15; sy[k] = y + dy * 0.15;
        svx[k] = (dx / d) * sp; svy[k] = (dy / d) * sp;
        svz[k] = 300 + Math.random() * 700;
        wx[k] = (Math.random() - 0.5) * 18; wy[k] = (Math.random() - 0.5) * 18; wz[k] = (Math.random() - 0.5) * 10;
        sLife[k] = sMax[k] = 1.0 + Math.random() * 0.6;
      });
    },

    /**
     * Логотип собирается из осколков (dir = 1) или разлетается/схлопывается обратно (dir = -1).
     * rect — где логотип стоит на экране; dur — длительность.
     */
    logoShards(rect, dir, dur = 0.6, onDone) {
      if (!logoReady) { if (onDone) onDone(); return; }
      const first = shCount;
      triangulate(rect, 6, 7, 0, 1, (k, dx, dy) => {
        const a = Math.atan2(dy, dx) + (Math.random() - 0.5) * 1.2;
        const dist = 380 + Math.random() * 700;
        tw[k] = dir > 0 ? 1 : 2;
        tToX[k] = sx[k]; tToY[k] = sy[k];
        tFromX[k] = sx[k] + Math.cos(a) * dist; tFromY[k] = sy[k] + Math.sin(a) * dist;
        tFromZ[k] = 200 + Math.random() * 600;
        tFromR[k * 3] = (Math.random() - 0.5) * 9; tFromR[k * 3 + 1] = (Math.random() - 0.5) * 9; tFromR[k * 3 + 2] = (Math.random() - 0.5) * 6;
        const radial = Math.min(1, Math.hypot(dx, dy) / (rect.w * 0.6));
        tDelay[k] = dir > 0 ? (1 - radial) * dur * 0.3 + Math.random() * 0.08 : radial * dur * 0.25 + Math.random() * 0.06;
        tDur[k] = dur - tDelay[k];
        tT[k] = 0;
        sLife[k] = sMax[k] = 99;
        if (dir > 0) { sx[k] = tFromX[k]; sy[k] = tFromY[k]; sA[k] = 0; }
      });
      const last = shCount;
      if (onDone) setTimeout(onDone, dur * 1000);
      return [first, last];
    },

    /** Сколько живых частиц/осколков (для подсказок и тестов). */
    stats() { return { sprites: count, shards: shCount }; },

    render(dt) {
      const cw = canvas.width, ch = canvas.height;

      // Курсор: постоянное свечение и тающий след
      let extra = 0;
      if (mouse.on > 0.01) {
        const moved = Math.hypot(mouse.x - mouse.lx, mouse.y - mouse.ly);
        if (moved > 1.5 && mouse.lx > -900) {
          const steps = Math.min(6, Math.ceil(moved / 14));
          for (let k = 1; k <= steps; k++) {
            const t = k / steps;
            const i = spawn(mouse.lx + (mouse.x - mouse.lx) * t, mouse.ly + (mouse.y - mouse.ly) * t, 0, 0, 0.32, 22, 0.16 * mouse.on, 0);
            if (i >= 0) { drag[i] = 0; size1[i] = 4; }
          }
        }
        extra = 1;
      }
      mouse.lx = mouse.x; mouse.ly = mouse.y;

      // Обновление частиц
      for (let i = count - 1; i >= 0; i--) {
        life[i] -= dt;
        if (life[i] <= 0) { kill(i); continue; }
        if (attract[i] > 0 && attractK > 0) {
          const dx = ax - px[i], dy = ay - py[i];
          const d = Math.hypot(dx, dy) + 1;
          const k = attractK * 2600 / Math.max(d * 0.004, 0.25);
          vx[i] += (dx / d) * k * dt; vy[i] += (dy / d) * k * dt;
          if (d < 30) life[i] = Math.min(life[i], 0.08);
        }
        const dr = Math.exp(-drag[i] * dt);
        vx[i] *= dr; vy[i] = vy[i] * dr + grav[i] * dt;
        px[i] += vx[i] * dt; py[i] += vy[i] * dt;
        if (type[i] === 3) rot[i] = Math.atan2(vy[i], vx[i]);
      }

      // Обновление осколков
      for (let i = shCount - 1; i >= 0; i--) {
        if (tw[i]) {
          tT[i] += dt;
          const p = Math.min(1, Math.max(0, (tT[i] - tDelay[i]) / Math.max(0.01, tDur[i])));
          let e = 1 - Math.pow(1 - p, 3);              // ease-out cubic
          if (tw[i] === 2) e = 1 - p * p;              // разлёт: от места к краю
          if (tw[i] === 1) {
            sx[i] = tFromX[i] + (tToX[i] - tFromX[i]) * e;
            sy[i] = tFromY[i] + (tToY[i] - tFromY[i]) * e;
            sz[i] = tFromZ[i] * (1 - e);
            rx[i] = tFromR[i * 3] * (1 - e); ry[i] = tFromR[i * 3 + 1] * (1 - e); rz[i] = tFromR[i * 3 + 2] * (1 - e);
            sA[i] = Math.min(1, p * 3);
            light[i] = 1 + (1 - e) * 2;
            if (p >= 1 && tT[i] > tDelay[i] + tDur[i] + 0.25) { shardKill(i); continue; }
          } else {
            sx[i] = tFromX[i] + (tToX[i] - tFromX[i]) * e;
            sy[i] = tFromY[i] + (tToY[i] - tFromY[i]) * e;
            sz[i] = tFromZ[i] * (1 - e);
            rx[i] = tFromR[i * 3] * (1 - e); ry[i] = tFromR[i * 3 + 1] * (1 - e); rz[i] = tFromR[i * 3 + 2] * (1 - e);
            sA[i] = e;
            if (p >= 1) { shardKill(i); continue; }
          }
          continue;
        }
        sLife[i] -= dt;
        if (sLife[i] <= 0) { shardKill(i); continue; }
        const dr = Math.exp(-1.1 * dt);
        svx[i] *= dr; svy[i] = svy[i] * dr + 900 * dt; svz[i] *= dr;
        sx[i] += svx[i] * dt; sy[i] += svy[i] * dt; sz[i] += svz[i] * dt;
        if (sz[i] > 900) sz[i] = 900;
        rx[i] += wx[i] * dt; ry[i] += wy[i] * dt; rz[i] += wz[i] * dt;
        sA[i] = Math.min(1, sLife[i] / (sMax[i] * 0.45));
      }

      const nothing = count === 0 && shCount === 0 && !extra;
      if (nothing) {
        if (drewLast) { gl.viewport(0, 0, cw, ch); gl.clearColor(0, 0, 0, 0); gl.clear(gl.COLOR_BUFFER_BIT); drewLast = false; }
        return;
      }

      gl.viewport(0, 0, cw, ch);
      gl.clearColor(0, 0, 0, 0);
      gl.clear(gl.COLOR_BUFFER_BIT);
      gl.enable(gl.BLEND);

      // Осколки: обычное смешивание (премультиплицированное)
      if (shCount > 0) {
        for (let i = 0; i < shCount; i++) {
          const o = i * SH, g = i * 10;
          shData[o] = sx[i] * dpr; shData[o + 1] = sy[i] * dpr; shData[o + 2] = sz[i]; shData[o + 3] = dpr;
          shData[o + 4] = rx[i]; shData[o + 5] = ry[i]; shData[o + 6] = rz[i]; shData[o + 7] = sA[i];
          shData[o + 8] = geo[g]; shData[o + 9] = geo[g + 1]; shData[o + 10] = geo[g + 2]; shData[o + 11] = geo[g + 3];
          shData[o + 12] = geo[g + 4]; shData[o + 13] = geo[g + 5]; shData[o + 14] = geo[g + 6]; shData[o + 15] = geo[g + 7];
          shData[o + 16] = geo[g + 8]; shData[o + 17] = geo[g + 9]; shData[o + 18] = mode[i]; shData[o + 19] = light[i];
        }
        gl.useProgram(shProg);
        gl.uniform2f(uShRes, cw, ch);
        gl.activeTexture(gl.TEXTURE0); gl.bindTexture(gl.TEXTURE_2D, logoTex); gl.uniform1i(uLogo, 0);
        gl.bindVertexArray(shVao);
        gl.bindBuffer(gl.ARRAY_BUFFER, shBuf);
        gl.bufferSubData(gl.ARRAY_BUFFER, 0, shData, 0, shCount * SH);
        gl.blendFunc(gl.ONE, gl.ONE_MINUS_SRC_ALPHA);
        gl.drawArraysInstanced(gl.TRIANGLES, 0, 3, shCount);
      }

      // Спрайты: аддитивно (дым — с затемнением под собой)
      let n = 0;
      for (let i = 0; i < count; i++) {
        const k = 1 - life[i] / maxLife[i];
        let a = alpha[i], s = size[i];
        if (type[i] === 2) { s = size[i] + (size1[i] - size[i]) * (1 - Math.pow(1 - k, 3)); a *= 1 - k; }
        else if (type[i] === 1) { a *= Math.sin(Math.PI * Math.min(1, k * 1.1)); s *= 0.6 + 0.4 * Math.sin(Math.PI * k); }
        else if (type[i] === 4) { a *= Math.sin(Math.PI * k); }
        else if (size1[i] !== size[i]) { s = size[i] + (size1[i] - size[i]) * k; a *= 1 - k; }
        else a *= 1 - k * k;
        const o = n * 8;
        spData[o] = px[i] * dpr; spData[o + 1] = py[i] * dpr; spData[o + 2] = s * dpr; spData[o + 3] = a;
        spData[o + 4] = rot[i]; spData[o + 5] = aspect[i]; spData[o + 6] = type[i]; spData[o + 7] = bright[i];
        n++;
      }
      if (extra) {
        const o = n * 8;
        spData[o] = mouse.x * dpr; spData[o + 1] = mouse.y * dpr; spData[o + 2] = 120 * dpr; spData[o + 3] = 0.07 * mouse.on;
        spData[o + 4] = 0; spData[o + 5] = 1; spData[o + 6] = 0; spData[o + 7] = 1;
        n++;
      }
      gl.useProgram(spProg);
      gl.uniform2f(uSpRes, cw, ch);
      gl.uniform3fv(uSpTint, tint);
      gl.bindVertexArray(spVao);
      gl.bindBuffer(gl.ARRAY_BUFFER, spBuf);
      gl.bufferSubData(gl.ARRAY_BUFFER, 0, spData, 0, n * 8);
      gl.blendFunc(gl.ONE, gl.ONE_MINUS_SRC_ALPHA);
      gl.drawArraysInstanced(gl.TRIANGLE_STRIP, 0, 4, n);
      gl.bindVertexArray(null);
      drewLast = true;
    },
  };
  return fx;
}
