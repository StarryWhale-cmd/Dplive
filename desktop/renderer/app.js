// Dplive 桌面版 —— 渲染器
// 职责：加载 Live2D 模型、眨眼/口型/物理、表情与动作控制、设置面板、边框调整、像素级点击穿透
/* global PIXI */

const canvas = document.getElementById('stage');
const hud = document.getElementById('hud');
const panelEl = document.getElementById('panel');
const frameUI = document.getElementById('frameUI');
const frameBar = document.getElementById('frameBar');

const app = new PIXI.Application({
  view: canvas,
  backgroundAlpha: 0,
  antialias: true,
  autoDensity: true,
  resolution: Math.max(window.devicePixelRatio || 1, 2),
  resizeTo: window,
  // 像素级穿透要读 WebGL 内容
  preserveDrawingBuffer: true,
});

// 限制刷新帧率：高刷屏上不加限制会按 100+ fps 空转，CPU 占用翻几倍
app.ticker.maxFPS = 45;
let targetFps = 45;

// ---- 高质量降采样 ----
// WebGL 在 #stage 上按 2x 渲染，再用 Canvas2D 的 high 质量缩放降到显示尺寸。
// 这等效于超采样抗锯齿，能给「没有几何蒙版」的部件（例如尾巴）做出平滑边缘。
const view = document.getElementById('view');
const viewCtx = view.getContext('2d');

function syncViewSize() {
  const dpr = window.devicePixelRatio || 1;
  const w = Math.round(window.innerWidth * dpr);
  const h = Math.round(window.innerHeight * dpr);
  if (view.width !== w || view.height !== h) {
    view.width = w;
    view.height = h;
  }
}

function blit() {
  requestAnimationFrame(blit);
  try {
    syncViewSize();
    viewCtx.clearRect(0, 0, view.width, view.height);
    viewCtx.imageSmoothingEnabled = true;
    viewCtx.imageSmoothingQuality = 'high';
    viewCtx.filter = edgeSoftness > 0.02 ? 'blur(' + edgeSoftness + 'px)' : 'none';
    viewCtx.drawImage(canvas, 0, 0, view.width, view.height);
    viewCtx.filter = 'none';
  } catch { /* ignore */ }
}
requestAnimationFrame(blit);

// ---------------- 状态 ----------------
let multiplyShadowFix = true; // 关掉渲染错误的乘法阴影层（可在运行时开关） // 关掉渲染错误的乘法混合阴影层
let hidePartsEnabled = false;  // 大肥鱼专属：隐藏黑方块鼻子（Part46）；其他模型用 profile.json hideParts
let vtsHotkeys = [];          // VTS 键盘热键（model 目录里 *.vtube.json 的 Hotkeys）
const vtsApplied = new Map(); // 已应用的热键表情（file → 参数快照，再按一次恢复）
let vtsHotkeysB = [];         // 第二模型 VTS 键盘热键（如 miku 小键盘1去水印）
const vtsAppliedB = new Map();// 第二模型已应用的热键表情（不写 settings，换 B 清空）
let bWatermarkSync = null;    // A 主界面手动水印表情同步到 B 的持久状态 { file, modelB, saved:[{i,v}] }
// 桌宠程序功能会引用的标准参数（用于「参数说明」里的 ★ 标记；非标准/模型私有参数不在此列）
const APP_PARAM_REFS = [
  'ParamAngleX', 'ParamAngleY', 'ParamAngleZ',
  'ParamBodyAngleX', 'ParamBodyAngleY', 'ParamBodyAngleZ',
  'ParamBreath', 'ParamEyeLOpen', 'ParamEyeROpen', 'ParamEyeLSmile', 'ParamEyeRSmile',
  'ParamEyeBallX', 'ParamEyeBallY', 'ParamMouthOpenY', 'ParamMouthForm',
  'ParamBrowLAngle', 'ParamBrowLY', 'ParamBrowRAngle', 'ParamBrowRY',
  'ParamBrowLAngleSmoothing', 'ParamBrowRAngleSmoothing',
  'ParamTongueUpDown', 'ParamTongueWidth', 'Clothes1', 'key7', 'key9',
];
const HIDDEN_PARTS = ['Part46'];   // 大肥鱼的多余鼻子部件（模块级：主模型和第二模型都要用）
let personaHideParts = null;   // profile.json hideParts（按模型显式隐藏的部件 ID 列表）
let multiplyShadowOpacity = 0; // 乘法层保留的透明度 0~1（0=完全关掉，0.12≈很淡的阴影）
let multiplyShadowMode = 'off'; // off=全关；all=全部按透明度保留；masked=只保留有蒙版的（局部阴影）

let model = null;
let originalHeight = 1;
let contentBBox = null;   // 载入后实测的绘制内容范围（画布单位，相对画布底边）：{ top, bottom }
let measuring = false;    // true = 正在实测内容范围（此期间 layout/layoutB 不生效，避免临时状态被覆盖）
let zoom = 1;
let framing = 'full'; // full | bust
let bustCrop = 0.32;  // 半身取景：隐藏模型底部多少（0.32 = 只留上面 68%）

let mouthIndex = -1;
let mouthPhase = 0;
let speaking = false;
let talkingUntil = 0;       // 通用"说话"窗口（气泡/剧情台词）
let mouthRate = 4.5;        // 口型开合频率（次/秒），互动面板可调
let talkFixedOn = false;    // 固定说话时长（默认关：按字数自动，约 4.5 字/秒）
let talkFixedSec = 1.5;     // 固定说话时长（秒，0.5~5.0）
let hairInertia = 1;        // 发丝惯性强度（0~2×，互动面板可调；0 = 关闭）
let dshLinkOn = true;       // DSH 状态联动开关（必须在 UIStore.load() 之前声明：ui-store.js 会跨脚本引用）

// 纯标点/省略号（以及 Zzz 这种拟声）不出声、不动嘴
function isSilentText(text) {
  const t = String(text == null ? '' : text).trim();
  if (!t) return true;
  if (/^(?:[Zzｚ]+[.．。…⋯\s]*)+$/.test(t)) return true;
  const stripped = t.replace(/[\s…⋯.。,，、！!？?~～—\-–·「」『』“”‘’（）()\[\]【】:：;；]/g, '');
  return stripped.length === 0;
}

let autoMode = true;          // 自动模式
// 手动选中的表情现在是集合（可叠加），定义在表情区块里：manualExprs
let manualMotion = null;      // 手动选中的动作组（单选：一次只保持一个动作）

let panelOpen = false;
let panelDragged = false;   // 用户手动拖过面板 → 本次不再自动摆位
let frameMode = false;
let clickThroughEnabled = true;

let gazeTarget = { x: 0, y: 0 };
// 视线系统每帧算出的"目标角度"，rua 结束后头要平滑地交班到这些值（而不是先回 0 再被瞬间拉到视线角）
let lastGazeAx = 0, lastGazeAy = 0, lastGazeAz = 0;
let gaze = { x: 0, y: 0 };
let lastPointerMove = 0; // 最后一次鼠标移动时间（ms），用于静止后视线回正
let lastWander = 0;       // 上次"发呆"换视线目标的时间
let tiltBias = 0;
let wanderAmp = 0.50;
let wanderDelay = 5000;  // 鼠标静止多久后开始发呆
let hoverDelay = 2000;   // 悬停多久触发歪头  // 发呆时视线游移幅度
let tiltAmp = 26;
let tiltEnabled = true;  // 悬停歪头总开关（关掉就完全不做悬停反应）
let tiltHoldUntil = 0;
let tiltTarget = 0;   // 目标歪头角（实际值平滑逼近它，避免"断脖子"式的突跳） // 歪头保持到什么时候，之后才开始回正      // 悬停歪头角度         // 额外歪头角度（悬停反应用，缓慢回零）
let hoverSince = 0;       // 鼠标停在角色身上的起始时间
let hoverReacted = false; // 这次悬停是否已经反应过
let idleActionTimer = null;
let lastHitOpaque = false;
let lastPointerPos = { x: -1, y: -1 };  // 最后一次鼠标位置（不动时也要靠它判断悬停）
let hoverOver = false;                  // 当前是否悬停在角色身上
let lastHoverCheck = 0;
let hoverCooldownUntil = 0; // 悬停反应的冷却结束时间
let gazeGain = 0.42;
let headGain = 1.0;  // 头部跟随强度（1 = 默认幅度）
let edgeSoftness = 0.35; // 边缘柔化（px）：0=锐利，越大越顺滑但也越糊          // 视线追踪幅度（0 = 完全不追踪），面板里可调

let ignoreState = null;

// 聊天 / 多人 / 剧情等数据的持久化：
// - 桌面版走主进程文件 <userData>\data\<key>.json（preload 的 sync IPC），不受 localStorage 配额限制、方便备份；
// - 浏览器调试（devserver，无 petApi）回退 localStorage；
// - 旧版存在 localStorage 里的同名键，第一次读取时自动迁移进文件（然后删掉 localStorage 旧值）。
const KV = {
  get(key) {
    try {
      if (window.petApi && typeof window.petApi.kvGet === 'function') {
        const v = window.petApi.kvGet(key);
        if (v != null) return String(v);
        try {
          const old = localStorage.getItem(key);
          if (old != null) {
            if (window.petApi.kvSet(key, old)) { try { localStorage.removeItem(key); } catch { /* ignore */ } }
            return old;
          }
        } catch { /* ignore */ }
        return null;
      }
    } catch { /* ignore */ }
    try { return localStorage.getItem(key); } catch { return null; }
  },
  set(key, val) {
    const s = String(val == null ? '' : val);
    try {
      if (window.petApi && typeof window.petApi.kvSet === 'function') {
        if (window.petApi.kvSet(key, s)) return true;
      }
    } catch { /* ignore */ }
    try { localStorage.setItem(key, s); return true; } catch { return false; }
  },
  del(key) {
    try { if (window.petApi && typeof window.petApi.kvDel === 'function') window.petApi.kvDel(key); } catch { /* ignore */ }
    try { localStorage.removeItem(key); } catch { /* ignore */ }
  },
  dir() { try { return (window.petApi && typeof window.petApi.kvDir === 'function') ? window.petApi.kvDir() : ''; } catch { return ''; } },
};

// 界面设置持久化：桌面版读 settings.json，浏览器调试读 localStorage（见 ui-store.js）。
// loadModel() 里会 await 它，保证 layout / buildPanel 用上读回来的值。
const uiReady = UIStore.load();

// ---------------- 工具 ----------------
function log(msg) {
  console.log(msg);
  hud.textContent = msg;
  hud.classList.remove('hidden');
  clearTimeout(log._t);
  log._t = setTimeout(() => hud.classList.add('hidden'), 2600);
}
/** 常驻提示（不自动消失）：加载中这类要等真正完成后再由调用方收起/替换的提示用 */
function hudSticky(msg) {
  console.log(msg);
  clearTimeout(log._t);
  hud.textContent = msg;
  hud.classList.remove('hidden');
}
function hudHide() {
  clearTimeout(log._t);
  hud.classList.add('hidden');
}
/** 等模型真正上屏（已加到舞台且至少经历 2 个渲染帧；20s 兜底防止异常时提示永远不消失） */
function waitModelShown() {
  return new Promise((resolve) => {
    const t0 = performance.now();
    let n = 0;
    const tick = () => {
      if (!model || n >= 2 || performance.now() - t0 > 20000) return resolve();
      n++;
      requestAnimationFrame(tick);
    };
    requestAnimationFrame(tick);
  });
}

function clamp(v, a, b) { return Math.max(a, Math.min(b, v)); }

/** 把外部字符串塞进 innerHTML 前先转义（文件路径/工具名里可能出现 " < > 之类的字符） */
function escHTML(s) {
  return String(s == null ? '' : s)
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;')
    .replace(/'/g, '&#39;');
}

// ---------------- 布局 ----------------
function layout() {
  if (!model || measuring) return;
  // 用真实窗口尺寸（app.screen 在窗口缩放瞬间可能还是旧值 → 模型位置/大小过时，脚被切）
  const w = window.innerWidth || app.screen.width;
  const h = window.innerHeight || app.screen.height;
  const crop = framing === 'bust' ? bustCrop : 0;
  const pad = Math.round(h * 0.02);
  let scale;
  let y;
  if (crop > 0) {
    // 半身：以画布为基准（保持原行为）
    scale = (h / (originalHeight * (1 - crop))) * zoom;
    y = h + crop * originalHeight * scale;
  } else if (contentBBox && contentBBox.top > contentBBox.bottom) {
    // 全身：以真实内容范围为基准。不少模型（如 Mavuika）绘制内容超出画布底边，
    // 按画布适配会导致脚/脚踝被窗口边缘裁掉。
    const ch = contentBBox.top - contentBBox.bottom;
    scale = ((h - pad * 2) / ch) * zoom;
    y = h - pad + contentBBox.bottom * scale;   // 内容底边贴在窗口底部 pad 处
  } else {
    scale = (h / originalHeight) * zoom;
    y = h - pad;
  }
  model.scale.set(scale);
  model.anchor.set(0.5, 1);
  model.x = w * (multiMode ? multiPosA : (story ? story.pos : 0.5));
  y = y - (story || multiMode ? h * 0.07 : 0) - (multiMode ? multiOffA : 0);
  model.y = y;
  baseModelY = model.y;
}

/**
 * 载入后实测真实绘制内容范围：临时缩小模型放到底部，等两帧后扫描 #view 的非透明范围。
 * 解决"内容超出画布底边 → 脚被窗口切"（Mavuika 全身体就是这样）。
 */
/** 通用：实测某个模型（A 或 B）的绘制内容范围（画布单位，相对画布底边）
 *  做法：临时变换 → 同步渲染一帧 → 读 GL 画布像素 → 立即还原并重渲染。
 *  全程同步，不受 ticker 每帧写入干扰，也不会闪屏。 */
async function measureModelContent(which) {
  const m = which === 'B' ? modelB : model;
  if (!m) return null;
  measuring = true;
  const h = window.innerHeight || app.screen.height;
  const w = window.innerWidth || app.screen.width;
  const k = 0.04;
  const y0 = Math.round(h * 0.55);
  const savedA = model ? { v: model.visible, s: model.scale.x, x: model.x, y: model.y } : null;
  const savedB = modelB ? { v: modelB.visible, s: modelB.scale.x, x: modelB.x, y: modelB.y } : null;
  try {
    await new Promise((r) => setTimeout(r, 200));   // 等首帧/贴图就绪
    // 临时状态：只显示要测的模型，缩小放到窗口中部
    if (model) model.visible = which === 'A';
    if (modelB) modelB.visible = which === 'B';
    m.scale.set(k);
    m.x = w / 2;
    m.y = y0;
    // 同步渲染 + 读像素（单线程内完成，ticker 无法插进来改状态）
    app.renderer.render(app.stage);
    const glCanvas = app.view;
    const cw = app.renderer.width;
    const ch = app.renderer.height;
    const ratio = ch / h;                            // GL 像素 / CSS 像素
    const tmp = document.createElement('canvas');
    tmp.width = cw;
    tmp.height = ch;
    const tctx = tmp.getContext('2d');
    tctx.drawImage(glCanvas, 0, 0, cw, ch);
    const d = tctx.getImageData(0, 0, cw, ch).data;
    let top = -1;
    let bottom = -1;
    for (let y = 0; y < ch; y++) {
      let any = false;
      for (let x = 0; x < cw; x += 8) { if (d[(y * cw + x) * 4 + 3] > 8) { any = true; break; } }
      if (any) { if (top < 0) top = y; bottom = y; }
    }
    // 还原（before return，finally 里还会再兜一次）
    if (model && savedA) { model.scale.set(savedA.s); model.x = savedA.x; model.y = savedA.y; }
    if (modelB && savedB) { modelB.scale.set(savedB.s); modelB.x = savedB.x; modelB.y = savedB.y; }
    // 可见性按"当前应有的状态"恢复，不能用户测量开始时的旧快照（多人模式可能刚打开）
    if (model) model.visible = true;
    if (modelB) modelB.visible = multiMode;
    app.renderer.render(app.stage);                  // 立即补回正常画面
    if (top < 0 || bottom < 0) return null;
    const topCss = top / ratio;
    const bottomCss = bottom / ratio;
    return { top: Math.round((y0 - topCss) / k), bottom: Math.round((y0 - bottomCss) / k) };
  } finally {
    if (model && savedA) { model.scale.set(savedA.s); model.x = savedA.x; model.y = savedA.y; }
    if (modelB && savedB) { modelB.scale.set(savedB.s); modelB.x = savedB.x; modelB.y = savedB.y; }
    // 可见性按当前状态恢复（多人模式已开 → B 显示；否则隐藏）
    if (model) model.visible = true;
    if (modelB) modelB.visible = multiMode;
    measuring = false;
    try { if (which === 'B') layoutB(); else layout(); } catch { /* ignore */ }
  }
}
async function measureContent() {
  const bb = await measureModelContent('A');
  contentBBox = bb;
  console.log('[content] 主模型内容范围', JSON.stringify(bb), '画布高', originalHeight);
  try { layout(); } catch { /* ignore */ }
}

/** 第二模型的内容范围测量 */
async function measureContentB() {
  const bb = await measureModelContent('B');
  contentBBoxB = bb;
  console.log('[content] 第二模型内容范围', JSON.stringify(bb));
  try { layoutB(); } catch { /* ignore */ }
}

// ---------------- 多模型（B1：第二模型同屏） ----------------
let modelB = null;
let multiMode = false;
let multiSel = 'A';          // 当前选中的角色（'A' 主模型 / 'B' 第二模型）
let multiPosA = 0.35;        // 多模型模式下主模型位置（0~1）
let multiPosB = 0.68;        // 第二模型位置
let multiLook = null;        // 多人剧场语境视线（B 规则）：{ until, dir }；只在对对方说话/自动接话链触发
let multiSpeechQueue = [];   // 多人剧场嘴型排队：同一时间只让一个模型说话；{ who, ms, startAt, endAt }
let multiSpeechActive = null;
let multiSpeechLastEnd = 0;
let multiOffA = 0;           // 多模型模式下的垂直偏移（像素，向上为正）
let multiOffB = 0;
let multiDrag = null;        // { which, startX, startY, pos, off }
let multiPosSaved = false;   // 是否有保存过的水平位置（没有就在开多人时用默认 0.27/0.73）
try {
  const j = JSON.parse(KV.get('desk-pet:multi.off') || '{}');
  if (typeof j.a === 'number') multiOffA = j.a;
  if (typeof j.b === 'number') multiOffB = j.b;
} catch { /* ignore */ }
try {
  const p = JSON.parse(KV.get('desk-pet:multi.pos') || '{}');
  if (typeof p.a === 'number' && p.a >= 0.05 && p.a <= 0.95) { multiPosA = p.a; multiPosSaved = true; }
  if (typeof p.b === 'number' && p.b >= 0.05 && p.b <= 0.95) { multiPosB = p.b; multiPosSaved = true; }
} catch { /* ignore */ }
function saveMultiPrefs() {
  multiPosSaved = true;
  try {
    const pos = JSON.stringify({ a: +multiPosA.toFixed(3), b: +multiPosB.toFixed(3) });
    const off = JSON.stringify({ a: Math.round(multiOffA), b: Math.round(multiOffB) });
    const sc = String(multiScaleB);
    KV.set('desk-pet:multi.pos', pos);
    KV.set('desk-pet:multi.off', off);
    KV.set('desk-pet:multi.scaleB', sc);
    if (modelBName) {   // 按第二模型分开存（换第二模型不沿用旧偏移/缩放）
      KV.set('desk-pet:multi.pos.' + modelBName, pos);
      KV.set('desk-pet:multi.off.' + modelBName, off);
      KV.set('desk-pet:multi.scaleB.' + modelBName, sc);
    }
  } catch { /* ignore */ }
}
function saveMultiPos() { saveMultiPrefs(); }
/** 第二模型加载/切换后按模型名读回它的位置/偏移/缩放；没有记录就用默认（0.27/0.73、无偏移、1x） */
function applyMultiPrefsFromStore() {
  try {
    if (!modelBName) return;
    const suf = '.' + modelBName;
    const posRaw = KV.get('desk-pet:multi.pos' + suf);
    const offRaw = KV.get('desk-pet:multi.off' + suf);
    const scRaw = KV.get('desk-pet:multi.scaleB' + suf);
    multiPosA = 0.27;
    multiPosB = 0.73;
    multiPosSaved = false;
    if (posRaw != null) {
      try {
        const p = JSON.parse(posRaw);
        if (p && typeof p.a === 'number' && p.a >= 0.05 && p.a <= 0.95) { multiPosA = p.a; multiPosSaved = true; }
        if (p && typeof p.b === 'number' && p.b >= 0.05 && p.b <= 0.95) { multiPosB = p.b; multiPosSaved = true; }
      } catch { /* ignore */ }
    }
    multiOffA = 0;
    multiOffB = 0;
    if (offRaw != null) {
      try {
        const o = JSON.parse(offRaw);
        if (o && typeof o.a === 'number') multiOffA = o.a;
        if (o && typeof o.b === 'number') multiOffB = o.b;
      } catch { /* ignore */ }
    }
    const sc = Number(scRaw);
    multiScaleB = (scRaw != null && sc >= 0.45 && sc <= 1.7) ? sc : 1;
  } catch { /* ignore */ }
}
let bBreath = 0;
// B 呼吸幅度：去掉库的头/身体角度摆幅后，B 需要比 A 更明显一点的胸口/身体上下，才能看出呼吸
const B_BREATH_AMP = 0.48;        // 胸口 ParamBreath 幅度（A 是 0.42）
const B_BREATH_BODY_Y = 2.0;      // 身体上下角度幅度（A 是 0.35；B 去掉库呼吸后实测 ±0.9° 仍太微弱）
let bBlinkNext = 0;
let bBlinkStart = -1;
let bTalkingUntil = 0;      // 第二模型说话口型窗口
let bMouthPhase = 0;
let bGazeX = 0;              // 第二模型语境视线平滑值（-1..1；对 A 看时朝对方方向）
let bExprSaved = {};         // 第二模型 AI 表情覆盖前的参数基准值（id -> 值）；新表情/超时恢复
let bExprApplied = {};        // 第二模型 AI 表情实际写入值（id -> 值）；分层恢复用
let bWatermarkSyncSeq = 0;    // A 水印同步请求代际；旧异步请求返回后不得覆盖新状态
let bExprEyeL = 1;           // 第二模型表情对左眼开合的目标值（与眨眼相乘，不再被眨眼每帧覆盖成 1）
let bExprEyeR = 1;
let bExprMouthOpen = null;   // 第二模型表情对 ParamMouthOpenY 的目标（null=不覆盖；不说话时保持）
let bExprClearTimer = 0;
let multiScaleB = (() => { try { const v = Number(KV.get('desk-pet:multi.scaleB')); return v >= 0.45 && v <= 1.7 ? v : 1; } catch { return 1; } })();
/** 多人剧场：嘴型排队（同一时间只让一个模型说话，间隔 200ms；只排当前这一轮，用户发送会清空） */
function multiSpeechEnqueue(who, ms) {
  const now = performance.now();
  const startAt = Math.max(now, multiSpeechLastEnd ? (multiSpeechLastEnd + 200) : now);
  const endAt = startAt + Math.max(200, ms);
  multiSpeechLastEnd = endAt;
  multiSpeechQueue.push({ who, ms: Math.max(200, ms), startAt, endAt });
  return { startAt, endAt };
}
function multiSpeechTick() {
  if (!(multiMode || (multiStory && multiStory.on))) return;
  const now = performance.now();
  if (multiSpeechActive && now >= multiSpeechActive.endAt) multiSpeechActive = null;
  while (!multiSpeechActive && multiSpeechQueue.length && now >= multiSpeechQueue[0].startAt) {
    const it = multiSpeechQueue.shift();
    if (now >= it.endAt) continue;
    multiSpeechActive = it;
    if (it.who === 'A') { try { bTalkingUntil = 0; } catch { /* ignore */ } try { talkingUntil = it.endAt; } catch { /* ignore */ } }
    else { try { talkingUntil = 0; } catch { /* ignore */ } try { bTalkingUntil = it.endAt; } catch { /* ignore */ } }
  }
}
function multiSpeechClear() {
  multiSpeechQueue = [];
  multiSpeechActive = null;
  multiSpeechLastEnd = 0;
  try { talkingUntil = 0; } catch { /* ignore */ }
  try { bTalkingUntil = 0; } catch { /* ignore */ }
}
/** 剧情模式 / 多人剧场里关闭鼠标视线追踪/发呆漫游/悬停歪头（不改用户保存的滑杆值；退出后自动恢复） */
function multiMouseGazeSuppressed() {
  try {
    if (typeof story !== 'undefined' && story) return true;   // 单人剧情也用剧情演出，不让鼠标抢头/眼珠
    if (typeof multiStory !== 'undefined' && multiStory && multiStory.on) return true;
    return !!(typeof multiMode !== 'undefined' && multiMode);
  } catch { return false; }
}
let multiLoadPromise = null;    // multiLoadB 的 in-flight 去重（并发调用共用一次加载，防出两个 B 重影）
let switchBPromise = null;      // switchSecondModel 的 in-flight 去重
function bModelBase(candidateToken) {
  return candidateToken ? '/model2-candidate/' + encodeURIComponent(String(candidateToken)) + '/' : '/model2/';
}
async function fetchBName(base) {
  try {
    const nr = await fetch(base + 'name', { cache: 'no-store' });
    if (nr && nr.ok) {
      const nm = String(await nr.text()).trim();
      if (nm) return nm;
    }
  } catch { /* ignore */ }
  return '';
}
/** 从指定资源前缀加载 B 对象并配置 hooks；此时不加入舞台、不碰旧 B */
async function loadBModelFromBase(base) {
  const b = await PIXI.live2d.Live2DModel.from(base + 'pet.model3.json', { autoInteract: false, autoUpdate: true });
  try { PIXI.Ticker.shared.remove(b.update, b); b.autoUpdate = false; } catch { /* ignore */ }
  // 第二模型保留库自带的呼吸，但去掉它默认的头/身体角度摆幅（ParamAngleX/Y/Z ±15/8/10、ParamBodyAngleX ±4
  // 才是 B 整体摇晃的来源）；只保留 ParamBreath，并把呼吸摆幅交给物理/胸口使用。
  // A 有自己每帧角度覆盖，不受库呼吸抹掉；B 没有，所以只在 B 上裁剪。
  try { configureBBreath(b); } catch { /* ignore */ }
  try { configureBEyeBlink(b); } catch { /* ignore */ }
  try { installBBreathHook(b); } catch { /* ignore */ }
  try { installBCoreUpdateHook(b); } catch { /* ignore */ }   // 最终写入点：在 motion/物理之后写头/眼珠/身体朝向（同 A 的思路）
  return b;
}
function attachModelB(b, name) {
  modelB = b;
  modelBName = name || '';
  bExprDefs = null;
  contentBBoxB = null;
  try { app.stage.addChild(modelB); } catch { /* ignore */ }
  bBlinkNext = performance.now() + 2500;
  if (!multiMode) modelB.visible = false;
}
async function initLoadedModelB() {
  try { await loadBHotkeys(); } catch { /* ignore */ }
  try { syncBWatermarkFromA(); } catch { /* ignore */ }
  try { applyMultiPrefsFromStore(); } catch { /* ignore */ }   // 按第二模型读回位置/偏移/缩放
  try { layoutB(); } catch { /* ignore */ }
  try { measureContentB(); } catch { /* ignore */ }   // 异步实测第二模型的真实内容范围
  console.log('[multi] 第二模型已加载');
}
function logOptionalModelFiles(chk) {
  const list = (chk && Array.isArray(chk.missingOptional)) ? chk.missingOptional : [];
  if (list.length) console.warn('[multi] 第二模型可选文件缺失（按库语义忽略）：' + list.join('、'));
}
async function multiLoadB() {
  if (modelB) return modelB;
  if (multiLoadPromise) return multiLoadPromise;
  multiLoadPromise = (async () => {
    try {
      try {
        const r = await fetch('/model2/pet.model3.json', { cache: 'no-store' });
        if (!r.ok) { console.warn('[multi] 没有第二模型（/model2 404）'); return null; }
      } catch { return null; }
      const chk = await checkSecondModelFiles();
      logOptionalModelFiles(chk);
      if (!chk.ok) { reportSecondModelError(chk.error); return null; }
      let b = null;
      try {
        const base = bModelBase('');
        b = await loadBModelFromBase(base);
        const nm = await fetchBName(base);
        resetBState();
        attachModelB(b, nm);
        b = null;
        await initLoadedModelB();
        return modelB;
      } catch (e) {
        console.warn('[multi] 第二模型加载失败', e);
        if (b) { try { b.destroy({ children: true, texture: true, baseTexture: true }); } catch { /* ignore */ } }
        return null;
      }
    } finally { multiLoadPromise = null; }
  })();
  return multiLoadPromise;
}
/** 清空 B 的运行时状态（不销毁模型对象；初始加载/销毁共用） */
function resetBState() {
  contentBBoxB = null;
  modelBName = '';
  bExprDefs = null;
  bBlinkStart = -1;
  bTalkingUntil = 0;
  bMouthPhase = 0;
  bGazeX = 0;
  if (bExprClearTimer) { clearTimeout(bExprClearTimer); bExprClearTimer = 0; }
  bExprSaved = {};
  bExprApplied = {};
  bExprEyeL = 1;
  bExprEyeR = 1;
  bExprMouthOpen = null;
  vtsHotkeysB = [];
  vtsAppliedB.clear();
  bWatermarkSync = null;
  bWatermarkSyncSeq++;
}
/** 销毁当前第二模型（切换模型时用） */
function destroyModelB() {
  try { if (modelB) modelB.removeFromParent(); } catch { /* ignore */ }
  try { if (modelB) modelB.destroy({ children: true, texture: true, baseTexture: true }); } catch { /* ignore */ }
  modelB = null;
  resetBState();
}
function bWatermarkOwns(id) {
  return !!(id && bWatermarkSync && bWatermarkSync.applied &&
    Object.prototype.hasOwnProperty.call(bWatermarkSync.applied, id));
}
/** 临时层（AI 表情/热键）在某个参数上的当前值；exclude 指定要排除的层 */
function bTempUnderlyingValue(id, exclude) {
  if (!id) return undefined;
  if (exclude !== 'expr' && bExprApplied && Object.prototype.hasOwnProperty.call(bExprApplied, id)) return bExprApplied[id];
  if (exclude !== 'hotkey') {
    let found;
    for (const st of vtsAppliedB.values()) {
      if (st && st.applied && Object.prototype.hasOwnProperty.call(st.applied, id)) found = st.applied[id];
    }
    if (found !== undefined) return found;
  }
  return undefined;
}
/** 临时层覆盖前的底层值（用于水印持久层捕获基准，避免把临时值永久写回去） */
function bTempLayerBaseValue(id, fallback) {
  if (id && bExprSaved && Object.prototype.hasOwnProperty.call(bExprSaved, id)) return bExprSaved[id];
  if (id) {
    for (const st of vtsAppliedB.values()) {
      if (!st || !Array.isArray(st.saved)) continue;
      const x = st.saved.find((s) => s && s.id === id);
      if (x) return x.v;
    }
  }
  return fallback;
}
function bAWatermarkActive() {
  try { return [...manualExprs].some((n) => isWatermarkExprName(n, modelFileName)); } catch { return false; }
}
function bHotkeyIsWatermark(hk, file) {
  const name = String((hk && hk.name) || '');
  const base = String(file || '').split('/').pop().replace(/\.exp3\.json$/i, '');
  return isWatermarkExprName(name, modelBName) || isWatermarkExprName(base, modelBName);
}
/** 撤销第二模型当前 AI 表情覆盖的参数（恢复基准值；水印持久层优先，其次热键层） */
function bRestoreExprParams() {
  if (bExprClearTimer) { clearTimeout(bExprClearTimer); bExprClearTimer = 0; }
  try {
    const core2 = modelB && modelB.internalModel && modelB.internalModel.coreModel;
    if (core2) {
      for (const id of Object.keys(bExprSaved)) {
        if (bWatermarkOwns(id)) continue;   // 水印持久层优先，不还原成旧基线
        const i = coreHasParam(core2, id) ? core2.getParameterIndex(id) : -1;
        if (i < 0) continue;
        const under = bTempUnderlyingValue(id, 'expr');
        core2.setParameterValueByIndex(i, under !== undefined ? under : bExprSaved[id], 1);
      }
    }
  } catch { /* ignore */ }
  bExprSaved = {};
  bExprApplied = {};
  bExprEyeL = 1;
  bExprEyeR = 1;
  bExprMouthOpen = null;
}

/** B 当前模型的表情定义（首次使用时从 settings 里取） */
function bExpressionDefs() {
  try {
    if (Array.isArray(bExprDefs) && bExprDefs.length) return bExprDefs;
    const s = modelB && modelB.internalModel && modelB.internalModel.settings;
    bExprDefs = (s && Array.isArray(s.expressions)) ? s.expressions : [];
  } catch { bExprDefs = []; }
  return bExprDefs || [];
}
/** 恢复 B 的水印同步覆盖（回到 A 主界面没开水印时 B 的原始状态；保留当前 AI/热键临时层） */
function restoreBWatermarkSync() {
  const st = bWatermarkSync;
  bWatermarkSync = null;
  if (!st) return;
  try {
    if (!modelB || modelB !== st.modelB) return;
    const core = modelB.internalModel.coreModel;
    for (const s of st.saved) {
      const id = s.id || '';
      let v = s.v;
      if (id) {
        const tv = bTempUnderlyingValue(id, 'water');
        if (tv !== undefined) v = tv;
      }
      core.setParameterValueByIndex(s.i, v, 1);
    }
    console.log('[multi] B 取消水印同步');
  } catch { /* ignore */ }
}
/** A 主界面手动表情里的「水印」类，自动同步到 B（只同步水印；A 的其它手动表情不复制；不写 settings） */
async function syncBWatermarkFromA() {
  const seq = ++bWatermarkSyncSeq;
  const bModel = modelB;
  if (!bModel || !manualExprs) { if (modelB === bModel) restoreBWatermarkSync(); return; }
  try {
    if (!bAWatermarkActive()) {
      if (seq === bWatermarkSyncSeq && modelB === bModel) restoreBWatermarkSync();
      return;
    }
    const active = [...manualExprs].filter((n) => isWatermarkExprName(n, modelFileName));
    const defs = bExpressionDefs();
    let target = null;
    for (const n of active) {
      const d = defs.find((e) => e && String(e.Name) === String(n));
      if (d) { target = d; break; }
    }
    if (!target) target = defs.find((e) => e && isWatermarkExprName(e.Name, modelBName)) || null;
    if (!target) {
      if (seq === bWatermarkSyncSeq && modelB === bModel) restoreBWatermarkSync();
      return;
    }
    if (bWatermarkSync && bWatermarkSync.file === target.File && bWatermarkSync.modelB === bModel) return;
    const enc = String(target.File || '').split('/').map((s) => encodeURIComponent(s)).join('/');
    const r = await fetch('/model2/' + enc, { cache: 'no-store' });
    if (seq !== bWatermarkSyncSeq || modelB !== bModel) return;   // 已有更新的同步请求/已换模型
    if (!r.ok) { console.warn('[multi] B 水印表情文件读不到', target.File); restoreBWatermarkSync(); return; }
    const json = await r.json();
    if (seq !== bWatermarkSyncSeq || modelB !== bModel) return;
    if (!bAWatermarkActive()) { restoreBWatermarkSync(); return; }
    restoreBWatermarkSync();
    const core = modelB.internalModel.coreModel;
    const saved = [];
    const applied = {};
    for (const p of (json.Parameters || [])) {
      const id = String((p && p.Id) || '');
      if (!id) continue;
      const i = coreHasParam(core, id) ? core.getParameterIndex(id) : -1;
      if (i < 0) continue;
      const cur = core.getParameterValueByIndex(i);
      const base = bTempLayerBaseValue(id, cur);
      saved.push({ i, id, v: base });
      const blend = p.Blend || 'Add';
      const v = blend === 'Add' ? base + p.Value : (blend === 'Multiply' ? base * p.Value : p.Value);
      applied[id] = v;
      core.setParameterValueByIndex(i, v, 1);
    }
    bWatermarkSync = { file: target.File, modelB: bModel, saved, applied };
    console.log('[multi] B 同步水印表情:', target.Name);
  } catch (e) { console.warn('[multi] B 水印同步失败', e); }
}
/** 切换前检查第二模型引用的文件：必需（Moc/Textures）缺失才拒绝；可选（Physics/Pose/Expressions/Motions）只记录 */
async function checkSecondModelFiles(candidateToken) {
  const base = bModelBase(candidateToken);
  try {
    const r = await fetch(base + 'pet.model3.json', { cache: 'no-store' });
    if (!r.ok) return { ok: false, error: '读取模型配置失败 HTTP ' + r.status, missingRequired: [], missingOptional: [] };
    let j;
    try { j = await r.json(); } catch (e) { return { ok: false, error: '模型配置 JSON 无法解析', missingRequired: [], missingOptional: [] }; }
    const fr = (j && j.FileReferences) || {};
    const reqFiles = [];
    if (fr.Moc) reqFiles.push(String(fr.Moc));
    const tex = Array.isArray(fr.Textures) ? fr.Textures.map(String) : [];
    for (const f of tex) reqFiles.push(f);
    const optFiles = [];
    if (fr.Physics) optFiles.push(String(fr.Physics));
    if (fr.Pose) optFiles.push(String(fr.Pose));
    for (const e of (fr.Expressions || [])) if (e && e.File) optFiles.push(String(e.File));
    for (const group of Object.values(fr.Motions || {})) {
      if (!Array.isArray(group)) continue;
      for (const m of group) if (m && m.File) optFiles.push(String(m.File));
    }
    const uniq = (a) => Array.from(new Set(a));
    const req = uniq(reqFiles);
    const opt = uniq(optFiles).filter((f) => req.indexOf(f) < 0);
    const exists = async (f) => {
      try {
        const enc = String(f).split('/').map((s) => encodeURIComponent(s)).join('/');
        const rr = await fetch(base + enc, { method: 'HEAD', cache: 'no-store' });
        return !!rr.ok;
      } catch { return false; }
    };
    const [reqRes, optRes] = await Promise.all([
      Promise.all(req.map(async (f) => ({ f, ok: await exists(f) }))),
      Promise.all(opt.map(async (f) => ({ f, ok: await exists(f) }))),
    ]);
    const missingRequired = [];
    if (!fr.Moc) missingRequired.push('Moc（配置缺少 FileReferences.Moc）');
    if (!tex.length) missingRequired.push('Textures（配置缺少 FileReferences.Textures）');
    for (const x of reqRes) if (!x.ok) missingRequired.push(x.f);
    const missingOptional = optRes.filter((x) => !x.ok).map((x) => x.f);
    return {
      ok: missingRequired.length === 0,
      missingRequired,
      missingOptional,
      error: missingRequired.length ? ('缺少模型文件：' + missingRequired.join('、')) : '',
    };
  } catch (e) {
    return { ok: false, error: '检查模型文件失败：' + (e && e.message ? e.message : e), missingRequired: [], missingOptional: [] };
  }
}
function reportSecondModelError(error) {
  const text = '第二模型加载失败：' + String(error || '未知错误');
  console.warn('[multi] ' + text);
  try { if (storyUi && storyUi.step) storyUi.step.textContent = text; } catch { /* ignore */ }
  try { window.alert(text); } catch { /* ignore */ }
}
/** 就地切换第二模型（不刷新整个桌宠）；候选模式：预检 → 临时加载成功 → 提交主进程 → 再替换旧 B */
function switchSecondModel(candidateToken) {
  if (switchBPromise) return switchBPromise;
  const token = candidateToken ? String(candidateToken) : '';
  switchBPromise = (async () => {
    try {
      const base = bModelBase(token);
      // 先检查候选文件：必需文件缺失时保留旧 B（不销毁、不提交）
      const chk = await checkSecondModelFiles(token);
      logOptionalModelFiles(chk);
      if (!chk.ok) { reportSecondModelError(chk.error); return false; }
      let b = null;
      let name = '';
      try {
        b = await loadBModelFromBase(base);
        name = await fetchBName(base);
        if (token) {
          let commit = null;
          try {
            if (window.petApi && typeof window.petApi.commitModelDir2 === 'function') {
              commit = await window.petApi.commitModelDir2(token);
            } else {
              commit = { ok: false, error: '主进程不支持候选切换，请完全重启桌宠后再试' };
            }
          } catch (e) { commit = null; }
          if (!commit || !commit.ok) {
            try { b.destroy({ children: true, texture: true, baseTexture: true }); } catch { /* ignore */ }
            reportSecondModelError((commit && commit.error) || '提交第二模型目录失败');
            return false;
          }
        }
        // 新 B 已加载成功（候选已提交）：此时才销毁旧 B 并替换
        destroyModelB();
        attachModelB(b, name);
        b = null;
        await initLoadedModelB();
        if (multiMode) modelB.visible = true;
        try { multiSessionsInit(); } catch { /* ignore */ }   // 换第二模型 = 换「模型对」→ 载入那一对的剧场会话
        try { multiStoryRefreshUi(); } catch { /* ignore */ }
        // 安全网：切换更大的模型可能让 WASM 堆扩容，主模型的顶点视图会失效（表现为卡死）→ 刷新页面兜底
        try {
          const coreA = model.internalModel.coreModel;
          const coreB = modelB.internalModel.coreModel;
          const bufA = coreA._model.drawables.vertexPositions[0].buffer.byteLength;
          const bufB = coreB._model.drawables.vertexPositions[0].buffer.byteLength;
          if (bufA !== bufB) {
            console.warn('[multi] 切换第二模型触发 WASM 堆扩容，刷新页面以恢复主模型');
            try { sessionStorage.setItem('pet.multiResume', '1'); } catch { /* ignore */ }   // 重载后自动回到剧场
            location.reload();
          }
        } catch { /* ignore */ }
        return true;
      } catch (e) {
        console.warn('[multi] 第二模型切换失败', e);
        if (b) { try { b.destroy({ children: true, texture: true, baseTexture: true }); } catch { /* ignore */ } }
        reportSecondModelError('模型加载失败：' + (e && e.message ? e.message : e));
        return false;
      }
    } finally { switchBPromise = null; }
  })();
  return switchBPromise;
}

function layoutB() {
  if (!modelB || measuring) return;  const w = window.innerWidth || app.screen.width;
  const h = window.innerHeight || app.screen.height;
  const crop = framing === 'bust' ? bustCrop : 0;
  const origH = (modelB.internalModel && modelB.internalModel.originalHeight) || h;
  const pad = Math.round(h * 0.02);
  let scale;
  let y;
  if (contentBBoxB && crop === 0 && contentBBoxB.top > contentBBoxB.bottom) {
    const ch = contentBBoxB.top - contentBBoxB.bottom;
    scale = ((h - pad * 2) / ch) * 0.72 * multiScaleB;
    y = h - pad + contentBBoxB.bottom * scale;
  } else {
    const usable = origH * (1 - crop);
    scale = (h / usable) * 0.72 * multiScaleB;
    y = h - (crop === 0 ? Math.round(h * 0.03) : 0) + crop * origH * scale;
  }
  modelB.scale.set(scale);
  modelB.anchor.set(0.5, 1);
  modelB.x = w * (multiMode ? multiPosB : 0.68);
  modelB.y = y - (multiMode ? h * 0.07 : 0) - (multiMode ? multiOffB : 0);
}
let contentBBoxB = null;   // 第二模型实测内容范围
function updateModelB(dtMs) {
  if (!modelB) return;
  try {
    const core2 = modelB.internalModel.coreModel;
    // 大肥鱼作为第二模型时也要隐藏多余鼻子黑方块（和主模型同一个补丁）
    if (/大肥鱼/i.test(modelBName || '')) {
      for (const id of HIDDEN_PARTS) { try { core2.setPartOpacityById(id, 0); } catch { /* ignore */ } }
    }
    if (personaHideParts && personaHideParts.length) {
      for (const id of personaHideParts) { try { core2.setPartOpacityById(id, 0); } catch { /* ignore */ } }
    }
    bBreath += dtMs * 0.00125;   // 呼吸相位；真正写 ParamBreath 在 applyBBreathFinal（core.update 前）
    modelB.update(dtMs);
    // 第二模型不自动驱动库呼吸：ParamBreath 改在 B 的 core.update 钩子里只写胸口（见 applyBBreathFinal），
    // 不写头/身体角度、也不在帧末保留到下一帧物理，所以不会像库自带呼吸那样整体晃。
    // 眨眼已移到 core.update 最终写入口 applyBBlinkFinal（库 EyeBlink 已停用）
    // 口型（多人剧情里 B 说话时）
    const mi = coreHasParam(core2, 'ParamMouthOpenY') ? core2.getParameterIndex('ParamMouthOpenY') : -1;
    if (mi >= 0) {
      let v = 0;
      if (performance.now() < bTalkingUntil) {
        bMouthPhase += Math.PI * 2 * Math.max(1.5, mouthRate) * (dtMs / 1000);
        v = Math.min(1, 0.16 + 0.48 * Math.abs(Math.sin(bMouthPhase)) + Math.random() * 0.1);
      } else {
        bMouthPhase = 0;
        if (bExprMouthOpen != null) v = Math.max(0, Math.min(1, bExprMouthOpen));
      }
      core2.setParameterValueByIndex(mi, v, 1);
    }
    // 语境视线（B）：对对方说话 / 自动接话链时朝 A 平滑转头+眼珠；回正后停止写参数，避免覆盖 AI 表情对头/眼珠/身体角度的设置
    // 注意：头/身体角度必须写在 core.update 里（motion/物理之后），否则会被第二模型的 Idle motion 每帧重置回 0（表现就是只动眼睛、脖子不动）
  } catch { /* 单帧异常不中断 */ }
}
/** 读取第二模型 VTS 热键：优先 /model2/hotkeys.json；老主进程没有该端点时退回直接读 <模型名>.vtube.json */
async function loadBHotkeys() {
  const bAt = modelB;
  vtsHotkeysB = [];
  if (!bAt) return;
  try {
    const hr = await fetch('/model2/hotkeys.json', { cache: 'no-store' });
    if (modelB !== bAt) return;
    if (hr && hr.ok) {
      const hj = await hr.json();
      if (modelB !== bAt) return;
      vtsHotkeysB = ((hj && Array.isArray(hj.hotkeys)) ? hj.hotkeys : []).map(vtsHotkeyInfo);
      if (vtsHotkeysB.length) console.log('[vtsB] 键盘热键', vtsHotkeysB.map((h) => (h.name || '?') + '=' + h.trigger).join(' / '));
      return;
    }
  } catch { /* ignore */ }
  // 兜底：主进程未重启（/model2/hotkeys.json 404）时，按模型名直接读 vtube.json
  try {
    const names = [];
    if (modelBName) names.push(modelBName + '.vtube.json');
    for (const f of names) {
      const r = await fetch('/model2/' + encodeURIComponent(f), { cache: 'no-store' });
      if (modelB !== bAt) return;
      if (!r.ok) continue;
      const j = await r.json();
      if (modelB !== bAt) return;
      const hs = j && Array.isArray(j.Hotkeys) ? j.Hotkeys : [];
      vtsHotkeysB = hs.map(vtsHotkeyInfo);
      if (vtsHotkeysB.length) console.log('[vtsB] 键盘热键(直读 vtube)', vtsHotkeysB.map((h) => (h.name || '?') + '=' + h.trigger).join(' / '));
      break;
    }
  } catch { /* ignore */ }
}
/** B 呼吸单一所有者：停用库自带呼吸（否则会经物理驱动物理摆动且与自定义周期不同步），只保留 applyBBreathFinal */
function configureBBreath(m) {
  try {
    const im = m && m.internalModel;
    if (!im) return;
    im.breath = null;
    console.log('[multi] B 呼吸: 停用库呼吸，仅保留自定义 ParamBreath/BodyAngleY');
  } catch { /* ignore */ }
}
/** 停用 B 的库自带 EyeBlink：只在 core.update 最终写入点由 applyBBlinkFinal 驱动，避免覆盖/抽动/双重眨眼 */
function configureBEyeBlink(m) {
  try {
    const im = m && m.internalModel;
    if (im && im.eyeBlink) im.eyeBlink = null;
  } catch { /* ignore */ }
}
/** B 的自定义眨眼：在 core.update 最终写入（库 EyeBlink 已停用），保留 bExprEyeL/R 相乘 */
function applyBBlinkFinal(core2) {
  if (!core2) return;
  try {
    const li = coreHasParam(core2, 'ParamEyeLOpen') ? core2.getParameterIndex('ParamEyeLOpen') : -1;
    const ri = coreHasParam(core2, 'ParamEyeROpen') ? core2.getParameterIndex('ParamEyeROpen') : -1;
    if (li < 0 && ri < 0) return;
    const now = performance.now();
    let open = 1;
    if (bBlinkStart >= 0) {
      const t = now - bBlinkStart;
      if (t < 120) open = 1 - t / 120;
      else if (t < 220) open = 0;
      else open = Math.min(1, (t - 220) / 160);
      if (t >= 380) { bBlinkStart = -1; open = 1; bBlinkNext = now + 2000 + Math.random() * 3500; }
    } else if (now >= bBlinkNext) {
      bBlinkStart = now;
    }
    if (li >= 0) core2.setParameterValueByIndex(li, Math.max(0, Math.min(1.5, bExprEyeL)) * open, 1);
    if (ri >= 0) core2.setParameterValueByIndex(ri, Math.max(0, Math.min(1.5, bExprEyeR)) * open, 1);
  } catch { /* ignore */ }
}
/** B 的胸口呼吸：在 core.update 之前写 ParamBreath + 极小身体上下（同 A 的呼吸写法），不写头/身体左右角度、不进入下一帧物理 */
function applyBBreathFinal(core2) {
  if (!core2) return;
  try {
    const br = Math.sin(bBreath);
    const bi = coreHasParam(core2, 'ParamBreath') ? core2.getParameterIndex('ParamBreath') : -1;
    if (bi >= 0) core2.setParameterValueByIndex(bi, 0.5 + br * B_BREATH_AMP, 1);
    // 和 A 一样补极小的身体上下浮动（有些模型 ParamBreath 不直接驱动胸口网格，靠这个才有可见呼吸）
    for (const id of ['ParamBodyAngleY', 'BodyAngleY']) {
      if (!coreHasParam(core2, id)) continue;
      const i = core2.getParameterIndex(id);
      if (i < 0) continue;
      const v = core2.getParameterValueByIndex(i) + br * B_BREATH_BODY_Y;
      core2.setParameterValueByIndex(i, Math.max(-45, Math.min(45, v)), 1);
      break;
    }
  } catch { /* ignore */ }
}
/** 给 B 安装最终写入钩子：胸口呼吸/身体上下 + 自定义眨眼（库呼吸/库 EyeBlink 均已停用） */
function installBBreathHook(m) {
  try {
    const core2 = m && m.internalModel && m.internalModel.coreModel;
    if (!core2 || typeof core2.update !== 'function' || core2.__bBreathPatched) return;
    core2.__bBreathPatched = true;
    const origUpdate = core2.update.bind(core2);
    core2.update = function () {
      try { applyBBreathFinal(core2); } catch { /* ignore */ }
      try { applyBBlinkFinal(core2); } catch { /* ignore */ }
      return origUpdate();
    };
  } catch { /* ignore */ }
}
/** B 的最终写入：在 B 的 core.update 里（Idle motion/物理之后、变形计算之前）写语境视线，避免被 motion 每帧重置 */
function applyBGazeFinal(core2) {
  if (!core2) return;
  try {
    const nowL = performance.now();
    const looking = !!(multiLook && nowL < multiLook.until && multiMode);
    const d = (multiPosB >= multiPosA) ? 1 : -1;
    const bTarget = looking ? (-d * 0.65) : 0;
    bGazeX += (bTarget - bGazeX) * 0.12;
    if (looking || Math.abs(bGazeX) > 0.002) {
      const idxAx = coreHasParam(core2, 'ParamAngleX') ? core2.getParameterIndex('ParamAngleX') : -1;
      const idxAz = coreHasParam(core2, 'ParamAngleZ') ? core2.getParameterIndex('ParamAngleZ') : -1;
      const idxEx = coreHasParam(core2, 'ParamEyeBallX') ? core2.getParameterIndex('ParamEyeBallX') : -1;
      const idxBx = coreHasParam(core2, 'ParamBodyAngleX') ? core2.getParameterIndex('ParamBodyAngleX') : -1;
      if (idxAx >= 0) { try { core2.setParameterValueByIndex(idxAx, bGazeX * 45, 1); } catch { /* ignore */ } }
      if (idxAz >= 0) { try { core2.setParameterValueByIndex(idxAz, -bGazeX * 6, 1); } catch { /* ignore */ } }
      if (idxEx >= 0) { try { core2.setParameterValueByIndex(idxEx, bGazeX * 0.9, 1); } catch { /* ignore */ } }
      if (idxBx >= 0) { try { core2.setParameterValueByIndex(idxBx, bGazeX * 10, 1); } catch { /* ignore */ } }
    } else {
      bGazeX = 0;
    }
  } catch { /* ignore */ }
}
function installBCoreUpdateHook(m) {
  try {
    const core2 = m && m.internalModel && m.internalModel.coreModel;
    if (!core2 || core2.__bFinalPatched) return;
    if (typeof core2.loadParameters !== 'function' && typeof core2.update !== 'function') return;
    core2.__bFinalPatched = true;
    // pixi-live2d-display 的 Cubism4InternalModel.update 顺序是：motion/physics → core.update() → core.loadParameters() → 渲染。
    // 只写 core.update 之后会被紧跟的 loadParameters() 把参数回滚成 0（表现为 B 只动眼珠、脖子/身体不动）；
    // 因此优先挂在 loadParameters() 之后写，loadParameters 不存在时才退回 core.update 之后。
    if (typeof core2.loadParameters === 'function') {
      const origBLoadParameters = core2.loadParameters.bind(core2);
      core2.loadParameters = function () {
        const ret = origBLoadParameters();
        try { applyBGazeFinal(core2); } catch { /* ignore */ }
        return ret;
      };
    } else {
      const origBCoreUpdate = core2.update.bind(core2);
      core2.update = function () {
        const ret = origBCoreUpdate();
        try { applyBGazeFinal(core2); } catch { /* ignore */ }
        return ret;
      };
    }
  } catch { /* ignore */ }
}
async function multiShow(on) {
  if (on) {
    const b = await multiLoadB();
    multiMode = true;
    try {
      // 进入多人剧场：鼠标视线追踪立即清零（用户滑杆值不改；退出后自动恢复追踪）
      gazeTarget.x = 0; gazeTarget.y = 0; gaze.x = 0; gaze.y = 0;
      tiltTarget = 0; tiltHoldUntil = 0;
    } catch { /* ignore */ }
    if (b) b.visible = true;
    layout();
    layoutB();
  } else {
    multiMode = false;
    if (modelB) modelB.visible = false;
    layout();
  }
  return { mode: multiMode, hasB: !!modelB };
}
function multiSetPos(which, pos) {
  const p = Math.max(0.1, Math.min(0.9, Number(pos) || 0.5));
  if (which === 'A') multiPosA = p; else multiPosB = p;
  saveMultiPos();
  layout();
  layoutB();
  return { multiPosA, multiPosB };
}

// ---------------- 模型 ----------------
async function loadModel() {
  // 先把上次的界面设置读回来（缩放/取景/滑杆都在 layout 之前生效，避免闪一下默认值）
  try { await uiReady; } catch { /* 读不到就用默认值 */ }
  hudSticky('加载模型中…');
  // 多模型防坑：Live2D Cubism Core 的 WASM 内存在加载第二个模型时会扩容，
  // 扩容后先创建的模型缓存的顶点视图会指向旧堆 → 第一个模型网格冻结（表现为"卡死"），
  // 第二个模型正常。有第二模型时用 Core 官方 API 预先固定内存池，避免中途扩容。
  try {
    const r2 = await fetch('/model2/pet.model3.json', { cache: 'no-store' }).catch(() => null);
    if (r2 && r2.ok && window.Live2DCubismCore && Live2DCubismCore.Memory &&
        typeof Live2DCubismCore.Memory.initializeAmountOfMemory === 'function') {
      Live2DCubismCore.Memory.initializeAmountOfMemory(192 * 1024 * 1024);
      console.log('[core] 已预分配 WASM 内存 192MB（双模型防扩容）');
    }
  } catch { /* 没有第二模型/接口不可用就不管 */ }
  model = await PIXI.live2d.Live2DModel.from('/model/pet.model3.json', {
    autoInteract: false,
    autoUpdate: true,
  });
  app.stage.addChild(model);
  // 接管更新：库默认用 Ticker.shared 自动 update；改由 app.ticker 按倍速调用，
  // 这样抬手/放下手这类动作可以放慢（倍速 0.55 约等于慢一倍）。
  try {
    PIXI.Ticker.shared.remove(model.update, model);
    model.autoUpdate = false;
  } catch { /* ignore */ }
  // 表情参数表缓存里存的是"这个模型"的参数索引；换了模型必须清掉
  exprCache.clear();
  // 旧模型的姿势保持（poseHold 存的是参数索引，换模型会错位）/ 过渡 / override 也一并清掉
  try { clearPose(); } catch { /* ignore */ }
  try { endPoseOverride(); } catch { /* ignore */ }
  try { poseTween = null; } catch { /* ignore */ }
  originalHeight = model.height;
  contentBBox = null;
  layout();
  measureContent();   // 异步实测真实内容范围（两帧后按内容校正布局，防脚被窗口切）

  // VTS 键盘热键（小键盘/数字键 → 表情开关，例如"小键盘1去水印"）
  vtsHotkeys = [];
  vtsApplied.clear();
  fetch('/model/hotkeys.json', { cache: 'no-store' }).then((r) => (r.ok ? r.json() : null)).then((j) => {
    vtsHotkeys = ((j && Array.isArray(j.hotkeys)) ? j.hotkeys : []).map(vtsHotkeyInfo);
    if (vtsHotkeys.length) console.log('[vts] 键盘热键', vtsHotkeys.map((h) => (h.name || '?') + '=' + h.trigger).join(' / '));
  }).catch(() => { /* 没有热键就忽略 */ });

  // Cubism 蒙版缓冲默认 256×256，撑几百像素的人物时裁剪边缘会被放大成马赛克。
  // 提到 2048（8 倍精度），尾巴这种「被裙子遮住、靠蒙版决定可见边」的部件才光滑。
  try {
    const rd = model.internalModel.renderer;
    if (rd && typeof rd.setClippingMaskBufferSize === 'function') {
      rd.setClippingMaskBufferSize(2048);
      console.log('[mask] set to', rd.getClippingMaskBufferSize ? rd.getClippingMaskBufferSize() : 2048);
    }
  } catch (e) { console.warn('mask size 设置失败', e); }

  const core = model.internalModel.coreModel;
  // 统一眨眼所有者：停用库自带 EyeBlink，只保留自定义 applyBlink（在 core.update 最终写入）。
  // 库 EyeBlink 会在 motion 未播放时独立眨一次，和自定义眨眼节拍叠加；且有些模型（如艾莲）
  // 把 Param13/14 一起放进 EyeBlink，眨眼会带动物理抽动。自定义眨眼只写 ParamEyeLOpen/ROpen。
  try { model.internalModel.eyeBlink = null; } catch { /* ignore */ }
  // ID ∈ 参数表才算存在：getParameterIndex 对不存在 ID 返回越界幽灵索引（写它静默无效）
  mouthIndex = (typeof core.getParameterIndex === 'function' && coreHasParam(core, 'ParamMouthOpenY')) ? core.getParameterIndex('ParamMouthOpenY') : -1;

  // 多余「鼻子」部件（Part46）会渲染成黑方块，每帧压成透明
  // ⚠ 这是大肥鱼专属补丁：其他模型可能有同名部件（薇薇安的 Part46 就是一条腿）→ 只在 dafeiyu 下生效；
  //   其他模型要用 profile.json 的 hideParts 显式指定
  const im = model.internalModel;
  const origUpdate = im.update.bind(im);

  // —— 物理输入回灌（对照手机端 PetFinalApply.FeedPhysicsInputs）——
  // 大肥鱼这类 VTube Studio 模型的 physics3 用"原始输入" AngleX/Y/Z、PositionX/Z 驱动发丝/裙摆/尾巴/耳朵等刚体；
  // 只写最终输出 ParamAngle*/ParamBodyAngle* 时 raw 恒为 0（且物理刚体 1~3 会再用 raw=0 把输出写回 0）→ 物理整层冻结。
  // 做法：每帧物理计算前，把上一帧"最终渲染用的 ParamAngle* / ParamBodyAngle*"回灌给 raw 输入（缺失/没被物理用到的跳过）。
  // 注意：库每帧末尾会 loadParameters() 回滚参数，所以只能在 core.update 里抓当帧最终值，下一帧开头回灌。
  const physFeed = (() => {
    const cfg = { active: false, raw: {}, state: {}, warn: 0 };
    try {
      const ids = core._parameterIds || [];
      const nameOf = (i) => { try { return ids[i] && ids[i].getString ? ids[i].getString() : String(ids[i]); } catch { return ''; } };
      const idx = {};
      for (let i = 0; i < ids.length; i++) idx[nameOf(i)] = i;
      const rig = im.physics && im.physics._physicsRig;
      const used = new Set();
      for (const inp of (rig && rig.inputs) || []) { const sid = inp && inp.source && inp.source.id; if (sid) used.add(sid); }
      const pairs = [['AngleX', 'ParamAngleX'], ['AngleY', 'ParamAngleY'], ['AngleZ', 'ParamAngleZ'], ['PositionX', 'ParamBodyAngleX'], ['PositionZ', 'ParamBodyAngleZ']];
      for (const [rawName, srcName] of pairs) {
        const ri = idx[rawName], si = idx[srcName];
        if (ri == null || si == null || !used.has(rawName)) continue;
        let def = 0;
        try { const d = core.getParameterValueByIndex(ri); if (Number.isFinite(d)) def = d; } catch { /* ignore */ }
        cfg.raw[rawName] = { ri, si, def };
      }
      cfg.active = Object.keys(cfg.raw).length > 0;
      if (cfg.active) console.log('[physics] raw feed:', Object.keys(cfg.raw).join(', '));
    } catch { /* ignore */ }
    return cfg;
  })();
  try { model.__physFeed = physFeed; } catch { /* ignore */ }
  // 每帧开头（物理计算之前、updateFocus 之前）把上一帧最终角度写进 raw 输入；NaN/Inf 回退默认值/0（R41 教训）
  const feedPhysicsInputs = () => {
    if (!physFeed.active) return;
    try {
      for (const name of Object.keys(physFeed.raw)) {
        if (!(name in physFeed.state)) continue;
        const p = physFeed.raw[name];
        let val = physFeed.state[name];
        if (!Number.isFinite(val)) {
          val = Number.isFinite(p.def) ? p.def : 0;
          physFeed.warn = (physFeed.warn || 0) + 1;
        }
        core.setParameterValueByIndex(p.ri, val, 1);
      }
    } catch { /* ignore */ }
  };

  // —— 头部角度的最终写入点 ——
  // 物理(physics.evaluate)、呼吸(updateNaturalMovements)都在 updateFocus 之后跑，
  // 会把 ParamAngleX/Y 覆盖掉。所以挂到 coreModel.update() 上：
  // 这是算变形前的最后一步，物理已经跑完，写进去一定生效。
  const IDX_AX = (() => { try { return core.getParameterIndex('ParamAngleX'); } catch { return -1; } })();
  const IDX_AY = (() => { try { return core.getParameterIndex('ParamAngleY'); } catch { return -1; } })();
  const IDX_AZ = (() => { try { return core.getParameterIndex('ParamAngleZ'); } catch { return -1; } })();
  const IDX_BAX = (() => { try { return core.getParameterIndex('ParamBodyAngleX'); } catch { return -1; } })();
  const IDX_BAY = (() => { try { return core.getParameterIndex('ParamBodyAngleY'); } catch { return -1; } })();
  if (typeof core.update === 'function' && !core.__anglePatched) {
    core.__anglePatched = true;
    const origCoreUpdate = core.update.bind(core);
    core.update = function () {
      try {
        lastGazeAx = gaze.x * 50 * headGain;
        lastGazeAy = -gaze.y * 24 * headGain;
        lastGazeAz = gaze.x * -8 * headGain + tiltBias;
        if (IDX_AX >= 0) core.setParameterValueByIndex(IDX_AX, lastGazeAx, 1);
        // 上下收窄到 18°：太大时脖子网格会崩，看起来就"不自然"
        if (IDX_AY >= 0) core.setParameterValueByIndex(IDX_AY, lastGazeAy, 1);
        // 侧倾只跟左右有关，去掉 gaze.x*gaze.y 的斜向交叉项（那样往斜下走会又转又歪）
        if (IDX_AZ >= 0) core.setParameterValueByIndex(IDX_AZ, lastGazeAz, 1);
        // 身体轻微跟随，避免"只有头在动"的僵硬感
        if (IDX_BAX >= 0) core.setParameterValueByIndex(IDX_BAX, gaze.x * 13 * headGain, 1);
        // 肩膀/胸腔也要跟着上下走，否则斜向看时只有头在动，很僵
        if (IDX_BAY >= 0) core.setParameterValueByIndex(IDX_BAY, -gaze.y * 9 * headGain, 1);
        applyPose(core); // 过渡动作结束后冻结的姿势
        // ---- 最后一刻再写笑容/眨眼 ----
        // 「脱捕」这个动作本身就会驱动 ParamEyeLOpen/ParamEyeROpen 和 ParamMouthForm，
        // 而动作、库自带眨眼都在 coreModel.update() 之前跑 → 只写一次就会被盖掉，
        // 表现就是笑起来"有时自然、有时闪一下"。这里是唯一"最后说话"的位置（同坑 8）。
        // 动作也会驱动 key3/key8/Movement1 这些表情参数（探测过：脱捕、狗尾草、竖手指都有重叠）
        // 所以表情也在最后一刻再写一遍，否则手动选的表情会被动作盖掉一部分
        applyActiveExpression(core);
        applySmile(core);
        applyBlink(core);
        applyInteractionOverlay(core);
        // 物理输入回灌：抓当帧最终角度（含 gaze/pose/表情/互动/睡眠等所有覆盖之后；帧末会被 loadParameters 回滚）
        if (physFeed.active) {
          try {
            for (const name of Object.keys(physFeed.raw)) {
              const p = physFeed.raw[name];
              const v = core.getParameterValueByIndex(p.si);
              physFeed.state[name] = Number.isFinite(v) ? v : NaN;
            }
          } catch { /* ignore */ }
        }
        try {
          lastFrameEyes = {
            L: core.getParameterValueByIndex(core.getParameterIndex('ParamEyeLOpen')),
            R: core.getParameterValueByIndex(core.getParameterIndex('ParamEyeROpen')),
            smile: core.getParameterValueByIndex(core.getParameterIndex('EyeSmile')),
            ax: core.getParameterValueByIndex(core.getParameterIndex('ParamAngleX')),
            az: core.getParameterValueByIndex(core.getParameterIndex('ParamAngleZ')),
            ay: core.getParameterValueByIndex(core.getParameterIndex('ParamAngleY')),
            bodyY: core.getParameterValueByIndex(core.getParameterIndex('ParamBodyAngleY')),
            shoulderY: core.getParameterValueByIndex(core.getParameterIndex('ShoulderY')),
            tongue: core.getParameterValueByIndex(core.getParameterIndex('TongueOut')),
            sway: +(Math.sin(swayPhase) * 9).toFixed(2),
            bodyX: +(core.getParameterValueByIndex(core.getParameterIndex('ParamBodyAngleX')) || 0).toFixed(2),
            bodyZ: +(core.getParameterValueByIndex(core.getParameterIndex('ParamBodyAngleZ')) || 0).toFixed(2),
            breath: +(core.getParameterValueByIndex(core.getParameterIndex('ParamBreath')) || 0).toFixed(2),
            shoulderY2: +(core.getParameterValueByIndex(core.getParameterIndex('ShoulderY')) || 0).toFixed(2),
            swayOn: swayEnabled,
            swayPhase: +swayPhase.toFixed(2),
            jaw: core.getParameterValueByIndex(core.getParameterIndex('JawOpen')),
            teeth: core.getParameterValueByIndex(core.getParameterIndex('key9')),
            mouthOpen: core.getParameterValueByIndex(core.getParameterIndex('ParamMouthOpenY')),
            lArm: core.getParameterValueByIndex(core.getParameterIndex('LArm')),
            rArm: core.getParameterValueByIndex(core.getParameterIndex('RArm')),
          };
        } catch { /* ignore */ }
        if (!im.__lastDiag2 || performance.now() - im.__lastDiag2 > 8000) {
          im.__lastDiag2 = performance.now();
          const v = IDX_AX >= 0 ? core.getParameterValueByIndex(IDX_AX) : NaN;
          console.log('[final] angleX=' + (isNaN(v) ? 'n/a' : v.toFixed(1)) + ' gazeX=' + gaze.x.toFixed(3) +
            ' | framing=' + framing + ' zoom=' + zoom.toFixed(2) +
            ' scale=' + (model.scale.x || 0).toFixed(3) + ' pos=' + Math.round(model.x) + ',' + Math.round(model.y) +
            ' multi=' + (multiMode ? 'on' : 'off') + '/' + multiSel +
            ' sleep=' + sleepStage + ' sway=' + (swayEnabled ? 1 : 0) +
            ' pTween=' + (poseTween ? 1 : 0) + ' slow=' + (performance.now() < slowUntil ? slowVal : 0));
        }
      } catch (e) { noteFrameErr('core.update', e); }
      return origCoreUpdate();
    };
  }

  // 头部跟随：库的 updateFocus 只把 focusController 的值加上去，
  // 但 ParamAngleX/Y 在 update 内部会被动作覆盖，所以在这里挂钩子，
  // 在 updateFocus 之后用 set（而不是 add）写入我们自己的角度，保证不累加。
  const idxAngleX = (() => { try { return core.getParameterIndex('ParamAngleX'); } catch { return -1; } })();
  const idxAngleY = (() => { try { return core.getParameterIndex('ParamAngleY'); } catch { return -1; } })();
  const idxAngleZ = (() => { try { return core.getParameterIndex('ParamAngleZ'); } catch { return -1; } })();
  const origFocusFn = typeof im.updateFocus === 'function' ? im.updateFocus.bind(im) : null;
  if (origFocusFn) {
    im.updateFocus = function () {
      try { origFocusFn(); } catch { /* ignore */ }
      try {
        if (idxAngleX >= 0) core.setParameterValueByIndex(idxAngleX, gaze.x * 46, 1);
        // 诊断：每秒打一次，确认 gaze 是否真的非 0、参数是否真的写进去了
        if (!im.__lastDiag || performance.now() - im.__lastDiag > 8000) {
          im.__lastDiag = performance.now();
          const rb = idxAngleX >= 0 ? core.getParameterValueByIndex(idxAngleX) : NaN;
          console.log('[gaze] x=' + gaze.x.toFixed(3) + ' y=' + gaze.y.toFixed(3) +
                      ' target=' + (gaze.x * 46).toFixed(1) + ' readback=' + (isNaN(rb) ? 'n/a' : rb.toFixed(1)));
        }
        if (idxAngleY >= 0) core.setParameterValueByIndex(idxAngleY, -gaze.y * 30, 1);
        if (idxAngleZ >= 0) core.setParameterValueByIndex(idxAngleZ, gaze.x * gaze.y * -20, 1);
      } catch { /* ignore */ }
    };
  }
  im.update = function (dt, now) {
    // 物理计算前回灌 raw 输入（对齐手机端：feed 在 physics 之前，最终写入在 physics 之后）
    feedPhysicsInputs();
    if (hidePartsEnabled) {
      for (const id of HIDDEN_PARTS) {
        try { core.setPartOpacityById(id, 0); } catch { /* 没有就算了 */ }
      }
    }
    if (personaHideParts && personaHideParts.length) {
      for (const id of personaHideParts) {
        try { core.setPartOpacityById(id, 0); } catch { /* ignore */ }
      }
    }
    // 库对自定义参数（key1..key13 / Clothes* / LeanInput…）的表情应用是坏的，
    // 这里在 model.update() 之前把参数写进去，渲染时才会生效。
    applyActiveExpression(core);
    // 眨眼统一由 core.update 最终写入口负责（唯一所有者；这里不再重复调用，避免两套节拍/两处修改）
    applySmile(core);
    return origUpdate(dt, now);
  };

  setupBlink(core);

  // 过渡动作（比如"默认手切举手"）播完后会被淡出、参数回默认，手就放下了。
  // 在这个时刻把动作改动过的参数冻结住，姿势才能保持。
  im.on('motionFinish', () => {
    if (manualMotion && manualMotion !== 'Idle') capturePose(core);
  });

  // 4K 贴图缩小显示时的锯齿，靠渲染分辨率超采样（见 application resolution: 2）解决；
  // 贴图本身 PIXI 默认 mipmap=POW2，已经是线性多级采样了。
  // 但尾巴没有裁剪蒙版（masks=0），轮廓完全由贴图 alpha 决定，
  // 所以额外显式打开 mipmap，保证缩小时走多级采样。
  try {
    for (const key of Object.keys(PIXI.utils.TextureCache)) {
      const bt = PIXI.utils.TextureCache[key].baseTexture;
      if (!bt) continue;
      if (bt.mipmap !== PIXI.MIPMAP_MODES.ON) {
        bt.mipmap = PIXI.MIPMAP_MODES.ON;
        bt.update();
      }
    }
  } catch { /* ignore */ }

  // 渲染库的「乘法混合」层（模型里的阴影/投影，84 个）在本机被算成接近全黑，
  // 典型症状：开「前倾」时脖子/锁骨整片发灰发黑。
  // 这里把乘法层的绘制透明度压成 0（等于取消这层阴影），实测观感更接近原画。
  if (typeof core.getDrawableOpacity === 'function') {
    const origOpacity = core.getDrawableOpacity.bind(core);
    core.getDrawableOpacity = function (i) {
      try {
        if (multiplyShadowFix && core.getDrawableBlendMode(i) === 2) {
          // 2 = Multiplicative；按模式决定保留多少
          if (multiplyShadowMode === 'off') return 0;
          if (multiplyShadowMode === 'masked') {
            const mc = core.getDrawableMaskCounts ? core.getDrawableMaskCounts()[i] : 0;
            if (!mc) return 0;
          }
          return origOpacity(i) * multiplyShadowOpacity;
        }
      } catch { /* ignore */ }
      return origOpacity(i);
    };
  }

  // P4/P3-2 顺序：先拿 modelKey 与 profile.json（别名/词表映射/台词），再扫描与建面板
  await fetchModelFileName();
  const mKey = modelFileName || 'default';
  tuneKey = 'pet.tune.v2.' + mKey;
  UIStore.setModelKey(mKey);
  await UIStore.loadModelProfile(mKey);
  loadTuneForModel();
  await loadPersonaProfile();            // aliases/exprMap/motionMap/lines 必须在 scan/ovInit 之前就位
  await loadLlmConfig();                 // 聊天 API 配置（A1）
  chatCfgLoad();                         // 聊天：模型级旧配置（多人 A/窗口高度兼容）
  chatSessionsInit();                    // 聊天：会话列表 + 当前会话历史（旧 chat.hist 自动迁成 legacy 会话）
  chatSessCfgLoad();                     // 聊天：当前会话自己的设置
  const freshScan = scanModel();
  modelProfile = detectProfile(freshScan);
  hidePartsEnabled = modelProfile.id === 'dafeiyu';   // Part46 鼻子补丁只对大肥鱼生效（薇薇安 Part46 是腿）
  lastScan = freshScan;
  uiMode = resolveUiMode();
  // 别名可能晚于首帧到达（ovInit 首帧已跑过）→ 重跑一次 OV 索引解析（幂等）
  try { if (model && model.internalModel) { OV.ready = false; ovInit(model.internalModel.coreModel); } } catch { /* ignore */ }
  buildPanel();
  UIStore.applyPanelState();   // 恢复上次折叠起来的组 / 面板缩放
  // 折叠组现在改为「点卡片 → 弹出子卡片」，主面板内始终收起（把旧存档里"展开"的组也收回，避免首屏被撑长）
  panelEl.querySelectorAll('.group.collapsible').forEach((g) => g.classList.add('collapsed'));
  sendAssets();
  // 等模型真正渲染上屏后再收起"加载模型中…"（换皮套 / 首次加载较慢时提示不提前消失）
  await waitModelShown();
  log(modelProfile.id === 'dafeiyu' ? '已加载 大肥鱼' : '已加载模型（' + (uiMode === 'generic' ? '通用模式' : 'legacy') + '）');
  lastPointerMove = performance.now();
  scheduleIdleAction();
  scheduleChatter();
  renderStatus();

  // 速记框按钮
  const nSave = document.getElementById('noteSave');
  const nCancel = document.getElementById('noteCancel');
  const btnHelp = document.getElementById('btnHelp');
  if (btnHelp) btnHelp.addEventListener('click', () => { setPanel(false); openHelp(); });
  const hClose = document.getElementById('helpClose');
  if (hClose) hClose.addEventListener('click', closeHelp);
  const cClose = document.getElementById('cleanClose');
  if (cClose) cClose.addEventListener('click', closeClean);
  const cScan = document.getElementById('cleanScan');
  const cRun = document.getElementById('cleanRun');
  if (cleanList) {
    cleanList.addEventListener('click', (ev) => {
      const b = ev.target.closest('button[data-open]');
      if (!b) return;
      const it = cleanItems[Number(b.dataset.open)];
      if (it && it.path) {
        if (window.petApi && window.petApi.openPath) {
          window.petApi.openPath(it.path).then((r) => {
            if (r && r.ok === false) say('打不开这个位置：' + (r.error || '未知原因'), 3000);
          }).catch(() => {});
        } else {
          log('浏览器调试环境无法打开资源管理器：' + it.path);
        }
      }
    });
  }
  if (cScan) cScan.addEventListener('click', scanClean);
  const bScan = document.getElementById('bigScan');
  if (bScan) bScan.addEventListener('click', async () => {
    cleanList.innerHTML = '<div class="item">正在找大文件（最多 15 秒）…</div>';
    startCleanProgress('找大文件中（最多 15 秒）', true);
    try {
      const drives = [...document.querySelectorAll('input[data-drive]')].filter((c) => c.checked).map((c) => c.dataset.drive);
      const r = window.petApi && window.petApi.bigFiles ? await window.petApi.bigFiles(drives) : null;
      const files = (r && r.files) || [];
      cleanTotal.textContent = files.length ? '最大 ' + fmtSize(files[0].size) : '无';
      cleanList.innerHTML = files.map((f, i) => '<div class="item"><span class="cwrap"><span class="nm">' + fmtSize(f.size) + ' · ' + escHTML(f.path.split('\\').pop()) + '</span><span class="pth" title="' + escHTML(f.path) + '">' + f.path + '</span></span><span class="rwrap"><button class="mini" data-open="' + i + '" title="在资源管理器打开">↗</button></span></div>').join('') || '<div class="item">没找到 50MB 以上的文件</div>';
      // 让「↗」走的点击委托（button[data-open] → cleanItems[i].path）拿到的是文件路径
      cleanItems = files.map((f, i) => ({ id: 'big' + i, path: f.path, big: true }));
      endCleanProgress(files.length ? '找到 ' + files.length + ' 个（最大 ' + fmtSize(files[0].size) + '）' : '没找到 50MB 以上的文件');
    } catch {
      cleanList.innerHTML = '<div class="item">扫描失败（桌面版可用）</div>';
      endCleanProgress('扫描失败');
    }
  });
  if (cRun) cRun.addEventListener('click', runClean);
  if (nSave) nSave.addEventListener('click', saveNote);
  if (nCancel) nCancel.addEventListener('click', closeNote);
  if (noteText) {
    noteText.addEventListener('keydown', (ev) => {
      if (ev.key === 'Enter' && (ev.ctrlKey || ev.metaKey)) { ev.preventDefault(); saveNote(); }
      if (ev.key === 'Escape') closeNote();
    });
  }
  await playIdle();
  await restoreManualSelection();
}

/** 启动时恢复上次手动选的表情/动作（自动模式下不恢复，避免"关不掉"） */
async function restoreManualSelection() {
  if (autoMode || !model) return;
  const hadExpr = manualExprs.size > 0;
  const hadMotion = !!manualMotion;
  if (manualExprs.size) {
    for (const n of [...manualExprs]) await ensureExprLoaded(n);
    syncSwitches();
  }
  if (manualMotion) {
    try {
      if (motionNames().indexOf(manualMotion) < 0) manualMotion = null;
      else setMotion(manualMotion);
    } catch { /* ignore */ }
  }
  if (hadExpr || hadMotion) log('已恢复上次的表情/动作');
}

function expressionNames() {
  const list = (model && model.internalModel.settings.expressions) || [];
  // 诚实列表：0 表情的模型返回 []（面板显示「无表情文件」空态），不再伪造假表情
  return list.map((e) => e.Name);
}

function motionNames() {
  const motions = (model && model.internalModel.settings.motions) || {};
  // 诚实列表：0 动作的模型返回 []（面板显示「无动作文件」），不再伪造 Idle
  return Object.keys(motions);
}

async function playIdle() {
  if (!model) return;
  try { await model.motion('Idle'); } catch { /* ignore */ }
}

// ---------------- 眨眼 ----------------
// 库自带的眨眼被 Idle 动作每帧覆盖，所以自己做：闭眼 → 保持 → 睁眼带过冲，
// 同时给眼珠一个回弹（游戏动画里叫 Squash & Stretch / 瞳孔回弹）。
let eyeIdxL = -1;
let eyeIdxR = -1;
let eyeBallIdx = -1;
let blinkCountdown = 1800;
let blinkStartAt = -1;
let blinkBounceY = 0; // 眨眼时的眼珠回弹偏移（不累加，直接并入 focus）

function setupBlink(core) {
  const idx = (id) => (coreHasParam(core, id) && typeof core.getParameterIndex === 'function') ? core.getParameterIndex(id) : -1;
  eyeIdxL = idx('ParamEyeLOpen');
  eyeIdxR = idx('ParamEyeROpen');
  eyeBallIdx = idx('ParamEyeBallY');
}

/** 笑眼时眼睛本来就眯着 → 眨眼的"睁眼基线"要跟着降，否则每次眨完都会弹回全睁 */
function smileEyeBase() {
  if (!smileOn) return 1;
  return Math.max(0.25, 1 - 0.45 * Math.max(0, smileValue.eyes));
}

let lastBlinkTick = 0;
function applyBlink(core) {
  if (eyeIdxL < 0 || eyeIdxR < 0) return false;
  const now = performance.now();
  // 每帧只在 core.update 最终写入点调用一次
  const dt = Math.min(120, lastBlinkTick ? now - lastBlinkTick : 16);
  lastBlinkTick = now;
  const base = smileEyeBase();
  if (blinkStartAt < 0) {
    blinkCountdown -= dt;
    if (blinkCountdown > 0) {
      // 不眨眼时也要维持基线：笑眼眯着，就一直写这个眯度（以前什么都不写 → 全睁）
      if (base < 0.995) {
        try {
          core.setParameterValueByIndex(eyeIdxL, base, 1);
          core.setParameterValueByIndex(eyeIdxR, base, 1);
        } catch { /* ignore */ }
      }
      return false;
    }
    blinkStartAt = now;
    blinkCountdown = 2000 + Math.random() * 4000;
  }
  const t = now - blinkStartAt;
  let v = 1;
  let bounce = 0;
  if (t < 80) {
    v = 1 - t / 80;                       // 闭
  } else if (t < 140) {
    v = 0;                                // 合
  } else if (t < 320) {
    const k = (t - 140) / 180;            // 睁（带过冲）
    v = Math.min(1, k * (1 + 0.18 * Math.sin(k * Math.PI)));
    bounce = Math.sin(k * Math.PI) * 0.35;
  } else {
    blinkStartAt = -1;
    v = 1;
  }
  try {
    // 眨眼形状 × 笑眼基线：笑的时候从"眯"开始闭，不会先弹到全睁
    const vv = Math.max(0, Math.min(1, v * base));
    core.setParameterValueByIndex(eyeIdxL, vv, 1);
    core.setParameterValueByIndex(eyeIdxR, vv, 1);
    blinkBounceY = bounce; // 只记录，由 focus 一起写入，避免 add 累加导致视线越眨越飘
  } catch { /* ignore */ }
  return true;
}

/** 说话时长 ≈ 可见字符数 / 口型频率（平均一个字符一次开合），标点/省略号不算 */
/** 固定说话时长 UI：未勾选时秒数滑杆变暗并禁用 */
function syncTalkFixedUi() {
  try {
    if (!panelEl) return;
    // 注意：设置内容可能被搬进右侧弹出子卡片（#panelSub），必须两处都找
    const r = pQuery('#talkFixedRange');
    const v = pQuery('#talkFixedVal');
    const sec = Math.max(0.5, Math.min(5, Number(talkFixedSec) || 1.5));
    if (v) v.textContent = sec.toFixed(1) + ' 秒';
    if (r) {
      r.disabled = !talkFixedOn;
      r.value = String(Math.round(sec * 10));
      r.style.setProperty('--v', Math.round((sec - 0.5) / 4.5 * 100) + '%');
    }
  } catch { /* ignore */ }
}
function talkMsForText(text) {
  if (talkFixedOn) return Math.round(Math.max(0.5, Math.min(5, Number(talkFixedSec) || 1.5)) * 1000);
  const t = String(text || '').replace(/[\s…⋯.。,，、！!？?~～—\-–·「」『』“”‘’（）()\[\]【】:：;；]/g, '');
  const n = Math.max(1, Array.from(t).length);
  // 自动时长固定 4.5 字/秒，与「说话口型」的开合频率拆开（口型只控嘴巴张合快慢）
  const ms = (n / 4.5) * 1000;
  return Math.max(600, Math.min(8000, ms));
}

// ---------------- 动作姿势保持 ----------------
// 「举手」「竖食指」这类是"切换过渡"动画，播完会被淡出、参数回默认，手就放下了。
// 所以在动作结束时把"被改动过的参数"冻结住，每帧写回，姿势才能保持。
function snapshotParams(core) {
  try { return new Float32Array(core._parameterValues); } catch { return null; }
}

function capturePose(core) {
  if (!poseBaseline) return;
  const cur = core._parameterValues;
  const ids = core._parameterIds || [];
  // 只保持"当前这一个动作"的姿势（不跨动作合并）：避免旧动作 hold 的参数把新动作同参数盖住/抖动
  const held = new Map();
  for (let i = 0; i < cur.length; i++) {
    if (Math.abs(cur[i] - poseBaseline[i]) < 0.02) continue;
    let id = '';
    try { id = ids[i] && ids[i].getString ? ids[i].getString() : String(ids[i]); } catch { /* ignore */ }
    // 眼睛/嘴/头身角度/呼吸交给眨眼和视线系统，别冻结
    if (/^ParamEye|^ParamMouth|^ParamAngle|^ParamBody|Breath/.test(id)) continue;
    held.set(i, cur[i]);
  }
  poseHold = held.size ? held : null;
  console.log('[pose] captured ' + (poseHold ? poseHold.size : 0) + ' params');
}

function clearPose() {
  poseHold = null;
  poseBaseline = null;
}

function applyPose(core) {
  if (!poseHold) return;
  for (const [i, v] of poseHold) {
    try { core.setParameterValueByIndex(i, v, 1); } catch { /* ignore */ }
  }
}

function resetExpression() {
  manualExprs.clear();
  autoExpr = null;
  clearExpressionParams();
  try { syncSwitches(); } catch { /* ignore */ }
  try { syncBWatermarkFromA(); } catch { /* ignore */ }
  if (!model) return;
  try {
    const em = model.internalModel.motionManager.expressionManager;
    if (em && typeof em.resetExpression === 'function') { em.resetExpression(); return; }
  } catch { /* fall through */ }
  try { model.expression().catch(() => {}); } catch { /* ignore */ }
}

// ---------------- 帧错误记录 ----------------
// core.update / im.update 里为了不影响渲染，异常是 catch 掉的；
// 但"吞掉"会让严重 bug 静默失效（例如 poseHold 未定义 → 笑容/眨眼/表情/rua 全部不生效）。
// 这里把被吞的异常记下来，window.pet.frameErrors() 可查，GUI 检查会断言它为空。
const frameErrs = [];
let lastFrameEyes = null;
function noteFrameErr(where, e) {
  const msg = where + ': ' + String((e && e.message) || e);
  frameErrs.push({ t: Date.now(), msg });
  if (frameErrs.length > 20) frameErrs.shift();
  if (!noteFrameErr.at || performance.now() - noteFrameErr.at > 5000) {
    noteFrameErr.at = performance.now();
    console.error('[frame] ' + msg);
  }
}

// ---------------- 表情：可叠加（只有体型 1/2 互斥） ----------------
// 过渡动作播完后要冻结姿势，这两个状态被 applyPose/capturePose 用（改多表情时误删过，见 §28）
let poseHold = null;      // 一次性过渡动作结束后冻结的参数（保持姿势）
let poseBaseline = null;  // 播放动作前的参数快照
// 这个渲染库对自定义参数（key1..key13 / Clothes1..5 / LeanInput / Movement*）
// 的表情应用是坏的：expression() 返回 true，但参数根本没写进去。
// 所以这里直接读 exp3 JSON、按 Id 找参数索引、每帧写入。
// 和以前不同：现在可以同时开多个表情 —— 同一参数上 Add 累加、Multiply 累乘、
// Overwrite 取最后一个，合成后 clamp 到参数范围。真正冲突的只有「体型1/体型2」。
const EXPR_MUTEX_GROUPS = [['体型1', '体型2']];
const exprCache = new Map();   // 表情名 -> [{id,index,value,blend}]
let manualExprs = new Set();   // 用户勾上的表情（可多个）
let autoExpr = null;           // DSH / 工具 / 待机随机 / AI〔动作〕用的那一个（不进持久化）
let autoExprResetTimer = 0;    // AI 表情自动还原定时器（重新挂同一表情时重置，避免旧定时器提前清掉新表情）
let storyExpr = '';            // 剧情节点「持续保持」的表情（解析后的本模型表情名；不进持久化）
let storyPresetVals = null;    // 剧情节点「持续保持」的表情微调预设：{ name, vals }（只写参数值，不播预设动作；不进持久化）
let storyFlashPreset = null;   // 选项/结局「闪一下」的预设：{ name, vals, until }（临时覆盖，不进持久化）
let exprBaseline = {};         // 参数 id -> 被表情改动前的原值
let lastExprIds = new Set();   // 上一帧被表情影响过的参数（撤销表情时要还原）

/** 当前要叠加的表情（自动那个排最前） */
function activeExprNames() {
  const out = [];
  if (autoExpr) out.push(autoExpr);
  if (storyExpr && out.indexOf(storyExpr) < 0) out.push(storyExpr);
  for (const n of manualExprs) if (out.indexOf(n) < 0) out.push(n);
  return out;
}

/** 载入并缓存一个表情的参数表 */
async function ensureExprLoaded(name) {
  if (!name || !model) return null;
  name = resolveExprName(name);          // P3-3：本模型没有的表情直接跳过（不发无效 404）
  if (!name) return null;
  if (exprCache.has(name)) return exprCache.get(name);
  try {
    // 按 manifest 的 File 引用定位表情文件：老模型在 Exp3/ 子目录，
    // 新模型可能散在根目录（文件名各家随意，位置以 manifest 为准）
    const list = (model.internalModel.settings && model.internalModel.settings.expressions) || [];
    const hit = list.find((e) => e && e.Name === name);
    const rel = hit && hit.File ? String(hit.File) : 'Exp3/' + encodeURIComponent(name) + '.exp3.json';
    const res = await fetch('/model/' + rel.split('/').map(encodeURIComponent).join('/'));
    if (!res.ok) throw new Error('HTTP ' + res.status);
    const json = await res.json();
    const core = model.internalModel.coreModel;
    const params = (json.Parameters || []).map((p) => {
      let index = -1;
      try { index = core.getParameterIndex(p.Id); } catch { index = -1; }
      return { id: p.Id, index, value: Number(p.Value) || 0, blend: p.Blend || 'Add' };
    });
    exprCache.set(name, params);
    return params;
  } catch (e) {
    console.warn('载入表情失败', name, e);
    return null;
  }
}

/** 把所有被表情改过的参数还原回原值 */
function restoreExprParams(core) {
  if (core) {
    for (const id of Object.keys(exprBaseline)) {
      try {
        const i = core.getParameterIndex(id);
        if (i >= 0) core.setParameterValueByIndex(i, exprBaseline[id], 1);
      } catch { /* ignore */ }
    }
  }
  exprBaseline = {};
  lastExprIds = new Set();
}

function clearExpressionParams() {
  restoreExprParams(model && model.internalModel.coreModel);
  multiplyShadowFix = true;
}

/** 每帧合成所有生效的表情（在 coreModel.update 之前调用） */
function applyActiveExpression(core) {
  const names = activeExprNames();
  // 「黑脸」靠乘法混合层变暗：只有它在场时才放行乘法层
  multiplyShadowFix = names.indexOf('黑脸') < 0;
  if (!names.length) {
    restoreExprParams(core);
    return;
  }
  const agg = new Map();   // id -> {index, add, mul, over}
  for (const name of names) {
    const params = exprCache.get(name);
    if (!params) continue;
    for (const p of params) {
      if (p.index == null || p.index < 0) continue;
      let a = agg.get(p.id);
      if (!a) { a = { index: p.index, add: 0, mul: 1, over: null }; agg.set(p.id, a); }
      if (p.blend === 'Multiply') a.mul *= p.value;
      else if (p.blend === 'Overwrite') a.over = p.value;
      else a.add += p.value;
    }
  }
  // 上一帧有、这一帧没有的参数 → 还原（取消某个表情时用）
  for (const id of lastExprIds) {
    if (agg.has(id)) continue;
    if (!(id in exprBaseline)) continue;
    try {
      const i = core.getParameterIndex(id);
      if (i >= 0) core.setParameterValueByIndex(i, exprBaseline[id], 1);
    } catch { /* ignore */ }
    delete exprBaseline[id];
  }
  lastExprIds = new Set(agg.keys());

  for (const [id, a] of agg) {
    if (!(id in exprBaseline)) {
      try { exprBaseline[id] = core.getParameterValueByIndex(a.index); } catch { exprBaseline[id] = 0; }
    }
    let v = a.over !== null ? a.over : exprBaseline[id] * a.mul + a.add;
    try {
      const min = typeof core.getParameterMinimumValue === 'function' ? core.getParameterMinimumValue(a.index) : -Infinity;
      const max = typeof core.getParameterMaximumValue === 'function' ? core.getParameterMaximumValue(a.index) : Infinity;
      if (v < min) v = min;
      if (v > max) v = max;
    } catch { /* ignore */ }
    try { core.setParameterValueByIndex(a.index, v, 1); } catch { /* ignore */ }
  }
}

// ---------------- 笑容：嘴 / 眼 / 眉 ----------------
// 模型里能用的标准参数（cdi3 里有名字；数值范围在 moc3 里，这里运行时按 min/max 归一化）：
//   嘴   ：ParamMouthForm（嘴角变形）、MouthSmile_L / MouthSmile_R（嘴角上扬）
//   张嘴 ：ParamMouthOpenY（嘴角拉得很满时顺带张开 → 区分"微笑"和"大笑"）
//   眼   ：EyeSmile（微笑眼）、ParamEyeLOpen / ParamEyeROpen（越笑越眯）
//   眉   ：ParamBrowLY / ParamBrowRY（上下）、ParamBrowLAngle / ParamBrowRAngle（角度）
const SMILE_PARAMS = {
  mouth: ['ParamMouthForm', 'MouthSmile_L', 'MouthSmile_R'],
  mouthOpen: ['ParamMouthOpenY'],
  eyes: ['EyeSmile'],
  // 眼睛开合不在这里写：交给眨眼，用 smileEyeBase() 做基线，避免两处抢同一个参数
  brow: ['ParamBrowLY', 'ParamBrowRY', 'ParamBrowLAngle', 'ParamBrowRAngle'],
};

// 预设：值域 -1..1（0 = 模型默认）。说明书里写的是 ×100 后的推荐值。
const SMILE_PRESETS = {
  微笑: { mouth: 0.45, eyes: 0.30, brow: 0.08 },
  大笑: { mouth: 1.00, eyes: 0.85, brow: 0.45 },
  甜笑: { mouth: 0.70, eyes: 0.60, brow: 0.25 },
  尬笑: { mouth: 0.20, eyes: 0.00, brow: -0.45 },
};

let smileOn = false;
let smileValue = { mouth: 0, eyes: 0, brow: 0 };
let smileApplied = {};   // 参数 id -> 施加前的值（关掉时还原）

/** 把 -1..1 的比例写进参数：0 = 默认值，正数逼近 max，负数逼近 min */
function setParamByRatio(core, id, ratio) {
  if (!coreHasParam(core, id)) return;   // 防幽灵索引：参数不存在就跳过（别写越界槽位）
  let i = -1;
  try { i = core.getParameterIndex(id); } catch { /* ignore */ }
  if (i < 0) return;
  let min = 0;
  let max = 1;
  let def = 0;
  try {
    if (typeof core.getParameterMinimumValue === 'function') min = core.getParameterMinimumValue(i);
    if (typeof core.getParameterMaximumValue === 'function') max = core.getParameterMaximumValue(i);
    if (typeof core.getParameterDefaultValue === 'function') def = core.getParameterDefaultValue(i);
  } catch { /* ignore */ }
  const r = Math.max(-1, Math.min(1, ratio));
  const target = r >= 0 ? def + (max - def) * r : def - (def - min) * (-r);
  if (!(id in smileApplied)) {
    try { smileApplied[id] = core.getParameterValueByIndex(i); } catch { smileApplied[id] = def; }
  }
  try { core.setParameterValueByIndex(i, target, 1); } catch { /* ignore */ }
}

/** 每帧写笑容参数（挂在 model.update 之前，和表情同一时机） */
function applySmile(core) {
  if (!smileOn) return;
  const m = smileValue.mouth;
  const e = smileValue.eyes;
  const b = smileValue.brow;
  for (const id of SMILE_PARAMS.mouth) setParamByRatio(core, id, m);
  // 嘴角拉满才张嘴：微笑(≈0.45)闭嘴，大笑(≈1)咧嘴
  const open = m > 0.55 ? Math.min(1, (m - 0.55) / 0.45) * 0.75 : 0;
  for (const id of SMILE_PARAMS.mouthOpen) setParamByRatio(core, id, open);
  for (const id of SMILE_PARAMS.eyes) setParamByRatio(core, id, Math.max(0, e));
  for (const id of SMILE_PARAMS.brow) setParamByRatio(core, id, b);
}

/** 关掉笑容：还原被改过的参数 */
function clearSmile() {
  const core = model && model.internalModel.coreModel;
  if (core) {
    for (const id of Object.keys(smileApplied)) {
      try {
        const i = core.getParameterIndex(id);
        if (i >= 0) core.setParameterValueByIndex(i, smileApplied[id], 1);
      } catch { /* ignore */ }
    }
  }
  smileApplied = {};
}

function setSmile(on) {
  smileOn = !!on;
  if (!smileOn) clearSmile();
  syncSwitches();
  UIStore.saveSoon();
}

function setSmilePart(part, v) {
  if (part !== 'mouth' && part !== 'eyes' && part !== 'brow') return;
  smileValue[part] = Math.max(-1, Math.min(1, Number(v) || 0));
  if (!smileOn) smileOn = true;
  syncSwitches();
  UIStore.saveSoon();
}

function applySmilePreset(name) {
  const p = SMILE_PRESETS[name];
  if (!p) return;
  smileValue = { mouth: p.mouth, eyes: p.eyes, brow: p.brow };
  smileOn = true;
  syncSwitches();
  UIStore.saveSoon();
  try { say('笑容：' + name, 1800); } catch { /* ignore */ }
}

/** 自动表情槽（DSH 状态 / 工具 / 待机随机）：切换时不影响用户手动勾的表情 */
async function loadExpression(name) {
  const resolved = resolveExprName(name);
  autoExpr = resolved || null;
  if (autoExpr) await ensureExprLoaded(autoExpr);
  try { syncSwitches(); } catch { /* ignore */ }   // 表情面板同步显示 AI 当前挂的表情
  console.log('自动表情', autoExpr || '(清空)', '当前叠加:', activeExprNames().join('+') || '无');
}

/** 统一热键对象（主进程/devserver 返回 code+mods；旧主进程只有 trigger 字符串；直读 vtube 为原始对象） */
function vtsHotkeyInfo(h) {
  const H = window.DpliveHotkeys;
  if (H && typeof H.ensureHotkey === 'function') return H.ensureHotkey(h);
  if (!h) return null;
  if (typeof h.code === 'string' || h.mods) return h;
  return {
    name: String(h.name || h.Name || ''), action: String(h.action || h.Action || ''), file: String(h.file || h.File || ''),
    trigger: String(h.trigger || ''), code: '', mods: { alt: false, ctrl: false, shift: false, meta: false },
  };
}
/** VTS 热键触发器 → KeyboardEvent.code（N1 = 数字键1，Numpad1 = 小键盘1） */
function vtsTriggerToCode(t) {
  const H = window.DpliveHotkeys;
  if (H && typeof H.triggerToCode === 'function') return H.triggerToCode(t);
  const s = String(t || '').trim();
  if (/^Numpad\d$/.test(s)) return s;
  const m = s.match(/^N(\d)$/);
  if (m) return 'Digit' + m[1];
  return '';
}

/** 热键里的 File 可能是相对模型根目录的裸文件名（如 大肥鱼 的 Exp3/*.exp3.json）；按 manifest 解析真实路径 */
function vtsResolveExprFile(hk, which) {
  const raw = String((hk && hk.file) || '').replace(/\\/g, '/');
  if (!raw) return '';
  const m = which === 'B' ? modelB : model;
  let defs = [];
  try {
    const s = m && m.internalModel && m.internalModel.settings;
    if (s && Array.isArray(s.expressions)) defs = s.expressions;
  } catch { /* ignore */ }
  const name = String((hk && hk.name) || '').trim();
  const base = raw.split('/').pop();
  const norm = (x) => String((x && x.File) || '').replace(/\\/g, '/');
  const hit = (name && defs.find((e) => e && String(e.Name) === name)) ||
    defs.find((e) => { const f = norm(e); return f === raw || f.split('/').pop() === base; });
  return (hit ? norm(hit) : raw);
}
function vtsEncodePath(rel) {
  return String(rel || '').split('/').map((s) => encodeURIComponent(s)).join('/');
}
/** 应用过的热键表情参数快照 → 恢复 */
function vtsRestoreParams(saved) {
  try {
    if (!model) return;
    const core = model.internalModel.coreModel;
    for (const s of saved) core.setParameterValueByIndex(s.i, s.v, 1);
  } catch { /* ignore */ }
}

/** 第二模型热键参数快照恢复（水印持久层优先；若 AI 临时层覆盖同参数，恢复当前 AI 值） */
function vtsRestoreParamsB(entry) {
  try {
    if (!modelB) return;
    const core = modelB.internalModel.coreModel;
    const saved = Array.isArray(entry) ? entry : ((entry && entry.saved) || []);
    for (const s of saved) {
      if (!s) continue;
      const id = s.id || '';
      if (id && bWatermarkOwns(id)) continue;
      let v = s.v;
      if (id) {
        const tv = bTempUnderlyingValue(id, 'hotkey');
        if (tv !== undefined) v = tv;
      }
      core.setParameterValueByIndex(s.i, v, 1);
    }
  } catch { /* ignore */ }
}
/** 执行第二模型的 VTS 键盘热键（如 miku 的小键盘1去水印）；不写 settings，切换 B 时清空 */
async function vtsHotkeyB(hk) {
  if (!modelB) return;
  const bAt = modelB;
  try {
    if (hk.action === 'RemoveAllExpressions') {
      for (const saved of vtsAppliedB.values()) vtsRestoreParamsB(saved);
      vtsAppliedB.clear();
      console.log('[vtsB] 清除全部热键表情');
      return;
    }
    const file = vtsResolveExprFile(hk, 'B');
    if (hk.action !== 'ToggleExpression' || !file) return;
    // 产品规则：A 手动水印同步生效时，B 自己的水印类热键忽略（避免“无法关闭/互相覆盖”）
    if (bHotkeyIsWatermark(hk, file) && (bAWatermarkActive() || bWatermarkSync)) {
      console.log('[vtsB] A 水印同步生效中，忽略 B 水印热键：' + (hk.name || file));
      return;
    }
    if (vtsAppliedB.has(file)) {
      vtsRestoreParamsB(vtsAppliedB.get(file));
      vtsAppliedB.delete(file);
      console.log('[vtsB] 关闭', hk.name);
      return;
    }
    const enc = vtsEncodePath(file);
    const r = await fetch('/model2/' + enc, { cache: 'no-store' });
    if (modelB !== bAt) return;
    if (!r.ok) { console.warn('[vtsB] 热键文件读不到', file); return; }
    const json = await r.json();
    if (modelB !== bAt) return;
    const core = modelB.internalModel.coreModel;
    const saved = [];
    const applied = {};
    for (const p of (json.Parameters || [])) {
      const id = String((p && p.Id) || '');
      if (!id) continue;
      const i = coreHasParam(core, id) ? core.getParameterIndex(id) : -1;
      if (i < 0) continue;
      if (bWatermarkOwns(id)) continue;   // 水印持久层优先，不让临时热键覆盖
      const cur = core.getParameterValueByIndex(i);
      saved.push({ i, id, v: cur });
      const blend = p.Blend || 'Add';
      const v = blend === 'Add' ? cur + p.Value : (blend === 'Multiply' ? cur * p.Value : p.Value);
      applied[id] = v;
      core.setParameterValueByIndex(i, v, 1);
    }
    vtsAppliedB.set(file, { saved, applied });
    console.log('[vtsB] 打开', hk.name);
  } catch (e) { console.warn('[vtsB] 热键失败', e); }
}
/** 执行 VTS 键盘热键：ToggleExpression（带参数快照，可再按一次恢复）/ RemoveAllExpressions */
async function vtsHotkey(hk) {
  if (!model) return;
  try {
    if (hk.action === 'RemoveAllExpressions') {
      for (const saved of vtsApplied.values()) vtsRestoreParams(saved);
      vtsApplied.clear();
      console.log('[vts] 清除全部热键表情');
      return;
    }
    const file = vtsResolveExprFile(hk, 'A');
    if (hk.action !== 'ToggleExpression' || !file) return;
    if (vtsApplied.has(file)) {
      vtsRestoreParams(vtsApplied.get(file));
      vtsApplied.delete(file);
      console.log('[vts] 关闭', hk.name);
      return;
    }
    const r = await fetch('/model/' + vtsEncodePath(file), { cache: 'no-store' });
    if (!r.ok) { console.warn('[vts] 热键文件读不到', file); return; }
    const json = await r.json();
    const core = model.internalModel.coreModel;
    const saved = [];
    for (const p of (json.Parameters || [])) {
      const i = coreHasParam(core, p.Id) ? core.getParameterIndex(p.Id) : -1;
      if (i < 0) continue;
      const cur = core.getParameterValueByIndex(i);
      saved.push({ i, v: cur });
      const blend = p.Blend || 'Add';
      const v = blend === 'Add' ? cur + p.Value : (blend === 'Multiply' ? cur * p.Value : p.Value);
      core.setParameterValueByIndex(i, v, 1);
    }
    vtsApplied.set(file, saved);
    console.log('[vts] 打开', hk.name);
  } catch (e) { console.warn('[vts] 热键失败', e); }
}

/** 试一下某个表情（面板「AI 表情标签」里的试按钮）：临时打开 2.2 秒后恢复 */
async function tryExpr(name) {
  if (!model || !name) return;
  const wasOn = manualExprs.has(name);
  try { await ensureExprLoaded(name); } catch { /* ignore */ }
  await setManualExpression(name, true);
  if (!wasOn) {
    setTimeout(() => { try { setManualExpression(name, false); } catch { /* ignore */ } }, 2200);
  }
}

/** 开/关一个手动表情（可多选；只有体型1/体型2 互斥） */
async function setManualExpression(name, on) {
  if (!model || !name) return;
  const resolved = resolveExprName(name);
  if (!resolved) { if (!on) manualExprs.delete(name); return; }
  name = resolved;
  if (on) {
    for (const group of EXPR_MUTEX_GROUPS) {
      if (group.indexOf(name) < 0) continue;
      for (const other of group) if (other !== name) manualExprs.delete(other);
    }
    manualExprs.add(name);
    if (autoMode) setAutoMode(false);   // 手动触发 → 自动模式关闭
    await ensureExprLoaded(name);
  } else {
    manualExprs.delete(name);
  }
  syncSwitches();
  syncQualityLabel();
  UIStore.saveSoon();
  try { syncBWatermarkFromA(); } catch { /* ignore */ }
}

/** 关掉所有表情（手动 + 自动） */
/** 清掉表情参数缓存并重新载入当前生效的表情（改过 Exp3/*.exp3.json 之后用） */
async function reloadExpressions() {
  exprCache.clear();
  const names = activeExprNames();
  for (const n of names) await ensureExprLoaded(n);
  try { say('表情文件已重新读取', 2000); } catch { /* ignore */ }
  syncSwitches();
}

function clearAllExpressions() {
  manualExprs.clear();
  autoExpr = null;
  clearExpressionParams();
  syncSwitches();
  UIStore.saveSoon();
  try { syncBWatermarkFromA(); } catch { /* ignore */ }
}

function setMotion(group) {
  noteInteract();
  if (!model) return;
  const core = model.internalModel.coreModel;
  manualMotion = group;
  if (group) {
    if (talkingPose) talkingPose = false;   // 手动选动作接管姿势：不让 DSH 说话姿态收尾时抢动作/清 hold
    clearPose();                            // 先清旧 keep 的姿势，避免旧动作 hold 的参数盖住新动作
    poseBaseline = snapshotParams(core);    // 记下动作前的样子
    model.motion(group).catch(() => {});
    if (autoMode) setAutoMode(false);
  } else {
    clearPose();                            // 关掉开关 = 恢复
    playIdle();
  }
  syncSwitches();
  UIStore.saveSoon();
}

function setAutoMode(on) {
  autoMode = !!on;
  if (autoMode) {
    // 打开自动模式时清掉手动选择，避免打架；同时清掉手动动作保持的姿势（否则旧 hold 会一直压着）
    manualExprs.clear();
    manualMotion = null;
    clearPose();
    autoExpr = null;
    model && resetExpression();
  }
  syncSwitches();
  UIStore.saveSoon();
}

// ---- 半身范围选框（类似"调节边框大小"）----
let cropEdit = null;

function startCropEdit() {
  if (cropEdit) return;
  const prev = { framing, zoom, bustCrop };
  cropEdit = { prev, lineY: Math.round((1 - bustCrop) * app.screen.height) };
  framing = 'full';
  zoom = 1;
  layout();
  setPanel(false);
  try { setIgnore(false); } catch { /* ignore */ }   // 选框期间整窗可点
  const ui = document.createElement('div');
  ui.id = 'cropUI';
  ui.style.cssText = 'position:fixed;inset:0;z-index:9999;cursor:ns-resize;user-select:none';
  const mask = document.createElement('div');
  mask.style.cssText = 'position:absolute;left:0;right:0;bottom:0;background:rgba(0,0,0,.55);pointer-events:none';
  const line = document.createElement('div');
  line.style.cssText = 'position:absolute;left:0;right:0;height:0;border-top:2px dashed #7fd4ff;box-shadow:0 0 8px #7fd4ff;pointer-events:none';
  const bar = document.createElement('div');
  bar.style.cssText = 'position:absolute;left:50%;transform:translateX(-50%);display:flex;gap:8px;background:rgba(20,24,32,.92);padding:6px 10px;border-radius:10px;border:1px solid rgba(255,255,255,.18);font:12px system-ui;color:#dbe8ff;pointer-events:auto';
  const tip = document.createElement('span');
  tip.textContent = '拖动这条线：框住要保留的半身范围';
  tip.style.cssText = 'align-self:center;opacity:.85';
  const ok = document.createElement('button');
  ok.textContent = '确定';
  const cancel = document.createElement('button');
  cancel.textContent = '取消';
  for (const b of [ok, cancel]) {
    b.style.cssText = 'background:#2a3550;color:#eaf2ff;border:1px solid rgba(255,255,255,.2);border-radius:7px;padding:3px 12px;cursor:pointer;font:12px system-ui';
  }
  bar.append(tip, ok, cancel);
  bar.addEventListener('pointerdown', (e) => e.stopPropagation());
  ui.append(mask, line, bar);

  const applyLayout = () => {
    const h = app.screen.height;
    const y = Math.max(Math.round(h * 0.18), Math.min(Math.round(h * 0.92), cropEdit.lineY));
    cropEdit.lineY = y;
    line.style.top = y + 'px';
    mask.style.height = (h - y) + 'px';
    bar.style.top = Math.max(6, y - 46) + 'px';
  };
  applyLayout();

  const move = (e) => { if (!cropEdit) return; cropEdit.lineY = e.clientY; applyLayout(); };
  ui.addEventListener('pointerdown', (e) => { ui.setPointerCapture(e.pointerId); move(e); });
  ui.addEventListener('pointermove', (e) => { if (e.buttons) move(e); });

  const finish = (okPressed) => {
    if (!cropEdit) return;
    const h = app.screen.height;
    if (okPressed) {
      bustCrop = Math.max(0.05, Math.min(0.78, 1 - cropEdit.lineY / h));
      framing = 'bust';
    } else {
      framing = cropEdit.prev.framing;
      zoom = cropEdit.prev.zoom;
      bustCrop = cropEdit.prev.bustCrop;
    }
    cropEdit = null;
    ui.remove();
    layout();
    try { if (lastPointerPos) updateHit(lastPointerPos.x, lastPointerPos.y); } catch { /* ignore */ }
    try { UIStore.saveSoon(); } catch { /* ignore */ }
  };
  ok.addEventListener('click', () => finish(true));
  cancel.addEventListener('click', () => finish(false));
  ui.addEventListener('contextmenu', (e) => { e.preventDefault(); finish(false); });
  const onKey = (e) => {
    if (!cropEdit) return;
    if (e.key === 'Enter') finish(true);
    if (e.key === 'Escape') finish(false);
  };
  window.addEventListener('keydown', onKey);
  const cleanup = () => { window.removeEventListener('keydown', onKey); };
  ok.addEventListener('click', cleanup);
  cancel.addEventListener('click', cleanup);
  document.body.appendChild(ui);
  console.log('[crop] edit start, prev crop=' + prev.bustCrop);
}

function setFraming(f) {
  framing = f;
  layout();
  syncSwitches();
  UIStore.saveSoon();
}

function setFps(v) {
  targetFps = Number(v) || 0;
  app.ticker.maxFPS = targetFps; // 0 = 不限
  const el = panelEl.querySelector('#fpsLabel');
  if (el) el.textContent = targetFps === 0 ? '不限' : String(targetFps);
  log('帧率上限: ' + (targetFps === 0 ? '不限' : targetFps + ' fps'));
  UIStore.saveSoon();
}

function setZoom(z) {
  zoom = clamp(z, 0.45, 2.6);
  layout();
  syncSwitches();
  UIStore.saveSoon();
}

// ---------------- 口型 ----------------
app.ticker.add(() => {
  if (!model) return;
  // 模型更新（慢放窗口内按倍速推进；眨眼/口型用时间戳，不受影响）
  try {
    const sp = performance.now() < slowUntil ? slowVal : 1;
    model.update(app.ticker.deltaMS * sp);
  } catch { /* 单帧异常不要中断 */ }
  // 多人剧场：嘴型排队只在当前这一轮内交替（同一时间只有一个人在说）
  try { multiSpeechTick(); } catch { /* ignore */ }
  // 第二模型：轻量待机（呼吸 + 眨眼），不进完整宠物系统（B1）
  if (modelB && modelB.visible) updateModelB(app.ticker.deltaMS);
  const core = model.internalModel.coreModel;
  if (mouthIndex >= 0) {
    const nowMs = performance.now();
    const talking = speaking || nowMs < talkingUntil;
    let v = 0;
    if (talking) {
      // 频率可调：mouthRate = 每秒张合次数；|sin| 的一轮从张开到闭合
      mouthPhase += Math.PI * 2 * Math.max(0.5, Math.min(10, mouthRate)) * (app.ticker.deltaMS / 1000);
      v = Math.min(1, 0.16 + 0.48 * Math.abs(Math.sin(mouthPhase)) + Math.random() * 0.1);
    } else {
      mouthPhase = 0;
    }
    try { core.setParameterValueByIndex(mouthIndex, v, 1); } catch { /* ignore */ }
  }

  // 鼠标静止：2 秒后回正；8 秒后开始"发呆"，眼神自己到处飘（剧情/多人剧场不启用鼠标视线追踪/漫游）
  if (multiMouseGazeSuppressed()) {
    gazeTarget.x = 0;
    gazeTarget.y = 0;
    tiltTarget = 0;
  } else {
    const idleMs = performance.now() - lastPointerMove;
    if (idleMs > wanderDelay && !hoverOver) {   // 鼠标停在她身上时不要乱飘，否则会和歪头打架
      if (performance.now() - lastWander > 2200) {
        lastWander = performance.now();
        gazeTarget.x = (Math.random() * 2 - 1) * wanderAmp * gazeGain;
        gazeTarget.y = (Math.random() * 2 - 1) * wanderAmp * 0.9 * gazeGain;
      }
    } else if (idleMs > 2000) {
      gazeTarget.x *= 0.9;
      gazeTarget.y *= 0.9;
    }
  }
  // 多人剧场语境视线（B 规则）：只在对对方说话 / 自动接话链时双方对视；覆盖鼠标视线，结束后回正
  {
    const nowLook = performance.now();
    if (multiLook && nowLook < multiLook.until && (multiMode || multiStory.on) && modelB && modelB.visible) {
      const d = (multiPosB >= multiPosA) ? 1 : -1;
      multiLook.dir = d;
      gazeTarget.x = d * 0.65;
      gazeTarget.y = 0;
    } else if (multiLook) {
      multiLook = null;
      gazeTarget.x = 0;
      gazeTarget.y = 0;
    }
  }
  // 歪头：保持 1.6 秒后目标归零，角度始终平滑逼近目标（不会突然一歪）
  if (performance.now() > tiltHoldUntil) tiltTarget = 0;
  tiltBias += (tiltTarget - tiltBias) * 0.09;
  // 每帧检查一次悬停（放在 pointermove 里的话，鼠标不动就永远等不到）
  updateHover();  // 衰减慢一点，歪头停留更久
  // 视线平滑
  gaze.x += (gazeTarget.x - gaze.x) * 0.12;
  gaze.y += (gazeTarget.y - gaze.y) * 0.12;
  // 直接驱动 focusController（-1..1），不要用 model.focus()：
  // model.focus 是按模型包围盒中心归一化的，会把"头部中心"误当成"往上看"。
  {
    const fc = model.internalModel.focusController;
    if (fc && typeof fc.focus === 'function') {
      try { fc.focus(gaze.x, -gaze.y + blinkBounceY); } catch { /* ignore */ }
    }
  }
  applyAnchor();   // 浮层跟着模型走（内部 200ms 节流）
});

// ---------------- 点击穿透 ----------------
function alphaAt(cssX, cssY) {
  try {
    const gl = app.renderer.gl;
    if (!gl) return 255;
    const res = app.renderer.resolution;
    const x = Math.floor(cssX * res);
    const y = Math.floor(gl.drawingBufferHeight - cssY * res);
    if (x < 0 || y < 0 || x >= gl.drawingBufferWidth || y >= gl.drawingBufferHeight) return 0;
    const px = new Uint8Array(4);
    gl.bindFramebuffer(gl.FRAMEBUFFER, null);
    gl.readPixels(x, y, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, px);
    return px[3];
  } catch {
    return 255;
  }
}

function hitTest(x, y) {
  // 面板/边框/半身选框/剧情/聊天模式下整窗都可交互，避免穿透状态来回切换导致的卡顿
  if (frameMode || panelOpen || cropEdit || story || chatSession) return true;
  // 弹窗（备忘录 / 电脑清理 / 通用对话框）打开时整窗可交互，否则点击会被穿透掉
  try {
    const ne = document.getElementById('note');
    const ce = document.getElementById('clean');
    const he = document.getElementById('help');
    const me = document.getElementById('modelMissing');
    const gd = document.getElementById('genericDialog');
    if ((ne && ne.classList.contains('show')) || (ce && ce.classList.contains('show')) ||
        (he && he.classList.contains('show')) || (me && me.classList.contains('show')) ||
        (gd && gd.style.display === 'flex')) return true;
  } catch { /* ignore */ }
  if (panelOpen) {
    const r = panelEl.getBoundingClientRect();
    if (x >= r.left && x <= r.right && y >= r.top && y <= r.bottom) return true;
  }
  return alphaAt(x, y) > 12;
}

function setIgnore(ignore) {
  if (!clickThroughEnabled) ignore = false;
  if (ignoreState === ignore) return;
  ignoreState = ignore;
  try { window.petApi.setIgnoreMouse(ignore); } catch { /* 浏览器调试环境无此 API */ }
}

let lastHitCheck = 0;
// 头部中心（屏幕坐标）：模型底部锚在窗口下方，头大约在模型高度 87% 处
function headCenter() {
  const w = app.screen.width;
  const h = app.screen.height;
  const mh = model ? model.height : h;
  const my = model ? model.y : h;
  return { x: w / 2, y: my - mh * 0.82 }; // 82% = 眼睛高度，之前 87% 偏高导致视线上飘
}

// ---------------- 浮层贴着桌宠 ----------------
// 窗口可以被「调整边框 / 缩放」弄得比模型大很多；固定写 left:8px / right:10px 的浮层
// 就会落在离她很远的透明区，甚至跑到屏幕外。这里一律按模型的真实包围盒算位置。
function modelBoxCss() {
  if (!model) return null;
  try {
    const b = model.getBounds();     // 舞台坐标 = CSS 像素
    return { left: b.x, top: b.y, right: b.x + b.width, bottom: b.y + b.height };
  } catch { return null; }
}

let lastAnchorAt = 0;
function applyAnchor(force) {
  const now = performance.now();
  if (!force && now - lastAnchorAt < 200) return;   // 每帧调用也扛得住
  lastAnchorAt = now;
  const box = modelBoxCss();
  if (!box) return;
  const w = innerWidth;
  const h = innerHeight;

  // 状态挂件：贴模型左下角
  const st = typeof statusEl !== 'undefined' ? statusEl : null;
  if (st) {
    const sw = st.offsetWidth || 150;
    const sh = st.offsetHeight || 54;
    st.style.left = Math.max(2, Math.min(w - sw - 2, box.left + 4)) + 'px';
    st.style.bottom = Math.max(2, Math.min(h - sh - 2, h - box.bottom + 4)) + 'px';
  }

  // 气泡：模型头顶中间
  const bb = typeof bubbleEl !== 'undefined' ? bubbleEl : null;
  if (bb) {
    bb.style.left = Math.max(24, Math.min(w - 24, (box.left + box.right) / 2)) + 'px';
  }

  // 设置面板：贴模型右侧（开着、且用户这次没拖过）
  if (panelOpen && !panelDragged && panelEl) {
    const pw = panelEl.offsetWidth || 268;
    const ph = panelEl.offsetHeight || 420;
    panelEl.style.right = Math.max(2, Math.min(w - pw - 2, w - box.right - 6)) + 'px';
    panelEl.style.left = 'auto';
    panelEl.style.top = Math.max(2, Math.min(h - ph - 2, box.top + 6)) + 'px';
  }
}

function updateHit(x, y) {
  const now = performance.now();
  if (now - lastHitCheck < 45) return;
  lastHitCheck = now;
  const hit = hitTest(x, y);
  lastHitOpaque = hit;
  setIgnore(!hit);
}

// ---------------- 设置面板 ----------------
function switchHTML(checked, key) {
  return `<label class="sw"><input type="checkbox" data-key="${key}"${checked ? ' checked' : ''}><span class="track"><span class="knob"></span></span></label>`;
}

/** 笑容滑杆：两端写最小/最大值，中间 -100..100（0 = 模型默认） */
function smileSliderHTML(key, label, minTxt, maxTxt) {
  const v = Math.round((smileValue[key] || 0) * 100);
  return `<div class="row" style="margin-top:6px">
      <span class="label">${label}</span><span class="tip" id="smile_${key}_val">${v}</span>
    </div>
    <input type="range" class="rng" id="smile_${key}" data-smile="${key}" min="-100" max="100" step="5"
           value="${v}" style="--v:${((v + 100) / 2).toFixed(0)}%">
    <div class="hint" style="display:flex;justify-content:space-between"><span>${minTxt}</span><span>${maxTxt}</span></div>`;
}

function buildPanel() {
  // 面板重建前：收起可能打开的子卡片并把内容还回（旧 DOM 会被整体替换）
  try { closeGroupPop(); const sub0 = panelSubBox(); if (sub0) { sub0.classList.add('hidden'); const b0 = sub0.querySelector('#panelSubBody'); if (b0) b0.innerHTML = ''; } } catch { /* ignore */ }
  const exprs = expressionNames();
  const motions = motionNames();
  // generic 能力门控：由 FeatureRegistry（FEATURE_DEFS）声明；legacy（大肥鱼）一律放行，面板与之前完全一致。
  const gen = uiMode === 'generic';
  const hintRow = (label, role) => '<div class="row" style="opacity:.5" title="模型缺少「' + escHTML(role) + '」参数，对应功能不可用"><span class="label">' + escHTML(label) + '</span><span class="tip" style="color:#ffb86b">能力：' + escHTML(role) + ' ✗</span></div>';
  const scan = modelScan || lastScan;
  const summary = (gen && scan) ? '<div class="hint" style="margin:0 0 8px;padding:6px 8px;background:rgba(110,170,255,.10);border-radius:8px">通用模式 · 本模型：表情 ' + exprs.length + ' · 动作 ' + (motions.length ? motions.length + ' 组' : '无') + (scan.missing && scan.missing.length ? ' · 缺：' + escHTML(scan.missing.join('、')) : '') + '</div>' : '';
  const fG = featureState('gaze'), fH = featureState('headFollow'), fSm = featureState('smile'),
    fS = featureState('sway'), fT = featureState('talk'), fR = featureState('rua'),
    fTi = featureState('tilt'), fW = featureState('wander'), fIS = featureState('idleSmile');
  const tiltHtml = fTi.ok ?
    '<div class="row" style="margin-top:8px"><span class="label">悬停歪头</span>' + switchHTML(tiltEnabled, 'tiltOn') + '</div>' +
    '<div class="row"><span class="label">歪头幅度</span><span class="tip" id="tiltVal">' + tiltAmp + '°</span></div>' +
    '<input type="range" class="rng" id="tiltRange" min="0" max="40" step="2" value="' + tiltAmp + '" style="--v:' + Math.round(tiltAmp / 40 * 100) + '%">' +
    '<div class="hint">20–30° 自然；40° 会明显"歪脑袋"，适合卖萌</div>' +
    '<div class="row" style="margin-top:6px"><span class="label">悬停触发时间</span><span class="tip" id="hoverDelayVal">' + (hoverDelay / 1000).toFixed(0) + 's</span></div>' +
    '<input type="range" class="rng" id="hoverDelayRange" min="1" max="8" step="1" value="' + Math.round(hoverDelay / 1000) + '" style="--v:' + Math.round((hoverDelay / 1000 - 1) / 7 * 100) + '%">' +
    '<div class="hint">推荐 <b>2–3 秒</b>：太短容易误触，太长等不到</div>'
    : hintRow('悬停歪头', fTi.missing[0]);
  const wanderHtml = fW.ok ?
    '<div class="row" style="margin-top:8px;border-top:1px solid rgba(255,255,255,.06);padding-top:8px"><span class="label">眼神飘幅度</span><span class="tip" id="wanderVal">' + Math.round(wanderAmp * 100) + '</span></div>' +
    '<input type="range" class="rng" id="wanderRange" min="0" max="100" step="5" value="' + Math.round(wanderAmp * 100) + '" style="--v:' + Math.round(wanderAmp * 100) + '%">' +
    '<div class="hint">幅度 50 左右比较自然；100 会变成"心不在焉"</div>' +
    '<div class="row" style="margin-top:6px"><span class="label">发呆触发时间</span><span class="tip" id="wanderDelayVal">' + (wanderDelay / 1000).toFixed(0) + 's</span></div>' +
    '<input type="range" class="rng" id="wanderDelayRange" min="2" max="20" step="1" value="' + Math.round(wanderDelay / 1000) + '" style="--v:' + Math.round((wanderDelay / 1000 - 2) / 18 * 100) + '%">' +
    '<div class="hint">推荐 <b>5–10 秒</b>：太短像坐不住，太长像卡住了</div>'
    : hintRow('眼神飘', fW.missing[0]);

  panelEl.innerHTML = `
    <div class="title"><span>桌宠设置</span><span class="close" id="panelClose">✕</span></div>
    <div class="btnrow" style="margin:8px 0 10px"><button id="btnHelpTop" style="font-size:12.5px">📖 使用说明（单击/双击/右键能做什么）</button></div>
    ${summary}

    <div class="group collapsible collapsed">
      <div class="gtitle" data-toggle><span><span class="caret">▸</span>表情控制</span><span class="tip">可叠加 · 仅体型1/2 互斥</span></div>
      <div class="body">
      <div id="exprRows">${exprs.length ? exprs.map((n) => '<div class="row" style="gap:4px"><span class="label">' + escHTML(n) + '</span>' +
        '<button class="expr-try" data-expr="' + escHTML(n) + '" style="padding:0 5px;font-size:10.5px" title="试一下这个表情（约 2 秒后自动恢复）">试</button>' +
        '<input class="expr-tag" data-expr="' + escHTML(n) + '" placeholder="标签" title="AI 用〔动作〕时会说这个词；留空 = 不提供给 AI（水印类永不提供）" style="width:76px;background:rgba(255,255,255,.06);color:#e6eefc;border:1px solid rgba(110,170,255,.28);border-radius:5px;padding:1px 5px;font:10.5px system-ui">' +
        switchHTML(manualExprs.has(n), 'expr:' + n) + '</div>').join('') : '<div class="empty">无表情文件（该模型没有 .exp3.json；参数仍可用）</div>'}</div>
      <div class="hint">「标签」= AI 用〔动作〕控制表情时说的词：<b>中文名表情自动可用</b>（下方 placeholder 显示默认值），英文/编号名需手动起个中文标签；留空 = 不提供给 AI；水印类永不提供。「试」= 临时预览，开关 = 常驻</div>
      <div class="row" style="margin-top:8px;border-top:1px solid rgba(255,255,255,.06);padding-top:8px">
        <span class="label">前倾阴影（作者遮光层）</span><span class="tip" id="shadowVal">${Math.round(multiplyShadowOpacity * 100)}%</span>
      </div>
      <input type="range" class="rng" id="shadowRange" min="0" max="100" step="1"
             value="${Math.round(multiplyShadowOpacity * 100)}" style="--v:${Math.round(multiplyShadowOpacity * 100)}%">
      <div class="hint">「前倾」等姿势时作者做的遮光阴影；默认 0（关），建议 5~15%，太高会糊脸</div>
      <div class="hint">可以同时开多个（比如「黑框眼镜」+「单片眼镜」）；只有「体型1 / 体型2」互斥</div>
      <div class="btnrow" style="margin-top:6px"><button id="btnReloadExpr">重新读取表情文件</button></div>
      ${fSm.ok ? '<div class="row" style="margin-top:8px;border-top:1px solid rgba(255,255,255,.06);padding-top:8px"><span class="label">笑容（嘴 / 眼 / 眉）</span>' + switchHTML(smileOn, 'smileOn') + '</div>' +
        '<div id="smileBox" style="display:' + (smileOn ? 'block' : 'none') + '">' +
        '<div class="btnrow">' + Object.keys(SMILE_PRESETS).map((n) => '<button data-smile-preset="' + n + '">' + n + '</button>').join('') + '</div>' +
        (fSm.partOk('mouth') ? smileSliderHTML('mouth', '嘴角', '-100 瘪嘴', '+100 咧嘴笑') : hintRow('嘴角滑杆', '嘴部表情')) +
        (fSm.partOk('eyes') ? smileSliderHTML('eyes', '眼睛', '0 正常', '+100 笑成 ^^') : hintRow('眼睛滑杆', '笑眼')) +
        (fSm.partOk('brow') ? smileSliderHTML('brow', '眉毛', '-100 压低（尴尬）', '+100 抬高（开心）') : hintRow('眉毛滑杆', '眉毛')) +
        '</div>'
        : hintRow('笑容（嘴 / 眼 / 眉）', fSm.missing[0])}
      ${fG.ok ? '<div class="row" style="margin-top:8px"><span class="label">鼠标视线追踪</span><span class="tip" id="gazeVal">' + Math.round(gazeGain * 100) + '%</span></div>' +
        '<input type="range" class="rng" id="gazeRange" min="0" max="100" step="1" value="' + Math.round(gazeGain * 100) + '" style="--v:' + Math.round(gazeGain * 100) + '%">'
        : hintRow('鼠标视线追踪', fG.missing[0])}
      ${fH.ok ? '<div class="row" style="margin-top:8px"><span class="label">头部跟随幅度</span><span class="tip" id="headVal">' + Math.round(headGain * 100) + '%</span></div>' +
        '<input type="range" class="rng" id="headRange" min="0" max="150" step="5" value="' + Math.round(headGain * 100) + '" style="--v:' + Math.round(headGain / 1.5 * 100) + '%">'
        : hintRow('头部跟随幅度', fH.missing[0])}
      </div>
    </div>

    <div id="tuneMount"></div>

    <div class="group collapsible collapsed">
      <div class="gtitle" data-toggle><span><span class="caret">▸</span>互动</span><span class="tip">戳戳 · 羁绊 · 提醒</span></div>
      <div class="body">
        <div class="row"><span class="label">羁绊</span><span class="tip" id="bondText">初识 · 0/20</span></div>
        <div style="height:6px;margin:4px 2px 10px;border-radius:3px;background:rgba(255,255,255,.12);overflow:hidden">
          <i id="bondBar" style="display:block;height:100%;width:0%;background:linear-gradient(90deg,#ff8fbe,#ffd9ea)"></i>
        </div>
        <div class="row"><span class="label">戳一戳</span>${switchHTML(pokeEnabled, 'pokeOn')}</div>
        <div class="row"><span class="label">甩动会头晕</span>${switchHTML(swingEnabled, 'swingOn')}</div>
        ${fS.ok ? '<div class="row"><span class="label">随风摇摆</span>' + switchHTML(swayEnabled, 'swayOn') + '</div>' : hintRow('随风摇摆', fS.missing[0])}
        ${fS.ok ? (physicsPresent()
          ? '<div class="row" style="margin-top:6px"><span class="label">发丝惯性</span><span class="tip">模型物理驱动</span></div>' +
            '<div class="hint">模型自带物理在驱动发丝/裙摆/尾巴' + (physicsFeedActive() ? '（每帧还把最终头/身角度回灌 raw 输入）' : '') + '；手写惯性弹簧不再叠加（避免两套弹簧打架、头发看着别扭）</div>'
          : '<div class="row" style="margin-top:6px"><span class="label">发丝惯性</span><span class="tip" id="hairInertiaVal">' + Math.round(hairInertia * 100) + '%</span></div>' +
            '<input type="range" class="rng" id="hairInertiaRange" min="0" max="200" step="10" value="' + Math.round(hairInertia * 100) + '" style="--v:' + Math.round(hairInertia * 50) + '%">' +
            '<div class="hint">转头/身体动作时，两侧头发、刘海<b>慢半拍跟随 + 发梢多摆几下回稳</b>（0 = 关；仅在没有自带物理的模型上出现）</div>')
          : ''}
        ${fT.ok ? '<div class="row"><span class="label">说话口型</span><span class="tip" id="talkRateVal">' + mouthRate.toFixed(1) + ' 次/秒</span></div>' +
          '<input type="range" class="rng" id="talkRateRange" min="15" max="80" step="1" value="' + Math.round(mouthRate * 10) + '" style="--v:' + Math.round((mouthRate - 1.5) / 6.5 * 100) + '%">' +
          '<div class="hint">只控制嘴巴张合快慢；说话总时长见下面「固定说话时长 / 说话时长」</div>' +
          '<div class="row" style="margin-top:6px"><span class="label">固定说话时长</span>' + switchHTML(talkFixedOn, 'talkFixedOn') + '</div>' +
          '<div class="row" style="margin-top:4px"><span class="label">说话时长</span><span class="tip" id="talkFixedVal">' + talkFixedSec.toFixed(1) + ' 秒</span></div>' +
          '<input type="range" class="rng" id="talkFixedRange" min="5" max="50" step="1" value="' + Math.round(talkFixedSec * 10) + '" style="--v:' + Math.round((talkFixedSec - 0.5) / 4.5 * 100) + '%"' + (talkFixedOn ? '' : ' disabled') + '>' +
          '<div class="hint">不勾选时按字数自动说话（约 4.5 字/秒，0.6~8 秒），和「说话口型」频率无关；勾选后固定为上面秒数（0.5~5 秒）。聊天/多人剧场的 AI 回复、剧情「」台词和选项台词生效（剧情每句台词单独按这个时长）；普通气泡不受影响。</div>'
          : hintRow('说话口型', fT.missing[0])}
        <div class="row"><span class="label">羁绊提升时</span>
          <select id="bondExprSel" style="max-width:120px;background:#232c40;color:#e6eefc;border:1px solid rgba(255,255,255,.16);border-radius:6px;padding:1px 4px;font:11.5px system-ui">
            <option value="">不做表情</option>
            ${exprs.map((n) => `<option value="${n}"${bondExpr === n ? ' selected' : ''}>${n}</option>`).join('')}
          </select>
        </div>
        <div class="row"><span class="label">到点提醒</span>${switchHTML(alarmsEnabled, 'alarmsOn')}</div>
        <div class="btnrow"><button id="btnChat">聊天</button></div>
        <div class="btnrow"><button id="btnStory">剧情</button></div>
        <div class="btnrow"><button id="btnMultiStory" title="双模型同屏多人聊天；第二模型 / 角色人设 / API / 世界设定在剧情模式 ⋯ 设置 → 多人剧情里">多人剧场</button></div>
      <div class="hint">左键点她 = 戳一戳（点头/点身上/点腿反应不同）；拖太快会晕；双击 = 备忘录。<br>Agent 在回复里写〔动作〕她也会照着做，比如〔眯眼笑〕〔竖手指〕〔脸红〕。</div>
      </div>
    </div>

    <div class="group collapsible collapsed">
      <div class="gtitle" data-toggle><span><span class="caret">▸</span>动作控制</span><span class="tip">单选</span></div>
      <div class="body">
        <div id="motionRows">${motions.length ? motions.map((n) => `<div class="row"><span class="label">${n}</span>${switchHTML(false, 'motion:' + n)}</div>`).join('') : '<div class="empty">无动作文件（该模型没有 .motion3.json；表情/参数仍可用）</div>'}</div>
        <div class="hint">一次只保持一个动作：点别的会自动切过去；关掉 = 恢复默认姿势。同一时刻只有一个动作在写参数，不会互相覆盖/抖动</div>
      </div>
    </div>

    <div class="group">
      <div class="gtitle"><span>透明边框大小</span></div>
      <div class="btnrow"><button id="btnFrame">调整边框大小</button></div>
    </div>

    <div class="group">
      <div class="gtitle"><span>皮套（模型）</span><span class="tip">不随程序附带</span></div>
      <div class="row"><span class="label" id="modelLabel">读取中…</span></div>
      <div class="hint" id="modelScanInfo" style="font-size:11.5px">扫描中…</div>
      <div class="btnrow"><button id="btnPickModel">选择皮套文件夹</button><button id="btnRescanModel">重新扫描</button></div>
      <div id="modelParamMount"></div>
      <div class="hint">模型：DeepSeek-chan（大肥鱼）· 原画及拆分 神宫凉子 · Live2D 建模 霓虹猫_NeonNeko</div>
    </div>

    <div class="group">
      <div class="gtitle"><span>自动模式</span><span class="tip">触摸/待机会自动反应</span></div>
      <div class="row"><span class="label">自动模式</span>${switchHTML(autoMode, 'auto')}</div>
    </div>

    <div class="group collapsible collapsed">
      <div class="gtitle" data-toggle><span><span class="caret">▸</span>待机动作</span><span class="tip">随机候选</span></div>
      <div class="body">
      <div class="row" style="padding-top:2px"><span class="label">工具动作联动</span>${switchHTML(toolGesture, 'toolGestureOn')}</div>
      <div class="hint">我调工具时她跟着做手势（读文件指向、搜索举手）</div>
      ${fR.ok ? '<div class="row"><span class="label">rua鱼交互</span>' + switchHTML(ruaEnabled, 'ruaOn') + '</div>' +
        '<div class="hint">在她头上（头＋脸）按住左键约 0.3 秒再左右揉（也可以直接来回揉两下）：会像小猫一样眯眼、朝鼠标蹭，松手 wink 一下</div>' +
        '<div class="hint" id="ruaDbg" style="opacity:.75">rua 状态：待机</div>'
        : hintRow('rua鱼交互', fR.missing[0])}
      <div class="row" style="margin-top:6px"><span class="label" style="color:#7fb2e8">动作</span></div>
      <div id="idleMotionRows">${motions.length ? motions.map((n) => `<div class="row"><span class="label">${n}</span>${switchHTML(idleMotionPool.has(n), 'idleMotion:' + n)}</div>`).join('') : '<div class="empty">无动作文件（待机动作只有表情/眼神/rua）</div>'}</div>
      <div class="hint">「…切回默认」是收尾过渡，随机时会被自动跳过（勾了也会换成对应的「切出来」）；<br>全勾上会很跳，建议保持 2–4 个</div>
      ${wanderHtml}
      ${tiltHtml}
      <div class="row" style="margin-top:8px;border-top:1px solid rgba(255,255,255,.06);padding-top:8px">
        <span class="label">闲聊气泡</span>${switchHTML(bubbleEnabled, 'bubbleOn')}
      </div>
      <div class="row">
        <span class="label">气泡间隔</span><span class="tip" id="bubbleVal">${bubblePeriod}s</span>
      </div>
      <input type="range" class="rng" id="bubbleRange" min="60" max="600" step="30"
             value="${bubblePeriod}" style="--v:${Math.round((bubblePeriod - 60) / 540 * 100)}%">
      <div class="hint">推荐 <b>120–240 秒</b>：太密像话痨，太稀没存在感</div>
      <div class="row" style="margin-top:8px;border-top:1px solid rgba(255,255,255,.06);padding-top:8px"><span class="label" style="color:#7fb2e8">表情</span></div>
      <div id="idleExprRows">${exprs.length ? exprs.map((n) => `<div class="row"><span class="label">${n}</span>${switchHTML(idleExprPool.has(n), 'idleExpr:' + n)}</div>`).join('') : '<div class="empty">无表情文件（待机表情不可用）</div>'}</div>
      ${fIS.ok ? '<div class="row" style="margin-top:8px;border-top:1px solid rgba(255,255,255,.06);padding-top:8px"><span class="label" style="color:#7fb2e8">笑容</span></div>' +
        '<div id="idleSmileRows">' + Object.keys(SMILE_PRESETS).map((n) => '<div class="row"><span class="label">' + n + '</span>' + switchHTML(idleSmilePool.has(n), 'idleSmile:' + n) + '</div>').join('') + '</div>'
        : hintRow('待机笑容池', fIS.missing[0])}
      <div class="hint">勾上后待机会随机露个笑；<b>会同步更新「表情控制」里的笑容滑杆</b>，几秒后自动收回</div>
      </div>
    </div>

    <div class="group">
      <div class="gtitle"><span>显示</span></div>
      <div class="row"><span class="label">取景</span></div>
      <div class="btnrow">
        <button data-frame-cmd="full">全身</button>
        <button data-frame-cmd="bust">半身</button>
        <button id="btnBustCrop">调整半身范围</button>
      </div>
      <div class="row"><span class="label">缩放 <span id="zoomLabel">${Math.round(zoom * 100)}%</span></span></div>
      <div class="btnrow">
        <button data-zoom="-0.1">−</button>
        <button data-zoom="0.1">＋</button>
      </div>
      <div class="btnrow" style="margin-top:6px">
        <button id="btnResetUi">恢复默认设置</button>
        <button class="danger" id="btnQuit">退出桌宠</button>
      </div>
    </div>

    <div class="group collapsible collapsed">
      <div class="gtitle" data-toggle><span><span class="caret">▸</span>画质与性能</span><span class="tip">默认设置够用</span></div>
      <div class="body">
      <div class="row" style="padding-top:2px">
        <span class="label">状态挂件</span>${switchHTML(showStatus, 'statusOn')}
      </div>
      <div class="row">
        <span class="label">DSH 状态联动</span>${switchHTML(dshLinkOn, 'dshLink')}<span class="tip" id="dshLabel">检测中…</span>
      </div>
      <div class="hint" id="dshHint">桌宠只读 DSH 的会话日志；对方没装 DSH 时这里显示"未检测到"，其它功能正常</div>
      <div class="row">
        <span class="label">通用状态源</span>${switchHTML(stateGenericEnabled, 'genericOn')}
      </div>
      <div class="row">
        <span class="label">按 CPU 忙碌</span>${switchHTML(stateSystemEnabled, 'systemOn')}
      </div>
      <div class="hint" id="genericHint">没装 DSH 也能有反应：<b>pet-state.txt</b> 写一行关键词，或按下面的地址发 HTTP（两者共用上面这个开关；有 DSH 在用时它们会自动让路）</div>
      <div class="row"><span class="label">电脑清理</span><span class="tip">临时文件 / 缓存</span></div>
      <div class="btnrow"><button id="btnClean">打开清理面板</button><button id="btnHelp">使用说明</button><button id="btnMemo">备忘录</button></div>
      <div class="row"><span class="label">番茄钟</span></div>
      <div class="btnrow">
        <button data-pomo="25">25 分</button>
        <button data-pomo="45">45 分</button>
        <button data-pomo="0">停止</button>
      </div>
      <div class="row" style="margin-top:6px;border-top:1px solid rgba(255,255,255,.06);padding-top:8px">
        <span class="label">开机自启</span>${switchHTML(false, 'autoStart')}
      </div>
      <div class="row" style="margin-top:6px;border-top:1px solid rgba(255,255,255,.06);padding-top:8px">
        <span class="label">帧率上限 <span id="fpsLabel">${targetFps === 0 ? '不限' : targetFps}</span></span>
      </div>
      <div class="btnrow">
        <button data-fps="30">30</button>
        <button data-fps="45">45</button>
        <button data-fps="60">60</button>
        <button data-fps="0">不限</button>
      </div>
      <div class="row" style="margin-top:6px;border-top:1px solid rgba(255,255,255,.06);padding-top:8px">
        <span class="label">画质 <span class="tip" id="qualityLabel" style="font-size:11px;color:#5c7189">标准</span></span>
      </div>
      <div class="btnrow">
        <button data-quality="high">标准（4K）</button>
        <button data-quality="low">省显存（2K）</button>
      </div>
      <div class="row" style="margin-top:6px;border-top:1px solid rgba(255,255,255,.06);padding-top:8px">
        <span class="label">边缘柔化</span><span class="tip" id="softVal">${Math.round(edgeSoftness * 100)}</span>
      </div>
      <input type="range" class="rng" id="softRange" min="0" max="120" step="5"
             value="${Math.round(edgeSoftness * 100)}" style="--v:${Math.round(edgeSoftness / 1.2 * 100)}%">
      </div>
    </div>
    <div class="resizer r-se" data-dir="se"></div>
    <div class="resizer r-sw" data-dir="sw"></div>
    <div class="resizer r-ne" data-dir="ne"></div>
    <div class="resizer r-nw" data-dir="nw"></div>
  `;

  buildTunePanel();

  // 给折叠组编号：用来持久化「哪一组是收起的」（组顺序变了编号会变，够用）
  panelEl.querySelectorAll('.group').forEach((g, i) => { g.dataset.gid = 'g' + i; });
  buildPersonaPanel();   // 人设编辑器：动态挂载（在编号之后，不占主面板组编号）
  // 所有滑杆统一落盘（saveSoon 里有 400ms 防抖，拖动时不会疯狂写盘）
  panelEl.querySelectorAll('input.rng').forEach((r) => {
    r.addEventListener('input', () => UIStore.saveSoon());
  });
  // 关窗口前把最后一次改动同步刷进 settings.json（防抖没跑完就退出）
  window.addEventListener('beforeunload', () => UIStore.flush());

  const storyBtn = panelEl.querySelector('#btnStory');
  if (storyBtn) {
    storyBtn.addEventListener('click', async () => {
      setPanel(false);
      if (chatSession) chatClose();
      if (multiStory.on || multiMode) { try { await multiStoryToggle(false); } catch { /* ignore */ } }
      startStoryMode();   // 单人剧情（不再自动切多人剧场）
    });
  }
  // 弹出第二模型文件夹选择框并就地切换（取消/失败返回 false）
  const pickSecondModelInteractive = async () => {
    try {
      if (!(window.petApi && window.petApi.pickModelDir2)) return false;
      const pick = await window.petApi.pickModelDir2();
      if (!pick || !pick.ok) return false;
      const ok2 = await switchSecondModel(pick.token || '');
      if (!ok2) { try { if (storyUi && storyUi.step) storyUi.step.textContent = '第二模型加载失败：换一个模型文件夹试试'; } catch { /* ignore */ } }
      return ok2;
    } catch { return false; }
  };
  // 多人剧场：一键进多人剧场（双模型 + 聊天框）；设置用剧场自己的 ⋯（面板按模式切换）
  const multiBtn = panelEl.querySelector('#btnMultiStory');
  if (multiBtn) {
    multiBtn.addEventListener('click', async () => {
      setPanel(false);
      if (chatSession) chatClose();
      if (await enterMultiTheater()) return;
      // 没有第二模型（或加载失败）→ 弹模型文件夹选择框；取消时：在单人剧情里给提示，不在剧情则留在桌面
      if (await pickSecondModelInteractive()) {
        if (await enterMultiTheater()) return;
      } else if (story && storyUi && storyUi.step) {
        storyUi.step.textContent = '多人剧场需要第二个模型：再点一次「多人剧场」可重新选择模型文件夹';
      }
    });
  }
  const chatBtn = panelEl.querySelector('#btnChat');
  if (chatBtn) chatBtn.addEventListener('click', () => { setPanel(false); chatOpen(); });
  const rescanBtn = panelEl.querySelector('#btnRescanModel');
  if (rescanBtn) rescanBtn.addEventListener('click', () => refreshModelScan(true));
  const shadowRange = panelEl.querySelector('#shadowRange');
  const shadowVal = panelEl.querySelector('#shadowVal');
  if (shadowRange) {
    shadowRange.addEventListener('input', () => {
      const v = Math.max(0, Math.min(100, Number(shadowRange.value) || 0));
      multiplyShadowOpacity = v / 100;
      multiplyShadowMode = v > 0 ? 'all' : 'off';
      if (shadowVal) shadowVal.textContent = v + '%';
      shadowRange.style.setProperty('--v', v + '%');
      try { UIStore.saveSoon(); } catch { /* ignore */ }
    });
  }
  const talkRange = panelEl.querySelector('#talkRateRange');
  const talkVal = panelEl.querySelector('#talkRateVal');
  const hairRange = panelEl.querySelector('#hairInertiaRange');
  const hairVal = panelEl.querySelector('#hairInertiaVal');
  if (hairRange) {
    hairRange.addEventListener('input', () => {
      hairInertia = Math.max(0, Math.min(2, Number(hairRange.value) / 100));
      if (hairVal) hairVal.textContent = Math.round(hairInertia * 100) + '%';
      hairRange.style.setProperty('--v', Math.round(hairInertia * 50) + '%');
      try { UIStore.saveSoon(); } catch { /* ignore */ }
    });
  }
  if (talkRange) {
    talkRange.addEventListener('input', () => {
      mouthRate = Math.max(1.5, Math.min(8, Number(talkRange.value) / 10));
      if (talkVal) talkVal.textContent = mouthRate.toFixed(1) + ' 次/秒';
      talkRange.style.setProperty('--v', Math.round((mouthRate - 1.5) / 6.5 * 100) + '%');
      try { UIStore.saveSoon(); } catch { /* ignore */ }
    });
  }
  const talkFixedRange = panelEl.querySelector('#talkFixedRange');
  if (talkFixedRange) {
    talkFixedRange.addEventListener('input', () => {
      talkFixedSec = Math.max(0.5, Math.min(5, Number(talkFixedRange.value) / 10));
      syncTalkFixedUi();
      try { UIStore.saveSoon(); } catch { /* ignore */ }
    });
  }
  syncTalkFixedUi();
  const bondExprSel = panelEl.querySelector('#bondExprSel');
  if (bondExprSel) {
    bondExprSel.addEventListener('change', () => { bondExpr = bondExprSel.value || ''; try { UIStore.saveSoon(); } catch { /* ignore */ } });
  }
  panelEl.querySelector('#panelClose').addEventListener('click', () => setPanel(false));
  // 互动：羁绊进度条
  refreshBondUi();

  // DSH 联动状态（打开面板时刷新，面板开着时每 5 秒刷一次）
  refreshDshInfo();

  // 皮套目录：显示当前是哪个文件，按钮换目录（换完主进程会 reload）
  if (window.petApi && window.petApi.getModelInfo) {
    window.petApi.getModelInfo().then((m) => {
      const el = panelEl.querySelector('#modelLabel');
      if (el) el.textContent = m && m.ok ? '当前：' + m.name : '未设置（点下面选择）';
      const btn = panelEl.querySelector('#btnPickModel');
      if (btn) {
        btn.addEventListener('click', async () => {
          try {
            try { sessionStorage.setItem('pet.modelSwitched', '1'); } catch { /* ignore */ }
            const r = await window.petApi.pickModelDir();
            if (r && r.ok) location.reload();
            else if (r && r.error) { showDialog('切换模型失败', '<pre style="white-space:pre-wrap;color:#ffb4b4">' + escHTML(String(r.error)) + '</pre>'); say(r.error, 5000); }
          } catch { /* ignore */ }
        });
      }
    }).catch(() => {});
  } else {
    // 浏览器调试模式：选文件夹是桌面版功能，给明确提示而不是死按钮
    const btnNoApi = panelEl.querySelector('#btnPickModel');
    if (btnNoApi) {
      btnNoApi.addEventListener('click', () => {
        showDialog('浏览器调试模式', '<div style="line-height:1.9">浏览器里不能选皮套文件夹（那是桌面版功能）。<br><br>切模型用环境变量启动不同端口的 devserver：<br><code>PET_MODEL_DIR="D:\\…\\Mavuika" node devserver.js 8910</code><br>然后打开 http://127.0.0.1:8910/</div>');
      });
    }
  }

  panelEl.querySelector('#btnResetUi').addEventListener('click', async () => {
    log('恢复默认设置…');
    await UIStore.reset();
    location.reload();
  });
  panelEl.querySelector('#btnFrame').addEventListener('click', () => enterFrameMode());
  panelEl.querySelector('#btnQuit').addEventListener('click', () => {
    if (window.petApi && window.petApi.quit) window.petApi.quit();
  });
  panelEl.querySelectorAll('[data-frame-cmd]').forEach((b) => {
    b.addEventListener('click', () => setFraming(b.dataset.frameCmd));
  });
  const cropBtn = panelEl.querySelector('#btnBustCrop');
  if (cropBtn) cropBtn.addEventListener('click', () => startCropEdit());
  panelEl.querySelectorAll('[data-quality]').forEach((b) => {
    b.addEventListener('click', async () => {
      try {
        if (window.petApi && window.petApi.setQuality) {
          await window.petApi.setQuality(b.dataset.quality);
          location.reload();   // 重新加载模型（换贴图）
        } else {
          log('画质切换只在桌面版可用');
        }
      } catch (e) { console.warn(e); }
    });
  });
  const btnClean = panelEl.querySelector('#btnClean');
  if (btnClean) btnClean.addEventListener('click', () => { setPanel(false); openClean(); });
  panelEl.querySelectorAll('[data-pomo]').forEach((b) => {
    b.addEventListener('click', () => {
      const min = Number(b.dataset.pomo);
      if (min > 0) startPomo(min); else stopPomo();
    });
  });
  panelEl.querySelectorAll('[data-fps]').forEach((b) => {
    b.addEventListener('click', () => setFps(b.dataset.fps));
  });
  panelEl.querySelectorAll('[data-zoom]').forEach((b) => {
    b.addEventListener('click', () => setZoom(zoom + Number(b.dataset.zoom)));
  });

  // 笑容：预设按钮 + 三条滑杆
  panelEl.querySelectorAll('[data-smile-preset]').forEach((b) => {
    b.addEventListener('click', () => applySmilePreset(b.dataset.smilePreset));
  });
  const btnReloadExpr = panelEl.querySelector('#btnReloadExpr');
  if (btnReloadExpr) btnReloadExpr.addEventListener('click', () => { reloadExpressions(); });

  // AI 表情标签「试」预览、变更事件、折叠组弹出子卡片：统一走面板级事件委托（见 panelDelegatedClick / panelDelegatedChange）

  panelEl.querySelectorAll('input[data-smile]').forEach((r) => {
    r.addEventListener('input', () => setSmilePart(r.dataset.smile, Number(r.value) / 100));
  });

  // 边缘柔化
  const softRange = panelEl.querySelector('#softRange');
  if (softRange) {
    softRange.addEventListener('input', () => {
      const v = Number(softRange.value) / 100;
      edgeSoftness = v;
      softRange.style.setProperty('--v', (v * 100) + '%');
      const label = panelEl.querySelector('#softVal');
      if (label) label.textContent = String(Math.round(v * 100));
    });
  }

  const br = panelEl.querySelector('#bubbleRange');
  if (br) {
    br.addEventListener('input', () => {
      bubblePeriod = Number(br.value);
      br.style.setProperty('--v', ((bubblePeriod - 60) / 540 * 100) + '%');
      const el = panelEl.querySelector('#bubbleVal');
      if (el) el.textContent = bubblePeriod + 's';
    });
  }

  // 触发时间
  const wdr = panelEl.querySelector('#wanderDelayRange');
  if (wdr) {
    wdr.addEventListener('input', () => {
      wanderDelay = Number(wdr.value) * 1000;
      wdr.style.setProperty('--v', ((wdr.value - 2) / 18 * 100) + '%');
      const el = panelEl.querySelector('#wanderDelayVal');
      if (el) el.textContent = wdr.value + 's';
    });
  }
  const hdr = panelEl.querySelector('#hoverDelayRange');
  if (hdr) {
    hdr.addEventListener('input', () => {
      hoverDelay = Number(hdr.value) * 1000;
      hdr.style.setProperty('--v', ((hdr.value - 1) / 7 * 100) + '%');
      const el = panelEl.querySelector('#hoverDelayVal');
      if (el) el.textContent = hdr.value + 's';
    });
  }

  // 眼神飘 / 歪头 幅度
  const wanderRange = panelEl.querySelector('#wanderRange');
  if (wanderRange) {
    wanderRange.addEventListener('input', () => {
      wanderAmp = Number(wanderRange.value) / 100;
      wanderRange.style.setProperty('--v', wanderRange.value + '%');
      const el = panelEl.querySelector('#wanderVal');
      if (el) el.textContent = wanderRange.value;
    });
  }
  const tiltRange = panelEl.querySelector('#tiltRange');
  if (tiltRange) {
    tiltRange.addEventListener('input', () => {
      tiltAmp = Number(tiltRange.value);
      tiltRange.style.setProperty('--v', (tiltAmp / 40 * 100) + '%');
      const el = panelEl.querySelector('#tiltVal');
      if (el) el.textContent = tiltAmp + '°';
    });
  }

  // 头部跟随幅度
  const headRange = panelEl.querySelector('#headRange');
  if (headRange) {
    headRange.addEventListener('input', () => {
      const v = Number(headRange.value);
      headGain = v / 100;
      headRange.style.setProperty('--v', (v / 1.5) + '%');
      const label = panelEl.querySelector('#headVal');
      if (label) label.textContent = v + '%';
    });
  }

  // 视线追踪强度滑杆（0% = 完全不追踪）
  const gazeRange = panelEl.querySelector('#gazeRange');
  if (gazeRange) {
    gazeRange.addEventListener('input', () => {
      const v = Number(gazeRange.value);
      gazeGain = v / 100;
      gazeRange.style.setProperty('--v', v + '%');
      const label = panelEl.querySelector('#gazeVal');
      if (label) label.textContent = v + '%';
      if (v === 0) { gazeTarget.x = 0; gazeTarget.y = 0; gaze.x = 0; gaze.y = 0; }
    });
  }

  // 折叠组：点标题 → 在面板外弹出子卡片（内容搬过去，主面板不被撑长）；委托已统一绑在 panelDelegatedClick
  makePanelDraggable();
  makePanelResizable();
}

// 面板缩放：拖任意一个角，等比缩放（和 WPS 拖图片角一致）
let panelZoom = 1;

function makePanelResizable() {
  const grips = panelEl.querySelectorAll('.resizer');
  if (!grips.length) return;
  let rs = null;
  grips.forEach((grip) => {
    grip.addEventListener('pointerdown', (e) => {
      e.preventDefault(); e.stopPropagation();
      const dir = grip.dataset.dir || 'se';
      rs = {
        x: e.clientX, y: e.clientY, z: panelZoom,
        sx: dir.includes('e') ? 1 : -1,
        sy: dir.includes('s') ? 1 : -1,
      };
      try { grip.setPointerCapture(e.pointerId); } catch { /* ignore */ }
    });
  });
  window.addEventListener('pointermove', (e) => {
    if (!rs) return;
    // 往"远离面板中心"的方向拖 = 放大
    const d = (e.clientX - rs.x) * rs.sx + (e.clientY - rs.y) * rs.sy;
    const z = Math.max(0.65, Math.min(1.9, rs.z + d / 420));
    panelZoom = z;
    panelEl.style.zoom = String(z);
    UIStore.saveSoon();
  });
  window.addEventListener('pointerup', () => { if (rs) { rs = null; UIStore.saveSoon(); } });
}

// 让设置面板可以像窗口一样拖动，避免挡住模型
function makePanelDraggable() {
  let drag = null;
  panelEl.addEventListener('pointerdown', (e) => {
    // 点关闭按钮 / 缩放手柄时不要触发拖动（之前点 X 会把面板"拽"走）
    if (e.target.closest('.close') || e.target.closest('.resizer')) return;
    if (!e.target.closest('.title')) return;

    panelDragged = true;
    const z = panelZoom || 1;
    const r = panelEl.getBoundingClientRect();
    // 面板有 CSS zoom，style.left/top 是"未缩放"坐标，屏幕坐标要除以 z
    drag = { dx: (e.clientX - r.left) / z, dy: (e.clientY - r.top) / z };
    panelEl.style.left = r.left / z + 'px';
    panelEl.style.top = r.top / z + 'px';
    panelEl.style.right = 'auto';
  });
  window.addEventListener('pointermove', (e) => {
    if (!drag) return;
    const z = panelZoom || 1;
    const maxX = Math.max(0, innerWidth / z - panelEl.offsetWidth);
    const maxY = Math.max(0, innerHeight / z - 30);
    const x = Math.max(0, Math.min(maxX, e.clientX / z - drag.dx));
    const y = Math.max(0, Math.min(maxY, e.clientY / z - drag.dy));
    panelEl.style.left = x + 'px';
    panelEl.style.top = y + 'px';
    if (panelSubGroup) positionPanelSub();
  });
  window.addEventListener('pointerup', () => { drag = null; });
}

// ---------------- 设置子卡片：点折叠组 → 在面板外弹出内容卡片（不把主面板撑长） ----------------
let panelSubGroup = null;
let panelSubNodes = [];
function panelSubBox() { return document.getElementById('panelSub'); }
/** 组的内容所在容器：内容被搬进子卡片时返回子卡片，否则返回组本身（供动态组里的运行时查询用） */
function groupScope(group) {
  const sub = panelSubBox();
  if (sub && panelSubGroup === group) return sub;
  return group;
}
function closeGroupPop() {
  const sub = panelSubBox();
  if (!panelSubGroup) { if (sub) sub.classList.add('hidden'); return; }
  const g = panelSubGroup;
  const body = sub && sub.querySelector('#panelSubBody');
  if (body) {
    for (const n of panelSubNodes) {
      try { g.appendChild(n); } catch { /* ignore */ }
    }
    while (body.firstChild) body.removeChild(body.firstChild);
  }
  try { g.classList.remove('pop-open'); } catch { /* ignore */ }
  if (sub) sub.classList.add('hidden');
  panelSubGroup = null;
  panelSubNodes = [];
}
function openGroupPop(group) {
  const sub = panelSubBox();
  if (!sub || !group) return;
  if (panelSubGroup === group) { closeGroupPop(); return; }   // 再点同一张 = 收起
  if (panelSubGroup) closeGroupPop();
  const nodes = [];
  for (const ch of Array.from(group.children)) {
    if (ch.classList && ch.classList.contains('gtitle')) continue;
    nodes.push(ch);
  }
  if (!nodes.length) return;
  group.classList.add('collapsed');     // 主面板里的卡片始终保持收起，不撑长
  group.classList.add('pop-open');
  const body = sub.querySelector('#panelSubBody');
  body.innerHTML = '';
  for (const n of nodes) body.appendChild(n);
  const titleSpan = group.querySelector('.gtitle > span');
  const title = titleSpan ? titleSpan.textContent.replace(/[▸▶▼]/g, '').trim() : '设置';
  const tEl = sub.querySelector('#panelSubTitle');
  if (tEl) tEl.textContent = title;
  panelSubGroup = group;
  panelSubNodes = nodes;
  sub.classList.remove('hidden');
  positionPanelSub();
  try { syncSwitches(); } catch { /* ignore */ }
}
function positionPanelSub() {
  const sub = panelSubBox();
  if (!sub || !panelSubGroup) return;
  try {
    const z = panelZoom || 1;
    const r = panelEl.getBoundingClientRect();
    const w = (window.innerWidth || 460);
    const h = (window.innerHeight || 720);
    sub.style.zoom = String(z);
    sub.style.width = '292px';
    const visW = (sub.offsetWidth || 318) * z;          // 含内边距/边框
    const visH = 0;
    let vx;
    if (r.left >= visW + 16) vx = r.left - visW - 8;    // 主面板左边放得下 → 并排
    else vx = Math.max(8, Math.min(w - visW - 8, r.left));   // 否则盖在面板位置上
    const vy = Math.max(8, Math.min(h - 80, r.top));
    sub.style.left = (vx / z) + 'px';
    sub.style.top = (vy / z) + 'px';
    sub.style.right = 'auto';
  } catch { /* ignore */ }
}
/** 同时在主面板与弹出子卡片里查询（内容被搬进子卡片时也能同步/跑事件） */
function pQuery(sel) {
  const sub = document.getElementById('panelSub');
  return panelEl.querySelector(sel) || (sub ? sub.querySelector(sel) : null);
}
function pQueryAll(sel) {
  const out = Array.from(panelEl.querySelectorAll(sel));
  const sub = document.getElementById('panelSub');
  if (sub) out.push(...Array.from(sub.querySelectorAll(sel)));
  return out;
}
// 委托事件：内容可能被搬到子卡片里（事件不会冒泡到 #panel），所以两处都绑
function panelDelegatedClick(e) {
  const t = e.target && e.target.closest ? e.target : null;
  if (!t) return;
  const tryBtn = t.closest('.expr-try');
  if (tryBtn) { try { tryExpr(tryBtn.dataset.expr); } catch { /* ignore */ } return; }
  const title = t.closest('.gtitle[data-toggle]');
  if (title) {
    const g = title.closest('.group');
    if (g) openGroupPop(g);
  }
}
function panelDelegatedChange(e) {
  const input = e.target;
  // AI 表情标签输入（不是 data-key 开关）
  if (input && input.classList && input.classList.contains('expr-tag')) {
    exprTagSet(modelFileName, input.dataset.expr, String(input.value || '').trim());
    try { syncBWatermarkFromA(); } catch { /* ignore */ }
    return;
  }
  if (!(input instanceof HTMLInputElement) || !input.dataset.key) return;
  const [kind, ...rest] = input.dataset.key.split(':');
  const name = rest.join(':');
  if (kind === 'expr') {
    // 关掉某个表情时，如果它同时是 AI/自动挂的 autoExpr，也一并清掉（否则手动开关关了但模型还保持该表情）
    try {
      const resolvedName = (typeof resolveExprName === 'function' ? resolveExprName(name) : '') || name;
      if (!input.checked && autoExpr && (autoExpr === name || autoExpr === resolvedName)) autoExpr = null;
    } catch { /* ignore */ }
    setManualExpression(name, input.checked);
  }
  else if (kind === 'motion') setMotion(input.checked ? name : null);
  else if (kind === 'auto') setAutoMode(input.checked);
  else if (kind === 'smileOn') setSmile(input.checked);
  else if (kind === 'genericOn') setGenericSource({ enabled: input.checked });
  else if (kind === 'systemOn') setGenericSource({ system: input.checked });
  else if (kind === 'ruaOn' || kind === 'pokeOn' || kind === 'swingOn' || kind === 'swayOn' || kind === 'alarmsOn') {
    setInteractToggle(kind, input.checked);
  }
  else if (kind === 'tiltOn') tiltEnabled = input.checked;
  else if (kind === 'talkFixedOn') { talkFixedOn = input.checked; syncTalkFixedUi(); }
  else if (kind === 'toolGestureOn') toolGesture = input.checked;
  else if (kind === 'statusOn') { showStatus = input.checked; renderStatus(); }
  else if (kind === 'dshLink') {
    dshLinkOn = input.checked;
    if (!dshLinkOn) {
      // 关掉联动：立刻清掉 DSH 挂上的表情/姿态（不管自动模式开没开，否则"加载"会一直挂着）
      clearDshExpression();
      try { if (autoMode && manualExprs.size === 0) resetExpression(); } catch { /* ignore */ }
    }
  }
  else if (kind === 'bubbleOn') { bubbleEnabled = input.checked; if (!bubbleEnabled && bubbleEl) bubbleEl.classList.remove('show'); }
  else if (kind === 'autoStart') {
    if (window.petApi && window.petApi.setAutoStart) {
      window.petApi.setAutoStart(input.checked).catch(() => {});
    } else { log('开机自启只在桌面版可用'); input.checked = false; }
  }
  else if (kind === 'idleMotion') { if (input.checked) idleMotionPool.add(name); else idleMotionPool.delete(name); }
  else if (kind === 'idleExpr') { if (input.checked) idleExprPool.add(name); else idleExprPool.delete(name); }
  else if (kind === 'idleSmile') { if (input.checked) idleSmilePool.add(name); else idleSmilePool.delete(name); }
  UIStore.saveSoon();
}
// 绑定一次（面板与子卡片共用同一套委托；面板重建也不重复绑）
(function bindPanelDelegation() {
  if (panelEl && !panelEl.__delegated) {
    panelEl.__delegated = true;
    panelEl.addEventListener('click', panelDelegatedClick);
    panelEl.addEventListener('change', panelDelegatedChange);
  }
  const sub = panelSubBox();
  if (sub && !sub.__delegated) {
    sub.__delegated = true;
    sub.addEventListener('click', panelDelegatedClick);
    sub.addEventListener('change', panelDelegatedChange);
    const cl = sub.querySelector('#panelSubClose');
    if (cl) cl.addEventListener('click', () => closeGroupPop());
  }
})();

async function syncQualityLabel() {
  try {
    if (!window.petApi || !window.petApi.getSettings) return;
    const st = await window.petApi.getSettings();
    const asw = pQuery('input[data-key="autoStart"]');
    if (asw && st) asw.checked = !!st.autoStart;
    const el = pQuery('#qualityLabel');
    if (el) el.textContent = st && st.quality === 'low' ? '省显存 2K' : '标准 4K';
  } catch { /* ignore */ }
}

function syncSwitches() {
  if (!panelEl) return;
  pQueryAll('input[data-key]').forEach((input) => {
    const [kind, ...rest] = input.dataset.key.split(':');
    const name = rest.join(':');
    if (kind === 'tiltOn') input.checked = tiltEnabled;    else if (kind === 'bubbleOn') input.checked = bubbleEnabled;
    else if (kind === 'talkFixedOn') input.checked = talkFixedOn;
    else if (kind === 'toolGestureOn') input.checked = toolGesture;
    else if (kind === 'statusOn') input.checked = showStatus;
    else if (kind === 'dshLink') input.checked = dshLinkOn;
    else if (kind === 'idleMotion') input.checked = idleMotionPool.has(name);
    else if (kind === 'idleExpr') input.checked = idleExprPool.has(name);
    else if (kind === 'idleSmile') input.checked = idleSmilePool.has(name);
    else if (kind === 'expr') {
      // 让面板显示当前真正在生效的表情（AI/自动挂的 autoExpr 也点亮；关掉开关时上面的 change 会清 autoExpr）
      let resolvedName = name;
      try { resolvedName = resolveExprName(name) || name; } catch { /* ignore */ }
      input.checked = manualExprs.has(name) || manualExprs.has(resolvedName) || autoExpr === resolvedName || autoExpr === name;
    }
    else if (kind === 'motion') input.checked = manualMotion === name;
    else if (kind === 'auto') input.checked = autoMode;
    else if (kind === 'smileOn') input.checked = smileOn;
    else if (kind === 'genericOn') input.checked = stateGenericEnabled;
    else if (kind === 'systemOn') input.checked = stateSystemEnabled;
    else if (kind === 'ruaOn') input.checked = ruaEnabled;
    else if (kind === 'pokeOn') input.checked = pokeEnabled;
    else if (kind === 'swingOn') input.checked = swingEnabled;
    else if (kind === 'swayOn') input.checked = swayEnabled;
    else if (kind === 'alarmsOn') input.checked = alarmsEnabled;
  });
  syncTalkFixedUi();
  // AI 表情标签输入框回填（当前模型）：有自定义标签显示标签，否则 placeholder 显示默认（中文名自动可用）
  pQueryAll('.expr-tag').forEach((inp) => {
    const n = inp.dataset.expr;
    const stored = exprTagGet(modelFileName, n);
    inp.value = stored;
    inp.placeholder = stored ? '标签' : (/[\u4e00-\u9fa5]/.test(n) ? '默认：' + n : '标签');
  });
  const zl = pQuery('#zoomLabel');
  if (zl) zl.textContent = Math.round(zoom * 100) + '%';

  // 笑容区：显示/隐藏 + 三条滑杆的值与底色
  const sbox = pQuery('#smileBox');
  if (sbox) sbox.style.display = smileOn ? 'block' : 'none';
  ['mouth', 'eyes', 'brow'].forEach((k) => {
    const v = Math.round((smileValue[k] || 0) * 100);
    const r = pQuery('#smile_' + k);
    if (r) {
      r.value = String(v);
      r.style.setProperty('--v', ((v + 100) / 2).toFixed(0) + '%');
    }
    const l = pQuery('#smile_' + k + '_val');
    if (l) l.textContent = String(v);
  });

  const gr = pQuery('#gazeRange');
  if (gr) {
    const v = Math.round(gazeGain * 100);
    gr.value = String(v);
    gr.style.setProperty('--v', v + '%');
    const gv = pQuery('#gazeVal');
    if (gv) gv.textContent = v + '%';
  }
}

let dshInfoTimer = null;
// 通用状态源（主进程侧的开关，缓存一份给面板显示）
let stateGenericEnabled = true;
let stateSystemEnabled = false;

/** 面板里显示 DSH 联动状态：没装 DSH 的电脑上也要一眼看懂 */
async function refreshDshInfo() {
  const lab = panelEl && pQuery('#dshLabel');
  const hint = panelEl && pQuery('#dshHint');
  if (!lab) return;
  if (!window.petApi || !window.petApi.getDshInfo) { lab.textContent = '仅桌面版可查'; return; }
  try {
    const d = await window.petApi.getDshInfo();
    if (!d) { lab.textContent = '未知'; return; }
    let state;
    if (!d.exists) state = '未检测到 DSH';
    else if (!d.files) state = '目录在，但没有会话日志';
    else if (d.lastEventAgoMs >= 0 && d.lastEventAgoMs < 60000) state = '已连接（刚刚有事件）';
    else if (d.lastEventAgoMs >= 0) state = '已连接（' + Math.max(1, Math.round(d.lastEventAgoMs / 60000)) + ' 分钟前有事件）';
    else state = '已连接（等事件中）';
    lab.textContent = state;
    // rua 调试（面板开着时随 5 秒刷新）——排查手势问题用
    const rd = pQuery('#ruaDbg');
    if (rd && window.pet && window.pet.ruaInfo) {
      const ri = window.pet.ruaInfo();
      const ld = ri.lastDown;
      rd.textContent = 'rua 状态：' + (ri.active ? '抚摸中' : (ri.pending ? '长按判定中' : '待机'))
        + '｜开关 ' + (ri.enabled ? '开' : '关') + '｜自动模式 ' + (ri.autoMode ? '开' : '关')
        + (ld ? ('｜上次按下 y=' + ld.y + '（头部比例 ' + Number(ld.rel).toFixed(2) + (ld.hit ? ' 命中' : ' 未命中') + '）') : '｜还没按过');
    }
    if (hint) {
      hint.textContent = '会话目录：' + d.dir + '（' + (d.files || 0) + ' 个日志，解码 ' + d.decoder + '）'
        + (d.exists ? '' : ' —— 这台机器没装 DSH 就只会一直空闲，其它功能都正常');
    }
    // 通用状态源
    const g = d.generic || null;
    const gh = pQuery('#genericHint');
    if (g) {
      stateGenericEnabled = !!g.enabled;
      stateSystemEnabled = !!g.system;
      if (gh) {
        let line = '';
        if (!g.enabled) {
          line = '已关闭（打开后才能用文件/HTTP 控制）';
        } else {
          line = '文件：' + g.file + (g.fileExists ? '' : '（还没有，新建即可）');
          if (g.http) line += '　HTTP：POST ' + g.http;
          if (g.last && g.last.at) {
            const ago = Math.max(0, Math.round((Date.now() - g.last.at) / 1000));
            line += '　最近：' + g.last.phase + (g.last.source ? '(' + g.last.source + ')' : '') + ' ' + ago + ' 秒前';
          }
        }
        gh.textContent = line;
      }
      syncSwitches();
    }
  } catch (e) {
    lab.textContent = '读取失败';
  }
}

/** 改通用状态源开关（存主进程的 settings.json） */
async function setGenericSource(patch) {
  try {
    const r = window.petApi && window.petApi.setGenericState
      ? await window.petApi.setGenericState(patch) : null;
    if (r) { stateGenericEnabled = !!r.enabled; stateSystemEnabled = !!r.system; }
    refreshDshInfo();
  } catch { /* ignore */ }
}

function setPanel(open) {
  panelOpen = open;
  panelEl.classList.toggle('hidden', !open);
  if (open) {
    setIgnore(false);
    syncSwitches();
    applyAnchor(true);   // 打开就贴回桌宠旁边
    refreshDshInfo();
    if (dshInfoTimer) clearInterval(dshInfoTimer);
    dshInfoTimer = setInterval(refreshDshInfo, 5000);
  } else {
    closeGroupPop();     // 关面板时顺手收起弹出的子卡片（内容还回组里）
    panelDragged = false;
    if (dshInfoTimer) { clearInterval(dshInfoTimer); dshInfoTimer = null; }
    // 关面板 = 退出"微调覆盖"：否则滑杆值会一直压着视线/头部跟随
    if (tuneOn) tuneOn = false;
    dbgParams = null;
  }
}

// ---------------- 边框调整 ----------------
let savedBounds = null;
let frameColor = '#4c9aff';

async function enterFrameMode() {
  if (!window.petApi || !window.petApi.getBounds) {
    log('边框调整需要在桌面版里用');
    return;
  }
  setPanel(false);
  savedBounds = await window.petApi.getBounds();
  frameMode = true;
  setIgnore(false);
  renderFrameBar();
  applyFrameColor(frameColor);
  frameUI.classList.remove('hidden');
}

function renderFrameBar() {
  const colors = ['#4c9aff', '#39d98a', '#ffd166', '#ff6b6b'];
  frameBar.innerHTML = colors.map((c) => `<div class="swatch" data-color="${c}" style="background:${c}"></div>`).join('')
    + `<button id="frCancel">取消</button><button class="ok" id="frOk">确定</button>`;
  frameBar.querySelectorAll('.swatch').forEach((s) => {
    s.addEventListener('click', () => {
      frameColor = s.dataset.color;
      applyFrameColor(frameColor);
      frameBar.querySelectorAll('.swatch').forEach((x) => x.classList.toggle('active', x.dataset.color === frameColor));
    });
  });
  frameBar.querySelector('#frCancel').addEventListener('click', exitFrameModeCancel);
  frameBar.querySelector('#frOk').addEventListener('click', exitFrameModeOk);
}

function applyFrameColor(c) {
  frameUI.style.setProperty('--fc', c);
  frameBar.querySelectorAll('.swatch').forEach((x) => x.classList.toggle('active', x.dataset.color === c));
}

async function exitFrameModeOk() {
  frameMode = false;
  frameUI.classList.add('hidden');
  savedBounds = null;
  layout();
  log('边框已固定');
}

async function exitFrameModeCancel() {
  if (savedBounds) await window.petApi.setBounds(savedBounds);
  frameMode = false;
  frameUI.classList.add('hidden');
  savedBounds = null;
  layout();
  log('已还原边框');
}

// 拖动 8 个把手调整窗口
(function bindFrameHandles() {
  let drag = null;
  frameUI.querySelectorAll('.handle').forEach((h) => {
    h.addEventListener('mousedown', (e) => {
      e.preventDefault();
      e.stopPropagation();
      drag = { edge: h.dataset.edge, x: e.screenX, y: e.screenY };
      h.setPointerCapture && h.setPointerCapture(e.pointerId);
    });
  });
  window.addEventListener('mousemove', (e) => {
    if (!drag) return;
    const dx = e.screenX - drag.x;
    const dy = e.screenY - drag.y;
    if (!dx && !dy) return;
    drag.x = e.screenX;
    drag.y = e.screenY;
    window.petApi.resizeBy({ edge: drag.edge, dx, dy });
  });
  window.addEventListener('mouseup', () => { drag = null; });
})();

// ---------------- 互动：戳戳 / 甩晕 / 羁绊 / 到点提醒 ----------------
// 参考 DeepFish 的互动思路（戳不同部位有反应、拖快了会晕、羁绊随陪伴成长；摸头已按用户反馈移除），
// 但全部复用现有资产（22 个表情 + 8 个动作 + 气泡 + 参数），不引入任何新资源。

const BOND_LEVELS = [
  { at: 0, name: '初识' },
  { at: 20, name: '磨合' },
  { at: 60, name: '同频' },
  { at: 140, name: '默契' },
  { at: 300, name: '羁绊' },
];

const PET_LINES = {
  pokeHead: ['唔…别点脑袋啦', '敲傻了怎么办', '头会晕的呀'],
  pokeBody: ['呀！', '痒……', '戳我做什么呀'],
  pokeLow: ['那里不能戳！', '喂喂喂——', '讨厌啦'],
  swing: ['晕…晕了…', '别甩啦我要吐了', '转得我眼冒金星'],
  hover: ['在看什么呀？', '需要帮忙吗？', '我就在附近哦'],
  ruaStart: ['呼…', '唔…好放松', '再揉揉…'],
  ruaEnd: ['呼啊…', '好啦好啦～', '嘿嘿…'],
  petShort: ['嘿嘿…', '唔…谢谢', '唔…有点意犹未尽'],
  petMid: ['唔…真会按', '这个力度刚好', '嗯…喜欢'],
  petLong: ['呼…要化掉了', '别走嘛…', '这么喜欢我呀'],
  pokeEar: ['耳、耳朵！', '别捏耳朵啦', '抖——'],
  pokeHair: ['别弄乱头发嘛', '刚梳好的！', '发丝会翘起来的'],
  pokeSkirt: ['裙、裙子！', '呀！别掀', '下面不能看！'],
  pokeTail: ['尾巴别乱拽！', '呀——尾巴！', '尾巴是敏感部位…'],
  sleepYawn: ['唔啊…好困', '困了…', '眼皮好重…'],
  sleepZzz: ['Zzz…', '呼…呼…'],
  wakeSurprise: ['！', '唔…！', '谁！'],
  wakeYawn: ['啊——欠…', '唔…睡得好香'],
  wakeLine: ['唔…你回来啦', '刚睡着呢…', '……我才没睡'],
  alarmLunch: ['到饭点了，去吃点东西吧。', '中午了，先垫垫肚子。'],
  alarmDinner: ['天黑了，晚饭别忘了。', '该吃晚饭啦。'],
  alarmSleep: ['很晚了，该睡了。', '剩下的明天再说，快去睡。'],
  alarmLate: ['到点了，快去睡吧。', '再不睡我要生气了。'],
};

// 人设/气泡台词：默认大肥鱼（PET_LINES / IDLE_LINES）；可按模型用 profile.json 的 lines 覆盖。
// profile 文件：<模型目录>/profile.json = { "lines": { "pokeHead": ["…"], "idle": "单句也行" } }
// 语义：键存在 → 整键替换（可预测）；键缺失 → 用默认。没有 profile.json → 全默认（大肥鱼）。
let personaLines = null;
function getLines(key) {
  const ov = personaLines && personaLines[key];
  if (Array.isArray(ov) && ov.length) return ov;
  if (typeof ov === 'string' && ov) return [ov];
  if (key === 'idle') return IDLE_LINES;
  return PET_LINES[key] || [];
}
function pickLine(key) {
  const arr = getLines(key);
  if (!arr || !arr.length) return '';
  return arr[Math.floor(Math.random() * arr.length)];
}
async function loadPersonaProfile() {
  personaLines = null;
  personaExprMap = null;
  personaMotionMap = null;
  personaAliasMap = null;
  personaRawProfile = null;
  personaHideParts = null;
  try {
    const r = await fetch('/model/profile.json');
    if (r.ok) {
      const j = await r.json();
      if (j && typeof j === 'object' && !Array.isArray(j)) {
        personaRawProfile = j;
        const lines = j.lines;
        if (lines && typeof lines === 'object' && !Array.isArray(lines)) {
          personaLines = lines;
          log('人设台词覆盖：' + Object.keys(lines).length + ' 组（profile.json）');
        }
        // 语义桥接（P3-3）：大肥鱼词表 → 本模型真实资源
        if (j.exprMap && typeof j.exprMap === 'object' && !Array.isArray(j.exprMap)) personaExprMap = j.exprMap;
        if (j.motionMap && typeof j.motionMap === 'object' && !Array.isArray(j.motionMap)) personaMotionMap = j.motionMap;
        // 参数别名（P4）：角色 → 本模型参数 ID 候选表（优先于内建）
        if (j.aliases && typeof j.aliases === 'object' && !Array.isArray(j.aliases)) personaAliasMap = j.aliases;
        // 需要隐藏的部件（如作者模型带黑方块瑕疵件）
        if (Array.isArray(j.hideParts)) personaHideParts = j.hideParts.map(String);
      }
    }
  } catch { /* 没有 profile.json → 默认（大肥鱼） */ }
  syncPersonaEditor();
}

// P3-3：语义名 → 本模型真实表情/动作名（profile.json exprMap/motionMap 桥接；没有映射就原样查）
let personaExprMap = null;
let personaMotionMap = null;
let personaAliasMap = null;     // P4：角色 → 参数 ID 候选表（profile.json aliases，优先于内建）
let personaRawProfile = null;   // profile.json 原始内容（编辑器保存时保留未编辑的键）
// RoleMap：标准参数角色 → 候选 ID（标准 ID 优先，其后是实测别名）。
// 别名来自 Mavuika 实测：它用 BodyAngleX / HAIR_LX1 / OpenEYESmile 等命名而非标准 ID。
// 有 profile.json 时先读别名再回落标准 ID（P4 AliasProfile）。
// ⚠ 存在性判定必须用「ID ∈ 参数表」（见 scanModel）：
//   getParameterIndex(id) 对不存在的 ID 返回越界幽灵索引（≥ 参数总数）而非 -1，>= 0 恒真。
const ROLES = {
  '眼睛开合': ['ParamEyeLOpen', 'ParamEyeROpen'],
  '眼珠': ['ParamEyeBallX', 'ParamEyeBallY'],
  '笑眼': ['EyeSmile', 'OpenEYESmile', 'LEYESmile', 'REYESmile', 'ParamEyeLSmile', 'ParamEyeRSmile'],
  '嘴部表情': ['ParamMouthForm', 'MouthSmile_L', 'MouthSmile_R'],
  '张嘴': ['ParamMouthOpenY'],
  '眉毛': ['ParamBrowLY', 'ParamBrowRY', 'ParamBrowLAngle', 'ParamBrowRAngle'],
  '头部角度': ['ParamAngleX', 'ParamAngleY', 'ParamAngleZ'],
  '身体角度': ['ParamBodyAngleX', 'ParamBodyAngleY', 'BodyAngleX', 'BodyAngleY'],
  // P4 细粒度角色：让 profile.json 别名能精确落到 OV 字段（分轴，避免 X/Y 互相顶替）
  '头部角度X': ['ParamAngleX'],
  '头部角度Y': ['ParamAngleY'],
  '头部角度Z': ['ParamAngleZ'],
  '身体角度X': ['ParamBodyAngleX', 'BodyAngleX'],
  '身体角度Y': ['ParamBodyAngleY', 'BodyAngleY'],
  '身体角度Z': ['ParamBodyAngleZ', 'BodyAngleZ'],
  '嘴型': ['ParamMouthForm'],
  '眼睛开合L': ['ParamEyeLOpen'],
  '眼睛开合R': ['ParamEyeROpen'],
  '呼吸参数': ['ParamBreath'],
  '肩膀': ['ShoulderY', 'ShoulderZ'],
  '头发摆动': ['SideHairX1', 'SideHairX2', 'FrontHairZ', 'FrontHairX1', 'HAIR_LX1', 'HAIR_RX1'],
  '裙摆': ['SkirtX1', 'SkirtX2'],
  '尾巴': ['Param_Angle_Rotation86', 'Param_Angle_Rotation88'],
  '兽耳': ['REar3'],
};
/** P4：角色有效候选 = 自定义别名（优先）+ 内建（ROLES） */
function roleCandidates(role) {
  const custom = (personaAliasMap && Array.isArray(personaAliasMap[role])) ? personaAliasMap[role].map(String) : [];
  const builtin = ROLES[role] || [];
  return custom.concat(builtin);
}
function mapDict(map, name) {
  const hit = map && Object.prototype.hasOwnProperty.call(map, name) ? map[name] : null;
  return typeof hit === 'string' && hit ? hit : null;
}
/** 用 AI 表情标签（面板「表情控制」里给英文/编号表情起的标签）反查本模型的表情原名 */
function exprNameByTag(tag) {
  try {
    const t = String(tag || '').trim();
    if (!t) return '';
    const list = expressionNames();
    for (const n of list) {
      if (!n) continue;
      const stored = exprTagGet(modelFileName, n);
      const label = stored || (/[\u4e00-\u9fa5]/.test(n) ? n : '');
      if (label && label === t) return n;
    }
  } catch { /* ignore */ }
  return '';
}
/** 表情名解析：
 *  1) 先去 profile.json 的 exprMap 桥接（语义名 → 本模型名）
 *  2) 直接是模型表情原名 → 用它
 *  3) 是「表情控制」里配的表情标签（如 脸红 → expression3）→ 用它对应的原名
 *  当前模型没有该表情时返回''（调用方据此跳过，避免无效 404 与静默无效） */
function resolveExprName(name) {
  const raw = String(name || '').trim();
  if (!raw) return '';
  const mapped = mapDict(personaExprMap, raw) || raw;
  try {
    const names = expressionNames();
    if (names.indexOf(mapped) >= 0) return mapped;
    const byTag = exprNameByTag(mapped);
    if (byTag && names.indexOf(byTag) >= 0) return byTag;
    return '';
  } catch { return mapped; }   // 模型 API 不可用（测试桩等）→ 放行，保持旧行为
}
/** 动作名解析：同理 */
function resolveMotionName(name) {
  const raw = String(name || '').trim();
  if (!raw) return '';
  const mapped = mapDict(personaMotionMap, raw) || raw;
  try {
    return motionNames().indexOf(mapped) >= 0 ? mapped : '';
  } catch { return mapped; }   // 模型 API 不可用（测试桩等）→ 放行，保持旧行为
}

// ---------------- 聊天（A1：OpenAI 兼容传输层） ----------------
// 配置：桌面走 settings.json 的 llm 段（主进程）；浏览器调试走 localStorage 'desk-pet:llm'
// 调用：桌面走主进程 pet:llmChat（无 CORS 限制）；浏览器调试回退为直接 fetch（需服务端 CORS）
let llmConfig = { baseUrl: '', apiKey: '', model: '', temperature: 0.85, maxTokens: 512, timeoutMs: 60000 };
async function loadLlmConfig() {
  try {
    if (window.petApi && window.petApi.getLlm) {
      const r = await window.petApi.getLlm();
      if (r && r.ok && r.llm) Object.assign(llmConfig, r.llm);
    } else if (typeof localStorage !== 'undefined') {
      const raw = KV.get('desk-pet:llm');
      if (raw) Object.assign(llmConfig, JSON.parse(raw));
    }
  } catch { /* ignore */ }
}
async function saveLlmConfig(patch) {
  Object.assign(llmConfig, patch || {});
  try {
    if (window.petApi && window.petApi.setLlm) await window.petApi.setLlm(patch || {});
    else if (typeof localStorage !== 'undefined') KV.set('desk-pet:llm', JSON.stringify(llmConfig));
  } catch { /* ignore */ }
  return Object.assign({}, llmConfig);
}
/** 发一轮对话：messages = [{role:'system'|'user'|'assistant', content}] */
async function llmChat(messages, opts) {
  const o = Object.assign({}, llmConfig, opts || {});
  if (!o.baseUrl) return { ok: false, error: '没配置 API 地址' };
  if (!o.model) return { ok: false, error: '没填模型名：DeepSeek 填 deepseek-chat，OpenAI 填 gpt-4o-mini 之类' };
  const payload = { baseUrl: o.baseUrl, apiKey: o.apiKey, model: o.model, messages, temperature: o.temperature, maxTokens: o.maxTokens, timeoutMs: o.timeoutMs };
  if (window.petApi && window.petApi.llmChat) return window.petApi.llmChat(payload);
  // 浏览器调试回退：直接 fetch
  try {
    const url = String(o.baseUrl).replace(/\/+$/, '') + '/chat/completions';
    const resp = await fetch(url, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', ...(o.apiKey ? { Authorization: 'Bearer ' + o.apiKey } : {}) },
      body: JSON.stringify({ model: o.model || undefined, messages, temperature: o.temperature, max_tokens: o.maxTokens, stream: false }),
    });
    const j = await resp.json();
    if (!resp.ok) return { ok: false, error: 'HTTP ' + resp.status + ': ' + ((j && j.error && j.error.message) || '') };
    const content = j.choices && j.choices[0] && j.choices[0].message ? String(j.choices[0].message.content || '') : '';
    return { ok: true, content };
  } catch (e) { return { ok: false, error: e.message }; }
}

/** 获取可用模型列表（OpenAI 兼容 GET {baseUrl}/models） */
async function llmModels(payload) {
  const p = payload || {};
  if (window.petApi && window.petApi.llmModels) return window.petApi.llmModels(p);
  // 浏览器调试回退：直接 fetch（需服务端 CORS）
  try {
    const url = String(p.baseUrl || '').replace(/\/+$/, '') + '/models';
    const resp = await fetch(url, { headers: p.apiKey ? { Authorization: 'Bearer ' + p.apiKey } : {} });
    const j = await resp.json();
    if (!resp.ok) return { ok: false, error: 'HTTP ' + resp.status + ': ' + ((j && j.error && j.error.message) || '') };
    const list = Array.isArray(j.data) ? j.data : (Array.isArray(j.models) ? j.models : []);
    const ids = list.map((m) => m && (m.id || m.name)).filter(Boolean);
    return { ok: true, models: [...new Set(ids)] };
  } catch (e) { return { ok: false, error: e.message }; }
}

// ---------------- 聊天（A2：界面 + 人设 + 历史；按模型隔离） ----------------
let chatSession = null;      // 打开时非空
let chatExprOn = (() => { try { return KV.get('desk-pet:chat.expr') !== '0'; } catch { return true; } })();
let chatUi = null;
let chatCfg = { name: '', desc: '', style: '', greeting: '', freePrompt: '', bg: 'dark' };
let chatUserAvatar = (() => { try { return KV.get('desk-pet:chat.avatar.user') || ''; } catch { return ''; } })();
let chatSessCfg = null;      // 当前聊天会话自己的设置：人设/背景/头像/API/动作开关（切换会话随之切换）
let chatHist = [];
let chatBusy = false;
const CHAT_BG_PRESETS = {
  dark: 'radial-gradient(120% 90% at 50% 32%, rgba(26,34,52,.93), rgba(6,8,14,.975))',
  warm: 'radial-gradient(120% 90% at 50% 32%, rgba(64,44,38,.94), rgba(20,12,10,.98))',
  gradient: 'linear-gradient(160deg, rgba(24,34,66,.96), rgba(8,10,20,.985))',
  black: 'rgba(0,0,0,.97)',
};
function chatKey(suffix) { return 'desk-pet:chat.' + suffix + '.' + (modelFileName || 'default'); }
function chatCfgLoad() {
  try {
    const raw = KV.get(chatKey('cfg'));
    if (raw) chatCfg = Object.assign(chatCfg, JSON.parse(raw));
  } catch { /* ignore */ }
  if (!chatCfg.name) chatCfg.name = modelFileName || '她';
}
function chatCfgSave() {
  try { KV.set(chatKey('cfg'), JSON.stringify(chatCfg)); } catch { /* ignore */ }
}
// ---- 会话级设置：每个会话一份（旧共享 cfg 会迁移进每个旧会话，之后互不影响） ----
function chatSessCfgKey(id) { return 'desk-pet:chat.scfg.' + (modelFileName || 'default') + '.' + id; }
function chatDefaultSessCfg() {
  return { name: '', desc: '', style: '', greeting: '', freePrompt: '', bg: 'dark', avatarChar: '', avatarUser: '', api: null, exprOn: true };
}
function chatSessApi() {
  const a = (chatSessCfg && chatSessCfg.api && typeof chatSessCfg.api === 'object') ? chatSessCfg.api : {};
  return {
    baseUrl: String(a.baseUrl != null ? a.baseUrl : (llmConfig.baseUrl || '')).trim(),
    apiKey: String(a.apiKey != null ? a.apiKey : (llmConfig.apiKey || '')).trim(),
    model: String(a.model != null ? a.model : (llmConfig.model || '')).trim(),
  };
}
function chatSessCfgSave() {
  if (!chatSessionId || !chatSessCfg) return;
  try { KV.set(chatSessCfgKey(chatSessionId), JSON.stringify(chatSessCfg)); } catch { /* ignore */ }
}
function chatSessCfgMigrateAll() {
  let legacy = {};
  try { const raw = KV.get(chatKey('cfg')); if (raw) legacy = JSON.parse(raw) || {}; } catch { /* ignore */ }
  let legacyAvatarChar = '';
  try { legacyAvatarChar = KV.get(chatKey('avatar')) || ''; } catch { /* ignore */ }
  const legacyApi = { baseUrl: llmConfig.baseUrl || '', apiKey: llmConfig.apiKey || '', model: llmConfig.model || '' };
  for (const s of chatSessions) {
    if (!s || !s.id) continue;
    try {
      const k = chatSessCfgKey(s.id);
      if (KV.get(k)) continue;
      const cfg = chatDefaultSessCfg();
      cfg.name = legacy.name || modelFileName || '她';
      cfg.desc = legacy.desc || '';
      cfg.style = legacy.style || '';
      cfg.greeting = legacy.greeting || '';
      cfg.freePrompt = legacy.freePrompt || '';
      cfg.bg = legacy.bg || 'dark';
      cfg.avatarChar = legacyAvatarChar || '';
      cfg.avatarUser = chatUserAvatar || '';
      cfg.api = legacyApi;
      cfg.exprOn = chatExprOn;
      KV.set(k, JSON.stringify(cfg));
    } catch { /* ignore */ }
  }
}
function chatSessCfgLoad() {
  try { if (!chatSessions.length && typeof chatSessionsInit === 'function') chatSessionsInit(); } catch { /* ignore */ }
  chatSessCfgMigrateAll();
  const cfg = chatDefaultSessCfg();
  try {
    const raw = chatSessionId ? KV.get(chatSessCfgKey(chatSessionId)) : '';
    if (raw) Object.assign(cfg, JSON.parse(raw));
  } catch { /* ignore */ }
  if (!cfg.api || typeof cfg.api !== 'object') cfg.api = { baseUrl: '', apiKey: '', model: '' };
  chatSessCfg = cfg;
  chatExprOn = cfg.exprOn !== false;
  return cfg;
}
function chatSessCfgApplyUi() {
  try { chatApplyBg(); } catch { /* ignore */ }
  try { chatRefreshAvatarUi(); } catch { /* ignore */ }
  try { chatRenderTitle(); } catch { /* ignore */ }
  try { if (chatUi && chatUi.settings && chatUi.settings.style.display !== 'none') chatFillCfgForm(); } catch { /* ignore */ }
}
function chatHistLoad() {
  chatHist = [];
  try {
    const raw = chatSessionId ? KV.get(chatSessHistKey(chatSessionId)) : null;
    if (raw) { const a = JSON.parse(raw); if (Array.isArray(a)) chatHist = a; }
  } catch { /* ignore */ }
}
function chatHistSave() {
  let cut = 0;
  try {
    if (!chatSessionId) chatSessionsInit();
    const over = chatHist.length - 200;
    if (over > 0) {
      cut = over;
      histArchiveAppend(chatArchiveKey(), chatHist.splice(0, over));   // 剪切归档（不丢完整历史）
    }
    KV.set(chatSessHistKey(chatSessionId), JSON.stringify(chatHist));
  } catch { /* ignore */ }
  return cut;
}

// ---- 单聊会话：一个模型可以有多个会话，每个会话一份 hist（≤200）+ 归档；旧版 chat.hist/chat.archive 自动迁移成 legacy 会话 ----
let chatSessions = [];
let chatSessionId = '';
function chatCurKey() { return chatKey('cur'); }
function chatSessHistKey(id) { return chatKey('sess') + '.' + id; }
function chatArcPrefixKey() { return 'desk-pet:chat.archive.' + (modelFileName || 'default'); }
function chatSessArcKey(id) { return 'desk-pet:chat.arc.' + (modelFileName || 'default') + '.' + id; }
/** 当前会话的归档 key（超过 200 条剪切到这里；桌面 → <userData>/data 文件） */
function chatArchiveKey() { return chatSessionId ? chatSessArcKey(chatSessionId) : chatArcPrefixKey(); }
function histArchiveAppend(key, items) {
  if (!items || !items.length) return;
  try {
    if (window.petApi && typeof window.petApi.histAppend === 'function') {
      window.petApi.histAppend(key, JSON.stringify(items));   // 主进程追加写文件，渲染层不把整个归档读进来
      return;
    }
  } catch { /* ignore */ }
  try {
    const cur = JSON.parse(localStorage.getItem(key) || '[]');
    const arr = Array.isArray(cur) ? cur : [];
    arr.push(...items);
    localStorage.setItem(key, JSON.stringify(arr));
  } catch { /* ignore */ }
}
function chatSessTitleFrom(msgs, fallback) {
  try {
    for (const m of msgs || []) {
      if (m && (m.role === 'user' || m.role === 'assistant') && String(m.content || '').trim()) {
        const t = String(m.content).replace(/\s+/g, ' ').trim();
        return t.length > 16 ? t.slice(0, 16) + '…' : t;
      }
    }
  } catch { /* ignore */ }
  return fallback || '新会话';
}
function chatSessionsSave() {
  try { KV.set(chatKey('sessions'), JSON.stringify(chatSessions)); } catch { /* ignore */ }
}
function chatCurSess() { return chatSessions.find((s) => s && s.id === chatSessionId) || null; }
function chatSessionsInit() {
  chatSessions = [];
  try {
    const raw = KV.get(chatKey('sessions'));
    if (raw) { const a = JSON.parse(raw); if (Array.isArray(a)) chatSessions = a.filter((s) => s && s.id); }
  } catch { /* ignore */ }
  if (!chatSessions.length) {
    let legacy = [];
    try {
      const r = KV.get(chatKey('hist'));
      if (r) { const a = JSON.parse(r); if (Array.isArray(a)) legacy = a; }
    } catch { /* ignore */ }
    let legacyArc = null;
    try { legacyArc = KV.get(chatArcPrefixKey()); } catch { /* ignore */ }
    const now = Date.now();
    if (legacy.length) {
      const id = 'legacy';
      try { KV.set(chatSessHistKey(id), JSON.stringify(legacy)); } catch { /* ignore */ }
      if (legacyArc != null) { try { KV.set(chatSessArcKey(id), legacyArc); } catch { /* ignore */ } }
      chatSessions.push({ id, title: chatSessTitleFrom(legacy, '旧会话'), createdAt: now, updatedAt: now });
      try { KV.del(chatKey('hist')); KV.del(chatArcPrefixKey()); } catch { /* ignore */ }
    } else {
      if (legacyArc != null) { try { KV.del(chatArcPrefixKey()); } catch { /* ignore */ } }
      chatSessions.push({ id: 's' + now, title: '新会话', createdAt: now, updatedAt: now });
    }
    chatSessionId = chatSessions[0].id;
    chatSessionsSave();
  } else {
    let cur = '';
    try { cur = KV.get(chatCurKey()) || ''; } catch { /* ignore */ }
    chatSessionId = (cur && chatSessions.some((s) => s.id === cur)) ? cur : chatSessions[chatSessions.length - 1].id;
  }
  try { KV.set(chatCurKey(), chatSessionId); } catch { /* ignore */ }
  chatHistLoad();
}
/** 每次发消息刷新会话 updatedAt；新会话拿第一句用户话当标题 */
function chatTouchSession(text) {
  const s = chatCurSess();
  if (!s) return;
  s.updatedAt = Date.now();
  if ((!s.title || s.title === '新会话') && !s.renamed && text) s.title = chatSessTitleFrom([{ role: 'user', content: text }], '新会话');
  chatSessionsSave();
}
/** 空会话首次打开/新建时插入开场白（每个会话只插一次，靠 greeted 标记） */
function chatEnsureGreeting() {
  const s = chatCurSess();
  if (!s || chatHist.length || !chatSessCfg.greeting) return;
  if (s.greeted) return;
  s.greeted = true;
  chatHist.push({ role: 'assistant', content: chatSessCfg.greeting });
  chatHistSave();
  chatSessionsSave();
  if (chatUi) chatRender();
}
function chatNewSession() {
  if (!chatSessions.length) chatSessionsInit();
  if (!chatSessCfg) chatSessCfgLoad();
  const now = Date.now();
  let id = 's' + now;
  while (chatSessions.some((s) => s.id === id)) id += 'x';
  // 新会话复制当前会话的设置作为起点（人设/背景/头像/API）；之后各改各的，互不影响
  const cfg = Object.assign(chatDefaultSessCfg(), chatSessCfg ? JSON.parse(JSON.stringify(chatSessCfg)) : {});
  try { KV.set(chatSessCfgKey(id), JSON.stringify(cfg)); } catch { /* ignore */ }
  chatSessions.push({ id, title: '新会话', createdAt: now, updatedAt: now });
  chatSessionId = id;
  chatSessionsSave();
  try { KV.set(chatCurKey(), id); } catch { /* ignore */ }
  chatHist = [];
  chatSessCfg = cfg;
  chatExprOn = cfg.exprOn !== false;
  chatSessCfgApplyUi();
  chatRender();
  chatRenderTitle();
  chatEnsureGreeting();
  return id;
}
function chatSwitchSession(id) {
  if (!id || id === chatSessionId || !chatSessions.some((s) => s.id === id)) return false;
  chatSessionId = id;
  try { KV.set(chatCurKey(), id); } catch { /* ignore */ }
  chatHistLoad();
  chatSessCfgLoad();             // 切回会话时恢复它自己的人设/背景/头像/API
  chatSessCfgApplyUi();
  chatRender();
  chatRenderTitle();
  chatEnsureGreeting();
  return true;
}
/** 重命名会话（不改排序/更新时间；手动改名后不再被"第一句话"自动覆盖） */
function chatRenameSession(id, name) {
  const s = chatSessions.find((x) => x && x.id === id);
  if (!s) return false;
  const t = String(name == null ? '' : name).replace(/\s+/g, ' ').trim().slice(0, 30);
  if (!t) return false;
  s.title = t;
  s.renamed = true;
  chatSessionsSave();
  if (id === chatSessionId) chatRenderTitle();
  return true;
}
function chatDeleteSession(id) {
  const idx = chatSessions.findIndex((s) => s.id === id);
  if (idx < 0) return false;
  const prevCfg = chatSessCfg ? JSON.parse(JSON.stringify(chatSessCfg)) : null;
  chatSessions.splice(idx, 1);
  try { KV.del(chatSessHistKey(id)); KV.del(chatSessArcKey(id)); KV.del(chatSessCfgKey(id)); } catch { /* ignore */ }
  if (!chatSessions.length) {
    const now = Date.now();
    const nid = 's' + now;
    chatSessions.push({ id: nid, title: '新会话', createdAt: now, updatedAt: now });
    if (prevCfg) { try { KV.set(chatSessCfgKey(nid), JSON.stringify(prevCfg)); } catch { /* ignore */ } }
  }
  if (id === chatSessionId) {
    chatSessionId = chatSessions[Math.min(idx, chatSessions.length - 1)].id;
    try { KV.set(chatCurKey(), chatSessionId); } catch { /* ignore */ }
    chatHistLoad();
    chatSessCfgLoad();
    chatSessCfgApplyUi();
    chatRender();
    chatRenderTitle();
    chatEnsureGreeting();
  }
  chatSessionsSave();
  return true;
}
/** 会话完整消息（归档的旧记录 + 当前 200 条） */
function chatFullMessages(id) {
  let live = [];
  let arc = [];
  try { const r = KV.get(chatSessHistKey(id)); if (r) { const a = JSON.parse(r); if (Array.isArray(a)) live = a; } } catch { /* ignore */ }
  try { const r = KV.get(chatSessArcKey(id)); if (r) { const a = JSON.parse(r); if (Array.isArray(a)) arc = a; } } catch { /* ignore */ }
  return arc.concat(live);
}
function safeFilePart(s) { return String(s || '').replace(/[\\/:*?"<>|\r\n]+/g, ' ').trim().slice(0, 30) || '记录'; }
function downloadJsonFile(name, data) {
  try {
    const blob = new Blob([JSON.stringify(data, null, 2)], { type: 'application/json' });
    const a = document.createElement('a');
    a.href = URL.createObjectURL(blob);
    a.download = name;
    document.body.appendChild(a);
    a.click();
    setTimeout(() => { URL.revokeObjectURL(a.href); a.remove(); }, 800);
    return true;
  } catch { return false; }
}
function chatExportSession() {
  if (!chatSessionId) return { ok: false, error: '没有会话' };
  const s = chatCurSess();
  const data = {
    format: 'dsh-pet-chat', version: 1, kind: 'chat',
    model: modelFileName || '',
    title: s ? s.title : '会话',
    exportedAt: new Date().toISOString(),
    persona: { name: chatSessCfg.name || '', desc: chatSessCfg.desc || '', style: chatSessCfg.style || '' },
    messages: chatFullMessages(chatSessionId),
  };
  const ok = downloadJsonFile('聊天记录-' + safeFilePart(data.title) + '.json', data);
  return ok ? { ok: true, count: data.messages.length } : { ok: false, error: '导出失败' };
}
function chatImportData(text) {
  let data;
  try { data = typeof text === 'string' ? JSON.parse(text) : text; } catch (e) { return { ok: false, error: '不是有效的 JSON：' + e.message }; }
  if (!data || !Array.isArray(data.messages)) return { ok: false, error: '文件里没有 messages 数组' };
  const msgs = [];
  for (const m of data.messages) {
    if (!m || (m.role !== 'user' && m.role !== 'assistant') || typeof m.content !== 'string') continue;
    msgs.push({ role: m.role, content: m.content });
  }
  if (!msgs.length) return { ok: false, error: '没有可导入的聊天消息' };
  if (!chatSessions.length) chatSessionsInit();
  const now = Date.now();
  let id = 's' + now;
  while (chatSessions.some((s) => s.id === id)) id += 'x';
  const live = msgs.slice(-200);
  const older = msgs.slice(0, Math.max(0, msgs.length - 200));
  try {
    if (older.length) KV.set(chatSessArcKey(id), JSON.stringify(older));
    KV.set(chatSessHistKey(id), JSON.stringify(live));
  } catch (e) { return { ok: false, error: '保存失败：' + e.message }; }
  const title = String(data.title || chatSessTitleFrom(msgs, '导入的会话')).slice(0, 24);
  const cfg = Object.assign(chatDefaultSessCfg(), chatSessCfg ? JSON.parse(JSON.stringify(chatSessCfg)) : {});
  if (data.persona && typeof data.persona === 'object') {
    if (typeof data.persona.name === 'string' && data.persona.name.trim()) cfg.name = data.persona.name.trim();
    if (typeof data.persona.desc === 'string') cfg.desc = data.persona.desc;
    if (typeof data.persona.style === 'string') cfg.style = data.persona.style;
  }
  try { KV.set(chatSessCfgKey(id), JSON.stringify(cfg)); } catch { /* ignore */ }
  chatSessions.push({ id, title, createdAt: now, updatedAt: now, greeted: true });
  chatSessionId = id;
  chatSessionsSave();
  try { KV.set(chatCurKey(), id); } catch { /* ignore */ }
  chatHist = live;
  chatSessCfg = cfg;
  chatExprOn = cfg.exprOn !== false;
  chatSessCfgApplyUi();
  chatRender();
  chatRenderTitle();
  return { ok: true, title, count: msgs.length };
}
function chatSystemPrompt() {
  if (chatSessCfg.freePrompt) return String(chatSessCfg.freePrompt);
  const name = chatSessCfg.name || modelFileName || '她';
  const words = chatExprOn ? aiActionWordsForPrompt() : [];
  return '你是"' + name + '"' + (chatSessCfg.desc ? '。' + chatSessCfg.desc : '') + '\n' +
    (chatSessCfg.style ? '说话风格：' + chatSessCfg.style + '\n' : '') +
    '规则：\n' +
    '1. 用中文回复，日常口语，每次 1~2 句（最多 3 句），不要列表/标题/代码块。\n' +
    (words.length
      ? '2. 可以用〔动作〕表达情绪/状态，只能从这些里选：' + words.join('、') + '（「恢复默认」= 清掉当前表情回到默认状态）。用户直接要求做某个表情/动作时，必须从上面选最接近的一个，用〔词表里的标签〕写进回复正文（标签不会显示给用户）；括号里不要写别的东西。\n'
      : '2. 不要写〔动作〕，只说话。\n') +
    '3. 不要复述用户的话，不要解释自己是 AI。';
}
function chatBuildUi() {
  if (chatUi) return chatUi;
  const backdrop = document.createElement('div');
  backdrop.id = 'chatBackdrop';
  backdrop.style.cssText = 'position:fixed;inset:0;z-index:-1;display:none';
  const box = document.createElement('div');
  box.id = 'chatBox';
  box.style.cssText = 'position:fixed;left:9px;right:9px;bottom:9px;height:62%;min-height:280px;z-index:9;display:none;flex-direction:column;' +
    'background:linear-gradient(180deg,rgba(18,24,36,.96),rgba(9,12,19,.985));' +
    'border:1px solid rgba(127,212,255,.35);border-radius:16px;color:#e6eefc;' +
    'font:13.5px/1.6 system-ui,"Microsoft YaHei",sans-serif;box-shadow:0 10px 34px rgba(0,0,0,.55);overflow:hidden';
  box.innerHTML =
    '<div id="chatResize" style="position:absolute;left:0;right:0;top:0;height:7px;cursor:ns-resize;z-index:2"></div>' +
    '<div style="display:flex;align-items:center;justify-content:space-between;padding:8px 12px 6px">' +
      '<span id="chatTitle" style="font-size:12px;color:#7fd4ff;letter-spacing:1px;flex:1;min-width:0;overflow:hidden;text-overflow:ellipsis;white-space:nowrap">聊天</span>' +
      '<span style="display:flex;gap:4px">' +
        '<button id="chatSessBtn" title="会话：新建 / 切换 / 导出 / 导入">会话</button>' +
        '<button id="chatSettingsBtn" title="聊天设置">⋯</button>' +
        '<button id="chatClose" title="关闭聊天">✕</button>' +
      '</span>' +
    '</div>' +
    '<div id="chatSettings" style="display:none;background:rgba(10,14,22,.97);border:1px solid rgba(127,212,255,.25);border-radius:10px;padding:8px 10px;margin:0 10px 6px;font-size:11.5px;color:#c7d6ef;max-height:62%;overflow-y:auto">' +
      '<div style="color:#7fd4ff;margin-bottom:4px">API（OpenAI 兼容；本地模型如 Ollama 填 http://127.0.0.1:11434/v1）</div>' +
      '<div style="color:#8fa3bf;font-size:10.5px;line-height:1.5;margin-bottom:5px">人设 / 背景 / 头像 / API / 动作开关都<b>按当前会话各自保存</b>；新建会话会复制当前会话设置作为起点。这里的 API 保存时也会同步为全局默认（多人剧场 A/B 的独立 API 留空时继续用它）。</div>' +
      '<div style="display:flex;gap:6px;flex-wrap:wrap;align-items:center;margin-bottom:4px">' +
        '<span>地址</span><input id="chatApiBase" placeholder="https://api.openai.com/v1" style="flex:1;min-width:140px">' +
        '<span>模型</span><input id="chatApiModel" list="chatModelList" placeholder="gpt-4o-mini" style="width:110px"><datalist id="chatModelList"></datalist>' +
        '<button id="chatFetchModels" title="从当前 API 获取可用模型列表">获取模型</button>' +
      '</div>' +
      '<div style="display:flex;gap:6px;align-items:center;margin-bottom:8px">' +
        '<span>密钥</span><input id="chatApiKey" type="password" placeholder="sk-…（本地模型可留空）" style="flex:1"><button id="chatApiKeyClear" title="一键清除密钥" style="padding:0 8px">✕</button>' +
      '</div>' +
      '<div style="color:#7fd4ff;margin-bottom:4px">聊天背景</div>' +
      '<div style="display:flex;gap:4px;flex-wrap:wrap;margin-bottom:8px">' +
        '<button data-chatbg="dark">深色</button><button data-chatbg="warm">暖色</button>' +
        '<button data-chatbg="gradient">渐变</button><button data-chatbg="black">纯黑</button>' +
        '<button id="chatBgPick">选图…</button><button id="chatBgClear">默认</button>' +
      '</div>' +
      '<div style="color:#7fd4ff;margin-bottom:4px">聊天头像</div>' +
      '<div style="display:flex;flex-direction:column;gap:7px;margin-bottom:8px">' +
        '<div style="display:flex;align-items:center;gap:8px;flex-wrap:wrap">' +
          '<span id="chatAvatarCharPreview" style="display:inline-flex;width:40px;height:40px;flex:none"></span>' +
          '<span style="min-width:76px">她的头像<div id="chatAvatarCharStatus" style="color:#8fa3bf;font-size:10.5px">默认头像</div></span>' +
          '<button id="chatAvatarCharPick">选择图片</button><button id="chatAvatarCharClear">清除</button>' +
        '</div>' +
        '<div style="display:flex;align-items:center;gap:8px;flex-wrap:wrap">' +
          '<span id="chatAvatarUserPreview" style="display:inline-flex;width:40px;height:40px;flex:none"></span>' +
          '<span style="min-width:76px">我的头像<div id="chatAvatarUserStatus" style="color:#8fa3bf;font-size:10.5px">默认头像</div></span>' +
          '<button id="chatAvatarUserPick">选择图片</button><button id="chatAvatarUserClear">清除</button>' +
        '</div>' +
        '<div style="color:#8fa3bf;font-size:10.5px;line-height:1.5">支持从本机选图（自动居中裁成圆形头像、压缩保存）；“我的头像”全模型共用，“她的头像”按当前模型保存。</div>' +
      '</div>' +
      '<div style="color:#7fd4ff;margin-bottom:4px">人物人设（本模型）</div>' +
      '<div style="display:flex;gap:6px;align-items:center;margin-bottom:4px"><span>名字</span><input id="chatName" style="flex:1"></div>' +
      '<textarea id="chatDesc" rows="2" placeholder="身份 / 性格描述（例：蓝发鲸鱼女仆，温柔有点屑、会撒娇）" style="width:100%;box-sizing:border-box;margin-bottom:4px;background:rgba(255,255,255,.06);color:#e6eefc;border:1px solid rgba(110,170,255,.28);border-radius:6px;padding:4px 6px;font:11.5px system-ui"></textarea>' +
      '<textarea id="chatStyle" rows="2" placeholder="说话风格（例：口语化、爱用「啦」「嘛」、偶尔毒舌）" style="width:100%;box-sizing:border-box;margin-bottom:4px;background:rgba(255,255,255,.06);color:#e6eefc;border:1px solid rgba(110,170,255,.28);border-radius:6px;padding:4px 6px;font:11.5px system-ui"></textarea>' +
      '<textarea id="chatGreeting" rows="2" placeholder="开场白（第一次打开聊天时她说的一句，可留空）" style="width:100%;box-sizing:border-box;margin-bottom:6px;background:rgba(255,255,255,.06);color:#e6eefc;border:1px solid rgba(110,170,255,.28);border-radius:6px;padding:4px 6px;font:11.5px system-ui"></textarea>' +
      '<label style="display:flex;align-items:center;gap:5px;margin-bottom:4px"><input id="chatFreePromptToggle" type="checkbox"> 自由编辑 system prompt</label>' +
      '<label style="display:flex;align-items:center;gap:5px;margin-bottom:4px" title="开启：提示词附上可用动作词表，回复里的〔脸红〕〔挥手〕等会被执行；关闭：不带词表也不执行，省一点 token"><input id="chatExprCtrl" type="checkbox"> 让 AI 用〔动作〕按聊天控制表情（省 token 可关）</label>' +
      '<textarea id="chatFreePrompt" rows="3" placeholder="自由 system prompt（勾选后生效，替换上面的自动拼装）" style="width:100%;box-sizing:border-box;display:none;background:rgba(255,255,255,.06);color:#e6eefc;border:1px solid rgba(110,170,255,.28);border-radius:6px;padding:4px 6px;font:11.5px system-ui"></textarea>' +
      '<div style="display:flex;gap:6px;margin-top:6px"><button id="chatSaveCfg">保存设置</button><button id="chatClearHist">清空记录</button><span id="chatCfgMsg" style="color:#7fb2e8;align-self:center"></span></div>' +
    '</div>' +
    '<div id="chatSessPanel" style="display:none;background:rgba(10,14,22,.97);border:1px solid rgba(127,212,255,.25);border-radius:10px;padding:8px 10px;margin:0 10px 6px;font-size:11.5px;color:#c7d6ef;max-height:50%;overflow-y:auto">' +
      '<div style="display:flex;gap:6px;flex-wrap:wrap;margin-bottom:6px"><button id="chatSessNew">＋ 新建会话</button><button id="chatSessExport">导出当前</button><button id="chatSessImport">导入…</button></div>' +
      '<div id="chatSessList" style="display:flex;flex-direction:column;gap:3px"></div>' +
      '<div id="chatSessMsg" style="color:#7fb2e8;min-height:14px;margin-top:4px"></div>' +
      '<div style="color:#8fa3bf;font-size:10.5px;line-height:1.5">点会话切换；每个模型各自的会话都在本机（见使用说明「数据文件夹」）。导入/导出为 JSON。</div>' +
    '</div>' +
    '<div id="chatList" style="flex:1;overflow-y:auto;padding:2px 12px 8px;display:flex;flex-direction:column;gap:8px"></div>' +
    '<div style="display:flex;gap:6px;padding:8px 12px 10px;border-top:1px solid rgba(255,255,255,.08)">' +
      '<input id="chatInput" placeholder="和她说点什么…（Enter 发送）" style="flex:1;background:rgba(255,255,255,.07);color:#e6eefc;border:1px solid rgba(110,170,255,.3);border-radius:9px;padding:7px 10px;font:13px system-ui;outline:none">' +
      '<button id="chatSend">发送</button>' +
    '</div>';
  const file = document.createElement('input');
  file.type = 'file';
  file.accept = 'image/*';
  file.style.display = 'none';
  document.body.appendChild(file);
  const avatarFile = document.createElement('input');
  avatarFile.type = 'file';
  avatarFile.accept = 'image/*';
  avatarFile.style.display = 'none';
  document.body.appendChild(avatarFile);
  const style = document.createElement('style');
  style.textContent = '#chatBox button{border:1px solid rgba(255,255,255,.16);background:#232c40;color:#e6eefc;' +
    'border-radius:8px;padding:2px 9px;font:12px system-ui;cursor:pointer}' +
    '#chatBox button:hover{background:#2c3854;border-color:#7fd4ff}' +
    '#chatBox button:disabled{opacity:.5;cursor:default}' +
    '#chatBox input,#chatBox textarea{font:11.5px system-ui}' +
    '.chat-avatar{width:32px;height:32px;border-radius:50%;flex:none;display:flex;align-items:center;justify-content:center;overflow:hidden;background:#2e4f82;color:#f2f7ff;font-weight:700;font-size:13px;user-select:none;line-height:1}' +
    '.chat-avatar.user{background:#336fb3}' +
    '.chat-avatar.preview{width:40px;height:40px;font-size:16px}' +
    '.chat-avatar img{width:100%;height:100%;object-fit:cover;display:block}';
  document.head.appendChild(style);
  document.body.appendChild(backdrop);
  document.body.appendChild(box);
  chatUi = {
    backdrop, box, file, avatarFile, avatarTarget: '',
    list: box.querySelector('#chatList'),
    input: box.querySelector('#chatInput'),
    send: box.querySelector('#chatSend'),
    settings: box.querySelector('#chatSettings'),
    sessPanel: box.querySelector('#chatSessPanel'),
    title: box.querySelector('#chatTitle'),
  };
  // 标题栏可拖动窗口
  try { enableWinDrag(box.children[1]); } catch { /* ignore */ }
  box.querySelector('#chatClose').addEventListener('click', () => chatClose());
  box.querySelector('#chatSettingsBtn').addEventListener('click', () => {
    const el = chatUi.settings;
    el.style.display = el.style.display === 'none' ? 'block' : 'none';
    if (el.style.display === 'block') {
      if (chatUi.sessPanel) chatUi.sessPanel.style.display = 'none';
      chatFillCfgForm();
    }
  });
  // 会话面板：新建 / 切换 / 导出 / 导入
  const chatSessMsg = (t) => { try { const el = box.querySelector('#chatSessMsg'); if (el) el.textContent = String(t || ''); } catch { /* ignore */ } };
  const chatSessBtn = box.querySelector('#chatSessBtn');
  if (chatSessBtn) chatSessBtn.addEventListener('click', () => {
    const el = chatUi.sessPanel;
    if (!el) return;
    el.style.display = el.style.display === 'none' ? 'block' : 'none';
    if (el.style.display === 'block') {
      if (chatUi.settings) chatUi.settings.style.display = 'none';
      chatSessMsg('');
      chatRenderSessions();
    }
  });
  box.querySelector('#chatSessNew').addEventListener('click', () => {
    if (chatBusy) { chatSessMsg('等这条回复完再操作'); return; }
    chatNewSession();
    chatRenderSessions();
    chatSessMsg('已新建会话');
  });
  box.querySelector('#chatSessExport').addEventListener('click', () => {
    const r = chatExportSession();
    chatSessMsg(r.ok ? ('已导出（' + r.count + ' 条）') : ('导出失败：' + r.error));
  });
  box.querySelector('#chatSessImport').addEventListener('click', () => {
    if (chatBusy) { chatSessMsg('等这条回复完再操作'); return; }
    try {
      const inp = document.createElement('input');
      inp.type = 'file';
      inp.accept = '.json,application/json';
      inp.addEventListener('change', () => {
        const f = inp.files && inp.files[0];
        if (!f) return;
        const reader = new FileReader();
        reader.onload = () => {
          const r = chatImportData(String(reader.result || ''));
          if (r.ok) { chatRenderSessions(); chatSessMsg('已导入会话：' + r.title + '（' + r.count + ' 条）'); }
          else chatSessMsg('导入失败：' + r.error);
        };
        reader.readAsText(f);
      });
      inp.click();
    } catch { chatSessMsg('导入失败'); }
  });
  box.querySelector('#chatFreePromptToggle').addEventListener('change', (e) => {
    box.querySelector('#chatFreePrompt').style.display = e.target.checked ? 'block' : 'none';
  });
  box.querySelector('#chatExprCtrl').addEventListener('change', (e) => {
    chatExprOn = !!e.target.checked;
    if (chatSessCfg) chatSessCfg.exprOn = chatExprOn;
    chatSessCfgSave();
    try { KV.set('desk-pet:chat.expr', chatExprOn ? '1' : '0'); } catch { /* ignore */ }
  });
  box.querySelectorAll('[data-chatbg]').forEach((b) => b.addEventListener('click', () => {
    chatSessCfg.bg = b.dataset.chatbg;
    chatApplyBg();
    chatSessCfgSave();
  }));
  box.querySelector('#chatBgPick').addEventListener('click', () => chatUi.file.click());
  chatUi.file.addEventListener('change', () => {
    const f = chatUi.file.files && chatUi.file.files[0];
    if (!f) return;
    const reader = new FileReader();
    reader.onload = () => {
      try {
        const img = new Image();
        img.onload = () => {
          // 压到 1280 宽以内再存（文件也不宜太大；1280 宽 JPEG 约几百 KB）
          const maxW = 1280;
          const scale = Math.min(1, maxW / img.width);
          const c = document.createElement('canvas');
          c.width = Math.round(img.width * scale);
          c.height = Math.round(img.height * scale);
          c.getContext('2d').drawImage(img, 0, 0, c.width, c.height);
          chatSessCfg.bg = 'img:' + c.toDataURL('image/jpeg', 0.82);
          chatApplyBg();
          chatSessCfgSave();
        };
        img.src = String(reader.result || '');
      } catch { /* ignore */ }
    };
    reader.readAsDataURL(f);
  });
  box.querySelector('#chatBgClear').addEventListener('click', () => {
    chatSessCfg.bg = 'dark';
    chatApplyBg();
    chatSessCfgSave();
  });
  avatarFile.addEventListener('change', () => {
    const f = avatarFile.files && avatarFile.files[0];
    const target = chatUi.avatarTarget;
    avatarFile.value = '';
    if (!f) return;
    chatSetAvatarFromFile(target === 'user', f);
  });
  const pickChatAvatar = (isUser) => {
    chatUi.avatarTarget = isUser ? 'user' : 'char';
    chatUi.avatarFile.click();
  };
  box.querySelector('#chatAvatarCharPick').addEventListener('click', () => pickChatAvatar(false));
  box.querySelector('#chatAvatarUserPick').addEventListener('click', () => pickChatAvatar(true));
  box.querySelector('#chatAvatarCharClear').addEventListener('click', () => chatSetAvatar(false, ''));
  box.querySelector('#chatAvatarUserClear').addEventListener('click', () => chatSetAvatar(true, ''));
  box.querySelector('#chatSaveCfg').addEventListener('click', () => {
    chatSessCfg.name = box.querySelector('#chatName').value.trim();
    chatSessCfg.desc = box.querySelector('#chatDesc').value.trim();
    chatSessCfg.style = box.querySelector('#chatStyle').value.trim();
    chatSessCfg.greeting = box.querySelector('#chatGreeting').value.trim();
    const freeT = box.querySelector('#chatFreePromptToggle').checked;
    chatSessCfg.freePrompt = freeT ? box.querySelector('#chatFreePrompt').value : '';
    chatSessCfg.api = {
      baseUrl: box.querySelector('#chatApiBase').value.trim(),
      apiKey: box.querySelector('#chatApiKey').value.trim(),
      model: box.querySelector('#chatApiModel').value.trim(),
    };
    chatSessCfgSave();
    // 全局 API 继续同步保存：多人剧场 A 的「全局默认 API」仍在这里改，单聊按会话各自的 api 快照走
    saveLlmConfig({
      baseUrl: box.querySelector('#chatApiBase').value.trim(),
      apiKey: box.querySelector('#chatApiKey').value.trim(),
      model: box.querySelector('#chatApiModel').value.trim(),
    }).catch(() => { /* ignore */ });
    const modelVal = box.querySelector('#chatApiModel').value.trim();
    chatCfgMsg(modelVal ? '已保存' : '已保存（模型名空着：DeepSeek 填 deepseek-chat）');
    chatRenderTitle();
    chatRefreshAvatarUi();
    try { chatRender(); } catch { /* ignore */ }
  });
  box.querySelector('#chatClearHist').addEventListener('click', () => {
    chatHist = [];
    chatHistSave();
    KV.del(chatArchiveKey());   // 清空记录 = 当前 200 条 + 归档的旧记录一起清掉
    chatRender();
    chatCfgMsg('记录已清空');
  });
  const chatKeyClear = box.querySelector('#chatApiKeyClear');
  if (chatKeyClear) {
    chatKeyClear.addEventListener('click', () => {
      const k = box.querySelector('#chatApiKey');
      if (k) k.value = '';
      if (chatSessCfg) {
        chatSessCfg.api = {
          baseUrl: box.querySelector('#chatApiBase').value.trim(),
          apiKey: '',
          model: box.querySelector('#chatApiModel').value.trim(),
        };
        chatSessCfgSave();
      }
      saveLlmConfig({
        baseUrl: box.querySelector('#chatApiBase').value.trim(),
        apiKey: '',
        model: box.querySelector('#chatApiModel').value.trim(),
      }).catch(() => { /* ignore */ });
      chatCfgMsg('密钥已清除');
    });
  }
  chatUi.input.addEventListener('keydown', (e) => {
    if (e.key === 'Enter' && !e.shiftKey) { e.preventDefault(); chatSend(); }
  });
  chatUi.send.addEventListener('click', () => chatSend());
  // 获取可用模型列表（OpenAI 兼容 /models）
  const fetchModelsBtn = box.querySelector('#chatFetchModels');
  if (fetchModelsBtn) {
    fetchModelsBtn.addEventListener('click', async () => {
      const base = box.querySelector('#chatApiBase').value.trim();
      const key = box.querySelector('#chatApiKey').value.trim();
      if (!base) { chatCfgMsg('先填 API 地址'); return; }
      chatCfgMsg('获取中…');
      const r = await llmModels({ baseUrl: base, apiKey: key });
      if (r && r.ok && r.models && r.models.length) {
        box.querySelector('#chatModelList').innerHTML = r.models.map((m) => '<option value="' + escHTML(m) + '"></option>').join('');
        const mi = box.querySelector('#chatApiModel');
        if (!mi.value) mi.value = r.models[0];
        chatCfgMsg('已获取 ' + r.models.length + ' 个模型，点模型框选择');
      } else {
        chatCfgMsg('获取失败：' + ((r && r.error) || '未知'));
      }
    });
  }
  // 聊天框高度拖拽（顶部把手）
  const handle = box.querySelector('#chatResize');
  if (handle) {
    let rz = null;
    handle.addEventListener('pointerdown', (e) => {
      e.preventDefault();
      e.stopPropagation();
      rz = { startY: e.clientY, startH: box.getBoundingClientRect().height };
      try { handle.setPointerCapture(e.pointerId); } catch { /* ignore */ }
    });
    handle.addEventListener('pointermove', (e) => {
      if (!rz) return;
      const h = Math.max(180, Math.min(window.innerHeight - 24, rz.startH + (rz.startY - e.clientY)));
      box.style.height = Math.round(h) + 'px';
    });
    const endRz = () => {
      if (!rz) return;
      rz = null;
      try { chatCfg.boxH = Math.round(box.getBoundingClientRect().height); chatCfgSave(); } catch { /* ignore */ }
    };
    handle.addEventListener('pointerup', endRz);
    handle.addEventListener('pointercancel', endRz);
  }
  return chatUi;
}
function chatCfgMsg(t) {
  try {
    const el = chatUi && chatUi.box.querySelector('#chatCfgMsg');
    if (el) { el.textContent = t; setTimeout(() => { el.textContent = ''; }, 1800); }
  } catch { /* ignore */ }
}
function chatFillCfgForm() {
  if (!chatUi) return;
  const q = (sel) => chatUi.box.querySelector(sel);
  const api = chatSessApi();
  q('#chatApiBase').value = api.baseUrl;
  q('#chatApiModel').value = api.model;
  q('#chatApiKey').value = api.apiKey;
  q('#chatName').value = chatSessCfg.name || '';
  q('#chatDesc').value = chatSessCfg.desc || '';
  q('#chatStyle').value = chatSessCfg.style || '';
  q('#chatGreeting').value = chatSessCfg.greeting || '';
  q('#chatFreePromptToggle').checked = !!chatSessCfg.freePrompt;
  q('#chatFreePrompt').value = chatSessCfg.freePrompt || '';
  q('#chatFreePrompt').style.display = chatSessCfg.freePrompt ? 'block' : 'none';
  const exprCb = q('#chatExprCtrl');
  if (exprCb) exprCb.checked = chatExprOn;
  chatRefreshAvatarUi();
}
function chatApplyBg() {
  if (!chatUi) return;
  const bg = chatSessCfg.bg || 'dark';
  if (bg.indexOf('img:') === 0) {
    chatUi.backdrop.style.background = 'url(' + JSON.stringify(bg.slice(4)) + ') center/cover no-repeat';
  } else {
    chatUi.backdrop.style.background = CHAT_BG_PRESETS[bg] || CHAT_BG_PRESETS.dark;
  }
}
function chatRenderTitle() {
  if (!chatUi) return;
  const s = chatCurSess();
  chatUi.title.textContent = '聊天 · ' + (chatSessCfg.name || modelFileName || '她') + (s && s.title ? ' · ' + s.title : '');
}
function fmtSessTime(ts) {
  try {
    const d = new Date(ts || Date.now());
    const p = (n) => (n < 10 ? '0' : '') + n;
    return (d.getMonth() + 1) + '-' + p(d.getDate()) + ' ' + p(d.getHours()) + ':' + p(d.getMinutes());
  } catch { return ''; }
}
/** 渲染聊天会话列表（会话面板里） */
function chatRenderSessions() {
  if (!chatUi) return;
  const host = chatUi.box.querySelector('#chatSessList');
  if (!host) return;
  host.innerHTML = '';
  const list = chatSessions.slice().sort((a, b) => (b.updatedAt || 0) - (a.updatedAt || 0));
  if (!list.length) { host.textContent = '（还没有会话）'; return; }
  const msg = (t) => { try { const m = chatUi.box.querySelector('#chatSessMsg'); if (m) m.textContent = t; } catch { /* ignore */ } };
  for (const s of list) {
    const row = document.createElement('div');
    const cur = s.id === chatSessionId;
    row.style.cssText = 'display:flex;align-items:center;gap:6px;padding:4px 6px;border-radius:8px;' + (cur ? 'background:rgba(127,212,255,.14)' : '');
    const name = document.createElement('span');
    name.textContent = (cur ? '● ' : '') + (s.title || '新会话');
    name.style.cssText = 'flex:1;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;cursor:pointer';
    name.title = '点击切换到这个会话';
    name.addEventListener('click', () => {
      if (s.id === chatSessionId) return;
      if (chatBusy) { msg('等这条回复完再切换会话'); return; }
      chatSwitchSession(s.id);
      chatRenderSessions();
      msg('已切换到：' + (s.title || '新会话'));
    });
    const time = document.createElement('span');
    time.style.cssText = 'color:#5c7189;font-size:10px;white-space:nowrap';
    time.textContent = fmtSessTime(s.updatedAt || s.createdAt);
    const ren = document.createElement('button');
    ren.textContent = '重命名';
    ren.title = '重命名这个会话';
    ren.style.cssText = 'padding:0 6px;font-size:11px';
    ren.addEventListener('click', (e) => {
      e.stopPropagation();
      const inp = document.createElement('input');
      inp.value = s.title || '新会话';
      inp.maxLength = 30;
      inp.title = 'Enter 保存 / Esc 取消';
      inp.style.cssText = 'flex:1;min-width:60px;padding:1px 6px;font:11.5px system-ui;background:#1b2130;color:#e6eefc;border:1px solid rgba(127,212,255,.5);border-radius:6px;outline:none';
      let done = false;
      const finish = (ok) => {
        if (done) return;
        done = true;
        if (ok) {
          const t = inp.value;
          if (chatRenameSession(s.id, t)) msg('已改名为：' + (String(t).replace(/\s+/g, ' ').trim().slice(0, 30)));
        }
        chatRenderSessions();
      };
      inp.addEventListener('keydown', (ev) => {
        if (ev.key === 'Enter') { ev.preventDefault(); finish(true); }
        else if (ev.key === 'Escape') { ev.preventDefault(); finish(false); }
      });
      inp.addEventListener('click', (ev) => ev.stopPropagation());
      inp.addEventListener('blur', () => finish(true));
      name.replaceWith(inp);
      inp.focus();
      inp.select();
    });
    const del = document.createElement('button');
    del.textContent = '删';
    del.title = '删除这个会话（连它的归档一起删）';
    del.style.cssText = 'padding:0 6px;font-size:11px';
    del.addEventListener('click', (e) => {
      e.stopPropagation();
      try { if (!window.confirm('删除会话「' + (s.title || '新会话') + '」？该会话的聊天记录与归档会一起删掉。')) return; } catch { /* ignore */ }
      chatDeleteSession(s.id);
      chatRenderSessions();
    });
    row.appendChild(name); row.appendChild(time); row.appendChild(ren); row.appendChild(del);
    host.appendChild(row);
  }
}
function chatAvatarGlyph(isUser) {
  if (isUser) return '我';
  try {
    const n = String(chatSessCfg.name || modelFileName || '她').trim();
    return (Array.from(n)[0] || '她');
  } catch { return '她'; }
}
function chatAvatarSrc(isUser) {
  try {
    const c = chatSessCfg || {};
    const v = isUser
      ? (c.avatarUser || chatUserAvatar || '')
      : (c.avatarChar || KV.get(chatKey('avatar')) || '');
    return (typeof v === 'string' && v.indexOf('data:image/') === 0) ? v : '';
  } catch { return ''; }
}
function chatAvatarEl(isUser, preview) {
  const el = document.createElement('div');
  el.className = 'chat-avatar' + (isUser ? ' user' : '') + (preview ? ' preview' : '');
  el.title = isUser ? '我的头像' : '她的头像';
  const src = chatAvatarSrc(isUser);
  if (src) {
    const img = document.createElement('img');
    img.src = src;
    img.alt = el.title;
    img.draggable = false;
    el.appendChild(img);
  } else {
    el.textContent = chatAvatarGlyph(isUser);
  }
  return el;
}
function chatRefreshAvatarUi() {
  if (!chatUi) return;
  const row = (suffix, isUser) => {
    try {
      const host = chatUi.box.querySelector('#chatAvatar' + suffix + 'Preview');
      if (host) { host.innerHTML = ''; host.appendChild(chatAvatarEl(isUser, true)); }
      const st = chatUi.box.querySelector('#chatAvatar' + suffix + 'Status');
      if (st) st.textContent = chatAvatarSrc(isUser) ? '已选图片' : '默认头像';
      const cl = chatUi.box.querySelector('#chatAvatar' + suffix + 'Clear');
      if (cl) cl.disabled = !chatAvatarSrc(isUser);
    } catch { /* ignore */ }
  };
  row('Char', false);
  row('User', true);
}
function chatSetAvatar(isUser, dataUrl) {
  const v = (typeof dataUrl === 'string' && dataUrl.indexOf('data:image/') === 0) ? dataUrl : '';
  try {
    if (!chatSessCfg) chatSessCfg = chatDefaultSessCfg();
    if (isUser) chatSessCfg.avatarUser = v; else chatSessCfg.avatarChar = v;
    chatSessCfgSave();
  } catch { /* ignore */ }
  try { chatRender(); } catch { /* ignore */ }
  chatRefreshAvatarUi();
  chatCfgMsg(v ? '头像已更新' : '已恢复默认头像');
}
function chatSetAvatarFromFile(isUser, f) {
  if (!f) return;
  const fail = () => { try { chatCfgMsg('图片无法读取，已保留原头像'); } catch { /* ignore */ } };
  try {
    const reader = new FileReader();
    reader.onload = () => {
      try {
        const img = new Image();
        img.onload = () => {
          try {
            const w = img.naturalWidth || img.width, h = img.naturalHeight || img.height;
            const s = Math.min(w, h);
            if (!(s > 0)) { fail(); return; }
            const c = document.createElement('canvas');
            c.width = c.height = 160;
            const ctx = c.getContext('2d');
            ctx.fillStyle = '#263a5a';
            ctx.fillRect(0, 0, 160, 160);
            ctx.drawImage(img, (w - s) / 2, (h - s) / 2, s, s, 0, 0, 160, 160);
            chatSetAvatar(isUser, c.toDataURL('image/jpeg', 0.86));
          } catch { fail(); }
        };
        img.onerror = fail;
        img.src = String(reader.result || '');
      } catch { fail(); }
    };
    reader.onerror = fail;
    reader.readAsDataURL(f);
  } catch { fail(); }
}
function chatBubble(role, text) {
  const row = document.createElement('div');
  row.style.cssText = 'display:flex;gap:8px;align-items:flex-start;' + (role === 'user' ? 'justify-content:flex-end' : 'justify-content:flex-start');
  const avatar = chatAvatarEl(role === 'user', false);
  const b = document.createElement('div');
  b.textContent = text;
  b.style.cssText = 'max-width:78%;white-space:pre-wrap;word-break:break-word;padding:7px 11px;border-radius:12px;' +
    (role === 'user'
      ? 'background:rgba(80,140,220,.45);border:1px solid rgba(110,170,255,.4)'
      : 'background:rgba(24,32,48,.92);border:1px solid rgba(255,255,255,.1)');
  if (role === 'user') { row.appendChild(b); row.appendChild(avatar); }
  else { row.appendChild(avatar); row.appendChild(b); }
  return row;
}
function chatRender() {
  if (!chatUi) return;
  chatUi.list.innerHTML = '';
  for (const m of chatHist) chatUi.list.appendChild(chatBubble(m.role, m.content));
  chatUi.list.scrollTop = chatUi.list.scrollHeight;
}
/** 增量追加一条聊天消息：进历史 + 存盘（超 200 自动剪切归档）+ 只往列表追加新气泡（同步删被裁剪的旧行）；按需滚底 */
function chatPushMsg(m, forceScroll) {
  chatHist.push(m);
  const cut = chatHistSave();
  if (m && m.role === 'user') chatTouchSession(String(m.content || ''));
  if (!chatUi) return;
  const list = chatUi.list;
  const nearBottom = list.scrollHeight - list.scrollTop - list.clientHeight < 40;
  for (let i = 0; i < cut; i++) { if (list.firstChild) list.removeChild(list.firstChild); }
  while (list.children.length >= 200) list.removeChild(list.firstChild);
  list.appendChild(chatBubble(m.role, m.content));
  if (forceScroll || nearBottom) list.scrollTop = list.scrollHeight;
}
function chatOpen() {
  if (story) exitStoryMode();     // 聊天与剧情/剧场不同时存在（避免两层 UI 叠在一起）
  chatBuildUi();
  chatCfgLoad();
  chatSessionsInit();             // 会话列表 + 当前会话历史（旧 chat.hist 自动迁移成 legacy 会话）
  chatSessCfgLoad();              // 当前会话自己的设置（人设/背景/头像/API）
  chatApplyBg();
  chatRenderTitle();
  chatSession = { open: true };
  clearDshExpression();   // 进聊天前把 DSH 挂的"加载/工具表情"清掉
  chatUi.backdrop.style.display = 'block';
  chatUi.box.style.display = 'flex';
  if (chatCfg.boxH) chatUi.box.style.height = Math.round(chatCfg.boxH) + 'px';
  try { if (statusEl) statusEl.style.display = 'none'; } catch { /* ignore */ }
  setIgnore(false);                      // 强制可交互，避免鼠标不动时窗口还停在穿透态
  try { if (lastPointerPos) updateHit(lastPointerPos.x, lastPointerPos.y); } catch { /* ignore */ }
  noteInteract();
  chatRefreshAvatarUi();
  chatRender();
  chatEnsureGreeting();
  if (chatUi.sessPanel && chatUi.sessPanel.style.display !== 'none') chatRenderSessions();
}
function chatClose() {
  if (!chatUi) return;
  chatSession = null;
  chatUi.box.style.display = 'none';
  chatUi.backdrop.style.display = 'none';
  try { if (statusEl) statusEl.style.display = showStatus ? '' : 'none'; } catch { /* ignore */ }
  try { if (lastPointerPos) updateHit(lastPointerPos.x, lastPointerPos.y); } catch { /* ignore */ }
}
function chatStripActions(text) {
  return String(text || '').replace(/〔([^〕]*)〕/g, '').replace(/\s{2,}/g, ' ').trim();
}
async function chatSend(text) {
  if (!chatUi || chatBusy) return;
  const t = String(text != null ? text : chatUi.input.value || '').trim();
  if (!t) return;
  chatUi.input.value = '';
  chatBusy = true;
  chatUi.send.disabled = true;
  chatPushMsg({ role: 'user', content: t }, true);
  try {
    const msgs = [{ role: 'system', content: chatSystemPrompt() }]
      .concat(chatHist.slice(-49).map((m) => ({ role: m.role, content: m.content })));
    const api = chatSessApi();
    const r = await llmChat(msgs, { baseUrl: api.baseUrl, apiKey: api.apiKey, model: api.model });
    const stillOpen = !!chatSession;   // 请求期间关了聊天：回复照样存进历史，但不动表情/口型
    if (!r.ok) {
      chatPushMsg({ role: 'assistant', content: '（出错了：' + (r.error || '未知') + '）' }, false);
      if (stillOpen) { try { if (!chatUi.input.value) chatUi.input.value = t; } catch { /* ignore */ } }   // 失败：把原文放回输入框，方便改了重试
    } else {
      const raw = String(r.content || '').trim();
      const clean = chatStripActions(raw) || '……';
      chatPushMsg({ role: 'assistant', content: clean }, false);
      if (stillOpen && chatExprOn) {
        try {
          let actionRaw = raw;
          if (!rawHasActionTag(raw)) {
            const fb = findRequestedExprName(t, modelFileName, expressionNames());
            if (fb) { actionRaw = raw + '〔' + fb + '〕'; console.log('[act] AI 未写标签，按用户请求兜底：' + fb); }
          }
          const toks = [];
          actionRaw.replace(/〔([^〕]+)〕/g, (m, x) => { toks.push(String(x).trim()); return m; });
          toks.forEach((tok) => { try { runActionToken(tok); } catch { /* ignore */ } });
        } catch { /* ignore */ }
      }
      if (stillOpen) { try { talkingUntil = performance.now() + talkMsForText(clean); } catch { /* ignore */ } }
    }
  } catch (e) {
    chatPushMsg({ role: 'assistant', content: '（出错了：' + e.message + '）' }, false);
    if (chatSession) { try { if (!chatUi.input.value) chatUi.input.value = t; } catch { /* ignore */ } }
  }
  chatBusy = false;
  chatUi.send.disabled = false;
  noteInteract();
}

// ---------------- 多人剧情（B2/B3：双模型 + 多角色聊天） ----------------
// 回复方式持久化（随机/轮流/导演）；「开/关」见 restoreMultiOn（重启后恢复）
let multiStory = {
  on: false,
  mode: (() => {
    try {
      const m = KV.get('desk-pet:multi.mode');
      return (m === 'round' || m === 'director') ? m : 'random';
    } catch { return 'random'; }
  })(),
  hist: [],
  sceneBg: '',
  busy: false,
};
let multiTyping = null;   // { who }：正在等待某个角色的回复（聊天框显示"正在输入…"）
let multiExprOn = (() => { try { return KV.get('desk-pet:multi.expr') !== '0'; } catch { return true; } })();
let multiGazeOn = (() => { try { return KV.get('desk-pet:multi.gaze') !== '0'; } catch { return true; } })();   // 语境视线独立开关（默认开）；关掉不影响动作/场景
let multiBgOn = (() => { try { return KV.get('desk-pet:multi.bgai') === '1'; } catch { return false; } })();   // 默认关：开才给提示词并执行〔场景:名字〕
let modelBName = '';
function chatCfgFor(key) {
  try { return JSON.parse(KV.get('desk-pet:chat.cfg.' + key) || '{}') || {}; } catch { return {}; }
}
function chatCfgSaveFor(key, cfg) {
  try { KV.set('desk-pet:chat.cfg.' + key, JSON.stringify(cfg)); } catch { /* ignore */ }
}
function charCfg(which) {
  if (which === 'B') {
    const key = modelBName || 'B';
    let c = chatCfgFor(key);
    // 旧版兜底键 'B' 迁移：名字没拿到时曾存到 'B' 键，拿到真名后自动搬过来
    if (!c.name && !c.desc && !c.style && !c.api && modelBName && modelBName !== 'B') {
      const legacy = chatCfgFor('B');
      if (Object.keys(legacy).length) {
        c = legacy;
        chatCfgSaveFor(key, c);
        try { KV.del('desk-pet:chat.cfg.B'); } catch { /* ignore */ }
      }
    }
    if (!c.name) c.name = modelBName || '第二角色';
    return c;
  }
  return chatCfg;
}
function charName(which) { return charCfg(which).name || (which === 'B' ? '她' : (modelFileName || '她')); }
function charApi(which) {
  const c = charCfg(which);
  return (c.api && c.api.baseUrl) ? c.api : llmConfig;
}
async function charChat(which, messages) {
  const api = charApi(which);
  if (!api.baseUrl) return { ok: false, error: '角色「' + charName(which) + '」没配置 API（全局或独立）' };
  return llmChat(messages, { baseUrl: api.baseUrl, apiKey: api.apiKey, model: api.model });
}
function multiSystemPrompt(which) {
  const me = charCfg(which);
  const other = which === 'A' ? charName('B') : charName('A');
  const bgNames = (typeof multiBgAvailableNames === 'function') ? multiBgAvailableNames() : [];
  const sceneRule = (multiBgOn && bgNames.length)
    ? '4. 可以用〔场景:图片名〕切换场景背景（只在场景/氛围明显变化时偶尔用，每次回复最多写 1 个；不写就不变）。只能从这些图片名里选：' +
      bgNames.join('、') + '（图片库共 ' + ((storyImgItems || []).length) + ' 张' +
      (bgNames.length < (storyImgItems || []).length ? '，这里只列前 ' + bgNames.length + ' 张' : '') +
      '）；想回默认背景就写〔场景:默认〕。不要解释这一行。\n'
    : '';
  if (me.freePrompt) return String(me.freePrompt) + (sceneRule ? '\n' + sceneRule.replace(/^4\. /, '场景切换规则：') : '');
  const acts = aiActionWordsForPrompt(which);
  const world = multiWorldLoad().trim();
  return (world ? '【世界设定】' + world + '\n' : '') +
    '你是"' + (me.name || charName(which)) + '"' + (me.desc ? '。' + me.desc : '') + '\n' +
    '你正在和用户以及另一名角色"' + other + '"一起聊天（多人剧情）。\n' +
    (me.style ? '说话风格：' + me.style + '\n' : '') +
    '规则：\n' +
    '1. 用中文，日常口语，每次 1~2 句（最多 3 句），不要列表/标题/代码块。\n' +
    (multiExprOn && acts.length
      ? '2. 可以用〔动作〕表达情绪/状态，只能从这些里选：' + acts.join('、') + '（「恢复默认」= 清掉当前表情回到默认状态）。用户直接要求做某个表情/动作时，必须从上面选最接近的一个，用〔词表里的标签〕写进回复正文（标签不会显示给用户）；括号里不要写别的东西。\n'
      : '2. 不要写〔动作〕，只说话。\n') +
    '3. 其它角色说话时你可以回应她，但别抢话；不要复述别人原话，不要解释自己是 AI。\n' +
    sceneRule;
}
/** AI 可见的场景图名（图片库前 50 张，去重去空） */
function multiBgAvailableNames() {
  try {
    const out = []; const seen = new Set();
    for (const it of (typeof storyImgItems !== 'undefined' && storyImgItems) || []) {
      const n = String((it && it.name) || '').trim();
      if (!n || seen.has(n)) continue;
      seen.add(n); out.push(n);
      if (out.length >= 50) break;
    }
    return out;
  } catch { return []; }
}
/** 从 AI 回复里取〔场景:名字〕/〔背景：名字〕标签（半角/全角冒号都认） */
function multiExtractSceneTags(raw) {
  const out = [];
  try {
    String(raw || '').replace(/〔\s*(?:场景|背景)\s*[:：]\s*([^〕]*?)\s*〕/g, (m, x) => { out.push(String(x).trim()); return m; });
  } catch { /* ignore */ }
  return out;
}
function multiSaveSceneBg() {
  try { const s = multiCurSess(); if (s) { s.sceneBg = multiStory.sceneBg || ''; multiSessionsSave(); } } catch { /* ignore */ }
}
/** 切换/持久化多人剧场场景背景（只认图片库里的名字；'' = 默认背景；只在图片库加载后生效） */
function multiSetSceneBg(name) {
  let valid = '';
  try {
    const nm = String(name == null ? '' : name).trim();
    if (nm) { const it = storyImgFind(nm); if (it) valid = it.name; }
  } catch { valid = ''; }
  multiStory.sceneBg = valid;
  multiSaveSceneBg();
  try { if (multiStory.on && story && storyUi) storySetBg(valid); } catch { /* ignore */ }
  return valid;
}
/** 解析并应用回复里的场景标签：只认当前图片库名字或「默认」；未知名字忽略；不绕过开关 */
function multiApplySceneTag(raw) {
  const res = { applied: false, name: '' };
  try {
    const tags = multiExtractSceneTags(raw);
    for (const t of tags) {
      let nm = String(t || '').trim();
      if (!nm) continue;
      if (nm === '默认' || nm === '默认背景' || nm === '无' || nm === '清除' || nm === '恢复默认') {
        multiSetSceneBg(''); res.applied = true; res.name = ''; continue;
      }
      nm = nm.replace(/^[「『"'“]+|[」』"'”]+$/g, '').trim();
      const it = storyImgFind(nm);
      if (it) { multiSetSceneBg(it.name); res.applied = true; res.name = it.name; }
      else { try { console.warn('[multi] 未知场景图，忽略：' + nm); } catch { /* ignore */ } }
    }
  } catch { /* ignore */ }
  return res;
}
/** 把多人剧场当前场景名应用回场景层（进入剧场/切换会话时） */
function multiBgApply() {
  try { if (story && storyUi) storySetBg(multiStory.sceneBg || ''); } catch { /* ignore */ }
}
/** 关闭多人剧场时把场景层还原为单人剧情当前保持的场景图（story.bg） */
function multiBgRestoreForStory() {
  try { if (story && storyUi) storySetBg(story.bg || ''); } catch { /* ignore */ }
}
/** 刷新多人剧场设置里的「场景背景」开关/提示 */
function multiBgRefreshUi() {
  try {
    if (!storyUi) return;
    const cb = storyUi.box.querySelector('#multiBgCtrl');
    if (cb) cb.checked = !!multiBgOn;
    const hint = storyUi.box.querySelector('#multiBgHint');
    if (!hint) return;
    const items = (typeof storyImgItems !== 'undefined' && storyImgItems) || [];
    const names = multiBgAvailableNames();
    if (!items.length) hint.textContent = '图片库还没有图片，先点左边「图片库…」导入';
    else if (!multiBgOn) hint.textContent = '关闭中（AI 不切换、不加提示词）· 图片库 ' + items.length + ' 张';
    else hint.textContent = 'AI 可切换 ' + names.length + ' 张' +
      (items.length > names.length ? '（共 ' + items.length + ' 张，只列前 ' + names.length + ' 张）' : '') +
      ' · 每轮多耗一点 token（不额外调 API）';
  } catch { /* ignore */ }
}
/** 当前模型对里有哪些剧场会话把这张图当场景背景（用于图片库引用统计/删除确认） */
function multiSceneUsage(name) {
  try {
    const nm = String(name == null ? '' : name).trim();
    if (!nm) return [];
    const out = [];
    const arr = (typeof multiSessions !== 'undefined' && Array.isArray(multiSessions)) ? multiSessions : [];
    for (const s of arr) if (s && s.sceneBg === nm) out.push(s.title || s.id || '剧场');
    if (typeof multiStory !== 'undefined' && multiStory && multiStory.sceneBg === nm &&
        !arr.some((s) => s && s.id === multiSessId && s.sceneBg === nm)) out.push('当前剧场');
    return out;
  } catch { return []; }
}
// ---- 剧场会话：按「模型对」(A+B) 各有一份会话列表；每个会话一份 hist（≤200）+ 归档；旧版 multi.hist/multi.archive 自动迁成 legacy 会话 ----
let multiSessions = [];
let multiSessId = '';
function multiSessBase() { return (modelFileName || 'A') + '+' + (modelBName || 'B'); }
function multiSessionsKey() { return 'desk-pet:multi.sessions.' + multiSessBase(); }
function multiCurKey() { return 'desk-pet:multi.cur.' + multiSessBase(); }
function multiSessHistKey(id) { return 'desk-pet:multi.sess.' + multiSessBase() + '.' + id; }
function multiSessArcKey(id) { return 'desk-pet:multi.arc.' + multiSessBase() + '.' + id; }
function multiArcPrefixKey() { return 'desk-pet:multi.archive.' + multiSessBase(); }
/** 旧版（无会话）key，仅迁移用 */
function multiHistKey() { return 'desk-pet:multi.hist.' + multiSessBase(); }
/** 当前剧场会话的归档 key（超 200 剪切归档） */
function multiArchiveKey() { return multiSessId ? multiSessArcKey(multiSessId) : multiArcPrefixKey(); }
function multiCurSess() { return multiSessions.find((s) => s && s.id === multiSessId) || null; }
function multiSessTitleFrom(msgs, fallback) {
  try {
    for (const m of msgs || []) {
      if (m && m.who === 'user' && String(m.content || '').trim()) {
        const t = String(m.content).replace(/\s+/g, ' ').trim();
        return t.length > 16 ? t.slice(0, 16) + '…' : t;
      }
    }
  } catch { /* ignore */ }
  return fallback || '新剧场';
}
function multiSessionsSave() { try { KV.set(multiSessionsKey(), JSON.stringify(multiSessions)); } catch { /* ignore */ } }
function multiHistLoad() {
  multiStory.hist = [];
  try {
    const raw = multiSessId ? KV.get(multiSessHistKey(multiSessId)) : null;
    if (raw) { const a = JSON.parse(raw); if (Array.isArray(a)) multiStory.hist = a; }
  } catch { /* ignore */ }
  try {
    const s = multiCurSess();
    multiStory.sceneBg = (s && typeof s.sceneBg === 'string') ? s.sceneBg : '';
  } catch { multiStory.sceneBg = ''; }
}
function multiHistSave() {
  let cut = 0;
  try {
    if (!multiSessId) multiSessionsInit();
    const over = multiStory.hist.length - 200;
    if (over > 0) {
      cut = over;
      histArchiveAppend(multiArchiveKey(), multiStory.hist.splice(0, over));   // 超 200 剪切归档
    }
    KV.set(multiSessHistKey(multiSessId), JSON.stringify(multiStory.hist));
  } catch { /* ignore */ }
  return cut;
}
function multiSessionsInit() {
  multiSessions = [];
  try {
    const raw = KV.get(multiSessionsKey());
    if (raw) { const a = JSON.parse(raw); if (Array.isArray(a)) multiSessions = a.filter((s) => s && s.id); }
  } catch { /* ignore */ }
  if (!multiSessions.length) {
    let legacy = [];
    try {
      const r = KV.get(multiHistKey());
      if (r) { const a = JSON.parse(r); if (Array.isArray(a)) legacy = a; }
    } catch { /* ignore */ }
    let legacyArc = null;
    try { legacyArc = KV.get(multiArcPrefixKey()); } catch { /* ignore */ }
    const now = Date.now();
    if (legacy.length) {
      const id = 'legacy';
      try { KV.set(multiSessHistKey(id), JSON.stringify(legacy)); } catch { /* ignore */ }
      if (legacyArc != null) { try { KV.set(multiSessArcKey(id), legacyArc); } catch { /* ignore */ } }
      multiSessions.push({ id, title: multiSessTitleFrom(legacy, '旧剧场'), createdAt: now, updatedAt: now });
      try { KV.del(multiHistKey()); KV.del(multiArcPrefixKey()); } catch { /* ignore */ }
    } else {
      if (legacyArc != null) { try { KV.del(multiArcPrefixKey()); } catch { /* ignore */ } }
      multiSessions.push({ id: 's' + now, title: '新剧场', createdAt: now, updatedAt: now });
    }
    multiSessId = multiSessions[0].id;
    multiSessionsSave();
  } else {
    let cur = '';
    try { cur = KV.get(multiCurKey()) || ''; } catch { /* ignore */ }
    multiSessId = (cur && multiSessions.some((s) => s.id === cur)) ? cur : multiSessions[multiSessions.length - 1].id;
  }
  try { KV.set(multiCurKey(), multiSessId); } catch { /* ignore */ }
  multiHistLoad();
}
/** 每次发消息刷新剧场会话 updatedAt；新剧场拿第一句用户话当标题 */
function multiTouchSession(text) {
  const s = multiCurSess();
  if (!s) return;
  s.updatedAt = Date.now();
  if ((!s.title || s.title === '新剧场') && !s.renamed && text) s.title = multiSessTitleFrom([{ who: 'user', content: text }], '新剧场');
  multiSessionsSave();
}
function multiNewSession() {
  if (!multiSessions.length) multiSessionsInit();
  const now = Date.now();
  let id = 's' + now;
  while (multiSessions.some((s) => s.id === id)) id += 'x';
  multiSessions.push({ id, title: '新剧场', createdAt: now, updatedAt: now });
  multiSessId = id;
  multiSessionsSave();
  try { KV.set(multiCurKey(), id); } catch { /* ignore */ }
  multiStory.hist = [];
  multiStory.sceneBg = '';
  try { if (multiStory.on) multiBgApply(); } catch { /* ignore */ }
  multiChatRender();
  return id;
}
function multiSwitchSession(id) {
  if (!id || id === multiSessId || !multiSessions.some((s) => s.id === id)) return false;
  multiSessId = id;
  try { KV.set(multiCurKey(), id); } catch { /* ignore */ }
  multiHistLoad();
  try { if (multiStory.on) multiBgApply(); } catch { /* ignore */ }
  multiChatRender();
  return true;
}
/** 重命名剧场会话（不改排序；手动改名后不再被"第一句话"自动覆盖） */
function multiRenameSession(id, name) {
  const s = multiSessions.find((x) => x && x.id === id);
  if (!s) return false;
  const t = String(name == null ? '' : name).replace(/\s+/g, ' ').trim().slice(0, 30);
  if (!t) return false;
  s.title = t;
  s.renamed = true;
  multiSessionsSave();
  return true;
}
function multiDeleteSession(id) {
  const idx = multiSessions.findIndex((s) => s.id === id);
  if (idx < 0) return false;
  multiSessions.splice(idx, 1);
  try { KV.del(multiSessHistKey(id)); KV.del(multiSessArcKey(id)); } catch { /* ignore */ }
  if (!multiSessions.length) {
    const now = Date.now();
    multiSessions.push({ id: 's' + now, title: '新剧场', createdAt: now, updatedAt: now });
  }
  if (id === multiSessId) {
    multiSessId = multiSessions[Math.min(idx, multiSessions.length - 1)].id;
    try { KV.set(multiCurKey(), multiSessId); } catch { /* ignore */ }
    multiHistLoad();
    try { if (multiStory.on) multiBgApply(); } catch { /* ignore */ }
    multiChatRender();
  }
  multiSessionsSave();
  return true;
}
function multiFullMessages(id) {
  let live = [];
  let arc = [];
  try { const r = KV.get(multiSessHistKey(id)); if (r) { const a = JSON.parse(r); if (Array.isArray(a)) live = a; } } catch { /* ignore */ }
  try { const r = KV.get(multiSessArcKey(id)); if (r) { const a = JSON.parse(r); if (Array.isArray(a)) arc = a; } } catch { /* ignore */ }
  return arc.concat(live);
}
function multiExportSession() {
  if (!multiSessId) return { ok: false, error: '没有剧场' };
  const s = multiCurSess();
  const data = {
    format: 'dsh-pet-multi', version: 1, kind: 'multi',
    modelA: charName('A'), modelB: charName('B'),
    title: s ? s.title : '剧场',
    exportedAt: new Date().toISOString(),
    world: multiWorldLoad(),
    background: multiStory.sceneBg || '',
    messages: multiFullMessages(multiSessId),
  };
  const ok = downloadJsonFile('剧场-' + safeFilePart(data.title) + '.json', data);
  return ok ? { ok: true, count: data.messages.length } : { ok: false, error: '导出失败' };
}
function multiImportData(text) {
  let data;
  try { data = typeof text === 'string' ? JSON.parse(text) : text; } catch (e) { return { ok: false, error: '不是有效的 JSON：' + e.message }; }
  if (!data || !Array.isArray(data.messages)) return { ok: false, error: '文件里没有 messages 数组' };
  const msgs = [];
  for (const m of data.messages) {
    if (!m || typeof m.content !== 'string') continue;
    if (m.who !== 'user' && m.who !== 'A' && m.who !== 'B') continue;
    msgs.push({ who: m.who, content: m.content });
  }
  if (!msgs.length) return { ok: false, error: '没有可导入的剧场消息' };
  if (!multiSessions.length) multiSessionsInit();
  const now = Date.now();
  let id = 's' + now;
  while (multiSessions.some((s) => s.id === id)) id += 'x';
  const live = msgs.slice(-200);
  const older = msgs.slice(0, Math.max(0, msgs.length - 200));
  try {
    if (older.length) KV.set(multiSessArcKey(id), JSON.stringify(older));
    KV.set(multiSessHistKey(id), JSON.stringify(live));
  } catch (e) { return { ok: false, error: '保存失败：' + e.message }; }
  const title = String(data.title || multiSessTitleFrom(msgs, '导入的剧场')).slice(0, 24);
  const bgWant = (typeof data.background === 'string') ? data.background.trim() : '';
  const bgValid = (bgWant && typeof storyImgFind === 'function' && storyImgFind(bgWant)) ? bgWant : '';
  multiSessions.push({ id, title, createdAt: now, updatedAt: now, sceneBg: bgValid });
  multiSessId = id;
  multiSessionsSave();
  try { KV.set(multiCurKey(), id); } catch { /* ignore */ }
  multiStory.hist = live;
  multiStory.sceneBg = bgValid;
  try { if (story && multiStory.on) multiBgApply(); } catch { /* ignore */ }
  multiChatRender();
  return { ok: true, title, count: msgs.length };
}
let multiTogglePromise = null;
async function multiToggleOn() {
  const b = await multiLoadB();
  if (!b) {
    console.warn('[multi] 没有第二模型');
    multiStory.on = false;
    try { multiStoryRefreshUi(); } catch { /* ignore */ }
    return { on: false, error: '没有第二模型（设置 → 皮套（模型）→ 第二个模型，或 PET_MODEL_DIR2）' };
  }
  let n = '';
  try { n = String(await fetch('/model2/name', { cache: 'no-store' }).then((r) => r.text()) || '').trim(); } catch { /* ignore */ }
  if (n) modelBName = n;
  multiStory.on = true;
  multiSessionsInit();            // 剧场会话列表 + 当前会话历史（旧 multi.hist 自动迁成 legacy 会话）
  if (!multiPosSaved) {           // 第一次用多人用左右站开默认；之后保留上次拖动/位置按钮的位置
    multiSetPos('A', 0.27);
    multiSetPos('B', 0.73);
  }
  try { multiStoryRefreshUi(); } catch { /* ignore */ }
  return { on: true, nameB: modelBName };
}
/**
 * 多人剧场 开/关（内部用）：on = 进剧场并加载第二模型（显示由调用方 multiShow(true)），off = 退出剧场并释放第二模型。
 * 注意：不再持久化 on、启动也不恢复（「开」= 在剧场里；普通剧情入口不受影响）。
 */
function multiStoryToggle(on) {
  if (!storyUi) storyBuildUi();
  if (multiTogglePromise) return multiTogglePromise;   // 并发（连点/恢复与点击交错）共用同一次切换
  const target = on === undefined ? !multiStory.on : !!on;
  const run = target
    ? multiToggleOn()
    : Promise.resolve().then(() => {
        multiStory.on = false;
        multiChatHide();
        multiShow(false).catch(() => { /* ignore */ });
        try { destroyModelB(); } catch { /* ignore */ }
        try { multiSpeechClear(); multiLook = null; } catch { /* ignore */ }
        try { autoExpr = null; } catch { /* ignore */ }   // 退出多人剧场：清掉 AI 自动表情（B 模型已销毁；A 回到手动/默认）
        try { multiBgRestoreForStory(); } catch { /* ignore */ }
        try { multiStoryRefreshUi(); } catch { /* ignore */ }
        return { on: false };
      });
  multiTogglePromise = run.finally(() => { multiTogglePromise = null; });
  return multiTogglePromise;
}
/** 进入多人剧场（假设第二模型已可用）：不在剧情则先进剧情，再显示第二模型并切聊天框。返回是否成功 */
async function enterMultiTheater() {
  if (chatSession) chatClose();
  if (story && multiStory.on) {
    multiShow(true).catch(() => { /* ignore */ });
    multiChatShow();
    try { await loadStoryImgLib(true); } catch { /* ignore */ }
    try { multiBgApply(); multiBgRefreshUi(); } catch { /* ignore */ }
    return true;
  }
  const res = await multiStoryToggle(true);
  if (!res || !res.on) return false;
  if (!story) startStoryMode();
  if (!story) { try { await multiStoryToggle(false); } catch { /* ignore */ } return false; }
  multiShow(true).catch(() => { /* ignore */ });
  multiChatShow();
  try { await loadStoryImgLib(true); } catch { /* ignore */ }
  try { multiBgApply(); multiBgRefreshUi(); } catch { /* ignore */ }
  return true;
}
function multiStoryRefreshUi() {
  if (!storyUi) return;
  const box = storyUi.box;
  if (!multiSessions.length && modelBName) { try { multiSessionsInit(); } catch { /* ignore */ } }
  try { multiBgRefreshUi(); } catch { /* ignore */ }
  const ss = box.querySelector('#multiSessSel');
  if (ss) {
    const arr = multiSessions.slice().sort((a, b) => (b.updatedAt || 0) - (a.updatedAt || 0));
    ss.innerHTML = arr.map((s) => '<option value="' + escHTML(s.id) + '">' + escHTML((s.title || '新剧场') + ' · ' + fmtSessTime(s.updatedAt || s.createdAt)) + '</option>').join('');
    if (multiSessId) ss.value = multiSessId;
  }
  const state = box.querySelector('#multiStoryState');
  if (state) {
    state.textContent = 'A: ' + charName('A') + ' · B: ' + (modelBName || '未加载') + '（面板里选角色后点左/中/右定位）';
  }
  const sel = box.querySelector('#multiSelSel');
  if (sel) {
    const oa = sel.querySelector('option[value="A"]');
    const ob = sel.querySelector('option[value="B"]');
    if (oa) oa.textContent = '角色A：' + charName('A');
    if (ob) ob.textContent = '角色B：' + (modelBName || charName('B'));
    sel.value = multiSel;
  }
  const ca = charCfg('A');
  const cb = charCfg('B');
  const modeSel = box.querySelector('#multiStoryMode');
  if (modeSel) modeSel.value = multiStory.mode || 'random';   // 回复方式下拉和当前模式保持同步
  const ga = box.querySelector('#multiGlobalApi');
  if (ga) {
    ga.textContent = '全局默认 API（在聊天设置里改，单聊按各自会话保存）：' +
      (llmConfig.baseUrl ? (llmConfig.baseUrl + ' · ' + (llmConfig.model || '未填模型')) : '未配置') +
      ' —— 角色 A/B 的「独立 API」留空就用它（仅剧场生效）';
  }
  const exprCb = box.querySelector('#multiExprCtrl');
  if (exprCb) exprCb.checked = multiExprOn;
  const gazeCb = box.querySelector('#multiGazeCtrl');
  if (gazeCb) gazeCb.checked = multiGazeOn;
  const setV = (sel2, v) => { const el = box.querySelector(sel2); if (el) el.value = v || ''; };
  setV('#multiNameA', ca.name);
  setV('#multiApiA', (ca.api && ca.api.baseUrl) || ''); setV('#multiApiAKey', (ca.api && ca.api.apiKey) || ''); setV('#multiApiAModel', (ca.api && ca.api.model) || '');
  setV('#multiNameB', cb.name);
  setV('#multiApiB', (cb.api && cb.api.baseUrl) || ''); setV('#multiApiBKey', (cb.api && cb.api.apiKey) || ''); setV('#multiApiBModel', (cb.api && cb.api.model) || '');
  setV('#multiWorld', multiWorldLoad());
}
function multiWorldKey() { return 'desk-pet:multi.world'; }
function multiWorldLoad() { try { return KV.get(multiWorldKey()) || ''; } catch { return ''; } }
function multiWorldSave(text) { try { KV.set(multiWorldKey(), String(text || '')); } catch { /* ignore */ } }
function multiApiSave() {
  if (!storyUi) return;
  const box = storyUi.box;
  const val = (sel) => { const el = box.querySelector(sel); return el ? el.value.trim() : ''; };
  const nameA = val('#multiNameA');
  if (nameA) chatCfg.name = nameA;
  const aBase = val('#multiApiA');
  chatCfg.api = aBase ? { baseUrl: aBase, apiKey: val('#multiApiAKey'), model: val('#multiApiAModel') } : undefined;
  chatCfgSave();
  const bKey = modelBName || 'B';
  const cb = chatCfgFor(bKey);
  const nameB = val('#multiNameB');
  if (nameB) cb.name = nameB;
  const bBase = val('#multiApiB');
  cb.api = bBase ? { baseUrl: bBase, apiKey: val('#multiApiBKey'), model: val('#multiApiBModel') } : undefined;
  chatCfgSaveFor(bKey, cb);
  const w = box.querySelector('#multiWorld');
  if (w) multiWorldSave(w.value);
  multiStoryRefreshUi();
}

/** 人设卡：给某个角色填详细人设（写回该角色的聊天配置） */
function openPersonaCard(which) {
  const key = which === 'B' ? (modelBName || 'B') : (modelFileName || 'default');
  const cfg = which === 'B' ? chatCfgFor(key) : chatCfg;
  const old = document.getElementById('personaCard');
  if (old) old.remove();
  const btnCss = 'background:#2a3550;color:#eaf2ff;border:1px solid rgba(255,255,255,.2);border-radius:7px;padding:4px 14px;cursor:pointer;font:12px system-ui';
  const fieldCss = 'background:rgba(255,255,255,.06);color:#e6eefc;border:1px solid rgba(110,170,255,.28);border-radius:6px;padding:5px 8px;font:12px system-ui;width:100%;box-sizing:border-box';
  const modal = document.createElement('div');
  modal.id = 'personaCard';
  modal.style.cssText = 'position:fixed;inset:0;z-index:10020;display:flex;align-items:center;justify-content:center;background:rgba(4,6,10,.65)';
  modal.innerHTML =
    '<div style="width:min(560px,92%);max-height:82%;display:flex;flex-direction:column;background:#141a26;border:1px solid rgba(255,255,255,.14);border-radius:14px;color:#e6eefc;font:13px/1.7 system-ui,Microsoft YaHei;box-shadow:0 20px 60px rgba(0,0,0,.6)">' +
      '<div style="padding:12px 16px 4px;font-size:14px;color:#7fd4ff">人设卡 · ' + escHTML(which === 'B' ? (modelBName || '第二角色') : (modelFileName || '她')) + '</div>' +
      '<div style="padding:0 16px 10px;overflow:auto;display:flex;flex-direction:column;gap:5px">' +
        '<label style="font-size:11.5px;color:#9fb0cc">名字</label><input id="pcName" style="' + fieldCss + '">' +
        '<label style="font-size:11.5px;color:#9fb0cc">身份 / 性格描述</label><textarea id="pcDesc" rows="3" placeholder="例：蓝发鲸鱼女仆，温柔有点屑，会撒娇但容易害羞" style="' + fieldCss + '"></textarea>' +
        '<label style="font-size:11.5px;color:#9fb0cc">说话风格</label><textarea id="pcStyle" rows="2" placeholder="例：口语化、爱用「啦」「嘛」、偶尔毒舌；句子短" style="' + fieldCss + '"></textarea>' +
        '<label style="font-size:11.5px;color:#9fb0cc">开场白（单人聊天用）</label><textarea id="pcGreet" rows="2" style="' + fieldCss + '"></textarea>' +
        '<label style="display:flex;align-items:center;gap:6px;font-size:11.5px;color:#9fb0cc"><input id="pcFreeOn" type="checkbox"> 自由编辑 system prompt（替换自动拼装，世界设定也不再拼）</label>' +
        '<textarea id="pcFree" rows="4" style="' + fieldCss + ';display:none"></textarea>' +
      '</div>' +
      '<div style="padding:10px 16px 14px;display:flex;gap:8px;justify-content:flex-end;border-top:1px solid rgba(255,255,255,.08)">' +
        '<button id="pcCancel" style="' + btnCss + '">取消</button><button id="pcSave" style="' + btnCss + '">保存</button>' +
      '</div>' +
    '</div>';
  document.body.appendChild(modal);
  const q = (s) => modal.querySelector(s);
  q('#pcName').value = cfg.name || (which === 'B' ? (modelBName || '第二角色') : (modelFileName || '她'));
  q('#pcDesc').value = cfg.desc || '';
  q('#pcStyle').value = cfg.style || '';
  q('#pcGreet').value = cfg.greeting || '';
  q('#pcFreeOn').checked = !!cfg.freePrompt;
  q('#pcFree').value = cfg.freePrompt || '';
  q('#pcFree').style.display = cfg.freePrompt ? 'block' : 'none';
  q('#pcFreeOn').addEventListener('change', () => { q('#pcFree').style.display = q('#pcFreeOn').checked ? 'block' : 'none'; });
  const close = () => modal.remove();
  q('#pcCancel').addEventListener('click', close);
  modal.addEventListener('click', (e) => { if (e.target === modal) close(); });
  q('#pcSave').addEventListener('click', () => {
    const target = which === 'B' ? chatCfgFor(key) : chatCfg;
    target.name = q('#pcName').value.trim() || target.name;
    target.desc = q('#pcDesc').value.trim();
    target.style = q('#pcStyle').value.trim();
    target.greeting = q('#pcGreet').value.trim();
    target.freePrompt = q('#pcFreeOn').checked ? q('#pcFree').value : '';
    if (which === 'B') chatCfgSaveFor(key, target); else chatCfgSave();
    close();
    multiStoryRefreshUi();
    if (storyUi && storyUi.step) {
      storyUi.step.textContent = '人设卡已保存';
      setTimeout(() => { try { if (storyUi && !multiStory.busy) storyUi.step.textContent = ''; } catch { /* ignore */ } }, 1600);
    }
  });
}
/** 获取某个角色的可用模型列表（独立 API 留空时用全局） */
async function fetchMultiModels(which) {
  if (!storyUi) return;
  const box = storyUi.box;
  const val = (sel) => { const el = box.querySelector(sel); return el ? el.value.trim() : ''; };
  const base = val(which === 'A' ? '#multiApiA' : '#multiApiB');
  const key = val(which === 'A' ? '#multiApiAKey' : '#multiApiBKey');
  const effBase = base || (llmConfig.baseUrl || '');
  const effKey = base ? key : (llmConfig.apiKey || '');
  const hint = (t) => {
    try {
      if (storyUi && storyUi.step) {
        storyUi.step.textContent = t;
        clearTimeout(view.__modelTip);
        view.__modelTip = setTimeout(() => { try { if (storyUi && !multiStory.busy) storyUi.step.textContent = ''; } catch { /* ignore */ } }, 3000);
      }
    } catch { /* ignore */ }
  };
  if (!effBase) { hint('先填该角色的独立 API 地址（或配置全局 API）'); return; }
  hint('获取中…');
  const r = await llmModels({ baseUrl: effBase, apiKey: effKey });
  const dl = box.querySelector(which === 'A' ? '#multiModelListA' : '#multiModelListB');
  const mi = box.querySelector(which === 'A' ? '#multiApiAModel' : '#multiApiBModel');
  if (r && r.ok && r.models && r.models.length) {
    if (dl) dl.innerHTML = r.models.map((m) => '<option value="' + escHTML(m) + '"></option>').join('');
    if (mi && !mi.value) mi.value = r.models[0];
    hint(which + ' 可用模型 ' + r.models.length + ' 个（点模型框选择）');
  } else {
    hint(which + ' 获取失败：' + ((r && r.error) || '未知'));
  }
}

function multiChatBubble(who, text) {
  const row = document.createElement('div');
  row.style.cssText = 'display:flex;flex-direction:column;align-items:' + (who === 'user' ? 'flex-end' : 'flex-start');
  const nameEl = document.createElement('div');
  nameEl.textContent = who === 'user' ? '你' : charName(who);
  nameEl.style.cssText = 'font-size:10px;color:#7fb2e8;margin:0 4px 1px';
  const b = document.createElement('div');
  b.textContent = text;
  b.style.cssText = 'max-width:82%;white-space:pre-wrap;word-break:break-word;padding:6px 10px;border-radius:11px;font-size:12.5px;' +
    (who === 'user'
      ? 'background:rgba(80,140,220,.45);border:1px solid rgba(110,170,255,.4)'
      : 'background:rgba(24,32,48,.92);border:1px solid rgba(255,255,255,.1)');
  row.appendChild(nameEl);
  row.appendChild(b);
  return row;
}
/** 「正在输入…」那一行（追加在消息末尾用） */
function multiTypingRow(who) {
  const row = multiChatBubble(who, '正在输入…');
  try {
    const b = row.lastChild;
    b.style.opacity = '0.65';
    b.style.fontStyle = 'italic';
  } catch { /* ignore */ }
  try { row.className = 'multi-typing'; } catch { /* ignore */ }
  return row;
}
function multiChatList() {
  try { return storyUi ? storyUi.box.querySelector('#storyChatList') : null; } catch { return null; }
}
/** 多剧场历史区高度：默认 CSS 52vh；用户拖动过剧情框高度/记住过高度时，让历史区跟着框高伸缩（不再固定 40vh） */
function syncStoryChatHeight() {
  try {
    const box = (storyUi && storyUi.box) || document.querySelector('#storyBox');
    if (!box) return;
    const list = box.querySelector('#storyChatList');
    if (!list) return;
    const h = parseFloat(box.style.height || '0');
    if (h > 0) list.style.maxHeight = Math.max(120, Math.round(h - 122)) + 'px';
    else list.style.maxHeight = '';
  } catch { /* ignore */ }
}
/** 增量显示/隐藏「正在输入…」行（不动已有消息） */
/** 多人剧场忙碌时：禁用发送按钮但保留输入框文字（AI 生成中不丢用户消息） */
function multiSyncBusyUi() {
  try {
    if (!storyUi || !storyUi.box) return;
    const btn = storyUi.box.querySelector('#storyChatSend');
    const input = storyUi.box.querySelector('#storyChatInput');
    if (btn) {
      btn.disabled = !!multiStory.busy;
      btn.title = multiStory.busy ? 'AI 正在生成回复，生成完才能发送' : '';
    }
    if (input) input.placeholder = multiStory.busy ? 'AI 正在生成回复，稍等…（可以先把下一句打在这里）' : '说点什么…（@名字 可点名，Enter 发送）';
  } catch { /* ignore */ }
}
function multiTypingShow(who) {
  const list = multiChatList();
  if (!list) return;
  const nearBottom = list.scrollHeight - list.scrollTop - list.clientHeight < 40;
  const old = list.querySelector('.multi-typing');
  if (old) list.removeChild(old);
  if (who) {
    list.appendChild(multiTypingRow(who));
    if (nearBottom) list.scrollTop = list.scrollHeight;
  }
}
/** 增量追加一条剧场消息：进历史 + 存盘（超 200 自动剪切归档）+ 只追加新气泡（删被裁剪的旧行），按需滚底 */
function multiPushMsg(m, forceScroll) {
  multiStory.hist.push(m);
  const cut = multiHistSave();
  if (m && m.who === 'user') multiTouchSession(String(m.content || ''));
  const list = multiChatList();
  if (!list) return;
  const nearBottom = list.scrollHeight - list.scrollTop - list.clientHeight < 40;
  const typ = list.querySelector('.multi-typing');
  if (typ) list.removeChild(typ);
  for (let i = 0; i < cut; i++) { if (list.firstChild) list.removeChild(list.firstChild); }
  while (list.children.length >= 200) list.removeChild(list.firstChild);
  list.appendChild(multiChatBubble(m.who, m.content));
  if (forceScroll || nearBottom) list.scrollTop = list.scrollHeight;
}
function multiChatRender() {
  if (!storyUi) return;
  const list = storyUi.box.querySelector('#storyChatList');
  if (!list) return;
  list.innerHTML = '';
  for (const m of multiStory.hist) list.appendChild(multiChatBubble(m.who, m.content));
  if (multiTyping) list.appendChild(multiTypingRow(multiTyping.who));
  list.scrollTop = list.scrollHeight;
}
/** 切换剧情框的“模式”：'story' 只显示剧情设置，'multi' 只显示多人剧场设置（共用字体/背景） */
function storyApplyMode(mode) {
  if (!storyUi) return;
  const m = mode === 'multi' ? 'multi' : 'story';
  storyUi.mode = m;
  try {
    storyUi.box.querySelectorAll('.story-only').forEach((el) => {
      el.style.display = (m === 'story') ? (el.dataset.disp || 'flex') : 'none';
    });
    storyUi.box.querySelectorAll('.multi-only').forEach((el) => {
      el.style.display = (m === 'multi') ? (el.dataset.disp || 'flex') : 'none';
    });
    const lb = storyUi.box.querySelector('#storyLogBtn');
    if (lb) lb.style.display = (m === 'story') ? '' : 'none';
    if (m === 'multi') { try { storyLogHide(); storyImgLibHide(); storyWbHide(true, true); } catch { /* ignore */ } }
  } catch { /* ignore */ }
  if (m === 'multi') { try { multiStoryRefreshUi(); } catch { /* ignore */ } }
  else { try { refreshChapterSel(); } catch { /* ignore */ } }
}
function multiChatShow() {
  if (!storyUi) return;
  const q = (s) => storyUi.box.querySelector(s);
  const t = q('#storyText'); if (t) t.style.display = 'none';
  const c = q('#storyChoices'); if (c) c.style.display = 'none';
  const sc = q('#storyChat'); if (sc) sc.style.display = 'block';
  if (storyUi.name) storyUi.name.textContent = '剧场';
  storyApplyMode('multi');
  multiChatRender();
}
function multiChatHide() {
  if (!storyUi) return;
  const q = (s) => storyUi.box.querySelector(s);
  const sc = q('#storyChat'); if (sc) sc.style.display = 'none';
  const t = q('#storyText'); if (t) t.style.display = '';
  const c = q('#storyChoices'); if (c) c.style.display = 'flex';
  if (storyUi.name) storyUi.name.textContent = '她';
  storyApplyMode('story');
}
function multiParseMention(text) {
  const t = String(text || '');
  // 显式点名（@名字 / /名字）优先，避免"@B 然后正文里提到 A"时误判成 A
  for (const w of ['A', 'B']) {
    const n = charName(w);
    if (!n) continue;
    if (t.indexOf('@' + n) >= 0 || t.indexOf('/' + n) >= 0) return w;
  }
  // 再找直接叫名字
  for (const w of ['A', 'B']) {
    const n = charName(w);
    if (!n) continue;
    if (t.indexOf(n) >= 0) return w;
  }
  return '';
}
async function multiDecideWho(text) {
  const hit = multiParseMention(text);
  if (hit) return [hit];
  if (multiStory.mode === 'round') return ['A', 'B'];
  if (multiStory.mode === 'director') {
    try {
      const sys = '你是多人剧情的导演。在场角色：A="' + charName('A') + '"，B="' + charName('B') + '"。根据用户这句话，只输出应该回复的角色字母（A 或 B），不要输出别的。';
      const r = await charChat('A', [{ role: 'system', content: sys }, { role: 'user', content: text }]);
      const ans = String((r && r.content) || '').trim();
      if (r && r.ok) {
        const hasB = /B/.test(ans);
        const hasA = /A/.test(ans);
        if (hasB && !hasA) return ['B'];
        if (hasA && !hasB) return ['A'];
      }
    } catch { /* ignore */ }
  }
  return [Math.random() < 0.5 ? 'A' : 'B'];   // 默认：随机一个来回答
}
function multiHistoryFor(which) {
  const out = [];
  for (const m of multiStory.hist.slice(-60)) {
    if (m.who === which) out.push({ role: 'assistant', content: m.content });
    else out.push({ role: 'user', content: (m.who === 'user' ? '用户' : '【' + charName(m.who) + '】') + '：' + m.content });
  }
  return out;
}
function applyCharAction(which, raw) {
  try {
    const toks = [];
    String(raw).replace(/〔([^〕]+)〕/g, (m, x) => { toks.push(String(x).trim()); return m; });
    toks.forEach((tok) => {
      if (which === 'A') { try { runActionToken(tok); } catch { /* ignore */ } }
      else { try { modelBAction(tok); } catch { /* ignore */ } }
    });
  } catch { /* ignore */ }
}
let bExprDefs = null;
function modelBAction(tok) {
  if (!modelB) return;
  tok = String(tok == null ? '' : tok).trim();
  if (!tok) return;
  try {
    if (!bExprDefs) {
      const s = modelB.internalModel && modelB.internalModel.settings;
      bExprDefs = (s && Array.isArray(s.expressions)) ? s.expressions : [];
    }
    const cands = (typeof exprTokenCandidates === 'function') ? exprTokenCandidates(tok) : [tok];
    const isWm = (n) => isWatermarkExprName(n, modelBName || '');
    if (cands.some((t) => isWm(t))) { console.log('[actB] 拒绝水印类 AI 表情：' + tok); return; }
    const hit = cands.map((t) => bExprDefs.find((e) => e && e.Name === t)).find(Boolean);
    if (hit) { if (isWm(hit.Name)) { console.log('[actB] 拒绝水印类 AI 表情：' + hit.Name); return; } bApplyExpression(hit).catch(() => { /* ignore */ }); return; }
    // 兜底：第二模型的「AI 表情标签」→ 真实表情名
    const map = exprTags[modelBName || ''] || {};
    const exprName = Object.keys(map).find((k) => cands.indexOf(String(map[k] || '').trim()) >= 0);
    if (exprName) {
      const d = bExprDefs.find((e) => e && e.Name === exprName);
      if (d) { if (isWm(d.Name)) { console.log('[actB] 拒绝水印类 AI 表情：' + d.Name); return; } bApplyExpression(d).catch(() => { /* ignore */ }); return; }
    }
    // 兜底：B 模型自己的表情名/标签（含 >< 归一化、去掉尾部“表情/状态”）
    const bNames = bExprDefs.map((e) => e && e.Name).filter(Boolean);
    const alias = actionWordToExpr(tok, modelBName || '', bNames);
    if (alias) {
      const d = bExprDefs.find((e) => e && e.Name === alias);
      if (d) { if (isWm(d.Name)) { console.log('[actB] 拒绝水印类 AI 表情：' + d.Name); return; } bApplyExpression(d).catch(() => { /* ignore */ }); return; }
    }
    // 通用「恢复默认」/ 反义词（如 伞打开）→ 清掉第二模型当前 AI 表情
    if (cands.some((t) => RESET_EXPR_TAGS.has(t)) || aiInverseExprForTag(tok, modelBName || '', bNames)) {
      bRestoreExprParams();
      console.log('[actB] 清空 AI 表情（' + tok + '）');
    }
  } catch { /* ignore */ }
}
async function bApplyExpression(def) {
  if (!modelB || !def || !def.File) return;
  if (isWatermarkExprName(def.Name, modelBName || '')) { console.log('[actB] 拒绝水印类 AI 表情：' + def.Name); return; }
  const bAt = modelB;
  try {
    let json = def._bJson;
    if (!json) {
      const r = await fetch('/model2/' + String(def.File), { cache: 'no-store' });
      if (modelB !== bAt) return;
      if (!r.ok) return;
      json = await r.json();
      if (modelB !== bAt) return;
      def._bJson = json;
    }
    if (modelB !== bAt) return;
    const core2 = modelB.internalModel.coreModel;
    bRestoreExprParams();   // 先撤销上一个 B 表情（避免参数累积/闭眼残留），再应用本次
    for (const p of (json.Parameters || [])) {
      const id = String((p && p.Id) || '');
      if (!id) continue;
      const i = coreHasParam(core2, id) ? core2.getParameterIndex(id) : -1;
      if (i < 0) continue;
      if (bWatermarkOwns(id)) continue;   // 水印持久层优先，不让临时 AI 表情覆盖
      const cur = core2.getParameterValueByIndex(i);
      const blend = p.Blend || 'Add';
      let v = blend === 'Add' ? cur + p.Value : (blend === 'Multiply' ? cur * p.Value : p.Value);
      try {
        const min = typeof core2.getParameterMinimumValue === 'function' ? core2.getParameterMinimumValue(i) : -Infinity;
        const max = typeof core2.getParameterMaximumValue === 'function' ? core2.getParameterMaximumValue(i) : Infinity;
        if (v < min) v = min; if (v > max) v = max;
      } catch { /* ignore */ }
      if (!(id in bExprSaved)) bExprSaved[id] = cur;
      bExprApplied[id] = v;
      if (id === 'ParamEyeLOpen') bExprEyeL = v;
      else if (id === 'ParamEyeROpen') bExprEyeR = v;
      else if (id === 'ParamMouthOpenY') bExprMouthOpen = v;
      core2.setParameterValueByIndex(i, v, 1);
    }
    if (bExprClearTimer) clearTimeout(bExprClearTimer);
    bExprClearTimer = setTimeout(() => {
      bExprClearTimer = 0;
      bRestoreExprParams();   // B 的 AI 表情也定时还原（不看 autoMode；手动模式同样只闪 3.2 秒）
    }, 3200);
  } catch { /* ignore */ }
}
async function multiSend(text) {
  if (!multiStory.on || multiStory.busy) return;
  const input = storyUi && storyUi.box.querySelector('#storyChatInput');
  const t = String((text != null && text !== '') ? text : (input ? input.value : '') || '').trim();
  if (!t) return;
  multiStory.busy = true;
  try { multiSyncBusyUi(); } catch { /* ignore */ }
  try { multiLook = null; gazeTarget.x = 0; gazeTarget.y = 0; multiSpeechClear(); } catch { /* ignore */ }
  if (input) input.value = '';
  multiPushMsg({ who: 'user', content: t }, true);
  let who = [];
  try {
    who = await multiDecideWho(t);
    // 队列：先由决定的角色回复；回复里提到另一个角色时，被提到的角色自动接话（最多 2 层，每个角色一轮只回一次）
    const queue = who.slice();
    const spoken = new Set();
    let chain = 0;
    while (queue.length) {
      if (!(story && multiStory.on)) { queue.length = 0; break; }   // 请求期间退出了剧场 → 不再继续队列
      const w = queue.shift();
      multiTyping = { who: w };
      multiTypingShow(w);
      const msgs = [{ role: 'system', content: multiSystemPrompt(w) }].concat(multiHistoryFor(w));
      const r = await charChat(w, msgs);
      multiTyping = null;
      multiTypingShow(null);
      const stillIn = !!(story && multiStory.on);   // 请求期间退出剧场：回复照样存历史，但不动表情/口型/接话
      if (!r.ok) {
        multiPushMsg({ who: w, content: '（出错了：' + (r.error || '未知') + '）' }, false);
      } else {
        const raw = String(r.content || '').trim();
        const clean = chatStripActions(raw) || '……';
        multiPushMsg({ who: w, content: clean }, false);
        if (stillIn) {
          const other = w === 'A' ? 'B' : 'A';
          if (multiExprOn) {
            let actionRaw = raw;
            if (!rawHasActionTag(raw)) {
              // 用户明确要求了某个表情、但 AI 只写文字没带〔标签〕→ 本地兜底（只在台词点名/请求的是当前角色时）
              const ownName = charName(w), otherName = charName(other);
              const ownMentioned = !!(ownName && t.indexOf(ownName) >= 0);
              const otherMentioned = !!(otherName && t.indexOf(otherName) >= 0);
              if (!(otherMentioned && !ownMentioned)) {
                const fb = findRequestedExprName(t, w === 'B' ? (modelBName || '') : modelFileName, w === 'B' ? modelBExpressionNames() : expressionNames());
                if (fb) { actionRaw = raw + '〔' + fb + '〕'; console.log('[act] AI 未写标签，按用户请求兜底：' + fb); }
              }
            }
            applyCharAction(w, actionRaw);
          }
          if (multiBgOn) { try { multiApplySceneTag(raw); } catch { /* ignore */ } }
          const ms = talkMsForText(clean);
          const slot = multiSpeechEnqueue(w, ms);
          spoken.add(w);
          const mentionOther = clean.indexOf(charName(other)) >= 0;
          // B 规则：只有「提到对方名字」或「自动接话链」时才双方对视（开关关掉则完全不触发）
          if (multiGazeOn && (mentionOther || chain > 0)) {
            try { multiLook = { until: Math.max(performance.now() + 1500, slot.endAt + 800), dir: 0 }; } catch { /* ignore */ }
          }
          // 她话里提到了另一个角色 → 让那个角色接一句（最多串 2 层）
          // !queue.includes(other)：轮流模式下对方已在队列里时不要重复入队（否则会回两次）
          if (chain < 2 && !spoken.has(other) && !queue.includes(other) && mentionOther) {
            chain++;
            queue.push(other);
          }
        }
      }
    }
  } catch (e) {
    multiTyping = null;
    multiTypingShow(null);
    multiPushMsg({ who: who[0] || 'A', content: '（出错了：' + e.message + '）' }, false);
  }
  multiTyping = null;
  multiTypingShow(null);
  multiStory.busy = false;
  try { multiSyncBusyUi(); } catch { /* ignore */ }
  noteInteract();
}

/** 把当前生效的人设同步进编辑器文本框（profile.json 异步加载完后调用） */
function syncPersonaEditor() {
  try {
    document.querySelectorAll('.persona-ta').forEach((ta) => {
      ta.value = getLines(ta.dataset.key).join('\n');
    });
    document.querySelectorAll('.persona-alias').forEach((inp) => {
      const cur = (personaAliasMap && Array.isArray(personaAliasMap[inp.dataset.role])) ? personaAliasMap[inp.dataset.role].join(', ') : '';
      inp.value = cur;
    });
  } catch { /* ignore */ }
}

// ---------------- 人设/台词编辑器（P3-4，A 案：两种模式都显示） ----------------
// 挂在「皮套（模型）」组内、模型参数之后；动态挂载 → 不占主面板组编号（折叠状态同「模型参数」不持久化）
const PERSONA_GROUPS = [
  { g: '戳一戳', keys: ['pokeHead', 'pokeBody', 'pokeLow', 'pokeEar', 'pokeHair', 'pokeSkirt', 'pokeTail'] },
  { g: '互动', keys: ['swing', 'hover', 'ruaStart', 'ruaEnd', 'petShort', 'petMid', 'petLong'] },
  { g: '睡意 / 苏醒', keys: ['sleepYawn', 'sleepZzz', 'wakeSurprise', 'wakeYawn', 'wakeLine'] },
  { g: '提醒', keys: ['alarmLunch', 'alarmDinner', 'alarmSleep', 'alarmLate'] },
  { g: '闲聊', keys: ['idle'] },
];
const PERSONA_LABELS = {
  pokeHead: '戳头', pokeBody: '戳身', pokeLow: '戳下身', pokeEar: '捏耳', pokeHair: '弄头发',
  pokeSkirt: '掀裙', pokeTail: '拽尾巴', swing: '甩晕', hover: '悬停', ruaStart: 'rua 开始',
  ruaEnd: 'rua 结束', petShort: '摸头（短）', petMid: '摸头（中）', petLong: '摸头（长）',
  sleepYawn: '犯困哈欠', sleepZzz: '睡着', wakeSurprise: '惊醒', wakeYawn: '醒后哈欠',
  wakeLine: '醒来台词', alarmLunch: '午饭提醒', alarmDinner: '晚饭提醒', alarmSleep: '睡觉提醒',
  alarmLate: '深夜提醒', idle: '闲聊气泡',
};
function buildPersonaPanel() {
  const mount = document.getElementById('modelParamMount');
  const host = mount && mount.parentElement;   // 「皮套（模型）」组
  if (!host || host.querySelector('.persona-group')) return;
  const group = document.createElement('div');
  group.className = 'group collapsible collapsed persona-group';
  let html = '<div class="gtitle" data-toggle><span><span class="caret">▸</span>人设 / 台词（本模型）</span><span class="tip">默认 ' + escHTML(modelFileName || '当前模型') + ' 人设</span></div>';
  html += '<div class="body">';
  html += '<div class="hint">一句一行，气泡时随机抽。只覆盖改过的键，其余保持默认；保存写入模型目录 profile.json。</div>';
  for (const { g, keys } of PERSONA_GROUPS) {
    html += '<div class="hint" style="margin-top:6px">' + g + '</div>';
    for (const k of keys) {
      html += '<div class="row" style="margin-top:4px"><span class="label">' + escHTML(PERSONA_LABELS[k] || k) + '</span></div>';
      html += '<textarea class="persona-ta" data-key="' + k + '" rows="2" style="width:100%;box-sizing:border-box;background:rgba(255,255,255,.06);color:#dcebff;border:1px solid rgba(110,170,255,.28);border-radius:6px;font:11.5px/1.5 system-ui;padding:4px 6px;resize:vertical">' + escHTML(getLines(k).join('\n')) + '</textarea>';
    }
  }
  html += '<div class="hint" style="margin-top:8px">—— 参数别名（aliases）：逗号分隔多个参数 ID，按顺序尝试；本模型命名不标准时填这里 ——</div>';
  const ALIAS_ROLES = ['身体角度X', '身体角度Y', '身体角度Z', '头部角度X', '头部角度Y', '头部角度Z', '笑眼', '眼睛开合L', '眼睛开合R', '嘴型', '张嘴', '眉毛', '眼睛开合', '眼珠', '呼吸参数', '肩膀', '头发摆动', '裙摆', '尾巴', '兽耳'];
  for (const role of ALIAS_ROLES) {
    const cur = (personaAliasMap && Array.isArray(personaAliasMap[role])) ? personaAliasMap[role].join(', ') : '';
    html += '<div class="row" style="margin-top:3px"><span class="label">' + escHTML(role) + '</span><span class="tip" style="font-size:10px;color:#5c7189">' + escHTML((ROLES[role] || []).slice(0, 2).join(' / ')) + '</span></div>';
    html += '<input class="persona-alias" data-role="' + role + '" placeholder="例：' + escHTML((ROLES[role] || [])[0] || '') + '" value="' + escHTML(cur) + '" style="width:100%;box-sizing:border-box;background:rgba(255,255,255,.06);color:#dcebff;border:1px solid rgba(110,170,255,.28);border-radius:6px;font:11.5px system-ui;padding:3px 6px">';
  }
  html += '<div class="btnrow" style="margin-top:8px"><button id="personaApply">应用</button><button id="personaReset">恢复默认</button><button id="personaSave">保存 profile.json</button></div>';
  html += '<div class="hint" id="personaMsg" style="min-height:14px"></div>';
  html += '</div>';
  group.innerHTML = html;
  host.appendChild(group);
  const msg = (t) => { const m = groupScope(group).querySelector('#personaMsg'); if (m) m.textContent = t; };
  // 折叠交给 buildPanel 末尾的全局 .gtitle[data-toggle] 处理器（本组在它之前挂载，会被一并绑定）
  // —— 不能再自己绑一次 click，否则两次 toggle 抵消、点不开（走查发现的 bug）
  const collectTa = () => {
    const obj = {};
    groupScope(group).querySelectorAll('.persona-ta').forEach((ta) => {
      const ls = ta.value.split('\n').map((s) => s.trim()).filter(Boolean);
      if (ls.length) obj[ta.dataset.key] = ls;
    });
    return obj;
  };
  const collectAliases = () => {
    const obj = {};
    groupScope(group).querySelectorAll('.persona-alias').forEach((inp) => {
      const ids = inp.value.split(/[,，\s]+/).map((s) => s.trim()).filter(Boolean);
      if (ids.length) obj[inp.dataset.role] = ids;
    });
    return obj;
  };
  const applyAliases = (obj) => {
    personaAliasMap = Object.keys(obj).length ? obj : null;
    // 别名变化 → 重新扫描 + 重解析 OV 索引（面板门控要重新加载才完整生效）
    try { refreshModelScan(false); } catch { /* ignore */ }
    try { if (model && model.internalModel) { OV.ready = false; ovInit(model.internalModel.coreModel); } } catch { /* ignore */ }
  };
  group.querySelector('#personaApply').addEventListener('click', () => {
    const obj = collectTa();
    personaLines = Object.keys(obj).length ? obj : null;
    const aliases = collectAliases();
    applyAliases(aliases);
    msg('已应用（台词 ' + Object.keys(obj).length + ' 组 / 别名 ' + Object.keys(aliases).length + ' 项，即时生效；未写文件）');
  });
  group.querySelector('#personaReset').addEventListener('click', () => {
    personaLines = null;
    personaAliasMap = null;
    groupScope(group).querySelectorAll('.persona-ta').forEach((ta) => { ta.value = getLines(ta.dataset.key).join('\n'); });
    groupScope(group).querySelectorAll('.persona-alias').forEach((inp) => { inp.value = ''; });
    msg('已恢复默认人设（台词 + 别名）');
  });
  group.querySelector('#personaSave').addEventListener('click', async () => {
    const obj = collectTa();
    const aliases = collectAliases();
    // 保留 profile.json 里没在本编辑器编辑过的键（exprMap/motionMap 等）
    const base = Object.assign({}, personaRawProfile || {});
    if (Object.keys(obj).length) base.lines = obj; else delete base.lines;
    if (Object.keys(aliases).length) base.aliases = aliases; else delete base.aliases;
    if (!base.lines && !base.aliases && !base.exprMap && !base.motionMap) { msg('没有可保存的内容（全是默认）'); return; }
    const payload = JSON.stringify(base, null, 2);
    try {
      if (window.petApi && window.petApi.savePersona) {
        const r = await window.petApi.savePersona(payload);
        if (r && r.ok) {
          personaLines = Object.keys(obj).length ? obj : null;
          personaAliasMap = Object.keys(aliases).length ? aliases : null;
          personaRawProfile = base;
          msg('已保存 → ' + r.file);
        } else msg('保存失败：' + ((r && r.error) || '未知'));
      } else {
        // 浏览器调试模式：下载 profile.json，用户自己放进模型目录
        const blob = new Blob([payload], { type: 'application/json' });
        const a = document.createElement('a');
        a.href = URL.createObjectURL(blob);
        a.download = 'profile.json';
        a.click();
        setTimeout(() => URL.revokeObjectURL(a.href), 5000);
        personaLines = Object.keys(obj).length ? obj : null;
        personaAliasMap = Object.keys(aliases).length ? aliases : null;
        personaRawProfile = base;
        msg('已下载 profile.json（浏览器模式：放进模型目录后生效）');
      }
    } catch (e) { msg('保存失败：' + e.message); }
  });
}

let ruaEnabled = true;
let pokeEnabled = true;
let swingEnabled = true;
let bondExpr = '脸红';            // 羁绊升级时做的表情（可配置；空 = 不做）
let swayEnabled = false;          // 随风左右摇摆（手动开关）
let swayPhase = 0;                // 摇摆相位
let breathPhase = 0;              // 呼吸相位
// 发丝惯性（身体动作带动头发滞后摆动）：5 级弹簧状态（发根→发梢）+ 上一帧的头/身体角度
let hairX = [0, 0, 0, 0, 0];
let hairVX = [0, 0, 0, 0, 0];
let hairY = [0, 0, 0, 0, 0];
let hairVY = [0, 0, 0, 0, 0];
let hairPrevAx = 0;
let hairPrevAy = 0;
let hairPrevAz = 0;
let hairPrevBx = 0;
let hairPrevBy = 0;
let hairPrevT = 0;
let hairRestX = 0;   // 慢跟随的"静止角"（头停住后追上当前角度 → 摆动目标归零 → 回落）
/** 模型自带物理是否已接通（有 raw 输入回灌）：通了就不再叠加手写发丝惯性，避免两套弹簧打架 */
function physicsFeedActive() {
  try { return !!(typeof model !== 'undefined' && model && model.__physFeed && model.__physFeed.active); } catch { return false; }
}
/** 模型是否带自带物理（physics3）：有的话发丝/裙摆交给自带物理，不叠加手写惯性（大肥鱼靠回灌 raw，薇薇安等直接读 ParamAngle） */
function physicsPresent() {
  try { return !!(typeof model !== 'undefined' && model && model.internalModel && model.internalModel.physics); } catch { return false; }
}
let hairRestY = 0;
let alarmsEnabled = false;
let bondPts = 0;
let bondLevelSeen = 0;
let alarmsDone = {};

let dizzy = { until: 0, amp: 0 };
let gesture = null;
let lastDragSpeed = 0;
let lastDragAt = 0;
// rua鱼交互：长按判定 / 揉 / 松手 wink
// rua 的状态/常量都放在下面"rua鱼交互"那一节里（避免重复声明）



function bondLevelIndex() {
  let idx = 0;
  for (let k = 0; k < BOND_LEVELS.length; k++) if (bondPts >= BOND_LEVELS[k].at) idx = k;
  return idx;
}

function refreshBondUi() {
  if (!panelEl) return;
  const t = pQuery('#bondText');
  const b = pQuery('#bondBar');
  if (!t || !b) return;
  const lv = bondLevelIndex();
  const cur = BOND_LEVELS[lv];
  const next = BOND_LEVELS[lv + 1];
  if (next) {
    const pct = Math.max(0, Math.min(100, ((bondPts - cur.at) / (next.at - cur.at)) * 100));
    t.textContent = cur.name + ' · ' + Math.floor(bondPts) + '/' + next.at;
    b.style.width = pct.toFixed(0) + '%';
  } else {
    t.textContent = cur.name + ' · 满级';
    b.style.width = '100%';
  }
}

/** 互动开关（存进 settings.json） */
function setInteractToggle(kind, on) {
  if (kind === 'ruaOn') ruaEnabled = !!on;
  else if (kind === 'pokeOn') pokeEnabled = !!on;
  else if (kind === 'swingOn') swingEnabled = !!on;
  else if (kind === 'swayOn') { swayEnabled = !!on; if (!on) swayPhase = 0; }
  else if (kind === 'alarmsOn') alarmsEnabled = !!on;
  syncSwitches();
  UIStore.saveSoon();
}

function gainBond(n) {
  bondPts = Math.max(0, Math.min(9999, bondPts + n));
  const lv = bondLevelIndex();
  if (lv > bondLevelSeen) {
    bondLevelSeen = lv;
    say('羁绊 → ' + BOND_LEVELS[lv].name, 3200);
    if (autoMode) {
      if (bondExpr) loadExpression(bondExpr);
      setTimeout(() => { if (autoMode && manualExprs.size === 0) resetExpression(); }, 3200);
    }
  }
  refreshBondUi();
  UIStore.saveSoon();
}

/** 按点击高度分区：头 / 上身 / 下身 */
function zoneAt(clientY) {
  try {
    const top = model.y - model.height;
    const rel = (clientY - top) / model.height;
    return rel < 0.26 ? 'head' : (rel < 0.58 ? 'body' : 'low');
  } catch { return 'body'; }
}

// ---- rua鱼交互：在头上（头＋脸）长按左键再揉 ----
// 参考 DeepFish（PetWindow.Touch.cs）的实现：
//   · 只动头：头朝手的【反方向】转，眼睛看着手；水平 22° / 垂直 14° / 歪头 7°
//   · 眼睛 0.45 开度 + 笑眼；手靠两侧单闭那只眼（0.65 进 / 0.5 出，带迟滞），手在脸中间双眼闭
//   · 摸的时候保留眨眼，换成慢眨眼；松手后头先回正，再演"摸后"反应
const RUA_HOLD_MS = 280;      // 按多久算"长按"
const RUA_CANCEL_PX = 60;     // 单向拖动超过这个距离才让位给窗口拖动（揉是来回的，不会触发）
const RUA_OPEN = 0.45;        // 笑眼开度（DeepFish 用 .45）
const RUA_SMILE = 0.9;        // EyeSmile
const RUA_MOUTH = 0.5;        // 嘴角
const RUA_K = 150, RUA_C = 14;          // 抚摸时的头弹簧（每秒单位，同 DeepFish）
const RUA_RET_K = 110, RUA_RET_C = 22;  // 松手回正（略欠阻尼但不过冲，回正更柔和）
const RUA_SPEED = 45;         // 低于这个速度不算"在摸"
const RUA_EYE_CLOSED = 0.06;  // 闭眼笑时的开度

let rua = null;               // 当前抚摸会话
let ruaPending = null;
let ruaHoldTimer = null;
let leftDown = false;
let ruaRel = null;            // 松手后的过渡 {start}
let ruaPinT = null;           // 测试用：把松手过渡钉在第 ruaPinT 毫秒（正常为 null）
let ruaArmRaised = false;     // 摸到一会儿就把手抬到胸前（举手动作）
let ruaTiltZ = 0;             // rua 期间写入的歪头角，松手后平滑归零
let ruaWinkNow = null;        // 正在 wink {start}
let ruaWinkDone = false;
let ruaAfter = null;          // 摸后反应 {at, tier}
let ruaLastOpen = 1;          // 诊断：最后一帧写进去的眼睛开度
let ruaHeadX = 0, ruaHeadY = 0, ruaHeadVX = 0, ruaHeadVY = 0;
let ruaLastFrame = 0;
let ruaBlink = { start: -1, next: 0 };
let ruaLastDown = null;       // 诊断用：最后一次在头部按下的位置

function ruaCancelPending() {
  if (ruaHoldTimer) { clearTimeout(ruaHoldTimer); ruaHoldTimer = null; }
  ruaPending = null;
}

/** 头 + 脸：模型高度的上 34% */
function inRuaZone(clientY) {
  try {
    const h = model.height;
    if (!(h > 0)) return true;
    return (clientY - (model.y - h)) / h < 0.34;
  } catch { return true; }
}

/** 手相对头心的位置（-1.3..1.3）：头半宽按 120 CSS px、半高 90 估 */
function ruaHandU(clientX, clientY) {
  try {
    const c = headCenter();
    return {
      ux: Math.max(-1.3, Math.min(1.3, (clientX - c.x) / 120)),
      uy: Math.max(-1.3, Math.min(1.3, (clientY - c.y) / 90)),
    };
  } catch { return { ux: 0, uy: 0 }; }
}

function startRuaNow(reason) {
  if (rua || !ruaPending) return false;
  const cx = ruaPending.cx;
  const cy = ruaPending.cy;
  if (ruaHoldTimer) { clearTimeout(ruaHoldTimer); ruaHoldTimer = null; }
  rua = {
    start: performance.now(), moveMs: 0, travel: 0,
    lastCX: null, lastCY: null, velX: 0,
    px: 0, py: 0, side: 0, face: true, blushed: false,
  };
  // 用按下的位置初始化"上一次坐标"，这样进入后第一下移动就能算（否则第一次会被吞掉）
  rua.lastCX = typeof cx === 'number' ? cx : null;
  rua.lastCY = typeof cy === 'number' ? cy : null;
  rua.lastMoveAt = performance.now();
  ruaHeadX = ruaHeadY = ruaHeadVX = ruaHeadVY = 0;
  ruaBlink = { start: -1, next: performance.now() + 1200 + Math.random() * 1200 };
  ruaAfter = null;
  ruaRel = null;
  ruaArmRaised = false;
  ruaTiltZ = 0;
  ruaLastOpen = 1;
  ruaPending = null;
  if (typeof cx === 'number') {
    lastPointerPos = { x: cx, y: typeof cy === 'number' ? cy : 0 };
    const u = ruaHandU(cx, cy);
    rua.px = u.ux;
    rua.py = u.uy;
    rua.face = Math.abs(u.ux) < 0.45;
  }
  console.log('[rua] begin (' + (reason || 'hold') + ')');
  if (Math.random() < 0.6) say(pickLine('ruaStart'), 1500);
  return true;
}

/** 左键按在头部区域内 → 进入"长按/揉动"判定 */
function ruaMaybeStart(e) {
  if (!ruaEnabled || !model || rua) return;
  let rel = -1;
  try {
    rel = (e.clientY - (model.y - model.height)) / model.height;
    if (!isFinite(rel)) rel = 0;
  } catch { rel = 0; }
  ruaLastDown = { y: Math.round(e.clientY), rel: rel, at: Date.now(), hit: rel >= 0 && rel < 0.34 };
  console.log('[rua] down y=' + Math.round(e.clientY) + ' rel=' + rel.toFixed(2) +
    ' zone=' + (ruaLastDown.hit ? 'head' : 'out') + ' enabled=' + ruaEnabled);
  if (!ruaLastDown.hit) return;
  leftDown = true;
  ruaPending = {
    at: performance.now(), cx: e.clientX, cy: e.clientY,
    sx: e.screenX, sy: e.screenY, lastX: e.screenX, lastY: e.screenY,
    reversals: 0, dir: 0, sameDir: 0,
  };
  lastPointerPos = { x: e.clientX, y: e.clientY };
  if (ruaHoldTimer) clearTimeout(ruaHoldTimer);
  ruaHoldTimer = setTimeout(() => {
    ruaHoldTimer = null;
    if (!leftDown || !ruaPending || rua) return;
    if (performance.now() - ruaPending.at < RUA_HOLD_MS - 30) return;  // 定时器被提前触发就等下一轮
    startRuaNow('hold');
  }, RUA_HOLD_MS);
}

/** 长按/揉动判定：'begin' | 'cancel' | 'wait'（抽出来方便单测） */
function ruaTrackMove(screenX, screenY) {
  if (!ruaPending) return '';
  const dist = Math.hypot(screenX - ruaPending.sx, screenY - ruaPending.sy);
  const dir = screenX - ruaPending.lastX > 2 ? 1 : (screenX - ruaPending.lastX < -2 ? -1 : 0);
  if (dir && ruaPending.dir && dir !== ruaPending.dir) {
    ruaPending.reversals++;
    ruaPending.sameDir = 0;
  }
  if (dir) {
    ruaPending.dir = dir;
    ruaPending.sameDir = (ruaPending.sameDir || 0) + Math.abs(screenX - ruaPending.lastX);
  }
  ruaPending.lastX = screenX;
  ruaPending.lastY = screenY;
  if (ruaPending.reversals >= 2 || performance.now() - ruaPending.at >= RUA_HOLD_MS) {
    startRuaNow(ruaPending.reversals >= 2 ? 'rub' : 'hold');
    return rua ? 'begin' : 'wait';
  }
  if ((ruaPending.sameDir || 0) > RUA_CANCEL_PX || dist > 160) {
    console.log('[rua] cancel sameDir=' + Math.round(ruaPending.sameDir || 0) + ' dist=' + Math.round(dist));
    ruaCancelPending();
    return 'cancel';
  }
  return 'wait';
}

/** 揉：累计"真的在动"的时间/距离 + 单眼迟滞 + 3 秒脸红 */
function ruaMove(clientX, clientY) {
  if (!rua) return;
  const now = performance.now();
  const dtReal = Math.max(0.004, Math.min(0.6, (now - (rua.lastMoveAt || now)) / 1000));
  const dt = Math.min(0.05, dtReal);   // 弹簧用小步长；计时间用真实 dt
  rua.lastMoveAt = now;
  const px = rua.lastCX;
  const py = rua.lastCY;
  rua.lastCX = clientX;
  rua.lastCY = clientY;
  if (px == null) return;
  const dx = clientX - px;
  const dy = clientY - py;
  const dist = Math.hypot(dx, dy);
  rua.travel += dist;
  if (dist / dtReal > RUA_SPEED) rua.moveMs += dtReal * 1000;   // 只累计"真的在动"的时间
  rua.velX = rua.velX * 0.72 + (dx / dt) * 0.28;
  const u = ruaHandU(clientX, clientY);
  rua.px = u.ux;
  rua.py = u.uy;
  rua.face = Math.abs(u.ux) < 0.45;
  // 单闭哪只眼：进 / 出各一道门槛（迟滞）
  if (rua.side === 0) rua.side = u.ux > 0.65 ? 1 : (u.ux < -0.65 ? -1 : 0);
  else if (rua.side > 0 && u.ux < 0.5) rua.side = 0;
  else if (rua.side < 0 && u.ux > -0.5) rua.side = 0;
  if (!rua.blushed && rua.moveMs > 3000) {
    rua.blushed = true;
    flashExpression('脸红', 2000);
  }
}

/** 松手：慢慢睁眼（0.9s）+ 脸红微笑；抬手的话把手放下；再排"摸后"台词 */
function ruaEnd() {
  if (!rua) return;
  const ms = Math.round(rua.moveMs);
  const travel = Math.round(rua.travel);
  const touched = travel > 8 && ms > 400;
  // wink 用哪只眼：手在左 → 她右眼（eyeR，屏幕左侧）；手在右 → 她左眼（eyeL）
  const winkSide = rua.px < 0 ? -1 : 1;
  rua = null;
  ruaRel = { start: performance.now(), side: winkSide };
  ruaPinT = null;
  console.log('[rua] end moveMs=' + ms + ' travel=' + travel);
  if (!touched) { ruaAfter = null; return; }
  const tier = ms >= 8000 ? 3 : (ms >= 3000 ? 2 : 1);
  ruaAfter = { at: performance.now() + 1000, tier };
  gainBond(Math.min(6, 0.6 + (ms / 1000) * 1.2));
}

/** 单击 = 戳一戳：按部位给不同反应 + 台词，顺便涨一点羁绊 */
// 临时表情：闪一下之后恢复之前的自动表情（避免戳完一直挂着 ＞＜）
let pokeExprTimer = null;
let pokePrevExpr = null;      // 连点时的"原始表情"只记一次，否则会把上一次的临时表情当成要恢复的表情
function flashExpression(name, ms) {
  // 关键：只有第一下戳的时候记住原表情；连续戳（＞＜ → ＞＜/脸红）不覆盖，
  // 否则恢复时会把旧临时表情（＞＜）当成要回到的状态，导致一直保持 ＞＜
  if (!pokeExprTimer) pokePrevExpr = (typeof autoExpr !== 'undefined' ? autoExpr : null);
  try { loadExpression(name); } catch { /* ignore */ }
  if (pokeExprTimer) clearTimeout(pokeExprTimer);
  pokeExprTimer = setTimeout(() => {
    pokeExprTimer = null;
    const back = pokePrevExpr;
    pokePrevExpr = null;
    if (autoMode) {
      try { loadExpression(null); } catch { /* ignore */ }   // 交回自动调度
    } else {
      try { loadExpression(back); } catch { /* ignore */ }
    }
  }, ms || 2200);
}

/** 立即结束「闪一下」临时表情并恢复闪之前的自动表情（退出剧情/换章/重开时用；不动手动勾选的表情） */
function clearFlashExpression() {
  storyFlashPreset = null;
  if (!pokeExprTimer) return;
  clearTimeout(pokeExprTimer);
  pokeExprTimer = null;
  const back = pokePrevExpr;
  pokePrevExpr = null;
  try { loadExpression(autoMode ? null : back); } catch { /* ignore */ }
}

function onPetClick(e) {
  if (story || chatSession) return;
  if (!model || !pokeEnabled) return;
  const part = partAt(e.clientX, e.clientY);
  const dir = e.clientX >= model.x ? 1 : -1;
  const fx = (kind) => { partFx = { part: kind, start: performance.now(), dir }; };
  switch (part) {
    case 'ear':
      fx('ear');
      flashExpression('＞＜', 2000);
      say(pickLine('pokeEar'), 2200);
      gainBond(0.6);
      break;
    case 'hair':
      fx('hair');
      flashExpression('＞＜', 2000);
      say(pickLine('pokeHair'), 2200);
      gainBond(0.4);
      break;
    case 'face':
    case 'head':
      fx('hair');
      flashExpression('＞＜', 2000);
      playAutoMotion('狗尾草切换出来', 2600);
      say(pickLine('pokeHead'), 2200);
      gainBond(0.6);
      break;
    case 'chest':
      flashExpression('脸红', 2000);
      say(pickLine('pokeBody'), 2200);
      gainBond(0.6);
      break;
    case 'skirt':
      fx('skirt');
      flashExpression('脸红', 2000);
      say(pickLine('pokeSkirt'), 2200);
      gainBond(0.3);
      break;
    case 'tail':
      fx('tail');
      flashExpression('＞＜', 2000);
      say(pickLine('pokeTail'), 2200);
      gainBond(0.5);
      break;
    case 'leg':
    default:
      flashExpression('脸红', 2000);
      say(pickLine('pokeLow'), 2200);
      gainBond(0.2);
      break;
  }
  hoverSince = 0;
  hoverReacted = false;
  setTimeout(() => {
    if (autoMode && manualExprs.size === 0) resetExpression();
  }, 1500);
}

/** 平滑插值（淡入淡出用） */
let slowUntil = 0;            // 慢放窗口结束时间
let slowVal = 1;              // 慢放倍速
function slowMotion(ms, val) {
  slowUntil = performance.now() + ms;
  slowVal = val;
}

// 成对过渡动作（默认手↔举手、竖手指/狗尾草等）用 FORCE 优先级启动：
// 库的 MotionManager 在普通优先级(2)进行中时会拒绝另一个普通优先级动作，
// 导致“举手切默认手”被当前“默认手切举手”拦下，手一直停在举起状态。
const MOTION_PRIORITY_FORCE = 3;
function playTransitionMotion(name) {
  if (!model || !name) return;
  try {
    const p = model.motion(name, undefined, MOTION_PRIORITY_FORCE);
    if (p && typeof p.catch === 'function') p.catch(() => {});
  } catch { /* ignore */ }
}

function smoothstep(a, b, x) {
  const t = Math.max(0, Math.min(1, (x - a) / (b - a)));
  return t * t * (3 - 2 * t);
}

// ---- 甩晕：拖得越快，晕得越厉害 ----
function startDizzy(speed) {
  if (!swingEnabled) return;
  dizzy = { until: performance.now() + 1500, amp: Math.min(16, 5 + speed / 320) };
  if (autoMode && model) {
    loadExpression('圈圈眼');
    say(pickLine('swing'), 2600);
    setTimeout(() => { if (autoMode && manualExprs.size === 0) resetExpression(); }, 2800);
  }
}

// ---- 到点提醒 ----
const ALARMS = [
  { id: 'lunch', h: 11, m: 30, line: 'alarmLunch' },
  { id: 'dinner', h: 18, m: 30, line: 'alarmDinner' },
  { id: 'sleep', h: 23, m: 30, line: 'alarmSleep' },
  { id: 'late', h: 0, m: 30, line: 'alarmLate', expr: '黑脸' },
];

function checkAlarms() {
  if (!alarmsEnabled || !model) return;
  if (dshPhase !== 'idle') return;   // 干活时不打扰
  const now = new Date();
  const day = now.getFullYear() + '-' + String(now.getMonth() + 1).padStart(2, '0') + '-' + String(now.getDate()).padStart(2, '0');
  // 只保留最近两天，避免 alarmsDone 越积越多
  for (const k of Object.keys(alarmsDone)) {
    if (k !== day && k < day) delete alarmsDone[k];
  }
  const today = alarmsDone && alarmsDone[day] ? alarmsDone[day] : (alarmsDone[day] = {});
  for (const a of ALARMS) {
    if (today[a.id]) continue;
    if (now.getHours() !== a.h || now.getMinutes() !== a.m) continue;
    today[a.id] = true;
    say(pickLine(a.line), 6000);
    if (a.expr && autoMode) {
      loadExpression(a.expr);
      setTimeout(() => { if (autoMode && manualExprs.size === 0) resetExpression(); }, 3000);
    }
    UIStore.saveSoon();
    break;
  }
}
setInterval(checkAlarms, 30000);

// ---- Agent 的〔动作〕→ 表情 / 动作 / 手势 ----
const ACTION_MAP = {
  脸红: { expr: '脸红' }, 害羞: { expr: '脸红' }, 羞: { expr: '脸红' },
  爱心眼: { expr: '爱心眼' }, 爱心: { expr: '爱心眼' }, 比心: { expr: '爱心眼' }, 喜欢: { expr: '爱心眼' },
  '＞＜': { expr: '＞＜' }, 闭眼: { expr: '＞＜' }, 无语: { expr: '＞＜' }, 委屈: { expr: '＞＜' },
  黑脸: { expr: '黑脸' }, 生气: { expr: '黑脸' }, 不满: { expr: '黑脸' },
  流泪: { expr: '流泪' }, 哭: { expr: '流泪' },
  流冷汗: { expr: '流冷汗' }, 冷汗: { expr: '流冷汗' }, 紧张: { expr: '流冷汗' }, 吓: { expr: '流冷汗' },
  圈圈眼: { expr: '圈圈眼' }, 头晕: { expr: '圈圈眼' },
  加载: { expr: '加载' }, 思考: { expr: '加载' }, 嗯: { expr: '加载' },
  屑屑眼: { expr: '屑屑眼' }, 屑: { expr: '屑屑眼' },
  黑框眼镜: { expr: '黑框眼镜' }, 眼镜: { expr: '黑框眼镜' }, 戴眼镜: { expr: '黑框眼镜' },
  单片眼镜: { expr: '单片眼镜' }, 单片: { expr: '单片眼镜' },
  兔牙: { expr: '兔牙' }, 钢盆: { expr: '钢盆' },
  前倾: { expr: '前倾' }, 凑近: { expr: '前倾' },
  脱鞋: { expr: '脱鞋' }, 裙子: { expr: '裙子切换' }, 换裙子: { expr: '裙子切换' },
  换装: { expr: '胸口衣服' }, 换衣服: { expr: '胸口衣服' },
  尾巴: { expr: '尾巴开关' }, 收尾巴: { expr: '尾巴开关' },
  竖食指开: { expr: '竖食指开' }, 竖食指关: { expr: '竖食指关' },
  体型1: { expr: '体型1' }, 小只: { expr: '体型1' }, Q版: { expr: '体型1' },
  体型2: { expr: '体型2' }, 全身: { expr: '体型2' }, 正常体型: { expr: '默认体型' },
  眯眼笑: { smile: '甜笑' }, 笑: { smile: '微笑' }, 开心: { smile: '大笑' }, 高兴: { smile: '大笑' },
  竖手指: { motion: '竖手指切出来动画' }, 强调: { motion: '竖手指切出来动画' },
  挥手: { motion: '狗尾草切换出来' }, 招手: { motion: '狗尾草切换出来' }, 打招呼: { motion: '狗尾草切换出来' },
  举手: { motion: '举手切默认手' }, 伸手: { motion: '举手切默认手' },
  脱捕: { motion: '脱捕' },
  点头: { gesture: 'nod' }, 摇头: { gesture: 'shake' }, 歪头: { gesture: 'tilt' },
  耸肩: { gesture: 'shrug' }, 摊手: { gesture: 'shrug' },
  跳: { gesture: 'bounce' }, 蹦: { gesture: 'bounce' },
};

// ================= AI 表情标签（给〔动作〕用的词表） =================
// 问题：不同模型的表情名千奇百怪（expression1…16、英文缩写），大模型无从知道每个表情长什么样。
// 方案：每个表情配一个"语义标签"——中文名自动可用；英文/编号名让用户起个中文标签（面板里可「试」预览）。
// 存储：KV['desk-pet:exprtags'] = { 模型名: { 表情名: 标签 } }（水印类永不进入词表）
let exprTags = (() => { try { return JSON.parse(KV.get('desk-pet:exprtags') || '{}'); } catch { return {}; } })();
function exprTagGet(modelName, expr) {
  try { const m = exprTags[modelName || ''] || {}; return String(m[expr] || '').trim(); } catch { return ''; }
}
/** 是否为水印类表情：名字（水印/watermark/water/shuiyin/shuiying）或用户标签（水印）命中 */
function isWatermarkExprName(name, modelName) {
  const n = String(name == null ? '' : name);
  if (!n) return false;
  if (/水印|watermark|water|shuiyin|shuiying/i.test(n)) return true;
  const tag = exprTagGet(modelName, n);
  return !!tag && /水印|watermark|water|shuiyin|shuiying/i.test(tag);
}
function exprTagSet(modelName, expr, tag) {
  try {
    const key = modelName || '';
    if (!exprTags[key]) exprTags[key] = {};
    if (tag) exprTags[key][expr] = tag; else delete exprTags[key][expr];
    KV.set('desk-pet:exprtags', JSON.stringify(exprTags));
  } catch { /* ignore */ }
}
/** 当前模型给 AI 用的表情词表：[{ tag, name }]（水印类排除；英文/编号名只认标签） */
function aiExprVocab(modelName, exprs) {
  try {
    const list = exprs || expressionNames();
    const out = [];
    const seen = new Set();
    for (const n of list) {
      if (!n || seen.has(n)) continue;
      if (isWatermarkExprName(n, modelName)) continue;
      const stored = exprTagGet(modelName, n);
      // 中文名或纯符号名（如 ＞＜）自动可用；英文/编号名（expression1 等）必须手动起标签
      const autoTag = (/[\u4e00-\u9fa5]/.test(n) || /^[^\w\s]+$/.test(n)) ? n : '';
      const tag = stored || autoTag;
      if (!tag) continue;
      seen.add(n);
      out.push({ tag, name: n });
    }
    return out;
  } catch { return []; }
}
/** 「恢复默认」类通用标签：清掉当前 AI 表情，回到模型默认状态（不传模型/不改用户手动表情） */
const RESET_EXPR_TAGS = new Set(['恢复默认', '默认表情', '取消表情', '清空表情']);
/** 只存在「XX关闭」表情时，给 AI 补一个反向词「XX打开」→ 清掉该表情（例如 伞关闭 → 伞打开） */
function aiInverseTagsForModel(modelName, exprs) {
  try {
    const list = exprs || expressionNames();
    const existing = new Set();
    for (const n of list) if (n) existing.add(String(n));
    for (const v of aiExprVocab(modelName, list)) existing.add(v.tag);
    const out = [];
    for (const n of list) {
      if (!n || isWatermarkExprName(n, modelName)) continue;
      const m = String(n).match(/^(.*?)关闭$/);
      if (!m || !m[1]) continue;
      const tag = m[1] + '打开';
      if (existing.has(tag)) continue;   // 已有同名表情/标签时保留真实表情，不覆盖
      existing.add(tag);
      out.push({ tag, name: n });
    }
    return out;
  } catch { return []; }
}
function aiInverseExprForTag(tok, modelName, exprs) {
  try {
    const t = String(tok || '').trim();
    if (!t) return '';
    const hit = aiInverseTagsForModel(modelName, exprs).find((v) => v.tag === t);
    return hit ? hit.name : '';
  } catch { return ''; }
}
/** 第二模型的表情名列表（多剧场 B 的 AI 词表必须用 B 自己的模型，不能错用主模型 A 的词表） */
function modelBExpressionNames() {
  try {
    let defs = (typeof bExprDefs !== 'undefined' && Array.isArray(bExprDefs)) ? bExprDefs : null;
    if (!defs) defs = (modelB && modelB.internalModel && modelB.internalModel.settings && modelB.internalModel.settings.expressions) || [];
    return defs.map((e) => e && e.Name).filter(Boolean);
  } catch { return []; }
}
/** 提示词里可用的〔动作〕词：按说话角色取对应模型；大肥鱼 = ACTION_MAP 语义词 + 表情标签；其他模型 = 表情标签；都带反义词/恢复默认 */
function aiActionWordsForPrompt(which) {
  try {
    if (which === 'B') {
      const exprs = modelBExpressionNames();
      const name = (typeof modelBName !== 'undefined' && modelBName) ? modelBName : 'B';
      const tags = aiExprVocab(name, exprs).map((v) => v.tag);
      const inv = aiInverseTagsForModel(name, exprs).map((v) => v.tag);
      return [...new Set([...tags, ...inv, '恢复默认'])];
    }
    const isDafeiyu = (modelProfile && modelProfile.id === 'dafeiyu') || /大肥鱼/.test(modelFileName || '');
    const exprs = expressionNames();
    const tags = aiExprVocab(modelFileName, exprs).map((v) => v.tag);
    const inv = aiInverseTagsForModel(modelFileName, exprs).map((v) => v.tag);
    const base = isDafeiyu ? [...Object.keys(ACTION_MAP), ...tags] : tags;
    return [...new Set([...base, ...inv, '恢复默认'])];
  } catch { return ['恢复默认']; }
}
/** 把〔动作〕词解析成本模型的表情名（标签 / 原名；兼容 ASCII >< ↔ 全角 ＞＜、去掉尾部“表情/状态”） */
function normalizeExprToken(t) {
  return String(t == null ? '' : t).trim().replace(/</g, '＜').replace(/>/g, '＞');
}
function exprTokenCandidates(t) {
  const raw = String(t == null ? '' : t).trim();
  const out = [];
  const add = (x) => { if (x && out.indexOf(x) < 0) out.push(x); };
  add(raw);
  add(normalizeExprToken(raw));
  const noSuffix = raw.replace(/\s*(?:表情|状态|中)$/u, '').trim();
  add(noSuffix);
  add(normalizeExprToken(noSuffix));
  return out;
}
function actionWordToExpr(tok, modelName, exprs) {
  try {
    const vocab = aiExprVocab(modelName, exprs);
    for (const t of exprTokenCandidates(tok)) {
      const hit = vocab.find((v) => v.tag === t || v.name === t);
      if (hit) return hit.name;
    }
    return '';
  } catch { return ''; }
}
/** 原始回复里是否有动作标签（忽略〔场景:…〕/〔背景:…〕这类场景标签） */
function rawHasActionTag(raw) {
  try {
    const s = String(raw || '').replace(/〔\s*(?:场景|背景)\s*[:：][^〕]*〕/g, '');
    return /〔[^〕]+〕/.test(s);
  } catch { return false; }
}
/** 用户明确要求“做个 XX 表情/动作”但 AI 漏写标签时的本地兜底：返回本模型真实表情名（找不到返回空） */
function findRequestedExprName(text, modelName, exprs) {
  try {
    let s = String(text == null ? '' : text).replace(/@/g, ' ').replace(/要不要/g, '').trim();
    if (!s) return '';
    const list = exprs || expressionNames();
    const entries = [];
    const add = (key, name) => { if (key && name) entries.push({ key: String(key), name: String(name) }); };
    for (const v of aiExprVocab(modelName, list)) { add(v.tag, v.name); add(v.name, v.name); }
    const isDafeiyu = (typeof modelProfile !== 'undefined' && modelProfile && modelProfile.id === 'dafeiyu') || /大肥鱼/.test(modelName || '');
    if (isDafeiyu) {
      for (const k of Object.keys(ACTION_MAP)) {
        const spec = ACTION_MAP[k];
        if (spec && spec.expr) {
          const ex = (typeof resolveExprName === 'function') ? resolveExprName(spec.expr) : '';
          if (ex) add(k, ex);
        }
      }
    }
    if (!entries.length) return '';
    let obj = '';
    const m = s.match(/(?:做|来|表演|切换|用)\s*(?:个|一个|一下)?\s*([^，。！？,.!?\n]{1,24}?)\s*(?:的)?\s*(?:表情|动作)/u);
    if (m) {
      // “不要做个哭表情 / 别做个…” 是否定请求，不兜底
      const pre = s.slice(Math.max(0, m.index - 4), m.index);
      if (/(?:不要|不用|不想|停止|取消|不许|别)$/.test(pre)) return '';
      obj = m[1].trim();
    } else if (/表情|动作/u.test(s)) {
      if (/(?:不要|不用|不想|停止|取消|不许|别)/.test(s)) return '';
      obj = s;
    }
    if (!obj) return '';
    const cands = (typeof exprTokenCandidates === 'function') ? exprTokenCandidates(obj) : [obj];
    for (const c of cands) {
      const hit = entries.find((e) => e.key === c || e.name === c);
      if (hit) return hit.name;
    }
    // 子串命中（如 哭哭 → 哭；长标签优先）
    let best = null;
    for (const e of entries) {
      if (e.key && obj.indexOf(e.key) >= 0 && (!best || e.key.length > best.key.length)) best = e;
    }
    return best ? best.name : '';
  } catch { return ''; }
}

/** 临时套一个笑容预设，几秒后还原用户原来的设置 */
function flashSmile(presetName, ms) {
  const p = SMILE_PRESETS[presetName];
  if (!p) return;
  if (!flashSmile.saved) flashSmile.saved = { on: smileOn, v: { ...smileValue } };
  const saved = flashSmile.saved;
  smileOn = true;
  smileValue = { mouth: p.mouth, eyes: p.eyes, brow: p.brow };
  syncSwitches();
  clearTimeout(flashSmile._t);
  flashSmile._t = setTimeout(() => {
    flashSmile.saved = null;
    smileOn = saved.on;
    smileValue = saved.v;
    if (!smileOn) clearSmile();
    syncSwitches();
    UIStore.saveSoon();
  }, ms || 3200);
}

function startGesture(kind, dirText) {
  const d = dirText === '左' || dirText === 'left' ? -1 : 1;
  gesture = { kind, dir: d, start: performance.now(), until: performance.now() + 1100 };
}

/** AI 表情的自动还原：到点只清掉自己（不覆盖新表情/手动表情），手动模式也生效；并同步面板开关 */
function scheduleAutoExprReset(name) {
  if (autoExprResetTimer) { try { clearTimeout(autoExprResetTimer); } catch { /* ignore */ } }
  autoExprResetTimer = setTimeout(() => {
    autoExprResetTimer = 0;
    try {
      if (!name || autoExpr !== name) return;
      autoExpr = null;
      syncSwitches();
    } catch { /* ignore */ }
  }, 3200);
}
function loadAiExprWithReset(ex) {
  if (!ex) return;
  ensureExprLoaded(ex).then(() => {
    loadExpression(ex);
    scheduleAutoExprReset(ex);
  });
}

function runActionToken(raw) {
  let tok = String(raw || '').trim().replace(/：/g, ':');
  if (!tok) return false;
  const bits = tok.split(':');
  let base = bits[0].trim();
  const mod = (bits[1] || '').trim();
  base = base.replace(/[x×]\d+$/i, '').trim();
  const mn = (typeof modelFileName !== 'undefined') ? modelFileName : '';
  if (isWatermarkExprName(base, mn)) { console.log('[act] 拒绝水印类 AI 表情：' + base); return false; }
  const isDafeiyu = (typeof modelProfile !== 'undefined' && modelProfile && modelProfile.id === 'dafeiyu') || /大肥鱼/.test(mn);
  const list = (typeof expressionNames === 'function') ? expressionNames() : [];
  // 非大肥鱼：优先用本模型自己的表情/标签（避免内置 ACTION_MAP 的 哭→流泪、害羞→脸红 把模型同名表情吞掉）
  if (!isDafeiyu) {
    try {
      const ex = actionWordToExpr(base, mn, list);
      if (ex) { loadAiExprWithReset(ex); return true; }
      // 通用「恢复默认」/ 反义词（如 伞打开）→ 清掉当前 AI 表情（下一帧恢复参数基准）
      const baseCands = (typeof exprTokenCandidates === 'function') ? exprTokenCandidates(base) : [base];
      if (baseCands.some((t) => RESET_EXPR_TAGS.has(t)) || baseCands.some((t) => aiInverseExprForTag(t, mn, list))) {
        autoExpr = null;
        try { syncSwitches(); } catch { /* ignore */ }
        console.log('[act] 清空 AI 表情（' + base + '）');
        return true;
      }
    } catch { /* ignore */ }
  }
  const spec = ACTION_MAP[base] || ACTION_MAP[base.toLowerCase()];
  if (!spec) {
    // 大肥鱼或其它模型的兜底：本模型的表情标签/表情原名
    if (isDafeiyu) {
      try {
        const ex = actionWordToExpr(base, mn, list);
        if (ex) { loadAiExprWithReset(ex); return true; }
        const baseCands = (typeof exprTokenCandidates === 'function') ? exprTokenCandidates(base) : [base];
        if (baseCands.some((t) => RESET_EXPR_TAGS.has(t)) || baseCands.some((t) => aiInverseExprForTag(t, mn, list))) {
          autoExpr = null;
          try { syncSwitches(); } catch { /* ignore */ }
          console.log('[act] 清空 AI 表情（' + base + '）');
          return true;
        }
      } catch { /* ignore */ }
    }
    console.log('[act] 不认识：' + raw);
    return false;
  }
  if (spec.expr) {
    const ex = resolveExprName(spec.expr);
    if (ex) loadAiExprWithReset(ex);
  }
  if (spec.smile) flashSmile(spec.smile, 3200);
  if (spec.motion) {
    const mo = resolveMotionName(spec.motion);
    if (mo) playAutoMotion(mo, 2600);
  }
  if (spec.gesture) startGesture(spec.gesture, mod);
  return true;
}

/** 执行 Agent 给的一串〔动作〕：最多 3 个，错开 420ms 演 */
function executeActions(list) {
  if (!autoMode || !model || !Array.isArray(list)) return;
  list.slice(0, 3).forEach((tok, i) => {
    setTimeout(() => runActionToken(tok), i * 420);
  });
}

// ---- 每帧最后写入：甩晕、手势 ----
// 参数表成员判定（按 core 缓存）：getParameterIndex 对不存在的 ID 返回越界幽灵索引（≥ 参数总数），
// >= 0 不代表参数存在——所有存在性判定都走这里。
// 读不到参数表（如自检的测试桩）时不拦截 → 视为存在（保持旧行为）。
let PARAM_CORE = null;
let PARAM_SET = null;
function paramSet(core) {
  if (!core || !core._parameterIds) return null;
  if (PARAM_CORE === core) return PARAM_SET;
  PARAM_CORE = core;
  PARAM_SET = new Set(Array.from(core._parameterIds).map((x) => String(x)));
  return PARAM_SET;
}
function coreHasParam(core, id) {
  const s = paramSet(core);
  return s ? s.has(String(id)) : true;
}

const OV = {
  ready: false, ax: -1, ay: -1, az: -1, eyeL: -1, eyeR: -1, eyeSmile: -1, mouthForm: -1,
  bodyX: -1, bodyY: -1, bodyZ: -1, shoulderY: -1, shoulderZ: -1, breath: -1,
  hairX1: -1, hairX2: -1, hairX3: -1, hairX4: -1, hairZ: -1,
  hairY1: -1, hairY2: -1, hairY3: -1, hairY4: -1,
  lateHairX1: -1, lateHairX2: -1, lateHairX3: -1, lateHairX4: -1, lateHairX5: -1, lateHairZ: -1,
  lateHairY1: -1, lateHairY2: -1, lateHairY3: -1, lateHairY4: -1, lateHairY5: -1,
  lateSideX1: -1, lateSideX2: -1, lateSideX3: -1, lateSideX4: -1, lateSideX5: -1,
  lateSideY1: -1, lateSideY2: -1, lateSideY3: -1, lateSideY4: -1, lateSideY5: -1,
  ponyX1: -1, ponyX2: -1, ponyXB1: -1, ponyXB2: -1,
  ponyY1: -1, ponyY2: -1, ponyYB1: -1, ponyYB2: -1,
  frontX1: -1, frontX2: -1, frontX3: -1, frontX4: -1,
  frontY1: -1, frontY2: -1, frontY3: -1, frontY4: -1,
  skirtX1: -1, skirtX2: -1, skirtX3: -1, skirtY: -1,
  tail1: -1, tail2: -1, earR: -1, smileSet: false,
};

function ovInit(core) {
  if (OV.ready) return;
  const idx = (id) => { try { return core.getParameterIndex(id); } catch { return -1; } };
  // 别名感知解析：ID ∈ 参数表才接受（防幽灵索引），按候选顺序取第一个存在的
  const ridx = (cands) => {
    for (const id of cands) {
      if (!coreHasParam(core, id)) continue;
      const i = idx(id);
      if (i >= 0) return i;
    }
    return -1;
  };
  OV.ax = ridx(roleCandidates('头部角度X'));
  OV.ay = ridx(roleCandidates('头部角度Y'));
  OV.az = ridx(roleCandidates('头部角度Z'));
  OV.eyeL = ridx(roleCandidates('眼睛开合L'));
  OV.eyeR = ridx(roleCandidates('眼睛开合R'));
  OV.eyeSmile = ridx(roleCandidates('笑眼'));
  OV.mouthForm = ridx(roleCandidates('嘴型'));
  // 脖子/肩：低头时让肩和胸腔一起参与，不然像"头在原地转"
  OV.bodyX = ridx(roleCandidates('身体角度X'));
  OV.bodyY = ridx(roleCandidates('身体角度Y'));
  OV.shoulderY = idx('ShoulderY');
  OV.shoulderZ = idx('ShoulderZ');
  OV.bodyZ = ridx(roleCandidates('身体角度Z'));
  OV.breath = ridx(roleCandidates('呼吸参数'));
  OV.hairX1 = idx('SideHairX1');
  OV.hairX2 = idx('SideHairX2');
  OV.hairX3 = idx('SideHairX3');
  OV.hairX4 = idx('SideHairX4');
  OV.hairY1 = idx('SideHairY1');
  OV.hairY2 = idx('SideHairY2');
  OV.hairY3 = idx('SideHairY3');
  OV.hairY4 = idx('SideHairY4');
  OV.hairZ = idx('FrontHairZ');
  OV.lateHairX1 = idx('LateHairX1');
  OV.lateHairX2 = idx('LateHairX2');
  OV.lateHairX3 = idx('LateHairX3');
  OV.lateHairX4 = idx('LateHairX4');
  OV.lateHairX5 = idx('LateHairX5');
  OV.lateHairZ = idx('LateHairZ');
  OV.lateHairY1 = idx('LateHairY1');
  OV.lateHairY2 = idx('LateHairY2');
  OV.lateHairY3 = idx('LateHairY3');
  OV.lateHairY4 = idx('LateHairY4');
  OV.lateHairY5 = idx('LateHairY5');
  OV.lateSideX1 = idx('LateSideHairX1');
  OV.lateSideX2 = idx('LateSideHairX2');
  OV.lateSideX3 = idx('LateSideHairX3');
  OV.lateSideX4 = idx('LateSideHairX4');
  OV.lateSideX5 = idx('LateSideHairX5');
  OV.lateSideY1 = idx('LateSideHairY1');
  OV.lateSideY2 = idx('LateSideHairY2');
  OV.lateSideY3 = idx('LateSideHairY3');
  OV.lateSideY4 = idx('LateSideHairY4');
  OV.lateSideY5 = idx('LateSideHairY5');
  OV.ponyX1 = idx('ShortPonytailX1');
  OV.ponyX2 = idx('ShortPonytailX2');
  OV.ponyXB1 = idx('ShortPonytailXBS');
  OV.ponyXB2 = idx('ShortPonytailXBS2');
  OV.ponyY1 = idx('ShortPonytailY');
  OV.ponyY2 = idx('ShortPonytailY2');
  OV.ponyYB1 = idx('ShortPonytailYBS');
  OV.ponyYB2 = idx('ShortPonytailYBS2');
  OV.frontX1 = idx('FrontHairX1');
  OV.frontX2 = idx('FrontHairX2');
  OV.frontX3 = idx('FrontHairX3');
  OV.frontX4 = idx('FrontHairX4');
  OV.frontY1 = idx('FrontHairY1');
  OV.frontY2 = idx('FrontHairY2');
  OV.frontY3 = idx('FrontHairY3');
  OV.frontY4 = idx('FrontHairY4');
  OV.skirtX1 = idx('SkirtX1');
  OV.skirtX2 = idx('SkirtX2');
  OV.skirtX3 = idx('SkirtX3');
  OV.skirtY = idx('SkirtY');
  OV.tail1 = idx('Param_Angle_Rotation86');
  OV.tail2 = idx('Param_Angle_Rotation88');
  OV.earR = idx('REar3');
  if (OV.ax < 0 && OV.eyeL < 0) return;
  OV.ready = true;
}

function addAngle(core, i, delta) {
  if (i < 0 || !delta) return;
  try {
    const v = core.getParameterValueByIndex(i) + delta;
    core.setParameterValueByIndex(i, Math.max(-45, Math.min(45, v)), 1);
  } catch { /* ignore */ }
}

// ---------------- 睡意与作息 ----------------
// 久不互动：犯困(60s) → 打盹(150s) → 睡着(240s)；一有互动就"惊醒 → 环顾 → 打哈欠 → 说话"
const SLEEP_DROWSY_MS = 60000;
const SLEEP_ASLEEP_MS = 150000;   // 犯困之后直接入睡（去掉"半眯眼"的打盹阶段，眼睛会慢慢闭上）
let sleepStage = 'awake';
let lastEyeOpen = 1;                // 上一帧眼睛睁开度（用于入睡时从当前状态平滑闭眼，避免跳一下）
let sleepEnteredAt = performance.now();
let lastInteractAt = performance.now();
let wakeSeq = null;                 // 旧的唤醒序列（保留给兼容判断，已不使用）
let wakeAnim = null;                // { start, target } 唤醒过渡
let drowsyBlink = { start: -1, next: 0 };
let sleepZzzAt = 0;
let sleepTicks = 0;                 // 调试：updateSleepStage 跑过多少帧

function noteInteract() {
  lastInteractAt = performance.now();
  if (sleepStage === 'asleep' && !wakeSeq) startWake();
}

// 唤醒：从睡姿用曲线过渡到用户保存的预设「惊」（没有该预设时退化成内置的惊讶姿势）
// 唤醒过渡（睡 → 惊 → 自然）：可在面板里调
const WAKE_CFG = { inMs: 420, holdMs: 900, outMs: 420, easing: 'back', hopPx: 16, hopMs: 300 };
function wakeTargetPose() {
  let preset = null;
  try {
    if (tunePresets && tunePresets['惊']) preset = presetParts(tunePresets['惊']).vals || null;
  } catch { /* ignore */ }
  // 预设里没有的参数用"刚醒"的基准值兜底
  return Object.assign({
    ParamEyeLOpen: 1, ParamEyeROpen: 1,
    ParamAngleX: 0, ParamAngleY: 0, ParamAngleZ: 0,
    ParamMouthForm: -0.15, ParamMouthOpenY: 0.4,
    ParamBrowLY: 0.45, ParamBrowRY: 0.45, BrowInnerUp: 0.5,
    ParamEyeBallX: 0, ParamEyeBallY: 0,
  }, preset || {});
}

// 睡姿的已知取值（core 在 update 之后会复位，直接读不到真实值）
let baseModelY = 0;                 // layout 算出的基准 Y（蹦跳时临时往上抬）
const WAKE_SLEEP_POSE = {
  ParamEyeLOpen: 0.02, ParamEyeROpen: 0.02,
  ParamMouthForm: 0.08, EyeSmile: 0,
  ParamAngleX: 0, ParamAngleY: -11, ParamAngleZ: 3.5,
};
function startWake() {
  const target = wakeTargetPose();
  const from = {};
  for (const id of Object.keys(target)) {
    from[id] = WAKE_SLEEP_POSE[id] != null ? WAKE_SLEEP_POSE[id] : target[id];
  }
  wakeAnim = { start: performance.now(), target, from, preset: !!(tunePresets && tunePresets['惊']) };
  wakeSeq = null;
  sleepStage = 'awake';
  console.log('[sleep] wake → 惊 (preset=' + (wakeAnim.preset ? 'user' : 'default') + ')');
  setTimeout(() => { try { say(pickLine('wakeLine'), 1800); } catch { /* ignore */ } }, 900);
}

function updateSleepStage(now) {
  sleepTicks++;
  if (story) {
    // 剧情模式：别让她在对话框下面睡着（眼睛闭上很出戏）
    if (sleepStage !== 'awake') sleepStage = 'awake';
    lastInteractAt = now;
    return;
  }
  if (chatSession) {
    // 聊天模式：同上，保持清醒
    if (sleepStage !== 'awake') sleepStage = 'awake';
    lastInteractAt = now;
    return;
  }
  if (dshPhase && dshPhase !== 'idle') {
    // DSH 在思考/调工具/说话时她在陪着干活，不该睡；空闲后 idle 计时重新开始
    if (sleepStage !== 'awake') sleepStage = 'awake';
    lastInteractAt = now;
    return;
  }
  if (wakeSeq) return;
  const idle = now - lastInteractAt;
  const next = idle >= SLEEP_ASLEEP_MS ? 'asleep'
    : (idle >= SLEEP_DROWSY_MS ? 'drowsy' : 'awake');
  if (next === sleepStage) return;
  sleepStage = next;
  sleepEnteredAt = now;
  if (next === 'drowsy') { try { say(pickLine('sleepYawn'), 1600); } catch { /* ignore */ } }
  else if (next === 'asleep') { sleepZzzAt = now + 4000; try { say(pickLine('sleepZzz'), 1800); } catch { /* ignore */ } }
}

// ---------------- 部位判定 ----------------
// 单张 Live2D：按落点归一化坐标区分部位（兽耳/头发/脸/胸/裙子/尾巴/腿）
function partAt(clientX, clientY) {
  try {
    const top = model.y - model.height;
    const v = (clientY - top) / model.height;                       // 0=头顶 1=脚底
    const u = (clientX - model.x) / Math.max(1, model.width);       // -0.5..0.5
    if (v >= 0 && v < 0.17 && Math.abs(u) > 0.10) return 'ear';     // 兽耳
    if (v >= 0 && v < 0.34) {
      if (Math.abs(u) > 0.15) return 'hair';                        // 两侧头发
      if (v < 0.17) return 'hair';                                  // 头顶发
      if (v < 0.29) return 'face';
      return 'head';
    }
    if (v < 0.42) return 'chest';
    if (v < 0.58) return Math.abs(u) < 0.30 ? 'skirt' : 'body';
    if (v < 0.94 && u > 0.12) return 'tail';                        // 尾巴在右后方
    return 'leg';
  } catch { return 'body'; }
}

// 被戳部位的小幅抖动（头发/裙子/尾巴/耳朵）
let partFx = null;                  // { part, start, dir }
let dbgParams = null;               // 测试用：每帧强制写的参数（试表情组合）
let modelParamOverride = {};        // 面板里手动调的模型参数（每帧写回）
// ---------------- 表情微调（实验） ----------------
const TUNE_SPEC = [
  { g: '眼睛', id: 'ParamEyeLOpen', label: '左眼开', min: 0, max: 1.5, step: 0.01, def: 1 },
  { g: '眼睛', id: 'ParamEyeROpen', label: '右眼开', min: 0, max: 1.5, step: 0.01, def: 1 },
  { g: '眼睛', id: 'LEyeSquint', label: '左眼眯', min: 0, max: 1, step: 0.01, def: 0 },
  { g: '眼睛', id: 'REyeSquint', label: '右眼眯', min: 0, max: 1, step: 0.01, def: 0 },
  { g: '眼睛', id: 'EyeSmile', label: '笑眼', min: -1, max: 1, step: 0.01, def: 0 },
  { g: '眼睛', id: 'ParamEyeBallX', label: '眼珠 X', min: -1, max: 1, step: 0.01, def: 0 },
  { g: '眼睛', id: 'ParamEyeBallY', label: '眼珠 Y', min: -1, max: 1, step: 0.01, def: 0 },
  { g: '眉毛', id: 'ParamBrowLY', label: '左眉 Y', min: -1, max: 1, step: 0.01, def: 0 },
  { g: '眉毛', id: 'ParamBrowRY', label: '右眉 Y', min: -1, max: 1, step: 0.01, def: 0 },
  { g: '眉毛', id: 'ParamBrowLAngle', label: '左眉角度', min: -1, max: 1, step: 0.01, def: 0 },
  { g: '眉毛', id: 'ParamBrowRAngle', label: '右眉角度', min: -1, max: 1, step: 0.01, def: 0 },
  { g: '眉毛', id: 'BrowInnerUp', label: '眉内抬', min: 0, max: 1, step: 0.01, def: 0 },
  { g: '嘴', id: 'ParamMouthForm', label: '嘴型 1（笑/瘪）', min: -1, max: 1, step: 0.01, def: 0 },
  { g: '嘴', id: 'key7', label: '脸红（表情开关）', min: 0, max: 1, step: 1, def: 0 },
  { g: '嘴', id: 'ParamMouthOpenY', label: '张嘴', min: 0, max: 1, step: 0.01, def: 0 },
  { g: '嘴', id: 'TongueOut', label: '吐舌头', min: 0, max: 1, step: 0.01, def: 0 },
  { g: '嘴', id: 'JawOpen', label: '下巴开合（露齿）', min: 0, max: 1, step: 0.01, def: 0 },
  { g: '嘴', id: 'key9', label: '大牙（露齿开关）', min: 0, max: 1, step: 1, def: 0 },
  { g: '嘴', id: 'ParamTongueUpDown', label: '舌头上下', min: -1, max: 1, step: 0.01, def: 0 },
  { g: '嘴', id: 'ParamTongueWidth', label: '舌头宽窄', min: -1, max: 1, step: 0.01, def: 0 },
  { g: '嘴', id: 'Mouthpucker', label: '撅嘴', min: 0, max: 1, step: 0.01, def: 0 },
  { g: '嘴', id: 'MouthFunnel', label: '漏斗嘴', min: 0, max: 1, step: 0.01, def: 0 },
  { g: '眼睑/眼角', id: 'REyes1', label: '右眼眶 1（眼角上）', min: -1, max: 1, step: 0.01, def: 0 },
  { g: '眼睑/眼角', id: 'REyes2', label: '右眼眶 2（眼角下）', min: -1, max: 1, step: 0.01, def: 0 },
  { g: '眼睑/眼角', id: 'LEyes1', label: '左眼眶 1（眼角上）', min: -1, max: 1, step: 0.01, def: 0 },
  { g: '眼睑/眼角', id: 'LEyes2', label: '左眼眶 2（眼角下）', min: -1, max: 1, step: 0.01, def: 0 },
  { g: '眼睑/眼角', id: 'ShockL', label: '左眼皮变形（Shock）', min: -1, max: 1, step: 0.01, def: 0 },
  { g: '眼睑/眼角', id: 'ShockR', label: '右眼皮变形（Shock）', min: -1, max: 1, step: 0.01, def: 0 },
  { g: '眼睑/眼角', id: 'ParamBrowLAngleSmoothing', label: '左眉角度过渡', min: -1, max: 1, step: 0.01, def: 0 },
  { g: '眼睑/眼角', id: 'ParamBrowRAngleSmoothing', label: '右眉角度过渡', min: -1, max: 1, step: 0.01, def: 0 },
  { g: '头', id: 'ParamAngleX', label: '头 X（左右）', min: -30, max: 30, step: 1, def: 0 },
  { g: '头', id: 'ParamAngleY', label: '头 Y（上下）', min: -30, max: 30, step: 1, def: 0 },
  { g: '头', id: 'ParamAngleZ', label: '头 Z（歪）', min: -30, max: 30, step: 1, def: 0 },
];
const TUNE_KEY = 'pet.tune.v1';              // 旧版（迁移源，保留不删）
const TUNE_CFG_KEY = 'pet.tune.v2.cfg';      // 全局曲线（POSE_CFG/WAKE_CFG 跨模型共享）
let tuneKey = '';                            // pet.tune.v2.<modelKey>（按模型：微调值/预设/待机姿势）
let tuneVals = {};
let tuneOn = false;
let tunePresets = {};

function loadTune() {
  // 全局曲线（P3-2：跨模型共享）
  try {
    const rawCfg = localStorage.getItem(TUNE_CFG_KEY);
    if (rawCfg) {
      const o = JSON.parse(rawCfg);
      if (o && o.cfg) Object.assign(POSE_CFG, o.cfg);
      if (o && o.wakeCfg) Object.assign(WAKE_CFG, o.wakeCfg);
    }
  } catch { /* ignore */ }
}
/** 按模型微调内容（modelKey 确定后调用；含 v1 一次性迁移） */
function loadTuneForModel() {
  try {
    const raw = tuneKey ? localStorage.getItem(tuneKey) : null;
    if (raw) {
      const o = JSON.parse(raw);
      tuneVals = (o && o.vals) || {};
      tunePresets = (o && o.presets) || {};
      if (o && Array.isArray(o.idlePoses)) { idlePosePool.clear(); o.idlePoses.forEach((n) => idlePosePool.add(n)); }
      return;
    }
    // v1 迁移：旧单键 → 拆成 全局曲线 + 按模型内容（旧键保留不删）
    const raw1 = localStorage.getItem(TUNE_KEY);
    if (raw1) {
      const o = JSON.parse(raw1);
      tuneVals = (o && o.vals) || {};
      tunePresets = (o && o.presets) || {};
      if (o && Array.isArray(o.idlePoses)) { idlePosePool.clear(); o.idlePoses.forEach((n) => idlePosePool.add(n)); }
      saveTune();   // 写入 v2（全局曲线 + 当前模型）
    }
  } catch { /* ignore */ }
}
function saveTune() {
  try {
    localStorage.setItem(TUNE_CFG_KEY, JSON.stringify({ cfg: POSE_CFG, wakeCfg: WAKE_CFG }));
    if (tuneKey) localStorage.setItem(tuneKey, JSON.stringify({ vals: tuneVals, presets: tunePresets, idlePoses: [...idlePosePool] }));
  } catch { /* ignore */ }
}
const POSE_CFG = { inMs: 520, holdMs: 2200, outMs: 620, easing: 'inout', bezier: [0.42, 0, 0.58, 1] };
// 缓动统一用三次贝塞尔（x1,y1,x2,y2），这样曲线能直接拖
const EASING_POINTS = {
  linear: [0, 0, 1, 1],
  inout: [0.42, 0, 0.58, 1],       // 平滑（默认）
  out: [0.1, 0.9, 0.2, 1],         // 快进慢出
  back: [0.34, 1.56, 0.64, 1],     // 回弹（y 超过 1 就是过冲）
};
function bezierY(x, pts) {
  const [x1, y1, x2, y2] = pts;
  const cx = 3 * x1, bx = 3 * (x2 - x1) - cx, ax = 1 - cx - bx;
  const cy = 3 * y1, by = 3 * (y2 - y1) - cy, ay = 1 - cy - by;
  let t = x;
  for (let i = 0; i < 6; i++) {                 // 牛顿迭代解 x(t)=x
    const xt = ((ax * t + bx) * t + cx) * t - x;
    const d = (3 * ax * t + 2 * bx) * t + cx;
    if (Math.abs(d) < 1e-6) break;
    t -= xt / d;
    t = Math.max(0, Math.min(1, t));
  }
  return ((ay * t + by) * t + cy) * t;
}
function ease(kind, t) {
  const x = Math.max(0, Math.min(1, t));
  const pts = kind === 'bezier' ? (POSE_CFG.bezier || EASING_POINTS.inout)
    : (EASING_POINTS[kind] || EASING_POINTS.inout);
  return Math.max(0, Math.min(1.25, bezierY(x, pts)));
}
let poseTween = null;               // { params, from, start, inMs, holdMs, outMs, easing, exprs }
const poseHist = [];                // 曲线/时长的撤销栈（最多 30 步）
let poseOverride = null;            // { params, exprs, until }
const idlePosePool = new Set();    // 待机时随机套用的"表情微调预设"（空 = 不随机）

loadTune();

function buildTunePanel() {
  const mount = panelEl.querySelector('#tuneMount');
  if (!mount) return;
  const group = document.createElement('div');
  group.className = 'group collapsible collapsed';
  // generic 模式：模型没有的参数不渲染滑杆（legacy=大肥鱼：全部渲染，与之前一致）
  const core0 = model && model.internalModel && model.internalModel.coreModel;
  const pset = (uiMode === 'generic' && core0) ? paramSet(core0) : null;
  const specs = pset ? TUNE_SPEC.filter((x) => pset.has(x.id)) : TUNE_SPEC;
  // 不在微调会话中（tuneOn=false）时，面板显示默认值：从下一次拖滑杆开始是一次全新的微调。
  // 否则会把上次保存的工作值（往往就是最近保存的某个预设，例如「惊」）在第一次拖动时整体套上。
  if (!tuneOn) {
    for (const item of TUNE_SPEC) tuneVals[item.id] = item.def;
  }
  const groups = [...new Set(specs.map((x) => x.g))];
  let html = '<div class="gtitle" data-toggle><span><span class="caret">▸</span>表情微调</span><span class="tip">实验 · 可存预设</span></div><div class="body">';
  html += '<div class="btnrow"><button id="tuneReset">全部重置</button><button id="tuneOff">收起（复原）</button></div>';
  html += '<div class="btnrow"><input id="tuneName" placeholder="预设名" style="width:96px">' +
    '<select id="presetMotion" style="flex:1;max-width:150px"><option value="">不带动作</option>' +
    motionNames().map((n) => '<option value="' + n + '">动作：' + n + '</option>').join('') +
    '</select></div>';
  html += '<div class="btnrow"><button id="tuneSave">保存预设</button><button id="tuneClear">清除预设</button></div>';
  html += '<div id="tunePresetList" class="btnrow"></div>';
  html += '<div class="hint" style="margin-top:8px">预设过渡曲线（套用预设 / 待机切过去时用）</div>';
  html += '<div class="hint">数字 = 每一段<b>总共花多久</b>；曲线 = 这段时间里<b>先慢还是先快</b>（不用算，拖了就知道）</div>';
  html += '<div class="btnrow" style="gap:4px;align-items:center">' +
    '进入<input type="number" id="poseIn" value="' + POSE_CFG.inMs + '" style="width:58px">ms ' +
    '保持<input type="number" id="poseHold" value="' + POSE_CFG.holdMs + '" style="width:58px">ms ' +
    '退出<input type="number" id="poseOut" value="' + POSE_CFG.outMs + '" style="width:58px">ms' +
    '</div>';
  html += '<div class="btnrow">曲线 <select id="poseEase" style="flex:1">' +
    ['inout', 'out', 'back', 'linear', 'bezier'].map((k) =>
      '<option value="' + k + '"' + (POSE_CFG.easing === k ? ' selected' : '') + '>' +
      ({ inout: '平滑（默认）', out: '快进慢出', back: '回弹（抖一点）', linear: '线性', bezier: '自定义（拖曲线）' }[k]) +
      '</option>').join('') +
    '</select></div>';
  html += '<div class="hint" style="margin-top:4px">拖下面两个圆点可以直接改曲线（数字框/曲线双向联动）</div>';
  html += '<canvas id="poseCurve" width="520" height="240" style="width:100%;height:120px;' +
    'background:rgba(10,14,22,.55);border:1px solid rgba(255,255,255,.12);border-radius:8px;margin:4px 0;touch-action:none"></canvas>';
  html += '<div class="hint" id="poseCurveText">自定义：P1(0.42, 0.00) P2(0.58, 1.00)</div>';
  html += '<div class="btnrow" style="gap:3px;align-items:center;font-size:11px">' +
    'P1 x<input type="number" id="p1x" step="0.01" style="width:52px"> ' +
    'y<input type="number" id="p1y" step="0.01" style="width:52px"> ' +
    'P2 x<input type="number" id="p2x" step="0.01" style="width:52px"> ' +
    'y<input type="number" id="p2y" step="0.01" style="width:52px">' +
    '</div>';
  html += '<div class="btnrow"><button id="poseUndo">撤销</button><button id="poseResetCurve">重置曲线</button></div>';
  html += '<div class="hint" style="margin-top:10px">唤醒曲线（睡 → 惊 → 自然）</div>';
  html += '<div class="hint">同样：数字是每段总时长，曲线是快慢分布</div>';
  html += '<div class="btnrow" style="gap:4px;align-items:center">' +
    '进入<input type="number" id="wakeIn" value="' + WAKE_CFG.inMs + '" style="width:58px">ms ' +
    '保持<input type="number" id="wakeHold" value="' + WAKE_CFG.holdMs + '" style="width:58px">ms ' +
    '退出<input type="number" id="wakeOut" value="' + WAKE_CFG.outMs + '" style="width:58px">ms ' +
    '蹦<input type="number" id="wakeHop" value="' + (WAKE_CFG.hopPx || 0) + '" style="width:52px">px ' +
    '<input type="number" id="wakeHopMs" value="' + (WAKE_CFG.hopMs || 300) + '" style="width:56px">ms' +
    '</div>';
  html += '<div class="btnrow">曲线 <select id="wakeEase" style="flex:1">' +
    ['inout', 'out', 'back', 'linear'].map((k) =>
      '<option value="' + k + '"' + (WAKE_CFG.easing === k ? ' selected' : '') + '>' +
      ({ inout: '平滑', out: '快进慢出', back: '回弹（默认）', linear: '线性' }[k]) + '</option>').join('') +
    '</select></div>';
  html += '<div class="hint" style="margin-top:10px">—— 下面是参数滑杆 ——</div>';
  for (const g of groups) {
    html += '<div class="hint" style="margin-top:6px">' + g + '</div>';
    for (const item of specs.filter((x) => x.g === g)) {
      const v = tuneVals[item.id] != null ? tuneVals[item.id] : item.def;
      html += '<div class="row" style="margin-top:4px"><span class="label">' + item.label +
        '</span><span class="tip" id="tv_' + item.id + '">' + v + '</span></div>';
      html += '<div style="display:flex;gap:6px;align-items:center">' +
        '<input type="range" class="rng tune-rng" data-param="' + item.id + '" min="' + item.min +
        '" max="' + item.max + '" step="' + item.step + '" value="' + v + '" style="flex:1">' +
        '<input type="number" class="tune-num" data-param="' + item.id + '" min="' + item.min +
        '" max="' + item.max + '" step="' + item.step + '" value="' + v +
        '" style="width:62px;flex:none">' +
        '</div>';
    }
  }
  html += '<div class="hint">拖动滑杆立刻生效；右边数字框可以直接输入精确值</div>';
  html += '<div class="hint">「吐舌头 / 舌头上下宽窄 / 大牙 / 下巴开合」需要把「张嘴」调到 0.3 以上才看得见</div>';
  html += '</div>';
  group.innerHTML = html;
  mount.appendChild(group);

  const specOf = (id) => TUNE_SPEC.find((x) => x.id === id);
  const clampTo = (id, v) => {
    const sp = specOf(id);
    const n = Number(v);
    if (!isFinite(n)) return sp ? sp.def : 0;
    return Math.max(sp.min, Math.min(sp.max, n));
  };
  const syncUi = (id, v) => {
    const root = groupScope(group);
    const range = root.querySelector('input.tune-rng[data-param="' + id + '"]');
    const num = root.querySelector('input.tune-num[data-param="' + id + '"]');
    const tip = root.querySelector('#tv_' + id);
    if (range && Number(range.value) !== Number(v)) range.value = v;
    if (num && Number(num.value) !== Number(v)) num.value = v;
    if (tip) tip.textContent = String(v);
  };
  const commit = (id, raw) => {
    const v = clampTo(id, raw);
    if (!tuneOn) {
      // 开始新一次微调：其它参数回到默认，避免整体套上上次的工作值（= 上次保存的预设）
      for (const item of TUNE_SPEC) {
        tuneVals[item.id] = item.def;
        if (item.id !== id) syncUi(item.id, item.def);
      }
    }
    tuneVals[id] = v;
    tuneOn = true;
    syncUi(id, v);
    saveTune();
    return v;
  };
  group.querySelectorAll('input.tune-rng').forEach((r) => {
    r.addEventListener('input', () => commit(r.dataset.param, r.value));
  });
  group.querySelectorAll('input.tune-num').forEach((nEl) => {
    const id = nEl.dataset.param;
    const onEdit = () => {
      if (nEl.value === '' || nEl.value === '-') return;   // 输入中途不要抢
      const v = commit(id, nEl.value);
      if (String(v) !== nEl.value) nEl.value = v;
    };
    nEl.addEventListener('input', onEdit);
    nEl.addEventListener('change', onEdit);
    nEl.addEventListener('blur', onEdit);
  });
  const applyVals = (vals) => {
    tuneVals = Object.assign({}, vals);
    tuneOn = true;
    saveTune();
    for (const item of TUNE_SPEC) {
      const v = tuneVals[item.id];
      if (v != null) syncUi(item.id, v);
    }
  };
  group.querySelector('#tuneReset').addEventListener('click', () => {
    const v = {};
    for (const item of TUNE_SPEC) v[item.id] = item.def;
    applyVals(v);
  });
  group.querySelector('#tuneOff').addEventListener('click', () => {
    tuneOn = false;
    // 收起（复原）后下一次开始是全新的微调：工作值回默认
    for (const item of TUNE_SPEC) { tuneVals[item.id] = item.def; syncUi(item.id, item.def); }
    saveTune();
  });
  group.querySelector('#tuneSave').addEventListener('click', () => {
    const nameEl = groupScope(group).querySelector('#tuneName');
    const name = (nameEl && nameEl.value || '').trim() || ('预设' + (Object.keys(tunePresets).length + 1));
    const moSel = groupScope(group).querySelector('#presetMotion');
    tunePresets[name] = { vals: Object.assign({}, tuneVals), motion: (moSel && moSel.value) || null };
    saveTune();
    renderPresets();
    if (nameEl) nameEl.value = '';
  });
  group.querySelector('#tuneClear').addEventListener('click', () => {
    const nameEl = groupScope(group).querySelector('#tuneName');
    const name = nameEl && nameEl.value;
    if (name && tunePresets[name]) { delete tunePresets[name]; saveTune(); renderPresets(); }
  });
  function renderPresets() {
    const list = groupScope(group).querySelector('#tunePresetList');
    if (!list) return;
    list.innerHTML = Object.keys(tunePresets).map((n) =>
      '<span style="display:inline-flex;align-items:center;gap:3px;margin:2px 4px 2px 0">' +
      '<button data-tune-preset="' + n + '">' + n + '</button>' +
      '<label style="font-size:11px;opacity:.85;display:inline-flex;align-items:center;gap:2px">' +
      '<input type="checkbox" data-idle-preset="' + n + '"' + (idlePosePool.has(n) ? ' checked' : '') + '>待机</label>' +
      '</span>').join('');
    list.querySelectorAll('input[data-idle-preset]').forEach((cb) => {
      cb.addEventListener('change', () => {
        const n = cb.dataset.idlePreset;
        if (cb.checked) idlePosePool.add(n); else idlePosePool.delete(n);
        saveTune();
        try { UIStore.saveSoon(); } catch { /* ignore */ }
      });
    });
    list.querySelectorAll('button[data-tune-preset]').forEach((b) => {
      b.addEventListener('click', () => {
        const p = tunePresets[b.dataset.tunePreset];
        if (!p) return;
        const parts = presetParts(p);
        applyVals(parts.vals);
        if (parts.motion) applyPreset(b.dataset.tunePreset).catch(() => {});
        const nameEl = group.querySelector('#tuneName');
        if (nameEl) nameEl.value = b.dataset.tunePreset;
      });
    });
  }
  // ---- 曲线可视化：拖圆点改曲线，下拉/数字联动 ----
  const curveCanvas = group.querySelector('#poseCurve');
  const curveText = group.querySelector('#poseCurveText');
  const easeSel2 = group.querySelector('#poseEase');
  const bezierPts = () => {
    const cur = POSE_CFG.easing === 'bezier' ? POSE_CFG.bezier : EASING_POINTS[POSE_CFG.easing];
    return (cur || EASING_POINTS.inout).slice();
  };
  const drawCurve = () => {
    if (!curveCanvas) return;
    const c2d = curveCanvas.getContext('2d');
    const W = curveCanvas.width, H = curveCanvas.height, pad = 24;
    c2d.clearRect(0, 0, W, H);
    c2d.strokeStyle = 'rgba(255,255,255,.18)';
    c2d.lineWidth = 2;
    c2d.strokeRect(pad, pad, W - pad * 2, H - pad * 2);
    const px = (x) => pad + x * (W - pad * 2);
    const py = (y) => H - pad - y * (H - pad * 2);
    const pts = bezierPts();
    // 曲线
    c2d.strokeStyle = '#7fd4ff';
    c2d.lineWidth = 4;
    c2d.beginPath();
    for (let i = 0; i <= 60; i++) {
      const x = i / 60;
      const y = bezierY(x, pts);
      if (i === 0) c2d.moveTo(px(x), py(y)); else c2d.lineTo(px(x), py(y));
    }
    c2d.stroke();
    // 参考线
    c2d.strokeStyle = 'rgba(255,255,255,.10)';
    c2d.lineWidth = 1;
    c2d.beginPath(); c2d.moveTo(px(0), py(0)); c2d.lineTo(px(1), py(1)); c2d.stroke();
    // 控制柄
    const handle = (x, y, color) => {
      c2d.strokeStyle = 'rgba(255,255,255,.35)';
      c2d.beginPath();
      if (x === pts[0] && y === pts[1]) { c2d.moveTo(px(0), py(0)); }
      else { c2d.moveTo(px(1), py(1)); }
      c2d.lineTo(px(x), py(y));
      c2d.stroke();
      c2d.fillStyle = color;
      c2d.beginPath(); c2d.arc(px(x), py(y), 11, 0, Math.PI * 2); c2d.fill();
    };
    handle(pts[0], pts[1], '#ffd166');
    handle(pts[2], pts[3], '#ff8fbe');
    if (curveText) {
      curveText.textContent = 'P1(' + pts[0].toFixed(2) + ', ' + pts[1].toFixed(2) +
        ')  P2(' + pts[2].toFixed(2) + ', ' + pts[3].toFixed(2) +
        ')  ｜ 进入 ' + POSE_CFG.inMs + 'ms · 保持 ' + POSE_CFG.holdMs + 'ms · 退出 ' + POSE_CFG.outMs + 'ms';
    }
    const put = (id, v) => { const el = group.querySelector('#' + id); if (el && String(el.value) !== String(v)) el.value = v; };
    put('p1x', pts[0].toFixed(2)); put('p1y', pts[1].toFixed(2));
    put('p2x', pts[2].toFixed(2)); put('p2y', pts[3].toFixed(2));
  };
  const snapCfg = () => ({
    inMs: POSE_CFG.inMs, holdMs: POSE_CFG.holdMs, outMs: POSE_CFG.outMs,
    easing: POSE_CFG.easing, bezier: (POSE_CFG.bezier || []).slice(),
  });
  const pushHist = () => {
    poseHist.push(snapCfg());
    if (poseHist.length > 30) poseHist.shift();
    refreshUndo();
  };
  const syncCfgUi = () => {
    const set = (id, v) => { const el = group.querySelector('#' + id); if (el) el.value = v; };
    set('poseIn', POSE_CFG.inMs); set('poseHold', POSE_CFG.holdMs); set('poseOut', POSE_CFG.outMs);
    if (easeSel2) easeSel2.value = POSE_CFG.easing;
    drawCurve();
  };
  const refreshUndo = () => {
    const b = group.querySelector('#poseUndo');
    if (b) { b.disabled = poseHist.length === 0; b.style.opacity = poseHist.length ? '1' : '.45'; }
  };
  const undoBtn = group.querySelector('#poseUndo');
  if (undoBtn) {
    undoBtn.addEventListener('click', () => {
      const prev = poseHist.pop();
      if (!prev) return;
      Object.assign(POSE_CFG, prev, { bezier: prev.bezier.slice() });
      syncCfgUi();
      saveTune();
      refreshUndo();
    });
  }
  const resetCurveBtn = group.querySelector('#poseResetCurve');
  if (resetCurveBtn) {
    resetCurveBtn.addEventListener('click', () => {
      pushHist();
      POSE_CFG.easing = 'inout';
      POSE_CFG.bezier = EASING_POINTS.inout.slice();
      POSE_CFG.inMs = 520; POSE_CFG.holdMs = 2200; POSE_CFG.outMs = 620;
      syncCfgUi(); saveTune();
    });
  }
  refreshUndo();

  const bindPts = () => {
    const ids = ['p1x', 'p1y', 'p2x', 'p2y'];
    const get = (id) => { const el = group.querySelector('#' + id); return el ? Number(el.value) : NaN; };
    ids.forEach((id, idx) => {
      const el = group.querySelector('#' + id);
      if (!el) return;
      el.addEventListener('change', () => {
        pushHist();
        const v = Number(el.value);
        if (!isFinite(v)) { drawCurve(); return; }
        const pts = bezierPts();
        const clampX = (x) => Math.max(0, Math.min(1, x));
        const clampY = (y) => Math.max(-0.35, Math.min(1.45, y));
        if (idx === 0) pts[0] = clampX(v);
        else if (idx === 1) pts[1] = clampY(v);
        else if (idx === 2) pts[2] = clampX(v);
        else pts[3] = clampY(v);
        POSE_CFG.bezier = pts.slice();
        POSE_CFG.easing = 'bezier';
        if (easeSel2) easeSel2.value = 'bezier';
        drawCurve();
        saveTune();
      });
    });
  };
  bindPts();

  let dragHandle = -1;
  const toNorm = (e) => {
    const r = curveCanvas.getBoundingClientRect();
    const pad = 24 * (r.width / curveCanvas.width);
    const x = (e.clientX - r.left - pad) / (r.width - pad * 2);
    const y = 1 - (e.clientY - r.top - pad) / (r.height - pad * 2);
    return { x: Math.max(0, Math.min(1, x)), y: Math.max(-0.35, Math.min(1.45, y)) };
  };
  if (curveCanvas) {
    curveCanvas.addEventListener('pointerdown', (e) => {
      const pts = bezierPts();
      const r = curveCanvas.getBoundingClientRect();
      const pad = 24 * (r.width / curveCanvas.width);
      const sx = (x) => r.left + pad + x * (r.width - pad * 2);
      const sy = (y) => r.top + (r.height - pad) - y * (r.height - pad * 2);
      const near = (x, y) => Math.hypot(e.clientX - sx(x), e.clientY - sy(y)) < 26;
      dragHandle = near(pts[0], pts[1]) ? 0 : (near(pts[2], pts[3]) ? 1 : -1);
      if (dragHandle >= 0) {
        pushHist();
        curveCanvas.setPointerCapture(e.pointerId);
        e.preventDefault();
      }
    });
    curveCanvas.addEventListener('pointermove', (e) => {
      if (dragHandle < 0) return;
      const n = toNorm(e);
      const pts = bezierPts();
      if (dragHandle === 0) { pts[0] = n.x; pts[1] = n.y; } else { pts[2] = n.x; pts[3] = n.y; }
      POSE_CFG.bezier = pts.slice();
      POSE_CFG.easing = 'bezier';
      if (easeSel2) easeSel2.value = 'bezier';
      drawCurve();
      saveTune();
      e.preventDefault();
    });
    const endDrag = () => { dragHandle = -1; };
    curveCanvas.addEventListener('pointerup', endDrag);
    curveCanvas.addEventListener('pointercancel', endDrag);
  }
  if (easeSel2) {
    easeSel2.addEventListener('change', () => {
      pushHist();
      POSE_CFG.easing = easeSel2.value;
      if (POSE_CFG.easing !== 'bezier') POSE_CFG.bezier = EASING_POINTS[POSE_CFG.easing].slice();
      drawCurve();
      saveTune();
    });
  }
  drawCurve();

  const bindCfg = (id, key, min, max, target) => {
    const el = group.querySelector('#' + id);
    if (!el) return;
    const obj = target || POSE_CFG;
    el.addEventListener('change', () => {
      if (obj === POSE_CFG) pushHist();
      const v = Number(el.value);
      if (isFinite(v)) obj[key] = Math.max(min, Math.min(max, Math.round(v)));
      el.value = obj[key];
      if (typeof drawCurve === 'function') drawCurve();
      saveTune();
    });
  };
  bindCfg('wakeHop', 'hopPx', 0, 80, WAKE_CFG);
  bindCfg('wakeHopMs', 'hopMs', 80, 2000, WAKE_CFG);
  bindCfg('wakeIn', 'inMs', 0, 3000, WAKE_CFG);
  bindCfg('wakeHold', 'holdMs', 100, 10000, WAKE_CFG);
  bindCfg('wakeOut', 'outMs', 0, 3000, WAKE_CFG);
  const wakeSel = group.querySelector('#wakeEase');
  if (wakeSel) wakeSel.addEventListener('change', () => { WAKE_CFG.easing = wakeSel.value; saveTune(); });
  bindCfg('poseIn', 'inMs', 0, 3000);
  bindCfg('poseHold', 'holdMs', 200, 15000);
  bindCfg('poseOut', 'outMs', 0, 3000);
  renderPresets();
}

// 姿势预设：表情 + 参数组合，持续一段时间后自动恢复
const POSES = {
  cheeky: {
    exprs: [],                       // 纯参数，不依赖内置表情
    params: {
      ParamEyeLOpen: 0.02,           // 左眼闭上（一条斜线）
      ParamEyeROpen: 0.55,           // 右眼半睁
      REyeSquint: 0.6,               // 右眼再眯窄
      EyeSmile: 0,
      ParamBrowRY: -0.45, ParamBrowRAngle: 0.45,   // 右眉压低 = 屑
      ParamBrowLY: 0.1, ParamBrowLAngle: -0.15,
      BrowInnerUp: 0.4,
      ParamEyeBallX: 0.3, ParamEyeBallY: -0.08,    // 眼神斜着看人
      ParamAngleX: 15, ParamAngleY: -5, ParamAngleZ: 10,   // 转头 + 歪头
      ParamMouthForm: 0.2, ParamMouthOpenY: 0.12,  // 只张一点点（张嘴太大会露牙）
      ParamMouthForm2: 0,
      TongueOut: 1.0,                              // 吐小舌头
      JawOpen: 0.1,                                // 下巴几乎不动 = 不露齿
      key9: 0,                                     // 关掉"大牙"开关
      ParamTongueUpDown: 0.25, ParamTongueWidth: -0.1,
      FaceRed: 0.5, ParamCheek: 0.3,               // 脸红
    },
    holdMs: 2600,
  },
};


// 预设统一成 { vals, motion }；旧存档是纯参数表，也兼容
function presetParts(p) {
  if (!p) return { vals: {}, motion: null };
  if (p.vals && typeof p.vals === 'object') return { vals: p.vals, motion: p.motion || null };
  return { vals: p, motion: null };
}

function startPoseTween(params, opts) {
  const o = opts || {};
  poseTween = {
    params: Object.assign({}, params),
    from: {},
    start: performance.now(),
    inMs: Math.max(0, o.inMs != null ? o.inMs : POSE_CFG.inMs),
    holdMs: Math.max(0, o.holdMs != null ? o.holdMs : POSE_CFG.holdMs),
    outMs: Math.max(0, o.outMs != null ? o.outMs : POSE_CFG.outMs),
    easing: o.easing || POSE_CFG.easing,
  };
  return poseTween;
}

function endPoseOverride() {
  poseTween = null;
  const p = poseOverride;
  poseOverride = null;
  if (!p) return;
  try {
    for (const e of (p.exprs || [])) setManualExpression(e, false);
  } catch { /* ignore */ }
}

function sleepEye(core, v) {
  try {
    if (OV.eyeL >= 0) core.setParameterValueByIndex(OV.eyeL, v, 1);
    if (OV.eyeR >= 0) core.setParameterValueByIndex(OV.eyeR, v, 1);
  } catch { /* ignore */ }
}
function sleepMouth(core, v) {
  try { if (OV.mouthForm >= 0) core.setParameterValueByIndex(OV.mouthForm, v, 1); } catch { /* ignore */ }
}
function sleepSmile(core, v) {
  try { if (OV.eyeSmile >= 0) core.setParameterValueByIndex(OV.eyeSmile, v, 1); } catch { /* ignore */ }
}
function sleepHead(core, ax, ay, az) {
  try {
    if (OV.ax >= 0) core.setParameterValueByIndex(OV.ax, ax, 1);
    if (OV.ay >= 0) core.setParameterValueByIndex(OV.ay, ay, 1);
    if (OV.az >= 0) core.setParameterValueByIndex(OV.az, az, 1);
  } catch { /* ignore */ }
}

function applyInteractionOverlay(core) {
  ovInit(core);
  if (!OV.ready) return;
  const now = performance.now();
  // rua：头跟手（22°/14°）、脖子/肩联动；眼睛淡入半眯 → 渐变闭眼笑；松手慢慢睁眼
  const dtFrame = Math.max(0.004, Math.min(0.05, (now - (ruaLastFrame || now - 16)) / 1000));
  ruaLastFrame = now;
  if (rua) {
    const elapsed = now - rua.start;
    const tx = rua.px * 22;       // 手在右 → 头朝右（跟着手，"朝鼠标蹭"）
    const ty = -rua.py * 14;      // 手在下 → 低头（ParamAngleY 负 = 低头，实测）
    ruaHeadVX += (RUA_K * (tx - ruaHeadX) - RUA_C * ruaHeadVX) * dtFrame;
    ruaHeadVY += (RUA_K * (ty - ruaHeadY) - RUA_C * ruaHeadVY) * dtFrame;
    ruaHeadX += ruaHeadVX * dtFrame;
    ruaHeadY += ruaHeadVY * dtFrame;
    const velTilt = Math.max(-1, Math.min(1, rua.velX / 900)) * 5;
    try {
      if (OV.ax >= 0) core.setParameterValueByIndex(OV.ax, ruaHeadX, 1);
      if (OV.ay >= 0) core.setParameterValueByIndex(OV.ay, ruaHeadY, 1);
      const tiltZ = rua.px * 7 + velTilt;
      ruaTiltZ = tiltZ;
      if (OV.az >= 0) core.setParameterValueByIndex(OV.az, tiltZ, 1);
      // 脖子/肩跟着动：手往下时低头 + 抬肩 + 胸腔前倾（像真人蹭过来）
      const down = Math.max(-1.3, Math.min(1.3, rua.py));
      const side = Math.max(-1.3, Math.min(1.3, rua.px));
      if (OV.bodyY >= 0) core.setParameterValueByIndex(OV.bodyY, -down * 8 + Math.sin(now * 0.0035) * 1.5, 1);
      if (OV.shoulderY >= 0) core.setParameterValueByIndex(OV.shoulderY, down * 7, 1);
      if (OV.bodyX >= 0) core.setParameterValueByIndex(OV.bodyX, side * 5, 1);
      if (OV.shoulderZ >= 0) core.setParameterValueByIndex(OV.shoulderZ, -side * 4, 1);
    } catch { /* ignore */ }

    // ---- 眼睛：淡入半眯 → 渐变闭眼笑（动作淡入淡出的感觉）----
    // 0~0.7s：1 → 0.45；2.2~4.2s：0.45 → 0.06
    const fadeIn = smoothstep(0, 700, elapsed);
    const closeFade = smoothstep(2200, 4200, elapsed);
    let openBase = 1 + (RUA_OPEN - 1) * fadeIn;
    openBase = openBase + (RUA_EYE_CLOSED - openBase) * closeFade;
    const smile = RUA_SMILE * fadeIn + (1 - RUA_SMILE * fadeIn) * closeFade;
    const mouth = RUA_MOUTH * fadeIn + (0.6 - RUA_MOUTH * fadeIn) * closeFade;

    // 慢眨眼只在"还睁得开"的阶段生效；闭眼笑阶段本来就不用眨
    let shape = 1;
    if (openBase > 0.25) {
      if (ruaBlink.start < 0 && now >= ruaBlink.next) {
        ruaBlink.start = now;
        ruaBlink.next = now + 2600 + Math.random() * 2200;
      }
      if (ruaBlink.start >= 0) {
        const t = now - ruaBlink.start;
        if (t < 220) shape = 1 - t / 220;
        else if (t < 340) shape = 0.02;
        else if (t < 900) {
          const k = (t - 340) / 560;
          shape = Math.min(1, k * (1 + 0.15 * Math.sin(k * Math.PI)));
        } else {
          ruaBlink.start = -1;
          shape = 1;
        }
      }
    }
    const open = openBase * shape;
    ruaLastOpen = open;
    try {
      const sideClose = openBase > 0.25 && rua.side !== 0;
      if (OV.eyeL >= 0) core.setParameterValueByIndex(OV.eyeL, sideClose && rua.side > 0 ? 0.02 : open, 1);
      if (OV.eyeR >= 0) core.setParameterValueByIndex(OV.eyeR, sideClose && rua.side < 0 ? 0.02 : open, 1);
      if (OV.eyeSmile >= 0) core.setParameterValueByIndex(OV.eyeSmile, Math.min(1, smile), 1);
      if (OV.mouthForm >= 0) core.setParameterValueByIndex(OV.mouthForm, mouth, 1);
      OV.smileSet = true;
    } catch { /* ignore */ }

    // 摸到 1.2 秒：把手抬到胸前（模型自带的举手动作），松手后保持到 wink 结束
    if (!ruaArmRaised && rua.moveMs >= 1200) {
      ruaArmRaised = true;
      slowMotion(2200, 0.55);                 // 抬手放慢
      playTransitionMotion('默认手切举手');
    }
  } else {
    // 松手：头弹簧回正（临界阻尼），回完就不再写
    const moving = Math.abs(ruaHeadX) > 0.2 || Math.abs(ruaHeadVX) > 0.5 ||
      Math.abs(ruaHeadY) > 0.2 || Math.abs(ruaHeadVY) > 0.5;
    if (moving) {
      ruaHeadVX += (RUA_RET_K * (0 - ruaHeadX) - RUA_RET_C * ruaHeadVX) * dtFrame;
      ruaHeadVY += (RUA_RET_K * (0 - ruaHeadY) - RUA_RET_C * ruaHeadVY) * dtFrame;
      ruaHeadX += ruaHeadVX * dtFrame;
      ruaHeadY += ruaHeadVY * dtFrame;
      try {
        if (OV.ax >= 0) core.setParameterValueByIndex(OV.ax, ruaHeadX, 1);
        if (OV.ay >= 0) core.setParameterValueByIndex(OV.ay, ruaHeadY, 1);
      } catch { /* ignore */ }
    } else {
      ruaHeadX = ruaHeadY = ruaHeadVX = ruaHeadVY = 0;
    }

    // 松手：两只眼慢慢睁开、笑眼淡出（不做 wink）；随后把抬到胸前的手慢慢放下
    if (ruaRel) {
      const t = ruaPinT != null ? ruaPinT : now - ruaRel.start;
      // 头平滑交班给视线：终点是视线目标角（不是 0），否则交班那一帧会被视线瞬间拉过去
      // （自检会把这段代码抽到独立函数里跑，那边没有模块级的视线状态，所以用 typeof 兜底）
      const gAx = typeof lastGazeAx === 'number' ? lastGazeAx : 0;
      const gAy = typeof lastGazeAy === 'number' ? lastGazeAy : 0;
      const gAz = typeof lastGazeAz === 'number' ? lastGazeAz : 0;
      const movingHead = Math.abs(ruaHeadX - gAx) > 0.3 || Math.abs(ruaHeadVX) > 0.8 ||
        Math.abs(ruaHeadY - gAy) > 0.3 || Math.abs(ruaHeadVY) > 0.8;
      if (movingHead) {
        ruaHeadVX += (RUA_RET_K * (gAx - ruaHeadX) - RUA_RET_C * ruaHeadVX) * dtFrame;
        ruaHeadVY += (RUA_RET_K * (gAy - ruaHeadY) - RUA_RET_C * ruaHeadVY) * dtFrame;
        ruaHeadX += ruaHeadVX * dtFrame;
        ruaHeadY += ruaHeadVY * dtFrame;
        try {
          if (OV.ax >= 0) core.setParameterValueByIndex(OV.ax, ruaHeadX, 1);
          if (OV.ay >= 0) core.setParameterValueByIndex(OV.ay, ruaHeadY, 1);
        } catch { /* ignore */ }
      } else {
        ruaHeadX = ruaHeadY = ruaHeadVX = ruaHeadVY = 0;
      }
      // 歪头也趋向视线值
      if (Math.abs(ruaTiltZ - gAz) > 0.2) {
        ruaTiltZ += (gAz - ruaTiltZ) * Math.min(1, dtFrame * 6);
        try { if (OV.az >= 0) core.setParameterValueByIndex(OV.az, ruaTiltZ, 1); } catch { /* ignore */ }
      } else {
        ruaTiltZ = gAz;
      }
      const OPEN_MS = 450;
      const k = smoothstep(0, 1, Math.min(1, t / OPEN_MS));
      const open = RUA_EYE_CLOSED + (1 - RUA_EYE_CLOSED) * k;
      const smile = RUA_SMILE * (1 - k);
      ruaLastOpen = open;
      try {
        if (OV.eyeL >= 0) core.setParameterValueByIndex(OV.eyeL, open, 1);
        if (OV.eyeR >= 0) core.setParameterValueByIndex(OV.eyeR, open, 1);
        if (OV.eyeSmile >= 0) core.setParameterValueByIndex(OV.eyeSmile, smile, 1);
        if (OV.mouthForm >= 0) core.setParameterValueByIndex(OV.mouthForm, 0.5 * (1 - k), 1);
      } catch { /* ignore */ }
      OV.smileSet = true;
      // 手慢慢放下（渐出）
      if (ruaArmRaised && t >= 500) {
        ruaArmRaised = false;
        slowMotion(2400, 0.42);
        playTransitionMotion('举手切默认手');
      }
      if (t >= 2800) {
        ruaRel = null;
        ruaPinT = null;
      }
    } else if (OV.smileSet) {
      try {
        if (OV.eyeSmile >= 0) core.setParameterValueByIndex(OV.eyeSmile, 0, 1);
        if (OV.mouthForm >= 0) core.setParameterValueByIndex(OV.mouthForm, 0, 1);
        if (OV.eyeL >= 0) core.setParameterValueByIndex(OV.eyeL, 1, 1);
        if (OV.eyeR >= 0) core.setParameterValueByIndex(OV.eyeR, 1, 1);
      } catch { /* ignore */ }
      OV.smileSet = false;
    }
  }
  // 摸后反应：头回正之后再演（统一"脸红 + 微笑"，台词按摸的时长分三档）
  if (ruaAfter && now >= ruaAfter.at) {
    const tier = ruaAfter.tier;
    ruaAfter = null;
    try {
      flashExpression('脸红', 2000);
      say(pickLine(tier >= 3 ? 'petLong' : (tier === 2 ? 'petMid' : 'petShort')), 2600);
      setTimeout(() => { if (autoMode && manualExprs.size === 0) resetExpression(); }, 2600);
    } catch { /* ignore */ }
  }
  // 甩晕
  if (now < dizzy.until) {
    const k = (dizzy.until - now) / 1500;
    const amp = dizzy.amp * (0.35 + 0.65 * k);
    addAngle(core, OV.az, Math.sin(now * 0.018) * amp);
    addAngle(core, OV.ax, Math.cos(now * 0.011) * amp * 0.45);
  }
  // 手势：点头 / 摇头 / 歪头 / 耸肩 / 蹦
  if (gesture && now < gesture.until) {
    const t = now - gesture.start;
    const d = gesture.dir || 1;
    if (gesture.kind === 'nod') addAngle(core, OV.ay, Math.sin(t * 0.02) * 8 * d);
    else if (gesture.kind === 'shake') addAngle(core, OV.ax, Math.sin(t * 0.025) * 10);
    else if (gesture.kind === 'tilt') addAngle(core, OV.az, 13 * d);
    else if (gesture.kind === 'bounce') addAngle(core, OV.ay, -Math.abs(Math.sin(t * 0.02)) * 7);
    else if (gesture.kind === 'shrug') { addAngle(core, OV.az, 4 * d); addAngle(core, OV.ay, 2); }
  } else if (gesture) {
    gesture = null;
  }

  // 说话口型/揉脸正在动的嘴：微调/姿势过渡/唤醒都不要去覆盖它（否则嘴被定住不动）
  const mouthBusy = !!((typeof speaking !== 'undefined' && speaking) ||
    (typeof talkingUntil !== 'undefined' && performance.now() < talkingUntil) ||
    (typeof rua !== 'undefined' && rua) || (typeof ruaRel !== 'undefined' && ruaRel));
  const mouthLockId = (id) => mouthBusy && (id === 'ParamMouthOpenY' || id === 'ParamMouthForm');

  // ---- 睡意 / 苏醒（绝对写：睡着时眼睛闭着、头低着）----
  updateSleepStage(now);
  if (sleepStage !== 'awake' || wakeSeq) {
    const gAx = typeof lastGazeAx === 'number' ? lastGazeAx : 0;
    const gAy = typeof lastGazeAy === 'number' ? lastGazeAy : 0;
    if (sleepStage === 'asleep') {
      // 入睡：眼睛从「当前睁开度」慢慢闭上到完全闭合（不再有半眯眼阶段）；头和身体也一起慢慢低下
      const t = Math.max(0, now - sleepEnteredAt);
      const k = Math.min(1, t / 1600);
      const ease = 1 - Math.pow(1 - k, 3);
      const eye = lastEyeOpen + (0.02 - lastEyeOpen) * ease;
      lastEyeOpen = eye;
      sleepEye(core, eye); sleepMouth(core, 0.08 * ease); sleepSmile(core, 0);
      sleepHead(core, 0, -11 * ease, 3.5 * ease);
      if (sleepZzzAt && now >= sleepZzzAt) {
        sleepZzzAt = now + 9000;
        try { say(pickLine('sleepZzz'), 1600); } catch { /* ignore */ }
      }
    } else if (sleepStage === 'drowsy') {
      let shape = lastEyeOpen;
      if (drowsyBlink.start < 0 && now >= drowsyBlink.next) {
        drowsyBlink.start = now;
        drowsyBlink.next = now + 2200 + Math.random() * 2200;
      }
      if (drowsyBlink.start >= 0) {
        const t = now - drowsyBlink.start;
        if (t < 260) shape = 1 - t / 260;
        else if (t < 420) shape = 0.02;
        else if (t < 1100) shape = Math.min(1, (t - 420) / 680);
        else { drowsyBlink.start = -1; shape = 1; }
      }
      lastEyeOpen = shape;
      if (shape < 0.98) sleepEye(core, shape);
    } else {
      lastEyeOpen = 1;
    }
  } else {
    lastEyeOpen = 1;
  }

  // ---- 呼吸：肩膀/胸口轻微起伏（不是风，是呼吸） ----
  if (sleepStage === 'awake' && !rua && !ruaRel && !wakeAnim) {
    breathPhase += (1 / 45) * 1.25;                 // 约 5 秒一次
    const br = Math.sin(breathPhase);
    // 呼吸只动胸口（ParamBreath）+ 极小前后，不让肩膀参与（肩膀不该左右摇/上下抽）
    if (OV.breath >= 0) core.setParameterValueByIndex(OV.breath, 0.5 + br * 0.42, 1);
    addAngle(core, OV.bodyY, br * 0.35);
  }

  // ---- 随风摇摆：身体左右慢摆，头发/裙摆滞后 ----
  if (swayEnabled && sleepStage === 'awake' && !rua && !ruaRel && !wakeAnim && !dragging) {
    swayPhase += (1 / 45) * 1.35;                  // 周期约 4.6 秒（按 45fps 估）
    const sw = Math.sin(swayPhase) * 9;            // 身体幅度（度，14 → 9）
    addAngle(core, OV.bodyX, sw);                  // 整个身体左右倾
    // 不再用 bodyZ 扭腰（那会让肩膀跟着左右转，看起来像肩膀在摇）
    addAngle(core, OV.az, -sw * 0.42);             // 头反向摆
    addAngle(core, OV.ax, sw * 0.12);              // 头轻微跟着转
    // 肩膀不跟风摆（风小吹不动肩膀），肩膀交给下面的呼吸
    if (!partFx) {
      // 头发/裙摆跟身体走，但滞后约 0.5 弧度、幅度小（像被身体带着，不是风吹）
      // 注意：这些是模型物理的输出参数（物理输入回灌后模型自带物理每帧会写它们）——
      // 这里必须"叠加"而不是覆盖，否则会把物理结果整帧冲掉（和手机端 poke 不能物理后写输出的教训同源）
      const lag = Math.sin(swayPhase - 0.5) * 9;
      const h = lag * 0.012;
      const addHS = (i, v) => {
        if (i < 0 || !v) return;
        try {
          const cur = core.getParameterValueByIndex(i) || 0;
          core.setParameterValueByIndex(i, Math.max(-1, Math.min(1, cur + v)), 1);
        } catch { /* ignore */ }
      };
      for (const i of [OV.hairX1, OV.hairX2, OV.hairX3, OV.hairX4]) addHS(i, h);
      for (const i of [OV.skirtX1, OV.skirtX2, OV.skirtX3]) addHS(i, h * 1.05);
      addHS(OV.skirtY, Math.abs(h) * 0.3);
    }
  } else if (!swayEnabled) {
    swayPhase = 0;
  }

  // ---- 发丝/裙摆惯性：身体动作（转头/歪头/身体摆动/蹦跳甩晕等）带动头发滞后摆动 ----
  // 4 级弹簧（发根 → 发梢）：越靠发梢跟得越慢、摆幅越大 → "慢半拍跟随 + 尾端多摆几下回稳"
  // 叠加在模型自带物理之上；强度由「发丝惯性」滑杆（0~2×）控制，0 = 关
  if (typeof hairPrevAx !== 'undefined' && typeof hairPrevT !== 'undefined' && !physicsPresent()) {
    const dtI = Math.max(0.004, Math.min(0.05, (now - (hairPrevT || now - 16)) / 1000));
    hairPrevT = now;
    const gv = (idx) => (idx >= 0 ? (core.getParameterValueByIndex(idx) || 0) : 0);
    const hax = gv(OV.ax);
    const hay = gv(OV.ay);
    const haz = gv(OV.az);
    const hbx = gv(OV.bodyX);
    const hby = gv(OV.bodyY);
    hairPrevAx = hax;
    hairPrevAy = hay;
    hairPrevAz = haz;
    hairPrevBx = hbx;
    hairPrevBy = hby;
    // 跟随型（带回落）：目标 = 头/身体角度 − 慢跟随的"静止角"（角度增量）
    // 头转动时：头发同向跟随（方向与模型自带物理 ParamAngleX→LateHairX 一致）
    // 头停住后：静止角追上当前角度 → 目标归零 → 弹簧带回落/回稳
    const driveX = hax + haz * 0.5 + hbx * 0.4;
    const driveY = hay + hby * 0.4;
    const restK = Math.min(1, dtI * 6);   // 静止角跟随更快 → 头停住后回落更快
    hairRestX += (driveX - hairRestX) * restK;
    hairRestY += (driveY - hairRestY) * restK;
    const deltaX = driveX - hairRestX;
    const deltaY = driveY - hairRestY;
    const str = Math.max(0, Math.min(2, (typeof hairInertia === 'number' ? hairInertia : 1)));
    for (let l = 0; l < 5; l++) {
      const k = 120 - 14 * l;           // 120 / 106 / 92 / 78 / 64：越靠发梢越软（越慢）
      const c = 18 - 1.6 * l;           // 18 / 16.4 / 14.8 / 13.2 / 11.6：阻尼递减 → 发梢多摆几下（回稳更快）
      const gain = (0.011 + 0.002 * l) * str;   // 摆幅：发根小、发梢大（角度增量 20° → 0.22~0.38）
      const tX = Math.max(-0.8, Math.min(0.8, deltaX * gain));
      hairVX[l] += ((tX - hairX[l]) * k - hairVX[l] * c) * dtI;
      hairX[l] += hairVX[l] * dtI;
      const tY = Math.max(-0.8, Math.min(0.8, deltaY * gain));
      hairVY[l] += ((tY - hairY[l]) * k - hairVY[l] * c) * dtI;
      hairY[l] += hairVY[l] * dtI;
      if (Math.abs(hairX[l]) < 0.0008 && Math.abs(hairVX[l]) < 0.0008) { hairX[l] = 0; hairVX[l] = 0; }
      if (Math.abs(hairY[l]) < 0.0008 && Math.abs(hairVY[l]) < 0.0008) { hairY[l] = 0; hairVY[l] = 0; }
    }
    // 只对带这些标准头发/裙摆参数的模型生效（大肥鱼）；其他模型交给自带 physics3
    if ((OV.hairX1 >= 0 || OV.lateHairX1 >= 0) && sleepStage === 'awake' && !rua && !ruaRel && !wakeAnim && !partFx && str > 0.001) {
      const addH = (i, v) => {
        if (i < 0 || !v) return;
        try {
          const cur = core.getParameterValueByIndex(i) || 0;
          core.setParameterValueByIndex(i, Math.max(-1, Math.min(1, cur + v)), 1);
        } catch { /* ignore */ }
      };
      // 侧发 / 额发（前发）方向与后发相反（用户实测：这两组参数要反向才是"头往哪转、发往哪跟"）
      addH(OV.hairX1, -hairX[0]);
      addH(OV.hairX2, -hairX[1]);
      addH(OV.hairX3, -hairX[2]);
      addH(OV.hairX4, -hairX[3]);
      addH(OV.hairY1, -hairY[0]);
      addH(OV.hairY2, -hairY[1]);
      addH(OV.hairY3, -hairY[2]);
      addH(OV.hairY4, -hairY[3]);
      addH(OV.frontX1, -hairX[0] * 0.8);
      addH(OV.frontX2, -hairX[1] * 0.8);
      addH(OV.frontX3, -hairX[2] * 0.8);
      addH(OV.frontX4, -hairX[3] * 0.8);
      addH(OV.frontY1, -hairY[0] * 0.9);
      addH(OV.frontY2, -hairY[1] * 0.9);
      addH(OV.frontY3, -hairY[2] * 0.9);
      addH(OV.frontY4, -hairY[3] * 0.9);
      addH(OV.hairZ, -hairX[2] * 0.5);
      // 后发（LateHair）：5 级，最长的后发摆幅最大
      addH(OV.lateHairX1, hairX[0] * 0.9);
      addH(OV.lateHairX2, hairX[1] * 0.95);
      addH(OV.lateHairX3, hairX[2]);
      addH(OV.lateHairX4, hairX[3] * 1.05);
      addH(OV.lateHairX5, hairX[4] * 1.1);
      addH(OV.lateHairY1, hairY[0] * 0.9);
      addH(OV.lateHairY2, hairY[1] * 0.95);
      addH(OV.lateHairY3, hairY[2]);
      addH(OV.lateHairY4, hairY[3] * 1.05);
      addH(OV.lateHairY5, hairY[4] * 1.1);
      addH(OV.lateHairZ, hairX[2] * 0.5);
      // 后侧发（LateSideHair）
      addH(OV.lateSideX1, hairX[0] * 0.8);
      addH(OV.lateSideX2, hairX[1] * 0.8);
      addH(OV.lateSideX3, hairX[2] * 0.8);
      addH(OV.lateSideX4, hairX[3] * 0.8);
      addH(OV.lateSideX5, hairX[4] * 0.8);
      addH(OV.lateSideY1, hairY[0] * 0.8);
      addH(OV.lateSideY2, hairY[1] * 0.8);
      addH(OV.lateSideY3, hairY[2] * 0.8);
      addH(OV.lateSideY4, hairY[3] * 0.8);
      addH(OV.lateSideY5, hairY[4] * 0.8);
      // 短马尾（ShortPonytail）
      addH(OV.ponyX1, hairX[0] * 0.8);
      addH(OV.ponyX2, hairX[1]);
      addH(OV.ponyXB1, hairX[2]);
      addH(OV.ponyXB2, hairX[3]);
      addH(OV.ponyY1, hairY[0] * 0.9);
      addH(OV.ponyY2, hairY[1] * 1.0);
      addH(OV.ponyYB1, hairY[2]);
      addH(OV.ponyYB2, hairY[3]);
      // (裙摆 SkirtX/SkirtY 不参与发丝惯性；仍由随风摇摆 / 戳裙子等原有逻辑驱动)
    }
  }

  // ---- 唤醒过渡：睡姿 →（曲线）→ 预设「惊」→（曲线）→ 自然状态 ----
  if (wakeAnim) {
    const t = now - wakeAnim.start;
    // 身体"惊一下"：先抬起来再落回（用正弦包络，末尾自然归零）
    const hopDur = Math.max(120, WAKE_CFG.hopMs || 300);
    const hp = Math.min(1, t / hopDur);
    // 起跳占 42%（快），落下占 58%（像重力加速：1 - u²）
    const hopK = hp <= 0.42
      ? 1 - Math.pow(1 - hp / 0.42, 2)
      : 1 - Math.pow((hp - 0.42) / 0.58, 2);
    const hop = (WAKE_CFG.hopPx || 0) * hopK;
    try { if (model) model.y = baseModelY - hop; } catch { /* ignore */ }
    if (hop > 0.02) {
      addAngle(core, OV.bodyY, hop * 0.22);          // 身体跟着轻轻后仰
      addAngle(core, OV.shoulderY, hop * 0.15);      // 耸一下肩
    }
    const tHold = WAKE_CFG.inMs + WAKE_CFG.holdMs;
    const tOut = tHold + WAKE_CFG.outMs;
    if (t >= tOut) {
      wakeAnim = null;
      try { if (model) model.y = baseModelY; } catch { /* ignore */ }
    } else {
      try {
        for (const id of Object.keys(wakeAnim.target)) {
          if (mouthLockId(id)) continue;
          const i = core.getParameterIndex(id);
          if (i < 0) continue;
          const target = wakeAnim.target[id];
          const from = wakeAnim.from[id] != null ? wakeAnim.from[id] : target;
          let val;
          if (t < WAKE_CFG.inMs) {
            val = from + (target - from) * ease(WAKE_CFG.easing, t / Math.max(1, WAKE_CFG.inMs));  // 睡姿 → 惊
          } else if (t < tHold) {
            val = target;                                                    // 保持
          } else {
            const k = Math.min(1, ease(WAKE_CFG.easing, (t - tHold) / Math.max(1, WAKE_CFG.outMs))); // 惊 → 自然
            const nat = core.getParameterValueByIndex(i);
            val = target + (nat - target) * k;
          }
          core.setParameterValueByIndex(i, val, 1);
        }
      } catch { /* ignore */ }
    }
  }

  // ---- 姿势过渡：当前值 →(曲线)→ 预设 →(曲线)→ 自然状态 ----
  if (poseTween) {
    const tw = poseTween;
    const t = now - tw.start;
    const tHold = tw.inMs + tw.holdMs;
    const tEnd = tHold + tw.outMs;
    if (t >= tEnd) {
      poseTween = null;
    } else {
      try {
        for (const id of Object.keys(tw.params)) {
          if (mouthLockId(id)) continue;
          const i = core.getParameterIndex(id);
          if (i < 0) continue;
          const target = tw.params[id];
          let val;
          if (t < tw.inMs) {
            // 第一帧记录"当前值"作为起点（update 后会复位，只能在帧内读）
            if (tw.from[id] == null) tw.from[id] = core.getParameterValueByIndex(i);
            const from = tw.from[id];
            val = from + (target - from) * ease(tw.easing, t / tw.inMs);
          } else if (t < tHold) {
            val = target;
          } else {
            const k = ease(tw.easing, (t - tHold) / tw.outMs);
            const nat = core.getParameterValueByIndex(i);
            val = target + (nat - target) * Math.min(1, k);
          }
          core.setParameterValueByIndex(i, val, 1);
        }
      } catch { /* ignore */ }
    }
  }

  // ---- 表情微调：滑杆值每帧写（开着才生效）----
  if (tuneOn) {
    try {
      for (const id of Object.keys(tuneVals)) {
        if (mouthLockId(id)) continue;   // 说话/揉脸时让口型系统驱动嘴
        const i = core.getParameterIndex(id);
        if (i < 0) continue;
        if (id === 'ParamEyeLOpen' || id === 'ParamEyeROpen') {
          // 眼睛开合要"乘"在眨眼后的值上：滑杆=1 时正常眨眼，<1 时半睁/闭眼但眨眼仍生效
          const cur = core.getParameterValueByIndex(i);
          core.setParameterValueByIndex(i, cur * tuneVals[id], 1);
        } else {
          core.setParameterValueByIndex(i, tuneVals[id], 1);
        }
      }
    } catch { /* ignore */ }
  }

  // ---- 剧情持续保持的「表情微调预设」：只写参数值，忽略/不触发预设动作（口型/眨眼保护同上）----
  applyStoryPresetVals(core, mouthBusy);

  // ---- 面板里手动调的模型参数（换皮套后确认绑定用）----
  if (modelParamOverride && Object.keys(modelParamOverride).length) {
    try {
      for (const id of Object.keys(modelParamOverride)) {
        const i = core.getParameterIndex(id);
        if (i >= 0) core.setParameterValueByIndex(i, modelParamOverride[id], 1);
      }
    } catch { /* ignore */ }
  }

  // ---- 调试/测试：直接写参数（跳过眨眼和表情，用来试表情组合）----
  if (dbgParams) {
    try {
      for (const id of Object.keys(dbgParams)) {
        const i = core.getParameterIndex(id);
        if (i >= 0) core.setParameterValueByIndex(i, dbgParams[id], 1);
      }
    } catch { /* ignore */ }
  }

  // ---- 被戳部位的小幅摆动（布料/头发的手感：慢摆 + 长衰减，不是高频抖动）----
  if (partFx) {
    const t = now - partFx.start;
    const dir = partFx.dir || 1;
    if (t > 1250) {
      partFx = null;
    } else {
      try {
        const swing = (omega, tau, phase) => Math.sin(t * omega + (phase || 0)) * Math.exp(-t / tau) * dir;
        if (partFx.part === 'hair') {
          // 发丝有先后：越外侧越晚一点，幅度也略小
          const ids = [OV.hairX1, OV.hairX2, OV.hairX3, OV.hairX4];
          const amps = [0.26, 0.22, 0.19, 0.16];
          for (let i = 0; i < ids.length; i++) {
            if (ids[i] < 0) continue;
            const w = swing(0.011, 560, -i * 0.55) * amps[i];
            core.setParameterValueByIndex(ids[i], w, 1);
          }
          if (OV.hairZ >= 0) core.setParameterValueByIndex(OV.hairZ, swing(0.011, 560, -2.4) * 0.11, 1);
          // 刘海：左右摆 + 轻微上下，比鬓角稍晚一点（像被带着晃了一下）
          const fxs = [OV.frontX1, OV.frontX2, OV.frontX3, OV.frontX4];
          const fxAmps = [0.22, 0.19, 0.16, 0.13];
          for (let i = 0; i < fxs.length; i++) {
            if (fxs[i] < 0) continue;
            const w = swing(0.012, 540, -1.4 - i * 0.45) * fxAmps[i];
            core.setParameterValueByIndex(fxs[i], w, 1);
          }
          const fys = [OV.frontY1, OV.frontY2, OV.frontY3, OV.frontY4];
          for (let i = 0; i < fys.length; i++) {
            if (fys[i] < 0) continue;
            const w = swing(0.010, 540, -2.0 - i * 0.4) * 0.09;
            core.setParameterValueByIndex(fys[i], w, 1);
          }
          // 头部也跟着轻轻缩/偏一下：刘海是挂在头网格上的，这样整体更像"被戳了一下"
          const headW = swing(0.012, 500, 0) * 2.4;
          addAngle(core, OV.ay, -Math.abs(headW) * 0.5);
          addAngle(core, OV.az, headW * 0.9);
        } else if (partFx.part === 'skirt') {
          // 裙摆：更慢、更软，先被带动再慢慢荡回来
          const ids = [OV.skirtX1, OV.skirtX2, OV.skirtX3];
          const amps = [0.42, 0.36, 0.30];
          for (let i = 0; i < ids.length; i++) {
            if (ids[i] < 0) continue;
            const w = swing(0.009, 620, -i * 0.6) * amps[i];
            core.setParameterValueByIndex(ids[i], w, 1);
          }
          if (OV.skirtY >= 0) core.setParameterValueByIndex(OV.skirtY, Math.max(0, swing(0.009, 620, 0.8)) * 0.22, 1);
        } else if (partFx.part === 'tail') {
          // 尾巴：像被轻碰一下，摆两下就停
          if (OV.tail1 >= 0) core.setParameterValueByIndex(OV.tail1, swing(0.008, 600, 0) * 13, 1);
          if (OV.tail2 >= 0) core.setParameterValueByIndex(OV.tail2, swing(0.008, 600, -0.9) * 9, 1);
        } else if (partFx.part === 'ear') {
          // 耳朵：最轻最快，像抖了一下
          if (OV.earR >= 0) core.setParameterValueByIndex(OV.earR, swing(0.014, 380, 0) * 0.26, 1);
        }
      } catch { /* ignore */ }
    }
  }
}


// ---------------- 剧情模式（galgame 布局：人物站位 + 底部对话框） ----------------
// 特点：不新开窗口，直接复用桌宠窗口里的 Live2D；背景是半透明画框，
// 人物按 pos 站到左/中/右，文字框固定在画面底部。
let story = null;          // { node, score, done, pos, full, shown, waiting, ending }
let storyTypeTimer = null; // 打字机定时器（模块级：退出/重开必须清掉，否则旧定时器会继续写文字）
let storyBg = null;        // 自定义背景（dataURL），存 KV['pet.story.bg']
// 剧情图片库（场景图）运行时缓存；桌面走主进程（<userData>/story-img），浏览器调试回退 localStorage
let storyImgItems = [];
let storyImgLoaded = false;
let storyImgPickInput = null;
let storyImgRenameChain = null;   // 改名串行队列（失焦自动保存 + 点保存/回车 可能同时触发）
let storyWb = null;               // 剧情工作台：{ editingKey, savedKey, sourceTitle, sourceBuiltin, dirty, draft }
let wbDrag = null;                // 工作台拖拽排序状态（段落/选项/结局）
let storyWbUndoStack = [];        // 工作台撤销栈（draft 快照）
let storyWbRedoStack = [];        // 工作台重做栈
let wbEditBurst = false;          // 文字连续输入合并成一步撤销
let wbEditTimer = null;
const storySceneImgCache = new Map();   // url -> Image（预加载/解码缓存）
// 剧情文字样式（可调）
const STORY_FONTS = [
  { id: '', name: '系统默认', css: '' },
  { id: 'yahei', name: '微软雅黑', css: '"Microsoft YaHei", sans-serif' },
  { id: 'song', name: '宋体', css: 'SimSun, "宋体", serif' },
  { id: 'kai', name: '楷体', css: 'KaiTi, "楷体", serif' },
  { id: 'deng', name: '等线', css: 'DengXian, "等线", sans-serif' },
  { id: 'hei', name: '黑体', css: 'SimHei, "黑体", sans-serif' },
  { id: 'serif', name: '衬线（阅读感）', css: 'Georgia, "Times New Roman", serif' },
];
let storyFont = { family: '', size: 13.5, line: 1.75 };
let storyUi = null;
let storyPrev = null;

const STORY_CUSTOM_KEY = 'pet.stories.custom';
const STORY_PROGRESS_PREFIX = 'pet.story.v1:';
let storyChapterId = (function () {
  try { return KV.get('pet.story.chapter') || 'evening'; } catch { return 'evening'; }
})();

function storyCustomAll() {
  try { return JSON.parse(KV.get(STORY_CUSTOM_KEY) || '{}') || {}; } catch { return {}; }
}
function storyCatalog() {
  const out = [];
  const chapters = window.STORY_CHAPTERS || {};
  Object.keys(chapters).forEach((id) => out.push({ id: id, title: chapters[id].title || id }));
  const custom = storyCustomAll();
  Object.keys(custom).forEach((name) => out.push({ id: 'custom:' + name, title: (custom[name].title || name) + '（自定义）' }));
  return out;
}
function storyChapterData() {
  const id = storyChapterId || 'evening';
  if (id.indexOf('custom:') === 0) return storyCustomAll()[id.slice(7)] || null;
  return (window.STORY_CHAPTERS || {})[id] || null;
}
function storyData() { return storyChapterData(); }
function storyProgressKey() { return STORY_PROGRESS_PREFIX + (story ? story.chapter : storyChapterId); }
function storySwitchChapter(id) {
  storyChapterId = id || 'evening';
  try { KV.set('pet.story.chapter', storyChapterId); } catch { /* ignore */ }
  if (!story) return;
  const d = storyChapterData();
  if (!d) return;
  story.chapter = storyChapterId;
  story.node = d.start || Object.keys(d.nodes)[0];
  story.page = 0;
  story.pages = [];
  story.score = 0;
  story.done = false;
  story.ending = null;
  story.waiting = null;
  story.log = [];
  story.past = [];
  story.expr = null;
  storySetExpr('');
  clearFlashExpression();
  story.bg = null;
  storySetBg('');
  try { storyLogHide(); } catch { /* ignore */ }
  storyNode(story.node);
}

function storyBuildUi() {
  if (storyUi) return storyUi;
  const box = document.createElement('div');
  box.id = 'storyBox';
  box.style.cssText = 'position:fixed;left:9px;right:9px;bottom:9px;z-index:8;display:none;' +
    'background:linear-gradient(180deg,rgba(18,24,36,.94),rgba(9,12,19,.98));' +
    'border:1px solid rgba(127,212,255,.35);border-radius:14px;padding:9px 13px 10px;color:#e6eefc;' +
    'font:13.5px/1.75 system-ui,"Microsoft YaHei",sans-serif;box-shadow:0 10px 34px rgba(0,0,0,.55)';
  box.innerHTML =
    '<div id="storyResize" style="position:absolute;left:0;right:0;top:0;height:7px;cursor:ns-resize;z-index:2"></div>' +
    '<div id="storyTitleBar" style="display:flex;align-items:center;justify-content:space-between;gap:8px">' +
      '<span id="storyName" style="font-size:12px;color:#7fd4ff;letter-spacing:1.5px">她</span>' +
      '<span style="display:flex;gap:4px">' +
        '<button id="storyLogBtn" title="回顾之前的剧情文本">回顾</button>' +
        '<button id="storySettingsBtn" title="剧情设置">⋯</button>' +
        '<button id="storyExit" title="退出剧情">✕</button>' +
      '</span>' +
    '</div>' +
    '<div id="storySettings" style="display:none;background:rgba(10,14,22,.96);border:1px solid rgba(127,212,255,.25);' +
      'border-radius:10px;padding:7px 9px;margin:4px 0 2px;font-size:11.5px;color:#c7d6ef">' +
      // —— 剧情模式设置（story-only）——
      '<div class="story-only" style="display:flex;gap:6px;flex-wrap:wrap;align-items:center;margin-bottom:5px">' +
        '<span style="color:#9fb0cc">位置</span>' +
        '<button data-spos="0.30">左</button><button data-spos="0.50">中</button><button data-spos="0.70">右</button>' +
        '<span style="color:#9fb0cc;margin-left:8px">背景</span>' +
        '<button class="storyBgBtn">选图</button><button class="storyBgClear">默认</button>' +
      '</div>' +
      '<div class="story-only" style="display:flex;gap:6px;flex-wrap:wrap;align-items:center;margin-bottom:5px">' +
        '<span style="color:#9fb0cc">章节</span>' +
        '<select id="storyChapterSel" style="max-width:140px;background:#232c40;color:#e6eefc;border:1px solid rgba(255,255,255,.16);border-radius:6px;padding:1px 4px;font:11px system-ui"></select>' +
        '<select id="storyExportFmt" title="导出格式：导出模板 / 导出当前 都按这个来" style="max-width:84px;background:#232c40;color:#e6eefc;border:1px solid rgba(255,255,255,.16);border-radius:6px;padding:1px 4px;font:11px system-ui">' +
          '<option value="md"' + (storyExportFmtSaved() === 'md' ? ' selected' : '') + '>.md 剧本</option>' +
          '<option value="json"' + (storyExportFmtSaved() === 'json' ? ' selected' : '') + '>.json</option>' +
        '</select>' +
        '<button id="storyImportBtn">导入剧情</button><button id="storyWorkbenchBtn" title="剧情工作台：可视化编写/修改剧情（段落/分屏/选项/结局/表情/场景图）">工作台</button><button id="storyTemplateBtn" title="按所选格式导出剧情模板">导出模板</button><button id="storyAiBtn">AI 提示词</button><button id="storyExportBtn" title="按所选格式导出当前章节">导出当前</button>' +
        '<button id="storyImgLibBtn" title="剧情图片库：导入 / 改名 / 删除场景图（剧情里写 #bg 图片名）">图片库</button>' +
        '<button id="storyDeleteBtn" title="删除当前自定义章节">删除</button>' +
      '</div>' +
      // —— 多人剧场设置（multi-only）——
      '<div class="multi-only" style="display:none;gap:6px;flex-wrap:wrap;align-items:center;margin-bottom:5px">' +
        '<span style="color:#9fb0cc">位置</span>' +
        '<select id="multiSelSel" style="max-width:120px;background:#232c40;color:#e6eefc;border:1px solid rgba(255,255,255,.16);border-radius:6px;padding:1px 4px;font:11px system-ui"><option value="A">角色A</option><option value="B">角色B</option></select>' +
        '<button data-spos="0.30">左</button><button data-spos="0.50">中</button><button data-spos="0.70">右</button>' +
        '<span style="color:#9fb0cc;margin-left:8px">背景</span>' +
        '<button class="storyBgBtn">选图</button><button class="storyBgClear">默认</button>' +
      '</div>' +
      '<div class="multi-only" style="display:none;gap:6px;flex-wrap:wrap;align-items:center;margin-bottom:5px">' +
        '<span style="color:#9fb0cc">场景背景</span>' +
        '<button id="multiImgLibBtn" title="打开剧情图片库：导入/改名/删除场景图（AI 可调用这里的图片名）">图片库…</button>' +
        '<label style="display:flex;align-items:center;gap:5px;color:#c7d6ef" title="开启：AI 回复里可以用〔场景:图片名〕切换场景背景（只附加提示词与执行标签，不会额外调用 API；每次回复多耗一点 token）；关闭：不提供图片名、不切换。默认关"><input id="multiBgCtrl" type="checkbox"> 让 AI 按剧情切换场景图</label>' +
        '<span id="multiBgHint" style="color:#5c7189;font-size:10.5px"></span>' +
      '</div>' +
      '<div class="multi-only" style="display:none;gap:6px;flex-wrap:wrap;align-items:center;margin-bottom:5px">' +
        '<span style="color:#9fb0cc">回复方式</span>' +
        '<select id="multiStoryMode" style="max-width:84px;background:#232c40;color:#e6eefc;border:1px solid rgba(255,255,255,.16);border-radius:6px;padding:1px 4px;font:11px system-ui">' +
          '<option value="random">随机</option><option value="round">轮流</option><option value="director">导演</option>' +
        '</select>' +
        '<button id="multiPickModel2" title="选择第二个 Live2D 模型文件夹">选第二模型…</button>' +
        '<span id="multiStoryState" style="color:#5c7189;font-size:10.5px"></span>' +
      '</div>' +
      '<div id="multiStoryCfg" class="multi-only" data-disp="block" style="display:none;margin-bottom:6px">' +
        '<div id="multiGlobalApi" style="color:#8fa3bf;font-size:10.5px;line-height:1.5;margin-bottom:4px"></div>' +
        '<div style="display:flex;gap:6px;flex-wrap:wrap;align-items:center;margin-bottom:5px">' +
          '<span style="color:#9fb0cc">剧场</span>' +
          '<select id="multiSessSel" title="选择要回到的剧场会话" style="max-width:150px;background:#232c40;color:#e6eefc;border:1px solid rgba(255,255,255,.16);border-radius:6px;padding:1px 4px;font:11px system-ui"></select>' +
          '<button id="multiSessNew" title="开一个全新的剧场会话">新建剧场</button><button id="multiSessRenameBtn" title="重命名当前剧场">重命名</button><button id="multiSessExport" title="导出当前剧场会话（JSON）">导出</button><button id="multiSessImport" title="导入剧场会话 JSON">导入…</button><button id="multiSessDel" title="删除当前剧场会话（连归档一起删）">删除</button>' +
        '</div>' +
        '<div style="color:#7fd4ff;font-size:10.5px;margin-bottom:2px">角色 A（主模型）</div>' +
        '<div style="display:flex;gap:4px;flex-wrap:wrap;margin-bottom:3px"><input id="multiNameA" placeholder="名字" style="width:110px"><button id="multiCardA" title="编辑人设卡：身份/性格/说话风格/开场白/自由 system prompt">编辑人设卡…</button></div>' +
        '<div style="display:flex;gap:4px;flex-wrap:wrap;margin-bottom:4px"><input id="multiApiA" placeholder="独立 API（可选；留空跟随全局，仅剧场生效）" style="flex:1;min-width:130px"><input id="multiApiAKey" type="password" placeholder="密钥" style="width:80px"><button id="multiApiAKeyClear" title="一键清除密钥" style="padding:0 7px">✕</button><input id="multiApiAModel" list="multiModelListA" placeholder="模型" style="width:90px"><datalist id="multiModelListA"></datalist><button id="multiFetchA" title="从该 API 获取可用模型列表">获取</button></div>' +
        '<div style="color:#7fd4ff;font-size:10.5px;margin-bottom:2px">角色 B（第二模型）</div>' +
        '<div style="display:flex;gap:4px;flex-wrap:wrap;margin-bottom:3px"><input id="multiNameB" placeholder="名字" style="width:110px"><button id="multiCardB" title="编辑第二模型的人设卡">编辑人设卡…</button></div>' +
        '<div style="display:flex;gap:4px;flex-wrap:wrap;margin-bottom:4px"><input id="multiApiB" placeholder="独立 API（可选；留空跟随全局，仅剧场生效）" style="flex:1;min-width:130px"><input id="multiApiBKey" type="password" placeholder="密钥" style="width:80px"><button id="multiApiBKeyClear" title="一键清除密钥" style="padding:0 7px">✕</button><input id="multiApiBModel" list="multiModelListB" placeholder="模型" style="width:90px"><datalist id="multiModelListB"></datalist><button id="multiFetchB" title="从该 API 获取可用模型列表">获取</button></div>' +
        '<div style="color:#7fd4ff;font-size:10.5px;margin-bottom:2px">世界设定 / 故事背景（会拼进每个角色的人设，类似世界书）</div>' +
        '<textarea id="multiWorld" rows="2" placeholder="例：这是一个海边小镇，每天傍晚有汽笛声；两个人和你一起住在一间旧书店的二楼。" style="width:100%;box-sizing:border-box;margin-bottom:4px;background:rgba(255,255,255,.06);color:#e6eefc;border:1px solid rgba(110,170,255,.28);border-radius:6px;padding:4px 6px;font:11.5px system-ui"></textarea>' +
        '<label style="display:flex;align-items:center;gap:6px;font-size:11px;color:#9fb0cc;margin-bottom:4px" title="开启：提示词里附上可用动作词表，AI 回复里的〔脸红〕〔挥手〕等会被执行（表情/动作随剧情变化）；关闭：不带词表、也不执行，省一点 token"><input id="multiExprCtrl" type="checkbox"> 让 AI 用〔动作〕按剧情控制表情（更生动；每次多耗一点 token）</label>' +
        '<label style="display:flex;align-items:center;gap:6px;font-size:11px;color:#9fb0cc;margin-bottom:4px" title="开启：回复里提到对方名字、或自动接话链时，双方会按站位互相对视（只动头/眼珠/身体朝向，不额外调 API、不加提示词）；关闭：不会触发对视，动作/表情和场景背景不受影响。默认开"><input id="multiGazeCtrl" type="checkbox"> 让角色互相对视（语境视线：提到对方/自动接话时）</label>' +
        '<div style="display:flex;gap:6px;flex-wrap:wrap"><button id="multiApiSave">保存设置</button><button id="multiReload" title="重新加载整个界面（等同重启桌宠，设置不会丢）">刷新页面</button></div>' +
      '</div>' +
      '<div style="display:flex;gap:6px;flex-wrap:wrap;align-items:center">' +
        '<span style="color:#9fb0cc">字体</span>' +
        '<select id="storyFontSel" style="max-width:120px;background:#232c40;color:#e6eefc;border:1px solid rgba(255,255,255,.16);border-radius:6px;padding:1px 4px;font:11px system-ui">' +
          STORY_FONTS.map((f) => '<option value="' + f.id + '"' + (storyFont.family === f.id ? ' selected' : '') + '>' + f.name + '</option>').join('') +
        '</select>' +
        '<span style="color:#9fb0cc">字号</span><input id="storyFontSize" type="number" min="11" max="24" step="0.5" value="' + storyFont.size + '" style="width:52px">' +
        '<span style="color:#9fb0cc">行距</span><input id="storyFontLine" type="number" min="1.2" max="2.6" step="0.05" value="' + storyFont.line + '" style="width:52px">' +
      '</div>' +
    '</div>' +
    '<div id="storyWorkbench" style="display:none;position:fixed;inset:0;z-index:12;background:rgba(8,11,18,.975);flex-direction:column;padding:10px 14px;user-select:text">' +
      '<div class="wb-hd" id="storyWbHd" title="按住标题栏空白处拖动整个桌宠窗口（同剧情标题栏；按钮/输入框上不会触发）">' +
        '<span class="wb-win-grip" title="按住拖动整个桌宠窗口">✥</span>' +
        '<div class="wb-title">剧情工作台</div>' +
        '<div id="storyWbInfo" class="wb-info"></div>' +
        '<div class="wb-btns">' +
          '<button id="storyWbSave" title="保存为自定义章节（不关闭工作台）">保存</button>' +
          '<button id="storyWbPlay" title="保存为自定义章节并从第一段开始试玩">保存并试玩</button>' +
          '<button id="storyWbClose" title="关闭工作台">✕</button>' +
        '</div>' +
      '</div>' +
      '<div id="storyWbTools" class="wb-tools">' +
        '<button id="storyWbUndo" title="撤销（Ctrl+Z；输入框内用输入框自己的撤销）">↶ 撤销</button>' +
        '<button id="storyWbRedo" title="重做（Ctrl+Y 或 Ctrl+Shift+Z）">↷ 重做</button>' +
        '<span class="wb-sep"></span>' +
        '<button id="storyWbNew" title="新建空白章节">新建</button>' +
        '<button id="storyWbTpl" title="从内置模板新建">模板…</button>' +
        '<button id="storyWbChapters" title="章节管理：切换 / 删除 / 新建">章节…</button>' +
        '<button id="storyWbReload" title="重新载入当前章节">重新载入</button>' +
        '<span class="wb-sep"></span>' +
        '<button id="storyWbPaste" title="粘贴 AI 返回的 JSON 或 .md 剧本，解析进工作台">粘贴导入…</button>' +
        '<button id="storyWbSource" title="查看/编辑当前草稿原文（剧本或 JSON）并复制">原文…</button>' +
        '<button id="storyWbImgLib" title="打开剧情图片库：导入/改名/删除场景图（关掉图片库后，段落卡的「场景图」下拉即可选新图片）">图片库…</button>' +
        '<button id="storyWbExportMd" title="导出当前草稿为 .md 剧本">导出md</button>' +
        '<button id="storyWbExportJson" title="导出当前草稿为 .json">导出json</button>' +
      '</div>' +
      '<div id="storyWbStatus" class="wb-status"></div>' +
      '<div id="storyWbBody" class="wb-body"></div>' +
      '<div id="storyWbTextModal" class="wb-modal">' +
        '<div class="wb-modal-hd">' +
          '<span id="storyWbTextTitle" class="wb-modal-title">粘贴导入</span>' +
          '<span class="wb-btns">' +
            '<select id="storyWbTextFmt" title="「当前草稿」按钮生成的格式"><option value="md">剧本 .md</option><option value="json">.json</option></select>' +
            '<button id="storyWbTextQuote" title="给文本框里选中的文字包成台词「」；没选中就插入「」并把光标放中间">「」</button>' +
            '<button id="storyWbTextCopy" title="复制文本框内容到剪贴板">复制</button>' +
            '<button id="storyWbTextLoad" title="解析文本框并载入工作台（替换当前草稿，先校验）">解析并载入</button>' +
            '<button id="storyWbTextRefresh" title="把文本框填成当前草稿（按左边格式）">当前草稿</button>' +
            '<button id="storyWbTextClose" title="关闭">✕</button>' +
          '</span>' +
        '</div>' +
        '<div id="storyWbTextMsg" class="wb-modal-msg"></div>' +
        '<textarea id="storyWbTextArea" class="wb-modal-text" spellcheck="false" placeholder="把 AI 返回的 JSON 或 .md 剧本粘贴到这里，再点「解析并载入」；也可以点「当前草稿」生成，改完再载入。"></textarea>' +
      '</div>' +
      '<div id="storyWbTplModal" class="wb-modal">' +
        '<div class="wb-modal-hd">' +
          '<span class="wb-modal-title">从模板新建</span>' +
          '<span class="wb-btns"><button id="storyWbTplClose" title="关闭">✕</button></span>' +
        '</div>' +
        '<div id="storyWbTplMsg" class="wb-modal-msg">选一个模板作为起点（会替换当前草稿；有未保存改动会先确认）</div>' +
        '<div id="storyWbTplList" class="wb-modal-list"></div>' +
      '</div>' +
      '<div id="storyWbChModal" class="wb-modal">' +
        '<div class="wb-modal-hd">' +
          '<span class="wb-modal-title">章节管理</span>' +
          '<span class="wb-btns"><button id="storyWbChNew" title="新建空白章节">新建空白</button><button id="storyWbChClose" title="关闭">✕</button></span>' +
        '</div>' +
        '<div id="storyWbChMsg" class="wb-modal-msg">点「载入」编辑；自定义章节可删除；内置章节会以副本打开（不改内置）。改标题再保存 = 重命名/新建章节。</div>' +
        '<div id="storyWbChList" class="wb-modal-list"></div>' +
      '</div>' +
    '</div>' +
    '<div id="storyImgLib" style="display:none;position:fixed;left:50%;transform:translateX(-50%);width:min(540px,calc(100vw - 20px));top:40px;bottom:92px;z-index:15;overflow:hidden;' +
      'flex-direction:column;background:rgba(10,14,22,.985);border:1px solid rgba(127,212,255,.3);border-radius:12px;padding:8px 12px;user-select:text;box-shadow:0 12px 40px rgba(0,0,0,.6)">' +
      '<div style="display:flex;justify-content:space-between;align-items:center;gap:6px;margin-bottom:4px;flex:0 0 auto">' +
        '<span style="color:#7fd4ff;font-size:12px;letter-spacing:1px">剧情图片库</span>' +
        '<span style="display:flex;gap:6px;align-items:center">' +
          '<button id="storyImgLibImport" title="导入场景图片（可多选）">导入图片…</button>' +
          '<button id="storyImgLibClose" title="关闭">✕</button>' +
        '</span>' +
      '</div>' +
      '<div id="storyImgLibMsg" style="font-size:10.5px;color:#8fa3bf;margin-bottom:4px;flex:0 0 auto"></div>' +
      '<div id="storyImgLibList" style="flex:1 1 auto;min-height:0;overflow:auto;padding-right:4px"></div>' +
    '</div>' +
    '<div id="storyLog" style="display:none;position:absolute;left:8px;right:8px;top:36px;bottom:34px;z-index:6;overflow:hidden;' +
      'flex-direction:column;background:rgba(10,14,22,.97);border:1px solid rgba(127,212,255,.3);border-radius:10px;padding:8px 12px;user-select:text">' +
      '<div style="display:flex;justify-content:space-between;align-items:center;margin-bottom:4px;flex:0 0 auto">' +
        '<span style="color:#7fd4ff;font-size:12px;letter-spacing:1px">回顾</span>' +
        '<button id="storyLogClose" title="关闭回顾">✕</button>' +
      '</div>' +
      '<div id="storyLogList" style="flex:1 1 auto;min-height:0;overflow:auto;display:flex;flex-direction:column;gap:8px;padding-right:4px"></div>' +
    '</div>' +
    '<div id="storyText" style="min-height:54px;white-space:pre-wrap;margin-top:2px"></div>' +
    '<div id="storyChoices" style="display:flex;flex-direction:column;gap:6px;margin-top:7px"></div>' +
    '<div id="storyChat" style="display:none">' +
      '<div id="storyChatList" style="overflow-y:auto;display:flex;flex-direction:column;gap:6px;padding:2px 0"></div>' +
      '<div style="display:flex;gap:6px;margin-top:6px">' +
        '<input id="storyChatInput" placeholder="说点什么…（@名字 可点名，Enter 发送）" style="flex:1;background:rgba(255,255,255,.07);color:#e6eefc;border:1px solid rgba(127,212,255,.3);border-radius:8px;padding:6px 9px;font:12.5px system-ui">' +
        '<button id="storyChatSend">发送</button>' +
      '</div>' +
    '</div>' +
    '<div style="display:flex;justify-content:space-between;font-size:11px;color:#9fb0cc;margin-top:5px">' +
      '<span id="storyBond">羁绊 +0</span><span id="storyStep"></span></div>';
  const backdrop = document.createElement('div');
  backdrop.style.cssText = 'position:fixed;inset:0;z-index:-1;display:none;' +
    'background:radial-gradient(120% 90% at 50% 32%,rgba(26,34,52,.93),rgba(6,8,14,.975));';
  backdrop.id = 'storyBackdrop';
  const frame = document.createElement('div');
  frame.id = 'storyFrame';
  frame.style.cssText = 'position:fixed;inset:9px;z-index:7;display:none;pointer-events:none;' +
    'border:1px solid rgba(255,255,255,.16);border-radius:16px;box-shadow:inset 0 0 70px rgba(0,0,0,.65)';
  const file = document.createElement('input');
  file.type = 'file';
  file.accept = 'image/*';
  file.style.display = 'none';
  document.body.appendChild(file);
  const storyFile = document.createElement('input');
  storyFile.type = 'file';
  storyFile.accept = '.json,.txt,.md,application/json,text/plain,text/markdown';
  storyFile.style.display = 'none';
  document.body.appendChild(storyFile);
  const style = document.createElement('style');
  style.textContent = '#storyBox button{border:1px solid rgba(255,255,255,.16);background:#232c40;color:#e6eefc;' +
    'border-radius:8px;padding:2px 9px;font:12px system-ui;cursor:pointer}' +
    '#storyBox button:hover{background:#2c3854;border-color:#7fd4ff}' +
    '#storyChoices button{text-align:left;padding:7px 11px;font:13px/1.5 system-ui;border-radius:10px;background:#1b2130}' +
    '#storyChoices button:hover{background:#1f2a3d;border-color:#7fd4ff}' +
    // 线性推进时的小提示（不抢戏；点它或对话框任意处都能继续）
    '#storyChoices button.story-continue{align-self:flex-end;padding:2px 10px;font:11.5px system-ui;border-radius:8px;background:transparent;color:#9fd8ff;border-color:rgba(127,212,255,.35);opacity:.85}' +
    '#storyChoices button.story-continue:hover{background:rgba(127,212,255,.12);opacity:1}' +
    // 回顾（历史文本）
    '#storyLog .log-item{padding-bottom:7px;border-bottom:1px solid rgba(255,255,255,.07)}' +
    '#storyLog .log-item:last-child{border-bottom:none}' +
    '#storyLog .log-meta{font-size:10.5px;color:#7f95b3;margin-bottom:1px}' +
    '#storyLog .log-text{white-space:pre-wrap;font-size:13px;line-height:1.7;color:#dfe9f8}' +
    // 场景图（淡入淡出两层）+ 图片库列表
    '#storySceneBg{position:fixed;inset:0;z-index:-1;display:none;overflow:hidden;pointer-events:none}' +
    '#storySceneBg .sbg-layer{position:absolute;inset:0;background-size:cover;background-position:center;background-repeat:no-repeat;opacity:0;transition:opacity .32s ease}' +
    '#storySceneBg .sbg-layer.on{opacity:1}' +
    '#storyImgLib .lib-item{display:flex;gap:8px;align-items:center;padding:6px 0;border-bottom:1px solid rgba(255,255,255,.07)}' +
    '#storyImgLib .lib-item:last-child{border-bottom:none}' +
    '#storyImgLib .lib-thumb{width:84px;height:52px;object-fit:cover;border-radius:6px;background:#0c1220;border:1px solid rgba(255,255,255,.12);flex:0 0 auto}' +
    '#storyImgLib .lib-main{flex:1 1 auto;min-width:0;display:flex;flex-direction:column;gap:3px}' +
    '#storyImgLib .lib-row{display:flex;gap:6px;align-items:center;flex-wrap:wrap}' +
    '#storyImgLib .lib-name{flex:1 1 100px;min-width:80px;background:#182133;color:#e6eefc;' +
    'border:1px solid rgba(127,212,255,.28);border-radius:6px;padding:4px 7px;font:12px system-ui;outline:none}' +
    '#storyImgLib .lib-name:focus{border-color:#7fd4ff;box-shadow:0 0 0 2px rgba(127,212,255,.18);background:#1d2940}' +
    '#storyImgLib .lib-item button{flex:0 0 auto}' +
    '#storyImgLib .lib-meta{font-size:10.5px;color:#7f95b3}' +
    // 剧情工作台（卡片式编辑器）
    '#storyWorkbench .wb-hd{display:flex;flex-wrap:wrap;align-items:center;gap:8px;flex:0 0 auto;padding-bottom:6px;border-bottom:1px solid rgba(127,212,255,.2)}' +
    '#storyWorkbench .wb-hd button{cursor:pointer}' +
    '#storyWorkbench .wb-win-grip{font-size:14px;color:#7fd4ff;opacity:.85;margin-right:-2px;user-select:none}' +
    '#storyWorkbench .wb-tools{display:flex;flex-wrap:wrap;gap:5px;align-items:center;flex:0 0 auto;padding:6px 0 2px;border-bottom:1px dashed rgba(255,255,255,.08)}' +
    '#storyWorkbench .wb-sep{width:1px;height:16px;background:rgba(255,255,255,.12);margin:0 2px}' +
    '#storyWorkbench .wb-tools button:disabled{opacity:.4;cursor:default}' +
    '#storyWorkbench .wb-modal{position:absolute;left:12px;right:12px;top:44px;bottom:12px;z-index:6;display:none;flex-direction:column;background:#0d1320;border:1px solid rgba(127,212,255,.3);border-radius:12px;padding:8px 10px;box-shadow:0 12px 40px rgba(0,0,0,.6)}' +
    '#storyWorkbench .wb-modal-hd{display:flex;justify-content:space-between;align-items:center;gap:8px;flex:0 0 auto;padding-bottom:6px;border-bottom:1px solid rgba(127,212,255,.18);flex-wrap:wrap}' +
    '#storyWorkbench .wb-modal-hd .wb-btns{display:flex;gap:5px;flex-wrap:wrap;align-items:center}' +
    '#storyWorkbench .wb-modal-title{color:#7fd4ff;font-size:13px;letter-spacing:1px}' +
    '#storyWorkbench .wb-modal-msg{font-size:11px;color:#9fb3cf;padding:4px 0;flex:0 0 auto;min-height:16px}' +
    '#storyWorkbench .wb-modal-list{flex:1 1 auto;min-height:0;overflow:auto;padding-right:4px}' +
    '#storyWorkbench .wb-modal-text{flex:1 1 auto;min-height:0;width:100%;box-sizing:border-box;resize:none;font:12px/1.55 ui-monospace,Consolas,monospace;white-space:pre;overflow:auto}' +
    '#storyWorkbench .wb-tpl-item,#storyWorkbench .wb-ch-item{display:flex;gap:8px;align-items:center;flex-wrap:wrap;padding:7px 8px;margin:5px 0;background:rgba(255,255,255,.035);border:1px solid rgba(255,255,255,.08);border-radius:9px}' +
    '#storyWorkbench .wb-tpl-name,#storyWorkbench .wb-ch-name{font-size:12px;color:#e6eefc}' +
    '#storyWorkbench .wb-tpl-desc,#storyWorkbench .wb-ch-desc{font-size:10.5px;color:#7f95b3;flex:1 1 160px;line-height:1.5}' +
    '#storyWorkbench .wb-ch-item.cur{border-color:rgba(127,212,255,.45)}' +
    '#storyWorkbench .wb-title{color:#7fd4ff;font-size:14px;letter-spacing:1px;font-weight:600}' +
    '#storyWorkbench .wb-info{font-size:11px;color:#9fb3cf;flex:1 1 140px}' +
    '#storyWorkbench .wb-btns{display:flex;gap:5px;flex-wrap:wrap}' +
    '#storyWorkbench .wb-status{font-size:11px;padding:4px 0;flex:0 0 auto;min-height:18px;color:#8fd9a8}' +
    '#storyWorkbench .wb-body{flex:1 1 auto;min-height:0;overflow:auto;padding-right:6px}' +
    '#storyWorkbench .wb-card{background:rgba(255,255,255,.035);border:1px solid rgba(127,212,255,.16);border-radius:10px;padding:7px 9px;margin:7px 0}' +
    '#storyWorkbench .wb-card.wb-collapsed{padding-bottom:6px}' +
    '#storyWorkbench .wb-card.wb-collapsed .wb-hdrow{border-bottom:none;padding-bottom:0;margin-bottom:0}' +
    '#storyWorkbench .wb-collapsed-preview{font-size:10.5px;color:#8fa3bf;line-height:1.5;margin:5px 0 0;white-space:pre-wrap;word-break:break-word}' +
    '#storyWorkbench .wb-row{display:flex;gap:6px;align-items:center;flex-wrap:wrap;margin:4px 0}' +
    '#storyWorkbench .wb-hdrow{padding-bottom:4px;border-bottom:1px dashed rgba(255,255,255,.08)}' +
    '#storyWorkbench .wb-lab{font-size:11px;color:#8fa3bf;flex:0 0 auto}' +
    '#storyWorkbench .wb-dim{font-size:10.5px;color:#6f83a0}' +
    '#storyWorkbench .wb-tag{font-size:11px;color:#7fd4ff;background:rgba(127,212,255,.12);padding:1px 6px;border-radius:5px}' +
    '#storyWorkbench .wb-sp{flex:1 1 auto}' +
    '#storyWorkbench .wb-grow{flex:1 1 140px;min-width:110px}' +
    '#storyWorkbench .wb-num{width:58px}' +
    '#storyWorkbench .wb-sec{display:flex;align-items:center;gap:8px;margin:14px 0 4px;flex-wrap:wrap;padding:5px 9px;border-radius:8px;background:rgba(40,195,255,.14);border-left:3px solid #36d3ff}' +
    '#storyWorkbench .wb-sec-ending{background:rgba(255,145,35,.15);border-left-color:#ff9f32}' +
    '#storyWorkbench .wb-sec-t{font-size:13px;font-weight:600;color:#45d9ff;letter-spacing:.3px;line-height:1.5;flex:1 1 auto}' +
    '#storyWorkbench .wb-sec-ending .wb-sec-t{color:#ffad3d}' +
    '#storyWorkbench .wb-page{margin:5px 0;padding:4px 8px 6px;background:rgba(90,160,255,.055);border-left:3px solid rgba(127,212,255,.55);border-radius:0 8px 8px 0}' +
    '#storyWorkbench .wb-choices{margin-top:6px;padding:5px 8px 6px;background:rgba(255,176,84,.055);border-left:3px solid rgba(255,176,84,.65);border-radius:0 8px 8px 0}' +
    '#storyWorkbench .wb-choice{background:rgba(255,176,84,.05);border:1px solid rgba(255,176,84,.24);border-radius:8px;padding:4px 6px;margin:4px 0}' +
    '#storyWorkbench .wb-pill{display:inline-block;font-size:10.5px;line-height:1.5;padding:1px 7px;border-radius:999px;letter-spacing:.5px;flex:0 0 auto}' +
    '#storyWorkbench .wb-pill-page{background:rgba(127,212,255,.14);color:#8ee0ff;border:1px solid rgba(127,212,255,.32)}' +
    '#storyWorkbench .wb-pill-choice{background:rgba(255,176,84,.15);color:#ffc27a;border:1px solid rgba(255,176,84,.38)}' +
    '#storyWorkbench input[type=text],#storyWorkbench input[type=number],#storyWorkbench textarea,#storyWorkbench select{background:#232c40;color:#e6eefc;border:1px solid rgba(255,255,255,.16);border-radius:6px;padding:3px 6px;font:12px system-ui}' +
    '#storyWorkbench textarea{width:100%;box-sizing:border-box;resize:vertical;line-height:1.5}' +
    '#storyWorkbench button{font-size:11px;padding:2px 8px;border-radius:6px;background:#2a3550;color:#e6eefc;border:1px solid rgba(255,255,255,.16);cursor:pointer}' +
    '#storyWorkbench button:hover{background:#354466}' +
    '#storyWorkbench .wb-drag{display:inline-block;padding:1px 5px;margin-right:4px;border-radius:5px;background:rgba(127,212,255,.12);color:#7fd4ff;cursor:grab;touch-action:none;user-select:none;font-size:12px;line-height:1.4}' +
    '#storyWorkbench .wb-drag:active{cursor:grabbing}' +
    '#storyWorkbench .wb-drag.wb-dragging{opacity:.5}' +
    '#storyWorkbench .wb-drop{outline:1px dashed #7fd4ff;outline-offset:1px}' +
    // 回退/继续按键排（继续键旁边放回退）
    '#storyChoices .story-actions{display:flex;justify-content:flex-end;gap:6px;margin-top:1px}' +
    '#storyChoices button.story-back{padding:2px 10px;font:11.5px system-ui;border-radius:8px;background:transparent;color:#a9bdd8;border-color:rgba(255,255,255,.2);opacity:.9}' +
    '#storyChoices button.story-back:hover:not(:disabled){background:rgba(255,255,255,.07);border-color:rgba(127,212,255,.5);color:#dcebff;opacity:1}' +
    '#storyChoices button:disabled{opacity:.35;cursor:default}' +
    '#storyBox input,#storyBox select{font:11px system-ui}';
  document.head.appendChild(style);
  document.body.appendChild(backdrop);
  document.body.appendChild(frame);
  document.body.appendChild(box);
  // 场景图层（背景之上、模型画布之下；两层做淡入淡出）
  const sceneBg = document.createElement('div');
  sceneBg.id = 'storySceneBg';
  sceneBg.innerHTML = '<div class="sbg-layer"></div><div class="sbg-layer"></div>';
  document.body.appendChild(sceneBg);

  storyUi = {
    backdrop: backdrop, frame: frame, box: box, file: file, storyFile: storyFile,
    name: box.querySelector('#storyName'),
    text: box.querySelector('#storyText'),
    choices: box.querySelector('#storyChoices'),
    bond: box.querySelector('#storyBond'),
    step: box.querySelector('#storyStep'),
    settings: box.querySelector('#storySettings'),
    chapterSel: box.querySelector('#storyChapterSel'),
    log: box.querySelector('#storyLog'),
    logList: box.querySelector('#storyLogList'),
    imgLib: box.querySelector('#storyImgLib'),
    imgLibList: box.querySelector('#storyImgLibList'),
    imgLibMsg: box.querySelector('#storyImgLibMsg'),
    wb: box.querySelector('#storyWorkbench'),
    wbBody: box.querySelector('#storyWbBody'),
    wbStatus: box.querySelector('#storyWbStatus'),
    wbInfo: box.querySelector('#storyWbInfo'),
    wbTextModal: box.querySelector('#storyWbTextModal'),
    wbTextArea: box.querySelector('#storyWbTextArea'),
    wbTextMsg: box.querySelector('#storyWbTextMsg'),
    wbTplModal: box.querySelector('#storyWbTplModal'),
    wbTplList: box.querySelector('#storyWbTplList'),
    wbChModal: box.querySelector('#storyWbChModal'),
    wbChList: box.querySelector('#storyWbChList'),
    sceneBg: sceneBg,
    sceneLayers: [...sceneBg.querySelectorAll('.sbg-layer')],
    sceneIdx: -1,
    sceneUrl: '',
    sceneTimer: null,
    mode: 'story',   // 'story' 单人剧情 / 'multi' 多人剧场（决定设置面板显示哪一套）
  };
  try { storyApplyMode('story'); } catch { /* ignore */ }
  // 标题栏可拖动窗口（children[0] 是新增的高度把手，标题栏是第二个）
  try { enableWinDrag(box.children[1]); } catch { /* ignore */ }
  // 剧情框高度拖拽（顶部把手）+ 记忆高度
  const storyRz = box.querySelector('#storyResize');
  if (storyRz) {
    let rz = null;
    storyRz.addEventListener('pointerdown', (e) => {
      e.preventDefault();
      e.stopPropagation();
      rz = { y: e.clientY, h: box.getBoundingClientRect().height };
      try { storyRz.setPointerCapture(e.pointerId); } catch { /* ignore */ }
    });
    storyRz.addEventListener('pointermove', (e) => {
      if (!rz) return;
      const h = Math.max(150, Math.min(window.innerHeight - 24, rz.h + (rz.y - e.clientY)));
      box.style.height = Math.round(h) + 'px';
      box.style.overflow = 'auto';
      syncStoryChatHeight();   // 历史区高度跟着聊天框变（不再固定 40vh）
    });
    const endRz = () => {
      if (!rz) return;
      rz = null;
      try { KV.set('pet.story.boxH', String(Math.round(box.getBoundingClientRect().height))); } catch { /* ignore */ }
    };
    storyRz.addEventListener('pointerup', endRz);
    storyRz.addEventListener('pointercancel', endRz);
    try {
      const bh = Number(KV.get('pet.story.boxH'));
      if (bh > 0) { box.style.height = Math.round(bh) + 'px'; box.style.overflow = 'auto'; }
    } catch { /* ignore */ }
    syncStoryChatHeight();
  }

  const toggleSettings = () => {
    const el = storyUi.settings;
    if (!el) return;
    el.style.display = el.style.display === 'none' ? 'block' : 'none';
    if (el.style.display === 'block') { refreshChapterSel(); multiStoryRefreshUi(); }
  };
  box.querySelector('#storySettingsBtn').addEventListener('click', toggleSettings);
  // 回顾：查看之前看过的剧情文本（新窗口滚动，不影响进度）
  const logBtn = box.querySelector('#storyLogBtn');
  if (logBtn) logBtn.addEventListener('click', (e) => { e.stopPropagation(); storyLogToggle(); });
  const logClose = box.querySelector('#storyLogClose');
  if (logClose) logClose.addEventListener('click', (e) => { e.stopPropagation(); storyLogHide(); });
  // 图片库（场景图）：导入 / 改名 / 删除
  const libBtn = box.querySelector('#storyImgLibBtn');
  if (libBtn) libBtn.addEventListener('click', (e) => { e.stopPropagation(); storyImgLibShow(); });
  const libClose = box.querySelector('#storyImgLibClose');
  if (libClose) libClose.addEventListener('click', (e) => { e.stopPropagation(); storyImgLibHide(); });
  const libImport = box.querySelector('#storyImgLibImport');
  if (libImport) libImport.addEventListener('click', (e) => { e.stopPropagation(); storyImgLibImport(); });
  // 剧情工作台
  const wbBtn = box.querySelector('#storyWorkbenchBtn');
  if (wbBtn) wbBtn.addEventListener('click', (e) => { e.stopPropagation(); storyWbShow(); });
  const wbClose = box.querySelector('#storyWbClose');
  if (wbClose) wbClose.addEventListener('click', (e) => { e.stopPropagation(); storyWbHide(false); });
  const wbNew = box.querySelector('#storyWbNew');
  if (wbNew) wbNew.addEventListener('click', (e) => { e.stopPropagation(); storyWbNew(); });
  const wbReload = box.querySelector('#storyWbReload');
  if (wbReload) wbReload.addEventListener('click', (e) => { e.stopPropagation(); storyWbReload(); });
  const wbSave = box.querySelector('#storyWbSave');
  if (wbSave) wbSave.addEventListener('click', (e) => { e.stopPropagation(); storyWbSaveClick(false); });
  const wbPlay = box.querySelector('#storyWbPlay');
  if (wbPlay) wbPlay.addEventListener('click', (e) => { e.stopPropagation(); storyWbSaveClick(true); });
  const wbMd = box.querySelector('#storyWbExportMd');
  if (wbMd) wbMd.addEventListener('click', (e) => { e.stopPropagation(); storyWbExport('md'); });
  const wbJson = box.querySelector('#storyWbExportJson');
  if (wbJson) wbJson.addEventListener('click', (e) => { e.stopPropagation(); storyWbExport('json'); });
  // 二期：撤销/重做、模板、章节管理、粘贴导入、原文
  const wbUndo = box.querySelector('#storyWbUndo');
  if (wbUndo) wbUndo.addEventListener('click', (e) => { e.stopPropagation(); storyWbUndo(); });
  const wbRedo = box.querySelector('#storyWbRedo');
  if (wbRedo) wbRedo.addEventListener('click', (e) => { e.stopPropagation(); storyWbRedo(); });
  const wbTpl = box.querySelector('#storyWbTpl');
  if (wbTpl) wbTpl.addEventListener('click', (e) => { e.stopPropagation(); storyWbTplOpen(); });
  const wbTplClose = box.querySelector('#storyWbTplClose');
  if (wbTplClose) wbTplClose.addEventListener('click', (e) => { e.stopPropagation(); storyWbTplClose(); });
  const wbChapters = box.querySelector('#storyWbChapters');
  if (wbChapters) wbChapters.addEventListener('click', (e) => { e.stopPropagation(); storyWbChaptersOpen(); });
  const wbChClose = box.querySelector('#storyWbChClose');
  if (wbChClose) wbChClose.addEventListener('click', (e) => { e.stopPropagation(); storyWbChaptersClose(); });
  const wbChNew = box.querySelector('#storyWbChNew');
  if (wbChNew) wbChNew.addEventListener('click', (e) => { e.stopPropagation(); storyWbChaptersClose(); storyWbNew(); });
  const wbPaste = box.querySelector('#storyWbPaste');
  if (wbPaste) wbPaste.addEventListener('click', (e) => { e.stopPropagation(); storyWbTextOpen('paste'); });
  const wbSource = box.querySelector('#storyWbSource');
  if (wbSource) wbSource.addEventListener('click', (e) => { e.stopPropagation(); storyWbTextOpen('source'); });
  const wbImgLib = box.querySelector('#storyWbImgLib');
  if (wbImgLib) wbImgLib.addEventListener('click', (e) => { e.stopPropagation(); storyImgLibShow(); });
  const wbTextClose = box.querySelector('#storyWbTextClose');
  if (wbTextClose) wbTextClose.addEventListener('click', (e) => { e.stopPropagation(); storyWbTextClose(); });
  const wbTextCopy = box.querySelector('#storyWbTextCopy');
  if (wbTextCopy) wbTextCopy.addEventListener('click', (e) => { e.stopPropagation(); storyWbTextCopy(); });
  const wbTextLoad = box.querySelector('#storyWbTextLoad');
  if (wbTextLoad) wbTextLoad.addEventListener('click', (e) => { e.stopPropagation(); storyWbTextLoad(); });
  const wbTextRefresh = box.querySelector('#storyWbTextRefresh');
  if (wbTextRefresh) wbTextRefresh.addEventListener('click', (e) => { e.stopPropagation(); storyWbTextFillFromDraft(); });
  const wbTextQuote = box.querySelector('#storyWbTextQuote');
  if (wbTextQuote) wbTextQuote.addEventListener('click', (e) => { e.stopPropagation(); wbApplyQuote(storyUi.wbTextArea, null, null); });
  const wbTextFmt = box.querySelector('#storyWbTextFmt');
  if (wbTextFmt) wbTextFmt.addEventListener('change', () => { if (storyUi.wbTextModal.dataset.mode === 'source') storyWbTextFillFromDraft(); });
  // 按住工作台标题栏空白处 = 拖动整个桌宠窗口（同剧情标题栏；按钮/输入框上不触发）
  try { enableWinDrag(box.querySelector('#storyWbHd')); } catch { /* ignore */ }
  // 工作台快捷键：Ctrl+Z 撤销 / Ctrl+Y 或 Ctrl+Shift+Z 重做（输入框/弹层里不抢，交给原生）
  document.addEventListener('keydown', (e) => {
    if (!storyWb || !storyUi || !storyUi.wb || storyUi.wb.style.display === 'none') return;
    const ae = document.activeElement;
    if (ae && ae.closest && ae.closest('input,textarea,select,#storyWbTextModal,#storyWbTplModal,#storyWbChModal')) return;
    if (!(e.ctrlKey || e.metaKey)) return;
    const k = String(e.key || '').toLowerCase();
    if (k === 'z') {
      e.preventDefault();
      if (e.shiftKey) storyWbRedo(); else storyWbUndo();
    } else if (k === 'y') {
      e.preventDefault();
      storyWbRedo();
    }
  });

  box.querySelectorAll('button[data-spos]').forEach((b) => {
    b.addEventListener('click', () => {
      if (!story) return;
      if (storyUi && storyUi.mode === 'multi') {
        // 多人剧场：位置按钮移动当前选中的角色（A/B）
        multiSetPos(multiSel, Number(b.dataset.spos));
        return;
      }
      story.pos = Number(b.dataset.spos);
      storySave();
      layout();
    });
  });
  box.querySelector('#storyExit').addEventListener('click', () => exitStoryMode());

  // 多人剧场：选中角色 / 回复方式 / 角色设置 / 聊天输入（开关由「多人剧场」入口控制，不再是面板里的一个下拉）
  const multiSelSel = box.querySelector('#multiSelSel');
  if (multiSelSel) {
    multiSelSel.value = multiSel;
    multiSelSel.addEventListener('change', () => { multiSel = multiSelSel.value === 'B' ? 'B' : 'A'; });
  }
  const multiExprCtrl = box.querySelector('#multiExprCtrl');
  if (multiExprCtrl) {
    multiExprCtrl.checked = multiExprOn;
    multiExprCtrl.addEventListener('change', () => {
      multiExprOn = !!multiExprCtrl.checked;
      try { KV.set('desk-pet:multi.expr', multiExprOn ? '1' : '0'); } catch { /* ignore */ }
    });
  }
  const multiGazeCtrl = box.querySelector('#multiGazeCtrl');
  if (multiGazeCtrl) {
    multiGazeCtrl.checked = multiGazeOn;
    multiGazeCtrl.addEventListener('change', () => {
      multiGazeOn = !!multiGazeCtrl.checked;
      try { KV.set('desk-pet:multi.gaze', multiGazeOn ? '1' : '0'); } catch { /* ignore */ }
      if (!multiGazeOn) {
        // 关闭语境视线：立刻取消当前对视并回正（动作/表情、场景背景开关互不影响）
        try { multiLook = null; gazeTarget.x = 0; gazeTarget.y = 0; } catch { /* ignore */ }
      }
    });
  }
  const multiBgCtrl = box.querySelector('#multiBgCtrl');
  if (multiBgCtrl) {
    multiBgCtrl.checked = !!multiBgOn;
    multiBgCtrl.addEventListener('change', () => {
      multiBgOn = !!multiBgCtrl.checked;
      try { KV.set('desk-pet:multi.bgai', multiBgOn ? '1' : '0'); } catch { /* ignore */ }
      multiBgRefreshUi();
      try { if (multiBgOn) loadStoryImgLib(true).then(() => multiBgRefreshUi()).catch(() => { /* ignore */ }); } catch { /* ignore */ }
    });
  }
  const multiImgLibBtn = box.querySelector('#multiImgLibBtn');
  if (multiImgLibBtn) multiImgLibBtn.addEventListener('click', () => { try { storyImgLibShow(); } catch { /* ignore */ } });
  const multiModeSel = box.querySelector('#multiStoryMode');
  if (multiModeSel) {
    multiModeSel.value = multiStory.mode;
    multiModeSel.addEventListener('change', () => {
      multiStory.mode = multiModeSel.value;
      try { KV.set('desk-pet:multi.mode', multiStory.mode); } catch { /* ignore */ }
    });
  }
  const multiApiSaveBtn = box.querySelector('#multiApiSave');
  if (multiApiSaveBtn) multiApiSaveBtn.addEventListener('click', () => multiApiSave());
  const multiKeyClearA = box.querySelector('#multiApiAKeyClear');
  if (multiKeyClearA) multiKeyClearA.addEventListener('click', () => {
    const k = box.querySelector('#multiApiAKey');
    if (k) k.value = '';
    multiApiSave();
    if (storyUi && storyUi.step) { storyUi.step.textContent = 'A 密钥已清除'; setTimeout(() => { try { if (storyUi && !multiStory.busy) storyUi.step.textContent = ''; } catch { /* ignore */ } }, 2000); }
  });
  const multiKeyClearB = box.querySelector('#multiApiBKeyClear');
  if (multiKeyClearB) multiKeyClearB.addEventListener('click', () => {
    const k = box.querySelector('#multiApiBKey');
    if (k) k.value = '';
    multiApiSave();
    if (storyUi && storyUi.step) { storyUi.step.textContent = 'B 密钥已清除'; setTimeout(() => { try { if (storyUi && !multiStory.busy) storyUi.step.textContent = ''; } catch { /* ignore */ } }, 2000); }
  });
  const multiReloadBtn = box.querySelector('#multiReload');
  if (multiReloadBtn) multiReloadBtn.addEventListener('click', () => { try { location.reload(); } catch { /* ignore */ } });
  const cardA = box.querySelector('#multiCardA');
  if (cardA) cardA.addEventListener('click', () => openPersonaCard('A'));
  const cardB = box.querySelector('#multiCardB');
  if (cardB) cardB.addEventListener('click', () => openPersonaCard('B'));
  const fetchA = box.querySelector('#multiFetchA');
  if (fetchA) fetchA.addEventListener('click', () => fetchMultiModels('A'));
  const fetchB = box.querySelector('#multiFetchB');
  if (fetchB) fetchB.addEventListener('click', () => fetchMultiModels('B'));
  const worldEl = box.querySelector('#multiWorld');
  if (worldEl) worldEl.addEventListener('change', () => multiWorldSave(worldEl.value));
  // 剧场会话：选择 / 新建 / 导出 / 导入 / 删除
  const multiHint = (t, ms) => {
    try {
      if (storyUi && storyUi.step) {
        storyUi.step.textContent = t;
        if (ms) setTimeout(() => { try { if (storyUi && !multiStory.busy) storyUi.step.textContent = ''; } catch { /* ignore */ } }, ms);
      }
    } catch { /* ignore */ }
  };
  const multiSessSel = box.querySelector('#multiSessSel');
  if (multiSessSel) multiSessSel.addEventListener('change', () => {
    if (multiStory.busy) { multiStoryRefreshUi(); multiHint('等这条回复完再切换剧场', 2000); return; }
    if (multiSwitchSession(multiSessSel.value)) multiHint('已切换剧场', 1600);
    multiStoryRefreshUi();
  });
  const multiSessNew = box.querySelector('#multiSessNew');
  if (multiSessNew) multiSessNew.addEventListener('click', () => {
    if (multiStory.busy) { multiHint('等这条回复完再新建剧场', 2000); return; }
    multiNewSession();
    multiStoryRefreshUi();
    multiHint('已新建剧场', 1600);
  });
  const multiSessExport = box.querySelector('#multiSessExport');
  if (multiSessExport) multiSessExport.addEventListener('click', () => {
    const r = multiExportSession();
    multiHint(r.ok ? ('已导出剧场（' + r.count + ' 条）') : ('导出失败：' + r.error), 3000);
  });
  // 重命名：点「重命名」→ 下拉框位置换成输入框（Enter 保存 / Esc 取消 / 失焦保存）
  const multiSessRenameBtn = box.querySelector('#multiSessRenameBtn');
  if (multiSessRenameBtn) multiSessRenameBtn.addEventListener('click', () => {
    if (multiStory.busy) { multiHint('等这条回复完再重命名', 2000); return; }
    const cur = multiCurSess();
    if (!cur) return;
    const selEl = box.querySelector('#multiSessSel');
    if (!selEl) return;
    let inp = box.querySelector('#multiSessRenameInp');
    if (!inp) {
      inp = document.createElement('input');
      inp.id = 'multiSessRenameInp';
      inp.maxLength = 30;
      inp.placeholder = '剧场名（Enter 保存 / Esc 取消）';
      inp.style.cssText = 'display:none;max-width:160px;background:#232c40;color:#e6eefc;border:1px solid rgba(127,212,255,.5);border-radius:6px;padding:1px 6px;font:11px system-ui;outline:none';
      selEl.parentNode.insertBefore(inp, selEl);
    }
    inp.value = cur.title || '新剧场';
    selEl.style.display = 'none';
    inp.style.display = '';
    let done = false;
    const finish = (ok) => {
      if (done) return;
      done = true;
      if (ok && multiRenameSession(multiSessId, inp.value)) multiHint('已改名为：' + (multiCurSess() ? multiCurSess().title : inp.value), 1600);
      inp.style.display = 'none';
      selEl.style.display = '';
      multiStoryRefreshUi();
    };
    inp.onkeydown = (ev) => {
      if (ev.key === 'Enter') { ev.preventDefault(); finish(true); }
      else if (ev.key === 'Escape') { ev.preventDefault(); finish(false); }
    };
    inp.onblur = () => finish(true);
    inp.focus();
    inp.select();
  });
  const multiSessDel = box.querySelector('#multiSessDel');
  if (multiSessDel) multiSessDel.addEventListener('click', () => {
    if (multiStory.busy) { multiHint('等这条回复完再操作', 2000); return; }
    const s = multiCurSess();
    try { if (!window.confirm('删除剧场「' + ((s && s.title) || '新剧场') + '」？记录与归档会一起删掉。')) return; } catch { /* ignore */ }
    multiDeleteSession(multiSessId);
    multiStoryRefreshUi();
    multiHint('已删除剧场', 1600);
  });
  const multiSessImport = box.querySelector('#multiSessImport');
  if (multiSessImport) multiSessImport.addEventListener('click', () => {
    if (multiStory.busy) { multiHint('等这条回复完再操作', 2000); return; }
    try {
      const inp = document.createElement('input');
      inp.type = 'file';
      inp.accept = '.json,application/json';
      inp.addEventListener('change', () => {
        const f = inp.files && inp.files[0];
        if (!f) return;
        const reader = new FileReader();
        reader.onload = () => {
          const r = multiImportData(String(reader.result || ''));
          if (r.ok) { multiStoryRefreshUi(); multiHint('已导入剧场：' + r.title + '（' + r.count + ' 条）', 3000); }
          else multiHint('导入失败：' + r.error, 4000);
        };
        reader.readAsText(f);
      });
      inp.click();
    } catch { multiHint('导入失败', 2000); }
  });
  const pick2 = box.querySelector('#multiPickModel2');
  if (pick2) pick2.addEventListener('click', async () => {
    try {
      if (window.petApi && window.petApi.pickModelDir2) {
        const r = await window.petApi.pickModelDir2();
        if (r && r.ok) {
          // 就地切换：渲染器先加载候选，成功提交后再替换旧第二模型（不刷新桌宠）
          const ok = await switchSecondModel(r.token || '');
          if (storyUi && storyUi.step) {
            storyUi.step.textContent = ok ? '第二模型已切换' : '第二模型加载失败';
            setTimeout(() => { try { if (storyUi && !multiStory.busy) storyUi.step.textContent = ''; } catch { /* ignore */ } }, 2000);
          }
        } else if (r && r.error) {
          console.warn('[multi] 选择第二模型失败：', r.error);
        }
      } else {
        console.warn('[multi] 浏览器调试：第二模型用 PET_MODEL_DIR2 环境变量指定');
      }
    } catch { /* ignore */ }
  });
  const chatSendBtn = box.querySelector('#storyChatSend');
  const chatInput = box.querySelector('#storyChatInput');
  if (chatSendBtn) chatSendBtn.addEventListener('click', () => {
    if (!chatInput || multiStory.busy) return;   // 生成中不发送、也不清空输入框（防止消息静默丢失）
    const v = chatInput.value;
    if (!String(v || '').trim()) return;
    chatInput.value = '';
    multiSend(v);
  });
  if (chatInput) chatInput.addEventListener('keydown', (e) => {
    if (e.key === 'Enter' && !e.shiftKey) {
      e.preventDefault();
      if (multiStory.busy) return;               // 生成中按 Enter 保留文字
      const v = chatInput.value;
      if (!String(v || '').trim()) return;
      chatInput.value = '';
      multiSend(v);
    }
  });

  // 背景（剧情/剧场两块面板各有一份按钮，共用逻辑）
  box.querySelectorAll('.storyBgBtn').forEach((b) => b.addEventListener('click', () => { if (storyUi) storyUi.file.click(); }));
  box.querySelectorAll('.storyBgClear').forEach((b) => b.addEventListener('click', () => {
    storyBg = null;
    try { KV.del('pet.story.bg'); } catch { /* ignore */ }
    applyStoryBg();
    try { if (storyUi && storyUi.mode === 'multi') multiSetSceneBg(''); } catch { /* ignore */ }
  }));
  file.addEventListener('change', () => {
    const f = file.files && file.files[0];
    if (!f) return;
    const reader = new FileReader();
    reader.onload = () => {
      const img = new Image();
      img.onload = () => {
        const maxW = 1280;
        const k = Math.min(1, maxW / img.width);
        const cw = Math.max(1, Math.round(img.width * k));
        const ch = Math.max(1, Math.round(img.height * k));
        const cv = document.createElement('canvas');
        cv.width = cw; cv.height = ch;
        cv.getContext('2d').drawImage(img, 0, 0, cw, ch);
        try {
          storyBg = cv.toDataURL('image/jpeg', 0.82);
          KV.set('pet.story.bg', storyBg);
        } catch (err) {
          storyBg = String(reader.result || '');
          try { KV.set('pet.story.bg', storyBg); } catch { /* ignore */ }
        }
        applyStoryBg();
        try { if (storyUi && storyUi.mode === 'multi') multiSetSceneBg(''); } catch { /* ignore */ }
      };
      img.src = String(reader.result || '');
    };
    reader.readAsDataURL(f);
    file.value = '';
  });

  // 章节
  const sel = box.querySelector('#storyChapterSel');
  sel.addEventListener('change', () => storySwitchChapter(sel.value));
  box.querySelector('#storyImportBtn').addEventListener('click', () => { if (storyUi) storyUi.storyFile.click(); });
  storyFile.addEventListener('change', () => {
    const f = storyFile.files && storyFile.files[0];
    if (!f) return;
    const srcName = f.name;
    const reader = new FileReader();
    reader.onload = () => {
      const r = storyImport(reader.result, srcName.replace(/\.(json|txt|md)$/i, ''));
      if (storyUi) storyUi.step.textContent = r.ok ? ('已导入：' + r.name + '（源文件：' + srcName + '，未改动）') : ('导入失败：' + r.error);
      refreshChapterSel();
    };
    reader.readAsText(f);
    storyFile.value = '';
  });
  box.querySelector('#storyDeleteBtn').addEventListener('click', () => storyDeleteCustom());
  box.querySelector('#storyAiBtn').addEventListener('click', () => {
    const prompt = storyAiPrompt();
    const done = () => { if (storyUi) storyUi.step.textContent = '已复制 AI 提示词'; };
    const fail = () => { if (storyUi) storyUi.step.textContent = '复制失败'; };
    try {
      if (navigator.clipboard && navigator.clipboard.writeText) {
        navigator.clipboard.writeText(prompt).then(done, () => {
          try {
            const ta = document.createElement('textarea');
            ta.value = prompt; ta.style.cssText = 'position:fixed;left:-9999px';
            document.body.appendChild(ta); ta.select();
            const ok = document.execCommand('copy'); ta.remove();
            ok ? done() : fail();
          } catch (e) { fail(); }
        });
      } else { fail(); }
    } catch (e) { fail(); }
  });
  box.querySelector('#storyExportBtn').addEventListener('click', () => storyExport());
  box.querySelector('#storyTemplateBtn').addEventListener('click', () => storyExportTemplate());
  const exFmtSel = box.querySelector('#storyExportFmt');
  if (exFmtSel) exFmtSel.addEventListener('change', () => {
    try { KV.set('pet.story.exportFmt', exFmtSel.value === 'json' ? 'json' : 'md'); } catch { /* ignore */ }
  });

  // 字体
  box.querySelector('#storyFontSel').addEventListener('change', (e) => {
    storyFont.family = e.target.value; applyStoryFont(); try { UIStore.saveSoon(); } catch { /* ignore */ }
  });
  box.querySelector('#storyFontSize').addEventListener('change', (e) => {
    const v = Number(e.target.value);
    storyFont.size = isFinite(v) ? Math.max(11, Math.min(24, v)) : 13.5;
    e.target.value = storyFont.size; applyStoryFont(); try { UIStore.saveSoon(); } catch { /* ignore */ }
  });
  box.querySelector('#storyFontLine').addEventListener('change', (e) => {
    const v = Number(e.target.value);
    storyFont.line = isFinite(v) ? Math.max(1.2, Math.min(2.6, v)) : 1.75;
    e.target.value = storyFont.line; applyStoryFont(); try { UIStore.saveSoon(); } catch { /* ignore */ }
  });

  // 剧情推进：点对话框/文字任意处继续（打字中先补完打字；有选项时只等玩家选项；多人剧场不生效）
  const onStoryAdvanceClick = (e) => {
    if (!story || !storyUi || multiStory.on || storyUi.mode !== 'story') return;
    try {
      const t = e.target;
      if (t && t.closest && t.closest('button,select,input,textarea,label,#storySettings,#storyResize,#storyChat,#storyTitleBar,#storyLog,#storyImgLib,#storyWorkbench')) return;
    } catch { /* ignore */ }
    if (!story.shown) { storyFinishTyping(); return; }
    storyAdvance();
  };
  storyUi.box.addEventListener('click', onStoryAdvanceClick);
  loadStoryImgLib(true).catch(() => { /* ignore */ });
  refreshChapterSel();
  return storyUi;
}

function applyStoryBg() {
  const ui = storyUi;
  if (!ui) return;
  if (storyBg) {
    ui.backdrop.style.backgroundImage = 'linear-gradient(rgba(6,8,14,.52), rgba(4,6,11,.78)), url("' + storyBg + '")';
    ui.backdrop.style.backgroundSize = 'cover';
    ui.backdrop.style.backgroundPosition = 'center';
  } else {
    ui.backdrop.style.backgroundImage = '';
    ui.backdrop.style.background = 'radial-gradient(120% 90% at 50% 32%,rgba(26,34,52,.93),rgba(6,8,14,.975))';
  }
}

function loadStoryBg() {
  try { storyBg = KV.get('pet.story.bg') || null; } catch { storyBg = null; }
}

// ---------------- 剧情图片库（场景图） ----------------
function storyImgDevList() {
  try {
    const j = JSON.parse(localStorage.getItem('desk-pet:storyimg-dev') || '[]');
    return Array.isArray(j) ? j.filter((x) => x && x.id && x.name) : [];
  } catch { return []; }
}
function storyImgDevSave(items) {
  try { localStorage.setItem('desk-pet:storyimg-dev', JSON.stringify(items)); return true; } catch { return false; }
}
async function storyImgListApi() {
  if (window.petApi && typeof window.petApi.storyImgList === 'function') {
    const r = await window.petApi.storyImgList();
    if (r && r.ok) return { ok: true, items: Array.isArray(r.items) ? r.items : [] };
    return { ok: false, error: (r && r.error) || '读取失败', items: [] };
  }
  return { ok: true, items: storyImgDevList() };
}
async function loadStoryImgLib(force) {
  if (storyImgLoaded && !force) return storyImgItems;
  try {
    const r = await storyImgListApi();
    if (r.ok) { storyImgItems = r.items; storyImgLoaded = true; }
  } catch { /* ignore */ }
  // 归一化剧场场景名：改名/删除/换了模型对后旧名不在图片库 → 清回默认背景（其它模型对的会话在下次加载时同样兜底）
  try {
    if (typeof multiSessions !== 'undefined' && Array.isArray(multiSessions)) {
      let dirty = false;
      for (const s of multiSessions) {
        if (s && typeof s.sceneBg === 'string' && s.sceneBg && !storyImgFind(s.sceneBg)) { s.sceneBg = ''; dirty = true; }
      }
      if (dirty) multiSessionsSave();
      const cur = multiCurSess();
      if (typeof multiStory !== 'undefined' && multiStory) {
        multiStory.sceneBg = (cur && typeof cur.sceneBg === 'string') ? cur.sceneBg : '';
      }
    }
  } catch { /* ignore */ }
  if (story && storyUi) {
    try {
      if (typeof multiStory !== 'undefined' && multiStory && multiStory.on) storySetBg(multiStory.sceneBg || '');
      else storySetBg(story.bg || '');
    } catch { /* ignore */ }
  }
  return storyImgItems;
}
function storyImgFind(name) {
  const n = String(name == null ? '' : name).trim();
  if (!n) return null;
  try { return (storyImgItems || []).find((it) => it && it.name === n) || null; } catch { return null; }
}
function storyChapterUsesBg(ch, name) {
  if (!ch || !ch.nodes) return false;
  try { return Object.keys(ch.nodes).some((id) => ch.nodes[id] && ch.nodes[id].bg === name); } catch { return false; }
}
/** 哪些章节引用了这个图片名（内置 + 自定义） */
function storyImgUsage(name) {
  const out = [];
  try {
    const chs = window.STORY_CHAPTERS || {};
    for (const id of Object.keys(chs)) if (storyChapterUsesBg(chs[id], name)) out.push(id);
    const custom = storyCustomAll();
    for (const k of Object.keys(custom)) if (storyChapterUsesBg(custom[k], name)) out.push('custom:' + k);
  } catch { /* ignore */ }
  return out;
}
/** 图片改名后同步自定义章节里的 bg 引用；当前剧情里正保持的也换掉 */
function storyRenameBgRefs(oldName, newName) {
  try {
    const all = storyCustomAll(); let changed = 0;
    for (const k of Object.keys(all)) {
      const ch = all[k]; if (!ch || !ch.nodes) continue;
      for (const id of Object.keys(ch.nodes)) {
        if (ch.nodes[id] && ch.nodes[id].bg === oldName) { ch.nodes[id].bg = newName; changed++; }
      }
    }
    if (changed) KV.set(STORY_CUSTOM_KEY, JSON.stringify(all));
    if (story && story.bg === oldName) { story.bg = newName; storySetBg(newName); }
    try {
      let multiChanged = false;
      if (typeof multiSessions !== 'undefined' && Array.isArray(multiSessions)) {
        for (const s of multiSessions) {
          if (s && s.sceneBg === oldName) { s.sceneBg = newName; multiChanged = true; }
        }
        if (multiChanged) multiSessionsSave();
      }
      if (typeof multiStory !== 'undefined' && multiStory && multiStory.sceneBg === oldName) {
        multiStory.sceneBg = newName; multiChanged = true;
      }
      if (multiChanged && typeof multiStory !== 'undefined' && multiStory && multiStory.on && story && storyUi) storySetBg(newName);
    } catch { /* ignore */ }
    return changed;
  } catch { return 0; }
}
function storyImgLoadImage(src) {
  return new Promise((res, rej) => {
    const im = new Image();
    im.onload = () => res(im);
    im.onerror = () => rej(new Error('图片解码失败'));
    im.src = src;
  });
}
/** 导入前处理：最大边 1920（webp/png）、缩略图最大边 320、文件名安全化 */
async function storyImgProcess(name, dataUrl) {
  const im = await storyImgLoadImage(dataUrl);
  const iw = im.naturalWidth || im.width || 1, ih = im.naturalHeight || im.height || 1;
  const sc = Math.min(1, 1920 / Math.max(iw, ih));
  const w = Math.max(1, Math.round(iw * sc)), h = Math.max(1, Math.round(ih * sc));
  const cv = document.createElement('canvas'); cv.width = w; cv.height = h;
  cv.getContext('2d').drawImage(im, 0, 0, w, h);
  let data = cv.toDataURL('image/webp', 0.86);
  if (!/^data:image\/webp/.test(data)) data = cv.toDataURL('image/png');
  const ts = Math.min(1, 320 / Math.max(w, h));
  const tw = Math.max(1, Math.round(w * ts)), th = Math.max(1, Math.round(h * ts));
  const tv = document.createElement('canvas'); tv.width = tw; tv.height = th;
  tv.getContext('2d').drawImage(cv, 0, 0, tw, th);
  let thumb = tv.toDataURL('image/webp', 0.8);
  if (!/^data:image\/webp/.test(thumb)) thumb = tv.toDataURL('image/png');
  const base = String(name || '图片').replace(/\.[^.]+$/, '').replace(/[\r\n|\\/:*?"<>]/g, ' ').replace(/\s+/g, ' ').trim().slice(0, 40) || '图片';
  return { name: base, dataUrl: data, thumbDataUrl: thumb, w, h };
}
async function storyImgAddProcessed(list) {
  const items = [];
  for (const f of (list || [])) {
    try { items.push(await storyImgProcess(f.name, f.dataUrl)); } catch (e) { console.warn('[storyimg] 处理失败', f && f.name, e); }
  }
  if (!items.length) return { ok: false, error: '没有可导入的图片' };
  if (window.petApi && typeof window.petApi.storyImgAdd === 'function') {
    return await window.petApi.storyImgAdd(items);
  }
  // 浏览器调试回退：直接存 localStorage（桌面版存 <userData>/story-img）
  try {
    const cur = storyImgDevList();
    const added = [];
    for (const it of items) {
      const base = it.name; let nm = base, k = 2;
      while (cur.some((x) => x.name === nm)) { nm = base + ' (' + k + ')'; k++; }
      const id = 'dev_' + Date.now().toString(36) + '_' + Math.random().toString(36).slice(2, 7);
      const entry = { id, name: nm, w: it.w, h: it.h, size: Math.round(it.dataUrl.length * 3 / 4), addedAt: Date.now(), url: it.dataUrl, thumbUrl: it.thumbDataUrl };
      cur.push(entry); added.push(entry);
    }
    if (!storyImgDevSave(cur)) return { ok: false, error: '浏览器调试存储空间不足（桌面版会存到图片库文件夹）' };
    return { ok: true, added, items: cur };
  } catch (e) { return { ok: false, error: e.message }; }
}
async function storyImgLibImport() {
  const msg = (t) => { if (storyUi && storyUi.imgLibMsg) storyUi.imgLibMsg.textContent = t; };
  try {
    // 先把列表里还没保存的改名都提交（防止改完名字直接点导入时丢）
    await storyImgCommitPendingEdits();
    if (window.petApi && typeof window.petApi.storyImgPick === 'function') {
      msg('选图片中…');
      const pick = await window.petApi.storyImgPick();
      if (!pick || !pick.ok) { msg('选择图片失败：' + ((pick && pick.error) || '未知错误')); return; }
      if (!pick.files || !pick.files.length) { msg(pick.skipped && pick.skipped.length ? ('没有导入（跳过 ' + pick.skipped.length + ' 个）') : '已取消'); return; }
      msg('处理中…');
      const r = await storyImgAddProcessed(pick.files);
      if (!r || !r.ok) { msg('导入失败：' + ((r && r.error) || '未知')); return; }
      await loadStoryImgLib(true);
      storyImgLibRender();
      const skipped = (pick.skipped && pick.skipped.length) ? ('（跳过 ' + pick.skipped.length + ' 个）') : '';
      msg('已导入 ' + ((r.added || []).length) + ' 张' + skipped);
      return;
    }
    // 浏览器调试：用临时 file input
    if (!storyImgPickInput) {
      storyImgPickInput = document.createElement('input');
      storyImgPickInput.type = 'file'; storyImgPickInput.accept = 'image/*'; storyImgPickInput.multiple = true;
      storyImgPickInput.style.display = 'none';
      document.body.appendChild(storyImgPickInput);
      storyImgPickInput.addEventListener('change', async () => {
        const files = [...(storyImgPickInput.files || [])];
        storyImgPickInput.value = '';
        if (!files.length) return;
        msg('处理中…');
        const list = [];
        for (const f of files) {
          try {
            const dataUrl = await new Promise((res, rej) => { const fr = new FileReader(); fr.onload = () => res(String(fr.result || '')); fr.onerror = () => rej(new Error('读取失败')); fr.readAsDataURL(f); });
            list.push({ name: f.name, dataUrl });
          } catch { /* ignore */ }
        }
        const r = await storyImgAddProcessed(list);
        if (!r || !r.ok) { msg('导入失败：' + ((r && r.error) || '未知')); return; }
        await loadStoryImgLib(true);
        storyImgLibRender();
        msg('已导入 ' + ((r.added || []).length) + ' 张（浏览器调试版存在本地）');
      });
    }
    storyImgPickInput.click();
  } catch (e) { msg('导入失败：' + e.message); }
}
function storyImgLibRender() {
  const ui = storyUi;
  if (!ui || !ui.imgLibList) return;
  const list = ui.imgLibList; list.innerHTML = '';
  if (!storyImgItems.length) {
    const d = document.createElement('div');
    d.style.cssText = 'color:#7f95b3;font-size:12px;line-height:1.7';
    d.textContent = '还没有场景图。点右上角「导入图片…」导入（可多选）；然后在剧情里写 #bg 图片名（JSON 节点 "bg": "图片名"）。';
    list.appendChild(d);
    return;
  }
  storyImgItems.forEach((it) => {
    const row = document.createElement('div'); row.className = 'lib-item'; row.dataset.id = it.id;
    const img = document.createElement('img'); img.className = 'lib-thumb'; img.alt = ''; img.src = it.thumbUrl || it.url || '';
    row.appendChild(img);
    const main = document.createElement('div'); main.className = 'lib-main';
    const r1 = document.createElement('div'); r1.className = 'lib-row';
    const inp = document.createElement('input'); inp.className = 'lib-name'; inp.type = 'text'; inp.maxLength = 40; inp.autocomplete = 'off'; inp.spellcheck = false; inp.value = it.name || ''; inp.title = '图片名（剧情里写 #bg 这个名；改完离开输入框会自动保存，点保存/回车也行）';
    const save = document.createElement('button'); save.textContent = '保存'; save.title = '保存图片名（会同步自定义章节里对旧名的引用）';
    const del = document.createElement('button'); del.textContent = '删除'; del.title = '从图片库删除（引用它的节点回退默认背景）';
    r1.appendChild(inp); r1.appendChild(save); r1.appendChild(del);
    const meta = document.createElement('div'); meta.className = 'lib-meta';
    const usage = storyImgUsage(it.name || '');
    const mus = (typeof multiSceneUsage === 'function') ? multiSceneUsage(it.name || '') : [];
    const refBits = [];
    if (usage.length) refBits.push('被 ' + usage.length + ' 个章节引用');
    if (mus.length) refBits.push('被 ' + mus.length + ' 个剧场会话当场景背景');
    meta.textContent = (it.w && it.h ? it.w + '×' + it.h + ' · ' : '') +
      (it.size ? Math.max(1, Math.round(it.size / 1024)) + ' KB · ' : '') +
      (refBits.length ? refBits.join(' · ') : '未被引用');
    main.appendChild(r1); main.appendChild(meta); row.appendChild(main);
    let lastTried = (it.name || '').trim();
    const commit = async () => {
      const v = inp.value.trim();
      if (!v) { storyImgLibShowMsg('名字不能为空', true); return; }
      if (v === lastTried) return;
      lastTried = v;
      const ok = await storyImgLibRename(it, inp.value);
      if (!ok) lastTried = (it.name || '').trim();   // 失败（重名等）允许再点保存重试
    };
    // 防止「blur 自动保存触发重绘 → 点击落空」和误点到新行；按下时不让输入框失焦，交给 click 统一保存
    save.addEventListener('mousedown', (e) => e.preventDefault());
    del.addEventListener('mousedown', (e) => e.preventDefault());
    save.addEventListener('click', (e) => { e.stopPropagation(); commit(); });
    // 失焦/切换焦点时自动保存（改完名字直接去导入下一张也不会丢）；回车保存；中文输入法组合中不触发
    inp.addEventListener('change', () => { commit(); });
    inp.addEventListener('blur', () => { commit(); });
    inp.addEventListener('keydown', (e) => {
      if (e.key !== 'Enter' || e.isComposing || e.keyCode === 229) return;
      e.preventDefault();
      commit();
    });
    del.addEventListener('click', (e) => { e.stopPropagation(); storyImgLibDelete(it); });
    list.appendChild(row);
  });
}
/** 提交图片库里所有可见输入框中还没保存的改名（导入/关闭/重开前兜底） */
async function storyImgCommitPendingEdits() {
  const ui = storyUi;
  if (ui && ui.imgLibList) {
    for (const row of [...ui.imgLibList.querySelectorAll('.lib-item')]) {
      const inp = row.querySelector('.lib-name');
      const id = row.dataset.id;
      if (!inp || !id) continue;
      const cur = (storyImgItems || []).find((x) => x && x.id === id);
      const v = inp.value.trim();
      if (cur && v && v !== cur.name) storyImgLibRename(cur, inp.value);
    }
  }
  if (storyImgRenameChain) { try { await storyImgRenameChain; } catch { /* ignore */ } }
}
/** 改名：串行排队（避免失焦自动保存和点「保存」同时触发时互相打断）；成功后同步自定义章节里的引用 */
async function storyImgLibRename(it, newName) {
  const prev = storyImgRenameChain || Promise.resolve();
  const task = prev.catch(() => {}).then(() => storyImgLibRenameDo(it, newName));
  storyImgRenameChain = task.catch(() => {});
  return task;
}
async function storyImgLibRenameDo(it, newName) {
  const msg = storyImgLibShowMsg;
  const nn = String(newName == null ? '' : newName).trim();
  if (!nn) { msg('名字不能为空', true); return false; }
  const fresh = (storyImgItems || []).find((x) => x && x.id === it.id) || it;
  const oldName = fresh.name || '';
  if (nn === oldName) { return true; }  try {
    let r;
    if (window.petApi && typeof window.petApi.storyImgRename === 'function') r = await window.petApi.storyImgRename(it.id, nn);
    else {
      const cur = storyImgDevList();
      if (cur.some((x) => x.id !== it.id && x.name === nn)) r = { ok: false, error: '已有同名图片：' + nn };
      else { const t = cur.find((x) => x.id === it.id); if (t) t.name = nn; storyImgDevSave(cur); r = { ok: true, items: cur }; }
    }
    if (!r || !r.ok) { msg('改名失败：' + ((r && r.error) || '未知'), true); return false; }
    it.name = nn;
    if (fresh !== it) fresh.name = nn;
    const changed = storyRenameBgRefs(oldName, nn);
    await loadStoryImgLib(true);
    storyImgLibRender();
    msg('已改名为「' + nn + '」' + (changed ? '；已同步 ' + changed + ' 处自定义剧情引用' : ''));
    return true;
  } catch (e) { msg('改名失败：' + e.message, true); return false; }
}
async function storyImgLibDelete(it) {
  const msg = storyImgLibShowMsg;
  const usage = storyImgUsage(it.name || '');
  const mus = (typeof multiSceneUsage === 'function') ? multiSceneUsage(it.name || '') : [];
  if (usage.length || mus.length) {
    const bits = [];
    if (usage.length) bits.push('被 ' + usage.length + ' 个章节引用');
    if (mus.length) bits.push('被 ' + mus.length + ' 个剧场会话用作场景背景');
    if (!window.confirm('「' + it.name + '」' + bits.join('，') + '，删除后这些节点/会话会回退默认背景。确定删除？')) return;
  } else if (!window.confirm('确定从图片库删除「' + it.name + '」？')) return;
  try {
    let r;
    if (window.petApi && typeof window.petApi.storyImgDelete === 'function') r = await window.petApi.storyImgDelete(it.id);
    else {
      const cur = storyImgDevList().filter((x) => x.id !== it.id);
      storyImgDevSave(cur);
      r = { ok: true, items: cur };
    }
    if (!r || !r.ok) { msg('删除失败：' + ((r && r.error) || '未知'), true); return; }
    try {
      if (typeof multiSessions !== 'undefined' && Array.isArray(multiSessions)) {
        let dirty = false;
        for (const s of multiSessions) {
          if (s && s.sceneBg === it.name) { s.sceneBg = ''; dirty = true; }
        }
        if (dirty) multiSessionsSave();
      }
      if (typeof multiStory !== 'undefined' && multiStory && multiStory.sceneBg === it.name) multiStory.sceneBg = '';
      multiSaveSceneBg();
    } catch { /* ignore */ }
    await loadStoryImgLib(true);
    try { if (typeof multiStory !== 'undefined' && multiStory && multiStory.on) multiBgApply(); } catch { /* ignore */ }
    storyImgLibRender();
    if (usage.length || mus.length) { try { if (typeof multiStory !== 'undefined' && multiStory && multiStory.on) multiBgRefreshUi(); } catch { /* ignore */ } }
    msg('已删除「' + it.name + '」' + ((usage.length || mus.length) ? '（被引用节点/会话会回退默认背景）' : ''));
  } catch (e) { msg('删除失败：' + e.message, true); }
}
/** 图片库顶部提示：错误用橙色，普通提示灰蓝 */
function storyImgLibShowMsg(t, isErr) {
  try {
    const m = storyUi && storyUi.imgLibMsg; if (!m) return;
    m.textContent = t || '';
    m.style.color = isErr ? '#ffb86c' : '#8fa3bf';
  } catch { /* ignore */ }
}
async function storyImgLibShow() {
  const ui = storyUi;
  if (!ui || !ui.imgLib) return;
  try { storyLogHide(); } catch { /* ignore */ }
  ui.imgLib.style.display = 'flex';
  if (ui.imgLibMsg) { ui.imgLibMsg.textContent = '加载中…'; ui.imgLibMsg.style.color = '#8fa3bf'; }
  try { await storyImgCommitPendingEdits(); } catch { /* ignore */ }
  await loadStoryImgLib(true);
  storyImgLibRender();
  if (ui.imgLibMsg) storyImgLibShowMsg(storyImgItems.length ? ('共 ' + storyImgItems.length + ' 张 · 改完名字自动保存 · 剧情里写 #bg 图片名 使用') : '');
}
function storyImgLibHide() {
  try { storyImgCommitPendingEdits(); } catch { /* ignore */ }
  if (storyUi && storyUi.imgLib) storyUi.imgLib.style.display = 'none';
  // 工作台开着时，关掉图片库后刷新一下：新导入/改名/删除的图片马上出现在「场景图」下拉里
  if (storyWb && storyUi && storyUi.wb && storyUi.wb.style.display !== 'none') {
    try { storyWbRender(); } catch { /* ignore */ }
  }
  try { multiBgRefreshUi(); } catch { /* ignore */ }
}

// ---------------- 剧情工作台（可视化卡片式写剧情 MVP） ----------------
function wbMake(tag, cls, text) {
  const e = document.createElement(tag);
  if (cls) e.className = cls;
  if (text != null) e.textContent = text;
  return e;
}
function wbBtn(label, title, onClick) {
  const b = document.createElement('button');
  b.type = 'button'; b.textContent = label;
  if (title) b.title = title;
  b.addEventListener('click', (e) => { try { e.stopPropagation(); } catch { /* ignore */ } try { onClick(e); } catch (err) { console.warn('[workbench]', err); } });
  return b;
}
function wbTextInput(value, onInput, opts) {
  const e = document.createElement('input');
  e.type = 'text'; e.value = String(value == null ? '' : value);
  if (opts) {
    if (opts.placeholder) e.placeholder = opts.placeholder;
    if (opts.title) e.title = opts.title;
    if (opts.className) e.className = opts.className;
  }
  e.addEventListener('input', () => { wbPreEdit(); onInput(e.value); });
  return e;
}
function wbNumInput(value, onInput, opts) {
  const e = document.createElement('input');
  e.type = 'number'; e.step = '1'; e.value = (value == null ? '' : String(value));
  e.className = (opts && opts.className) || 'wb-num';
  if (opts) {
    if (opts.title) e.title = opts.title;
    if (opts.min != null) e.min = String(opts.min);
    if (opts.max != null) e.max = String(opts.max);
  }
  e.addEventListener('input', () => { wbPreEdit(); onInput(e.value); });
  return e;
}
function wbTextArea(value, onInput, rows, placeholder) {
  const e = document.createElement('textarea');
  e.rows = rows || 2; e.value = String(value == null ? '' : value);
  if (placeholder) e.placeholder = placeholder;
  e.addEventListener('input', () => { wbPreEdit(); onInput(e.value); });
  return e;
}
function wbSelect(options, value, onChange, title) {
  const e = document.createElement('select');
  if (title) e.title = title;
  let has = false;
  options.forEach((o) => {
    const op = document.createElement('option');
    op.value = String(o.value); op.textContent = o.label;
    if (op.value === String(value)) { op.selected = true; has = true; }
    e.appendChild(op);
  });
  if (!has && value != null && value !== '') {
    const op = document.createElement('option');
    op.value = String(value); op.textContent = '（当前）' + value;
    op.selected = true; e.appendChild(op);
  }
  e.addEventListener('change', () => { wbPushUndo(true); onChange(e.value); });
  return e;
}
/** 当前焦点是否在工作台的可编辑文本栏（页面正文/选项文字/台词/结局台词等） */
function wbIsQuoteTarget(el) {
  try {
    if (!el || !el.closest || !el.closest('#storyWorkbench')) return false;
    if (el.tagName === 'TEXTAREA') return true;
    if (el.tagName === 'INPUT') {
      const t = String(el.type || 'text').toLowerCase();
      return t === 'text' || t === 'search' || t === 'url' || t === 'tel';
    }
  } catch { /* ignore */ }
  return false;
}
/** 台词引号快捷插入：把文本框选中的文字包成「...」；没选中就插入「」并把光标放中间；已是「...」不重复包 */
function wbApplyQuote(ta, beforeChange, onChanged) {
  if (!ta) return;
  const v = String(ta.value || '');
  const s = (typeof ta.selectionStart === 'number') ? ta.selectionStart : v.length;
  const e = (typeof ta.selectionEnd === 'number') ? ta.selectionEnd : v.length;
  const sel = v.slice(s, e);
  let out, curS, curE;
  if (sel) {
    const wrapped = (sel.charAt(0) === '「' && sel.charAt(sel.length - 1) === '」' && sel.length >= 2);
    const nextSel = wrapped ? sel : '「' + sel + '」';
    out = v.slice(0, s) + nextSel + v.slice(e);
    curS = s + (wrapped ? 0 : 1);
    curE = s + nextSel.length - (wrapped ? 0 : 1);
  } else {
    out = v.slice(0, s) + '「」' + v.slice(e);
    curS = curE = s + 1;
  }
  if (out === v) return;
  if (beforeChange) beforeChange();
  ta.value = out;
  try { ta.focus(); ta.setSelectionRange(curS, curE); } catch { /* ignore */ }
  if (onChanged) onChanged(out);
}
function wbExprNames() {
  try { return expressionNames(); } catch { return []; }
}
function wbExprLabel(n) {
  try {
    const tag = exprTagGet(modelFileName, n) || '';
    return (tag && tag !== n) ? (tag + ' / ' + n) : n;
  } catch { return n; }
}
function wbExprOptions(keep) {
  const opts = [];
  if (keep) opts.push({ value: '__keep', label: '— 沿用上一个 —' });
  opts.push({ value: '', label: keep ? '清除表情' : '— 无 —' });
  wbExprNames().forEach((n) => opts.push({ value: n, label: wbExprLabel(n) }));
  // 节点「保持表情」和选项/结局「闪一下」都列出「表情微调」里当前模型保存的预设：
  // value 用 preset: 前缀与普通表情区分；预设只写参数值，不播放预设动作。
  try {
    const names = (typeof tunePresets !== 'undefined' && tunePresets) ? Object.keys(tunePresets) : [];
    names.forEach((n) => { if (n) opts.push({ value: 'preset:' + n, label: '预设 · ' + n }); });
  } catch { /* ignore */ }
  return opts;
}
function wbBgOptions(keep) {
  const opts = [];
  if (keep) opts.push({ value: '__keep', label: '— 沿用上一张 —' });
  opts.push({ value: '', label: keep ? '清除场景图' : '— 默认背景 —' });
  (storyImgItems || []).forEach((it) => { if (it && it.name) opts.push({ value: it.name, label: it.name }); });
  return opts;
}
function wbNextOptions(d, forChoice) {
  const opts = [];
  if (!forChoice) opts.push({ value: '__auto', label: '自动（顺序接下一段）' });
  (d.nodes || []).forEach((n) => opts.push({ value: n.id, label: '到段落 ' + n.id }));
  (d.endings || []).forEach((e) => opts.push({ value: 'end:' + e.id, label: '结局：' + (e.title || e.id) }));
  opts.push({ value: 'end', label: '默认结局（按羁绊）' });
  return opts;
}
function wbNewNodeId(d) {
  const used = new Set((d.nodes || []).map((n) => n.id));
  let i = 1;
  while (used.has('s' + i)) i++;
  return 's' + i;
}
function wbNewEndingId(d) {
  const used = new Set((d.endings || []).map((e) => e.id));
  let i = 1;
  while (used.has('ending' + i)) i++;
  return 'ending' + i;
}
// ---------------- 工作台撤销 / 重做（草稿快照栈；文字连续输入 700ms 合并成一步） ----------------
function wbCloneDraft(d) { return JSON.parse(JSON.stringify(d)); }
function storyWbUpdateUndoBtns() {
  const ui = storyUi;
  if (!ui || !ui.box) return;
  const u = ui.box.querySelector('#storyWbUndo');
  const r = ui.box.querySelector('#storyWbRedo');
  if (u) u.disabled = !storyWbUndoStack.length;
  if (r) r.disabled = !storyWbRedoStack.length;
}
function storyWbResetUndo() {
  storyWbUndoStack = [];
  storyWbRedoStack = [];
  wbEditBurst = false;
  if (wbEditTimer) { clearTimeout(wbEditTimer); wbEditTimer = null; }
  storyWbUpdateUndoBtns();
}
function wbPushUndo(force) {
  if (!storyWb) return;
  storyWbUndoStack.push(wbCloneDraft(storyWb.draft));
  if (storyWbUndoStack.length > 50) storyWbUndoStack.shift();
  storyWbRedoStack = [];
  if (force) {
    wbEditBurst = false;
    if (wbEditTimer) { clearTimeout(wbEditTimer); wbEditTimer = null; }
  }
  storyWbUpdateUndoBtns();
}
/** 文字输入前调用：首次输入（或停 700ms 后再输入）压一份“改之前”的快照，连续打字合并为一步撤销 */
function wbPreEdit() {
  if (!storyWb) return;
  if (wbEditTimer) { clearTimeout(wbEditTimer); wbEditTimer = null; }
  if (!wbEditBurst) {
    wbPushUndo(false);
    wbEditBurst = true;
  }
  wbEditTimer = setTimeout(() => { wbEditTimer = null; wbEditBurst = false; }, 700);
}
function storyWbUndo() {
  if (!storyWb || !storyWbUndoStack.length) return;
  wbEditBurst = false;
  if (wbEditTimer) { clearTimeout(wbEditTimer); wbEditTimer = null; }
  storyWbRedoStack.push(wbCloneDraft(storyWb.draft));
  storyWb.draft = storyWbUndoStack.pop();
  storyWb.dirty = true;
  storyWbRender();
  storyWbSetStatus('已撤销', false);
  storyWbUpdateUndoBtns();
}
function storyWbRedo() {
  if (!storyWb || !storyWbRedoStack.length) return;
  wbEditBurst = false;
  if (wbEditTimer) { clearTimeout(wbEditTimer); wbEditTimer = null; }
  storyWbUndoStack.push(wbCloneDraft(storyWb.draft));
  if (storyWbUndoStack.length > 50) storyWbUndoStack.shift();
  storyWb.draft = storyWbRedoStack.pop();
  storyWb.dirty = true;
  storyWbRender();
  storyWbSetStatus('已重做', false);
  storyWbUpdateUndoBtns();
}
function storyWbBlankDraft() {
  return {
    title: '我的章节', start: 's1', goodAt: 9,
    nodes: [{ id: 's1', pages: [''], expr: undefined, bg: undefined, next: undefined, choices: [] }],
    endings: [
      { id: 'good', title: '好结局', text: '', expr: '', say: '' },
      { id: 'normal', title: '普通结局', text: '', expr: '', say: '' },
    ],
  };
}
function storyWbFromChapter(ch, copySuffix) {
  const d = {
    title: String(ch.title || '我的章节') + (copySuffix ? '（副本）' : ''),
    start: '', goodAt: 9, nodes: [], endings: [],
  };
  if (typeof ch.goodAt === 'number' && isFinite(ch.goodAt)) d.goodAt = ch.goodAt;
  const nodes = ch.nodes || {};
  Object.keys(nodes).forEach((id) => {
    const n = nodes[id] || {};
    const pages = Array.isArray(n.text) ? n.text.map((t) => String(t == null ? '' : t)) : [String(n.text == null ? '' : n.text)];
    if (!pages.length) pages.push('');
    d.nodes.push({
      id,
      pages,
      expr: Object.prototype.hasOwnProperty.call(n, 'expr') ? String(n.expr == null ? '' : n.expr) : undefined,
      bg: Object.prototype.hasOwnProperty.call(n, 'bg') ? String(n.bg == null ? '' : n.bg) : undefined,
      next: (typeof n.next === 'string' && n.next) ? n.next : undefined,
      choices: Array.isArray(n.choices) ? n.choices.map((c) => ({
        label: String(c && c.label != null ? c.label : ''),
        bond: (c && Number(c.bond)) || 0,
        expr: String(c && c.expr != null ? c.expr : ''),
        say: String(c && c.say != null ? c.say : ''),
        next: String(c && c.next != null ? c.next : ''),
      })) : [],
    });
  });
  const ends = ch.endings || {};
  Object.keys(ends).forEach((id) => {
    const e = ends[id] || {};
    d.endings.push({
      id,
      title: String(e.title != null ? e.title : id),
      text: String(e.text == null ? '' : e.text),
      expr: String(e.expr != null ? e.expr : ''),
      say: String(e.say != null ? e.say : ''),
    });
  });
  if (!d.nodes.length) d.nodes.push({ id: 's1', pages: [''], expr: undefined, bg: undefined, next: undefined, choices: [] });
  const startId = String(ch.start || '');
  d.start = d.nodes.some((n) => n.id === startId) ? startId : d.nodes[0].id;
  return d;
}
function storyWbBuildChapter(d) {
  const nodes = {};
  (d.nodes || []).forEach((n) => {
    const node = {};
    const pages = (n.pages || []).map((p) => String(p == null ? '' : p));
    node.text = pages.length > 1 ? pages : String(pages[0] == null ? '' : pages[0]);
    if (typeof n.expr === 'string') node.expr = n.expr;
    if (typeof n.bg === 'string') node.bg = n.bg;
    if (Array.isArray(n.choices) && n.choices.length) {
      node.choices = n.choices.map((c) => {
        const o = { label: String(c.label == null ? '' : c.label), bond: Number(c.bond) || 0 };
        if (c.expr) o.expr = String(c.expr);
        if (c.say) o.say = String(c.say);
        o.next = String(c.next == null ? '' : c.next).trim();
        return o;
      });
    } else if (typeof n.next === 'string' && n.next) {
      node.next = n.next;
    }
    nodes[n.id] = node;
  });
  const endings = {};
  (d.endings || []).forEach((e) => {
    endings[e.id] = {
      title: String(e.title == null ? '' : e.title),
      text: String(e.text == null ? '' : e.text),
      expr: String(e.expr == null ? '' : e.expr),
      say: String(e.say == null ? '' : e.say),
    };
  });
  const ch = {
    title: String(d.title == null ? '' : d.title).trim() || '我的章节',
    start: d.start || (d.nodes && d.nodes[0] && d.nodes[0].id) || '',
    nodes, endings,
  };
  if (d.goodAt != null && d.goodAt !== '' && isFinite(Number(d.goodAt))) ch.goodAt = Number(d.goodAt);
  return ch;
}
function storyWbSetStatus(text, bad) {
  const ui = storyUi;
  if (!ui || !ui.wbStatus) return;
  ui.wbStatus.textContent = text || '';
  ui.wbStatus.style.color = bad ? '#ff9a9a' : '#8fd9a8';
}
function storyWbValidateNow() {
  if (!storyWb) return '';
  return storyValidate(storyWbBuildChapter(storyWb.draft));
}
function wbChanged() {
  if (storyWb) storyWb.dirty = true;
  const err = storyWbValidateNow();
  storyWbSetStatus(err ? ('✗ ' + err) : '✓ 格式正确，可以保存', !!err);
  storyWbRenderInfo();
}
function storyWbRenderInfo() {
  const ui = storyUi;
  if (!ui || !ui.wbInfo || !storyWb) return;
  const wb = storyWb;
  let t;
  if (wb.editingKey || wb.savedKey) t = '自定义章节「' + (wb.editingKey || wb.savedKey) + '」';
  else if (wb.sourceBuiltin) t = '基于内置章节「' + (wb.sourceTitle || '') + '」的副本（保存为自定义章节，不改内置）';
  else t = '新章节（保存时存为自定义章节）';
  if (wb.dirty) t += ' · 未保存';
  ui.wbInfo.textContent = t;
}
function storyWbLoadDraftFromCurrent() {
  const cid = (story && storyData()) ? story.chapter : storyChapterId;
  const ch = storyChapterData();
  if (!ch) {
    return { editingKey: null, savedKey: null, sourceTitle: '', sourceBuiltin: false, dirty: false, draft: storyWbBlankDraft() };
  }
  const isCustom = !!(cid && cid.indexOf('custom:') === 0);
  const d = storyWbFromChapter(ch, !isCustom);
  return {
    editingKey: isCustom ? cid.slice(7) : null,
    savedKey: isCustom ? cid.slice(7) : null,
    sourceTitle: ch.title || cid || '',
    sourceBuiltin: !isCustom,
    dirty: false,
    draft: d,
  };
}
function storyWbNew() {
  if (storyWb && storyWb.dirty && !window.confirm('放弃当前未保存的改动，新建空白章节？')) return;
  storyWb = { editingKey: null, savedKey: null, sourceTitle: '', sourceBuiltin: false, dirty: false, draft: storyWbBlankDraft() };
  storyWbResetUndo();
  storyWbRender();
  storyWbSetStatus('已新建空白章节', false);
}
function storyWbReload() {
  if (storyWb && storyWb.dirty && !window.confirm('放弃当前未保存的改动，重新载入当前章节？')) return;
  storyWb = storyWbLoadDraftFromCurrent();
  storyWbResetUndo();
  storyWbRender();
}
function storyWbShow() {
  const ui = storyUi;
  if (!ui || !ui.wb) return;
  try { storyLogHide(); storyImgLibHide(); } catch { /* ignore */ }
  if (ui.settings) ui.settings.style.display = 'none';
  storyWb = storyWbLoadDraftFromCurrent();
  storyWbHideModals();
  storyWbResetUndo();
  ui.wb.style.display = 'flex';
  if (ui.wbBody) ui.wbBody.scrollTop = 0;
  storyWbRender();
  loadStoryImgLib(true).then(() => {
    const ui2 = storyUi;
    if (!ui2 || !storyWb || !ui2.wb || ui2.wb.style.display === 'none') return;
    if (document.activeElement && ui2.wb.contains(document.activeElement)) return;   // 正在输入时不打断
    storyWbRender();
  }).catch(() => { /* ignore */ });
}
function storyWbHide(silent, skipRestart) {
  const ui = storyUi;
  const wb = storyWb;
  if (!ui || !ui.wb) return;
  if (!silent && wb && wb.dirty) {
    if (!window.confirm('工作台有还没保存的改动，关闭会丢弃，确定？')) return;
  }
  ui.wb.style.display = 'none';
  storyWbHideModals();
  storyWb = null;
  if (wb && wb.savedKey && !skipRestart) {
    const target = 'custom:' + wb.savedKey;
    try { KV.del(STORY_PROGRESS_PREFIX + target); } catch { /* ignore */ }
    storyChapterId = target;
    try { KV.set('pet.story.chapter', target); } catch { /* ignore */ }
    refreshChapterSel();
    if (story) storySwitchChapter(target);
    else startStoryMode(0.5, target);
  }
}
function storyWbExport(fmt) {
  if (!storyWb) return;
  const ch = storyWbBuildChapter(storyWb.draft);
  const err = storyValidate(ch);
  if (err) { storyWbSetStatus('✗ ' + err, true); return; }
  const title = ch.title || '我的章节';
  if (fmt === 'json') storyDownload('剧情-' + title + '.json', JSON.stringify(ch, null, 2), 'application/json');
  else storyDownload('剧情-' + title + '.md', storyToDsl(ch), 'text/markdown');
  storyWbSetStatus('已导出 剧情-' + title + '.' + fmt, false);
}
function storyWbSaveClick(play) {
  if (!storyWb) return;
  const wb = storyWb;
  const ch = storyWbBuildChapter(wb.draft);
  const err = storyValidate(ch);
  if (err) { storyWbSetStatus('✗ ' + err, true); return; }
  const title = ch.title;
  const oldKey = wb.editingKey || wb.savedKey || null;
  const all = storyCustomAll();
  if (all[title] && title !== oldKey) {
    if (!window.confirm('已有同名自定义章节「' + title + '」，覆盖它吗？')) return;
  }
  all[title] = ch;
  if (oldKey && oldKey !== title) {
    delete all[oldKey];
    try { KV.del(STORY_PROGRESS_PREFIX + 'custom:' + oldKey); } catch { /* ignore */ }
  }
  try { KV.set(STORY_CUSTOM_KEY, JSON.stringify(all)); } catch { storyWbSetStatus('✗ 存不下了（剧情太大）', true); return; }
  wb.editingKey = title; wb.savedKey = title; wb.sourceBuiltin = false; wb.dirty = false; wb.draft.title = title;
  refreshChapterSel();
  if (play) {
    try { storyLogHide(); storyImgLibHide(); } catch { /* ignore */ }
    if (storyUi) { storyUi.wb.style.display = 'none'; if (storyUi.settings) storyUi.settings.style.display = 'none'; }
    storyWb = null;
    const target = 'custom:' + title;
    try { KV.del(STORY_PROGRESS_PREFIX + target); } catch { /* ignore */ }
    storyChapterId = target;
    try { KV.set('pet.story.chapter', target); } catch { /* ignore */ }
    refreshChapterSel();
    if (story) storySwitchChapter(target);
    else startStoryMode(0.5, target);
    return;
  }
  storyWbRender();
  storyWbSetStatus('已保存为自定义章节「' + title + '」。点「保存并试玩」从头试玩；关闭工作台后也会按新版本从头播放。', false);
}
function storyWbAddNode() {
  if (!storyWb) return;
  wbPushUndo(true);
  const d = storyWb.draft;
  const id = wbNewNodeId(d);
  d.nodes.push({ id, pages: [''], expr: undefined, bg: undefined, next: undefined, choices: [] });
  if (!d.start) d.start = id;
  wbSetExpanded('node', id, true);
  wbChanged();
  storyWbRender();
  wbScrollToCard('node', id);
}
function storyWbDupNode(idx) {
  if (!storyWb) return;
  wbPushUndo(true);
  const d = storyWb.draft;
  const copy = JSON.parse(JSON.stringify(d.nodes[idx]));
  copy.id = wbNewNodeId(d);
  d.nodes.splice(idx + 1, 0, copy);
  wbSetExpanded('node', copy.id, true);
  wbChanged();
  storyWbRender();
  wbScrollToCard('node', copy.id);
}
function storyWbDelNode(idx) {
  if (!storyWb) return;
  const d = storyWb.draft;
  const n = d.nodes[idx];
  if (!window.confirm('删除段落「' + n.id + '」？引用它的地方之后会校验报错，可以再改。')) return;
  wbPushUndo(true);
  if (storyWb.expanded) storyWb.expanded.delete(wbExpandedKey('node', n.id));
  d.nodes.splice(idx, 1);
  if (!d.nodes.length) d.nodes.push({ id: 's1', pages: [''], expr: undefined, bg: undefined, next: undefined, choices: [] });
  if (!d.start || !d.nodes.some((x) => x.id === d.start)) d.start = d.nodes[0].id;
  wbChanged();
  storyWbRender();
}
function storyWbAddEnding() {
  if (!storyWb) return;
  wbPushUndo(true);
  const d = storyWb.draft;
  const id = wbNewEndingId(d);
  d.endings.push({ id, title: '新结局', text: '', expr: '', say: '' });
  wbSetExpanded('ending', id, true);
  wbChanged();
  storyWbRender();
  wbScrollToCard('ending', id);
}
function storyWbMoveNode(fromId, targetId, after) {
  if (!storyWb) return;
  const d = storyWb.draft;
  const from = d.nodes.findIndex((n) => n.id === fromId);
  const to = d.nodes.findIndex((n) => n.id === targetId);
  if (from < 0 || to < 0 || from === to) return;
  wbPushUndo(true);
  const [item] = d.nodes.splice(from, 1);
  let idx = d.nodes.findIndex((n) => n.id === targetId);
  if (idx < 0) idx = d.nodes.length;
  else if (after) idx += 1;
  d.nodes.splice(Math.max(0, Math.min(d.nodes.length, idx)), 0, item);
  wbChanged();
  storyWbRender();
}
function storyWbMoveEnding(fromId, targetId, after) {
  if (!storyWb) return;
  const d = storyWb.draft;
  const from = d.endings.findIndex((e) => e.id === fromId);
  const to = d.endings.findIndex((e) => e.id === targetId);
  if (from < 0 || to < 0 || from === to) return;
  wbPushUndo(true);
  const [item] = d.endings.splice(from, 1);
  let idx = d.endings.findIndex((e) => e.id === targetId);
  if (idx < 0) idx = d.endings.length;
  else if (after) idx += 1;
  d.endings.splice(Math.max(0, Math.min(d.endings.length, idx)), 0, item);
  wbChanged();
  storyWbRender();
}
function storyWbMoveChoice(nodeId, fromIdx, targetIdx, after) {
  if (!storyWb) return;
  const n = storyWb.draft.nodes.find((x) => x.id === nodeId);
  if (!n || !Array.isArray(n.choices)) return;
  const len = n.choices.length;
  if (fromIdx === targetIdx || fromIdx < 0 || targetIdx < 0 || fromIdx >= len || targetIdx >= len) return;
  wbPushUndo(true);
  const [item] = n.choices.splice(fromIdx, 1);
  let idx = targetIdx;
  if (fromIdx < targetIdx) idx = targetIdx - 1;
  if (after) idx += 1;
  n.choices.splice(Math.max(0, Math.min(n.choices.length, idx)), 0, item);
  wbChanged();
  storyWbRender();
}
function wbDragHandle(title) {
  const h = wbMake('span', 'wb-drag', '⋮⋮');
  h.title = title || '按住拖动调整顺序（也有上移/下移按钮）';
  return h;
}
// ---------------- 工作台二期：模板 / 粘贴导入与原文 / 章节管理 ----------------
const STORY_TEMPLATES = [
  {
    id: 'linear', name: '线性短篇（点一下接一段）', desc: '3 段线性推进 + 一屏分屏 + good/normal 两结局；改字就能用，不用记符号。',
    chapter: {
      title: '线性小故事', start: 's1',
      nodes: {
        s1: { text: ['开场旁白：她坐在窗边，回头看了你一眼。', '「你来啦。」'] },
        s2: { text: '中间一段：可以直接在这里改文字。\n空行会自动分段。' },
        s3: { text: '最后一段：没写下一段，就按顺序走到默认结局。\n「今天也谢谢你来陪我。」' },
      },
      endings: {
        good: { title: '好结局', text: '她笑了一下，把窗帘拉开，让阳光照进来。', expr: '脸红', say: '' },
        normal: { title: '普通结局', text: '日子慢慢过去，窗外的天色暗了下来。', expr: '', say: '' },
      },
    },
  },
  {
    id: 'branch', name: '两选项分支（羁绊 + 表情）', desc: '一个分支点 2 个选项（不同羁绊 / 表情 / 台词），选完各接一个结局。',
    chapter: {
      title: '两选项分支', start: 'n1',
      nodes: {
        n1: { text: ['旁白：到了要选择的时候。', '「你打算怎么做？」'] },
        n2: {
          text: '这一段讲完最后一屏，才会出现下面的选项：',
          choices: [
            { label: '温柔地回答', bond: 2, expr: '脸红', say: '她害羞地笑了。', next: 'n3' },
            { label: '敷衍地回答', bond: 0, expr: '＞＜', say: '她有点不高兴。', next: 'end:normal' },
          ],
        },
        n3: { text: '好结局前的最后一小段。', next: 'end:good' },
      },
      endings: {
        good: { title: '好结局', text: '她开心了一整天。', expr: '脸红', say: '' },
        normal: { title: '普通结局', text: '今天就这样过去了。', expr: '', say: '' },
      },
    },
  },
  {
    id: 'multi', name: '多结局 + 默认阈值（goodAt）', desc: '分支选项 + 默认结局阈值（goodAt=4）+ secret 结局；演示「不写结局按羁绊走 good/normal」。',
    chapter: {
      title: '多结局与默认阈值', start: 'm1', goodAt: 4,
      nodes: {
        m1: {
          text: '这一段会出选项：',
          choices: [
            { label: '认真陪她（羁绊 +4）', bond: 4, expr: '', say: '', next: 'm2' },
            { label: '敷衍一下（羁绊 +0）', bond: 0, expr: '', say: '', next: 'm2' },
            { label: '触发隐藏结局（羁绊 +2）', bond: 2, expr: '脸红', say: '……这个秘密只告诉你。', next: 'end:secret' },
          ],
        },
        m2: { text: '没写下一段也没写结局：按羁绊走默认结局——达到 4 走 good，否则 normal。' },
      },
      endings: {
        good: { title: '好结局', text: '羁绊够了：她把珍藏的小东西拿出来给你看。', expr: '脸红', say: '' },
        normal: { title: '普通结局', text: '今天普普通通地过去了，明天再陪她吧。', expr: '', say: '' },
        secret: { title: '隐藏结局', text: '她凑近耳边，说了一个只有你知道的秘密。', expr: '爱心眼', say: '' },
      },
    },
  },
];
function storyWbHideModals() {
  const ui = storyUi;
  if (!ui) return;
  if (ui.wbTextModal) ui.wbTextModal.style.display = 'none';
  if (ui.wbTplModal) ui.wbTplModal.style.display = 'none';
  if (ui.wbChModal) ui.wbChModal.style.display = 'none';
}
// 模板
function storyWbTplOpen() {
  const ui = storyUi;
  if (!ui || !ui.wbTplModal || !storyWb) return;
  storyWbHideModals();
  storyWbRenderTplList();
  ui.wbTplModal.style.display = 'flex';
}
function storyWbTplClose() {
  if (storyUi && storyUi.wbTplModal) storyUi.wbTplModal.style.display = 'none';
}
function storyWbRenderTplList() {
  const ui = storyUi;
  if (!ui || !ui.wbTplList) return;
  const list = ui.wbTplList;
  list.innerHTML = '';
  STORY_TEMPLATES.forEach((t) => {
    const row = wbMake('div', 'wb-tpl-item');
    row.appendChild(wbMake('span', 'wb-tpl-name', t.name));
    row.appendChild(wbMake('span', 'wb-tpl-desc', t.desc));
    row.appendChild(wbMake('span', 'wb-sp'));
    row.appendChild(wbBtn('用这个模板', '用这个模板新建草稿（替换当前草稿，先确认未保存改动）', () => storyWbTplUse(t)));
    list.appendChild(row);
  });
}
function storyWbTplUse(t) {
  if (!t || !t.chapter) return;
  if (storyWb && storyWb.dirty && !window.confirm('用模板会替换当前草稿（未保存改动会丢），继续？')) return;
  storyWb = {
    editingKey: null, savedKey: null, sourceTitle: t.name, sourceBuiltin: false, dirty: false,
    draft: storyWbFromChapter(t.chapter, false),
  };
  storyWbResetUndo();
  storyWbTplClose();
  storyWbRender();
  storyWbSetStatus('已从模板「' + t.name + '」新建草稿，改完点「保存」或「保存并试玩」', false);
}
// 粘贴导入 / 原文
function storyWbDraftText(fmt) {
  const ch = storyWbBuildChapter(storyWb.draft);
  return fmt === 'json' ? JSON.stringify(ch, null, 2) : storyToDsl(ch);
}
function storyWbTextMsgSet(t, bad) {
  const ui = storyUi;
  if (!ui || !ui.wbTextMsg) return;
  ui.wbTextMsg.textContent = t || '';
  ui.wbTextMsg.style.color = bad ? '#ff9a9a' : '#8fd9a8';
}
function storyWbTextOpen(mode) {
  const ui = storyUi;
  if (!ui || !ui.wbTextModal || !storyWb) return;
  storyWbHideModals();
  ui.wbTextModal.dataset.mode = mode === 'source' ? 'source' : 'paste';
  const title = ui.wbTextModal.querySelector('#storyWbTextTitle');
  if (title) title.textContent = (mode === 'source') ? '当前草稿原文（可修改后载入）' : '粘贴导入（JSON 或 .md 剧本）';
  const fmtSel = ui.wbTextModal.querySelector('#storyWbTextFmt');
  if (fmtSel) fmtSel.value = storyExportFmtSaved() === 'json' ? 'json' : 'md';
  storyWbTextMsgSet('', false);
  ui.wbTextArea.value = (mode === 'source') ? storyWbDraftText(fmtSel ? fmtSel.value : 'md') : '';
  ui.wbTextArea.readOnly = false;
  ui.wbTextModal.style.display = 'flex';
  try {
    ui.wbTextArea.focus();
    if (mode === 'source') { ui.wbTextArea.setSelectionRange(0, 0); ui.wbTextArea.scrollTop = 0; }
  } catch { /* ignore */ }
}
function storyWbTextClose() {
  if (storyUi && storyUi.wbTextModal) storyUi.wbTextModal.style.display = 'none';
}
function storyWbTextFillFromDraft() {
  const ui = storyUi;
  if (!ui || !ui.wbTextArea || !storyWb) return;
  const fmtSel = ui.wbTextModal && ui.wbTextModal.querySelector('#storyWbTextFmt');
  const fmt = fmtSel ? fmtSel.value : 'md';
  ui.wbTextArea.value = storyWbDraftText(fmt);
  try { ui.wbTextArea.setSelectionRange(0, 0); ui.wbTextArea.scrollTop = 0; } catch { /* ignore */ }
  storyWbTextMsgSet('已填入当前草稿（' + fmt + '）', false);
}
async function storyWbTextCopy() {
  const ui = storyUi;
  if (!ui || !ui.wbTextArea) return;
  const text = ui.wbTextArea.value || '';
  if (!text) { storyWbTextMsgSet('文本框是空的，没有可复制的', true); return; }
  let ok = false;
  try { if (navigator.clipboard && navigator.clipboard.writeText) { await navigator.clipboard.writeText(text); ok = true; } } catch { ok = false; }
  if (!ok) {
    try { ui.wbTextArea.focus(); ui.wbTextArea.select(); ok = document.execCommand('copy'); } catch { ok = false; }
  }
  storyWbTextMsgSet(ok ? '已复制到剪贴板' : '复制失败：请手动全选文本框后 Ctrl+C', !ok);
}
function storyWbTextLoad() {
  const ui = storyUi;
  if (!ui || !ui.wbTextArea) return;
  const raw = String(ui.wbTextArea.value || '').trim();
  if (!raw) { storyWbTextMsgSet('✗ 文本框是空的：先粘贴 JSON / 剧本，或点「当前草稿」', true); return; }
  let data;
  try {
    data = raw.charAt(0) === '{' ? JSON.parse(raw) : storyParseDsl(raw);
  } catch (e) { storyWbTextMsgSet('✗ 解析失败：' + e.message, true); return; }
  const err = storyValidate(data);
  if (err) { storyWbTextMsgSet('✗ ' + err, true); return; }
  if (storyWb && storyWb.dirty && !window.confirm('载入会替换当前草稿（未保存改动会丢），继续？')) return;
  storyWb = {
    editingKey: null, savedKey: null, sourceTitle: '', sourceBuiltin: false, dirty: true,
    draft: storyWbFromChapter(data, false),
  };
  storyWbResetUndo();
  storyWbTextClose();
  storyWbRender();
  storyWbSetStatus('已把文本载入为草稿（未保存）；检查后点「保存」或「保存并试玩」', false);
}
// 章节管理
function storyWbChaptersOpen() {
  const ui = storyUi;
  if (!ui || !ui.wbChModal || !storyWb) return;
  storyWbHideModals();
  storyWbRenderChapterList();
  ui.wbChModal.style.display = 'flex';
}
function storyWbChaptersClose() {
  if (storyUi && storyUi.wbChModal) storyUi.wbChModal.style.display = 'none';
}
function storyWbRenderChapterList() {
  const ui = storyUi;
  if (!ui || !ui.wbChList) return;
  const list = ui.wbChList;
  list.innerHTML = '';
  const addRow = (name, desc, isCur, onLoad, onDelete) => {
    const row = wbMake('div', 'wb-ch-item' + (isCur ? ' cur' : ''));
    row.appendChild(wbMake('span', 'wb-ch-name', name));
    row.appendChild(wbMake('span', 'wb-ch-desc', desc));
    row.appendChild(wbMake('span', 'wb-sp'));
    row.appendChild(wbBtn('载入', '载入到工作台编辑（有未保存改动会先确认）', onLoad));
    if (onDelete) row.appendChild(wbBtn('删除', '删除这个自定义章节（它的进度也会删除）', onDelete));
    list.appendChild(row);
  };
  const builtins = window.STORY_CHAPTERS || {};
  Object.keys(builtins).forEach((id) => {
    const t = builtins[id].title || id;
    addRow('内置 · ' + t, '内置章节：载入为「（副本）」，保存成新自定义章节，不改内置', false,
      () => storyWbLoadChapter(id));
  });
  const custom = storyCustomAll();
  Object.keys(custom).forEach((k) => {
    const t = custom[k].title || k;
    const cur = !!(storyWb && !storyWb.sourceBuiltin && (storyWb.savedKey === k || storyWb.editingKey === k));
    addRow('自定义 · ' + t, '自定义章节：保存时覆盖它（改标题保存 = 改名 / 建新章节）', cur,
      () => storyWbLoadChapter('custom:' + k), () => storyWbDeleteChapter(k));
  });
  if (!Object.keys(custom).length) {
    list.appendChild(wbMake('div', 'wb-dim', '还没有自定义章节；用模板/新建写完点「保存」就会出现在这里。'));
  }
}
function storyWbLoadChapter(id) {
  const cid = String(id || '');
  const isCustom = cid.indexOf('custom:') === 0;
  const all = storyCustomAll();
  const ch = isCustom ? all[cid.slice(7)] : (window.STORY_CHAPTERS || {})[cid];
  if (!ch) { storyWbSetStatus('✗ 找不到章节：' + cid, true); return; }
  const title = ch.title || (isCustom ? cid.slice(7) : cid);
  if (storyWb && storyWb.dirty && !window.confirm('放弃当前未保存的改动，载入「' + title + '」？')) return;
  const draft = storyWbFromChapter(ch, !isCustom);
  storyWb = {
    editingKey: isCustom ? cid.slice(7) : null,
    savedKey: isCustom ? cid.slice(7) : null,
    sourceTitle: title, sourceBuiltin: !isCustom, dirty: false, draft,
  };
  storyWbResetUndo();
  storyWbChaptersClose();
  storyWbRender();
  storyWbSetStatus(isCustom ? ('已载入自定义章节「' + title + '」') : ('已载入内置章节「' + title + '」的副本（保存为新自定义，不改内置）'), false);
}
function storyWbDeleteChapter(key) {
  const all = storyCustomAll();
  if (!all[key]) return;
  if (!window.confirm('确定删除自定义章节「' + (all[key].title || key) + '」？该章节的进度也会一起删除。')) return;
  delete all[key];
  try {
    KV.set(STORY_CUSTOM_KEY, JSON.stringify(all));
    KV.del(STORY_PROGRESS_PREFIX + 'custom:' + key);
  } catch { /* ignore */ }
  if (storyWb && (storyWb.editingKey === key || storyWb.savedKey === key)) {
    storyWb.editingKey = null; storyWb.savedKey = null; storyWb.sourceBuiltin = false; storyWb.dirty = true;
  }
  if (storyChapterId === 'custom:' + key) {
    storyChapterId = 'evening';
    try { KV.set('pet.story.chapter', 'evening'); } catch { /* ignore */ }
  }
  if (story && story.chapter === 'custom:' + key) {
    try { storySwitchChapter('evening'); } catch { /* ignore */ }
  }
  refreshChapterSel();
  storyWbRenderChapterList();
  storyWbRender();
  storyWbSetStatus('已删除自定义章节「' + key + '」', false);
}
function wbClearDropHighlight() {
  try { document.querySelectorAll('#storyWorkbench .wb-drop').forEach((el) => el.classList.remove('wb-drop')); } catch { /* ignore */ }
}
function wbBindDragHandle(handle, kind, info) {
  handle.addEventListener('pointerdown', (ev) => {
    if (ev.button != null && ev.button !== 0) return;
    ev.preventDefault();
    try { handle.setPointerCapture(ev.pointerId); } catch { /* ignore */ }
    wbDrag = { kind, info: info || {}, moved: false, drop: null };
    handle.classList.add('wb-dragging');
  });
  handle.addEventListener('pointermove', (ev) => {
    const st = wbDrag;
    if (!st) return;
    st.moved = true;
    let el = null;
    try { el = document.elementFromPoint(ev.clientX, ev.clientY); } catch { /* ignore */ }
    let target = null;
    if (st.kind === 'node') {
      const card = (el && el.closest) ? el.closest('#storyWbBody [data-node]') : null;
      if (card && card.dataset.node !== st.info.id) target = card;
    } else if (st.kind === 'ending') {
      const card = (el && el.closest) ? el.closest('#storyWbBody [data-ending]') : null;
      if (card && card.dataset.ending !== st.info.id) target = card;
    } else if (st.kind === 'choice') {
      const ch = (el && el.closest) ? el.closest('#storyWbBody .wb-choice') : null;
      if (ch) {
        const node = ch.closest('[data-node]');
        if (node && node.dataset.node === st.info.nodeId) {
          const chs = [...node.querySelectorAll('.wb-choice')];
          if (chs.indexOf(ch) !== st.info.index) target = ch;
        }
      }
    }
    wbClearDropHighlight();
    if (target) {
      const r = target.getBoundingClientRect();
      const after = ev.clientY > (r.top + r.height / 2);
      st.drop = { el: target, after };
      target.classList.add('wb-drop');
    } else {
      st.drop = null;
    }
  });
  const finish = () => {
    const st = wbDrag;
    if (!st) return;
    wbDrag = null;
    handle.classList.remove('wb-dragging');
    wbClearDropHighlight();
    if (!st.moved || !st.drop) return;
    const { el, after } = st.drop;
    if (st.kind === 'node') {
      const targetId = el.dataset.node;
      if (targetId && targetId !== st.info.id) storyWbMoveNode(st.info.id, targetId, after);
    } else if (st.kind === 'ending') {
      const targetId = el.dataset.ending;
      if (targetId && targetId !== st.info.id) storyWbMoveEnding(st.info.id, targetId, after);
    } else if (st.kind === 'choice') {
      const node = el.closest('[data-node]');
      if (!node) return;
      const chs = [...node.querySelectorAll('.wb-choice')];
      const targetIdx = chs.indexOf(el);
      if (targetIdx >= 0 && targetIdx !== st.info.index) storyWbMoveChoice(st.info.nodeId, st.info.index, targetIdx, after);
    }
  };
  handle.addEventListener('pointerup', finish);
  handle.addEventListener('pointercancel', () => {
    wbDrag = null;
    handle.classList.remove('wb-dragging');
    wbClearDropHighlight();
  });
}
function storyWbAddChoice(n) {
  if (!storyWb) return;
  wbPushUndo(true);
  const d = storyWb.draft;
  if (!n.choices) n.choices = [];
  if (!n.choices.length) n.next = undefined;
  const other = (d.nodes || []).find((x) => x.id !== n.id);
  const endFirst = (d.endings || [])[0];
  const target = other ? other.id : (endFirst ? 'end:' + endFirst.id : 'end');
  n.choices.push({ label: '选项' + (n.choices.length + 1), bond: 0, expr: '', say: '', next: target });
  wbChanged();
  storyWbRender();
}
// 工作台卡片折叠状态：默认收起；新添加/复制的卡片自动展开。
// 按 kind:id 记录“已展开”，不写进草稿/设置；重新载入/新建/换章节时随 storyWb 对象自动清空。
function wbExpandedSet() {
  if (!storyWb) return new Set();
  if (!storyWb.expanded) storyWb.expanded = new Set();
  return storyWb.expanded;
}
function wbExpandedKey(kind, id) { return kind + ':' + id; }
/** 清理已不在当前草稿里的 expanded 记录（删除/撤销/重做/重新载入后调用） */
function wbPruneExpanded(wb) {
  const cur = wb || storyWb;
  if (!cur || !cur.expanded) return;
  const nodes = new Set(((cur.draft && cur.draft.nodes) || []).map((n) => wbExpandedKey('node', n.id)));
  const endings = new Set(((cur.draft && cur.draft.endings) || []).map((e) => wbExpandedKey('ending', e.id)));
  for (const k of Array.from(cur.expanded)) {
    if (!nodes.has(k) && !endings.has(k)) cur.expanded.delete(k);
  }
}
function wbScrollToCard(kind, id) {
  try {
    const body = storyUi && storyUi.wbBody;
    if (!body) return;
    const attr = kind === 'ending' ? 'ending' : 'node';
    const el = Array.from(body.querySelectorAll('[data-' + attr + ']')).find((x) => x.dataset && x.dataset[attr] === id);
    if (el && typeof el.scrollIntoView === 'function') el.scrollIntoView({ block: 'start' });
  } catch { /* ignore */ }
}
function wbIsExpanded(kind, id) { return wbExpandedSet().has(wbExpandedKey(kind, id)); }
function wbSetExpanded(kind, id, on) {
  const s = wbExpandedSet();
  const k = wbExpandedKey(kind, id);
  if (on) s.add(k); else s.delete(k);
}
function wbToggleExpanded(kind, id) {
  wbSetExpanded(kind, id, !wbIsExpanded(kind, id));
  storyWbRender();
}
function wbSetSectionExpanded(kind, ids, on) {
  (ids || []).forEach((id) => wbSetExpanded(kind, id, on));
  storyWbRender();
}
function wbPreviewText(v, max) {
  const s = String(v == null ? '' : v).replace(/\s+/g, ' ').trim();
  if (!s) return '';
  const m = max || 80;
  return s.length > m ? (s.slice(0, m) + '…') : s;
}
function wbNodeCard(n, idx) {
  const d = storyWb.draft;
  const card = wbMake('div', 'wb-card');
  card.dataset.node = n.id;
  const expanded = wbIsExpanded('node', n.id);
  if (!expanded) card.classList.add('wb-collapsed');
  const hd = wbMake('div', 'wb-row wb-hdrow');
  const nodeDrag = wbDragHandle('按住拖动调整段落顺序（也有上移/下移按钮）');
  hd.appendChild(nodeDrag);
  wbBindDragHandle(nodeDrag, 'node', { id: n.id });
  hd.appendChild(wbBtn(expanded ? '▾' : '▸', expanded ? '收起该段' : '展开该段（查看/编辑正文、表情、场景图、选项）', () => wbToggleExpanded('node', n.id)));
  hd.appendChild(wbMake('span', 'wb-tag', '段 ' + n.id));
  if (n.id === d.start) hd.appendChild(wbMake('span', 'wb-dim', '起始段'));
  hd.appendChild(wbMake('span', 'wb-dim', (n.pages || []).length + ' 屏' + ((n.choices || []).length ? ' · ' + n.choices.length + ' 选项' : '')));
  hd.appendChild(wbMake('span', 'wb-sp'));
  hd.appendChild(wbBtn('上移', '上移该段', () => { if (idx > 0) { const a = d.nodes; [a[idx - 1], a[idx]] = [a[idx], a[idx - 1]]; wbChanged(); storyWbRender(); } }));
  hd.appendChild(wbBtn('下移', '下移该段', () => { if (idx < d.nodes.length - 1) { const a = d.nodes; [a[idx + 1], a[idx]] = [a[idx], a[idx + 1]]; wbChanged(); storyWbRender(); } }));
  hd.appendChild(wbBtn('复制', '复制该段', () => storyWbDupNode(idx)));
  hd.appendChild(wbBtn('删除', '删除该段（引用它的地方会校验报错）', () => storyWbDelNode(idx)));
  card.appendChild(hd);
  if (!expanded) {
    const preview = wbPreviewText((n.pages || []).join(' / '), 84);
    const meta = [];
    if (n.expr) meta.push('表情 ' + n.expr);
    if (n.bg) meta.push('场景图 ' + n.bg);
    if (n.next && !(n.choices || []).length) meta.push('下一段 ' + n.next);
    card.appendChild(wbMake('div', 'wb-collapsed-preview', '正文：' + (preview || '（空）') + (meta.length ? ' · ' + meta.join(' · ') : '')));
    return card;
  }
  n.pages.forEach((p, pi) => {
    const pr = wbMake('div', 'wb-page');
    const ph = wbMake('div', 'wb-row');
    ph.appendChild(wbMake('span', 'wb-pill wb-pill-page', '第 ' + (pi + 1) + ' 屏'));
    if (n.pages.length > 1) {
      ph.appendChild(wbBtn('删除此屏', '删除这一屏', () => { wbPushUndo(true); n.pages.splice(pi, 1); if (!n.pages.length) n.pages.push(''); wbChanged(); storyWbRender(); }));
    }
    pr.appendChild(ph);
    const ta = wbTextArea(p, (v) => { n.pages[pi] = v; wbChanged(); }, n.pages.length > 1 ? 2 : 3, n.pages.length > 1 ? '这一屏的文字（「」里的台词会跳口型）' : '正文 / 旁白 /「她的台词」；多屏请点「添加一屏」');
    pr.appendChild(ta);
    const qrow = wbMake('div', 'wb-row');
    const quoteBtn = wbBtn('「」台词', '给当前光标所在的文本框插入「」：选中文字包成「…」，没选中就插入「」并把光标放中间（焦点在选项/结局台词栏时作用于该栏；只有「」里的台词会动嘴）', () => {
      const ae = document.activeElement;
      const target = wbIsQuoteTarget(ae) ? ae : ta;
      wbApplyQuote(target, null, () => { try { target.dispatchEvent(new Event('input', { bubbles: true })); } catch { /* ignore */ } });
    });
    // 让按钮不抢走输入框焦点：点按钮时仍能拿到刚才聚焦的选项/结局台词栏
    quoteBtn.addEventListener('mousedown', (e) => { try { e.preventDefault(); } catch { /* ignore */ } });
    qrow.appendChild(quoteBtn);
    qrow.appendChild(wbBtn('＋ 添加一屏', '把这一段分成多屏（点一下翻一屏）', () => { wbPushUndo(true); n.pages.push(''); wbChanged(); storyWbRender(); }));
    pr.appendChild(qrow);
    card.appendChild(pr);
  });
  const opts = wbMake('div', 'wb-row');
  opts.appendChild(wbMake('span', 'wb-lab', '保持表情'));
  const exVal = (typeof n.expr === 'string') ? n.expr : '__keep';
  opts.appendChild(wbSelect(wbExprOptions(true), exVal, (v) => { n.expr = (v === '__keep') ? undefined : v; wbChanged(); }, '从这个段起持续保持的表情（不写=沿用；清除=清掉）；也可选「预设 · 名字」（表情微调里的预设：只保持参数值、不播放动作）'));
  opts.appendChild(wbMake('span', 'wb-lab', '场景图'));
  const bgVal = (typeof n.bg === 'string') ? n.bg : '__keep';
  const hasImgs = !!(storyImgItems && storyImgItems.length);
  opts.appendChild(wbSelect(wbBgOptions(true), bgVal, (v) => { n.bg = (v === '__keep') ? undefined : v; wbChanged(); }, hasImgs ? '从这个段起切换场景图（图片库里的名字）' : '图片库还没有图片：先点顶部「图片库…」导入场景图'));
  if (!hasImgs) opts.appendChild(wbMake('span', 'wb-dim', '图片库为空：点顶部「图片库…」导入场景图'));
  card.appendChild(opts);
  if (!n.choices || !n.choices.length) {
    const nr = wbMake('div', 'wb-row');
    nr.appendChild(wbMake('span', 'wb-lab', '下一段'));
    nr.appendChild(wbSelect(wbNextOptions(d, false), (typeof n.next === 'string' && n.next) ? n.next : '__auto', (v) => { n.next = (v === '__auto') ? undefined : v; wbChanged(); }, '不写=按顺序接下一段'));
    card.appendChild(nr);
  } else {
    card.appendChild(wbMake('div', 'wb-dim', '这个段有分支选项：走哪个选项由下方决定（「下一段」不使用）'));
  }
  const cs = wbMake('div', 'wb-choices');
  const chd = wbMake('div', 'wb-row');
  chd.appendChild(wbMake('span', 'wb-pill wb-pill-choice', '分支选项'));
  if (!n.choices.length) chd.appendChild(wbMake('span', 'wb-dim', '不添加 = 普通段'));
  chd.appendChild(wbBtn('＋ 添加选项', '只有添加了选项的段才是分支点（讲完最后一屏才出选项）', () => storyWbAddChoice(n)));
  cs.appendChild(chd);
  (n.choices || []).forEach((c, ci) => {
    const cr = wbMake('div', 'wb-choice');
    const r1 = wbMake('div', 'wb-row');
    const chDrag = wbDragHandle('按住拖动调整选项顺序');
    r1.appendChild(chDrag);
    wbBindDragHandle(chDrag, 'choice', { nodeId: n.id, index: ci });
    r1.appendChild(wbTextInput(c.label, (v) => { c.label = v; wbChanged(); }, { className: 'wb-grow', placeholder: '选项文字' }));
    r1.appendChild(wbMake('span', 'wb-lab', '羁绊'));
    r1.appendChild(wbNumInput(c.bond, (v) => { c.bond = Number(v) || 0; wbChanged(); }, { title: '这个选项加的羁绊（可负）', min: -99, max: 99 }));
    r1.appendChild(wbSelect(wbExprOptions(false), c.expr || '', (v) => { c.expr = v; wbChanged(); }, '选这个选项时闪一下的表情；也可选「预设 · 名字」（只闪参数值，不播放预设动作）'));
    r1.appendChild(wbBtn('删选项', '删除这个选项', () => { wbPushUndo(true); n.choices.splice(ci, 1); wbChanged(); storyWbRender(); }));
    cr.appendChild(r1);
    const r2 = wbMake('div', 'wb-row');
    r2.appendChild(wbTextInput(c.say, (v) => { c.say = v; wbChanged(); }, { className: 'wb-grow', placeholder: '她的台词（可留空）' }));
    r2.appendChild(wbMake('span', 'wb-lab', '去往'));
    r2.appendChild(wbSelect(wbNextOptions(d, true), c.next || '', (v) => { c.next = v; wbChanged(); }, '选这个选项后去哪个段落/结局'));
    cr.appendChild(r2);
    cs.appendChild(cr);
  });
  card.appendChild(cs);
  return card;
}
function wbEndingCard(e, idx) {
  const d = storyWb.draft;
  const card = wbMake('div', 'wb-card');
  card.dataset.ending = e.id;
  const expanded = wbIsExpanded('ending', e.id);
  if (!expanded) card.classList.add('wb-collapsed');
  const hd = wbMake('div', 'wb-row wb-hdrow');
  const endDrag = wbDragHandle('按住拖动调整结局顺序');
  hd.appendChild(endDrag);
  wbBindDragHandle(endDrag, 'ending', { id: e.id });
  hd.appendChild(wbBtn(expanded ? '▾' : '▸', expanded ? '收起该结局' : '展开该结局（查看/编辑标题、表情、台词、正文）', () => wbToggleExpanded('ending', e.id)));
  hd.appendChild(wbMake('span', 'wb-tag', '结局 ' + e.id));
  hd.appendChild(wbMake('span', 'wb-dim', wbPreviewText(e.title || '未命名', 16)));
  hd.appendChild(wbMake('span', 'wb-sp'));
  hd.appendChild(wbBtn('删除', '删除这个结局（引用它的选项/段会校验报错）', () => {
    if (!window.confirm('删除结局「' + (e.title || e.id) + '」？')) return;
    wbPushUndo(true);
    if (storyWb.expanded) storyWb.expanded.delete(wbExpandedKey('ending', e.id));
    d.endings.splice(idx, 1);
    wbChanged();
    storyWbRender();
  }));
  card.appendChild(hd);
  if (!expanded) {
    const txt = wbPreviewText(e.text, 84);
    const meta = [];
    if (e.expr) meta.push('表情 ' + e.expr);
    if (e.say) meta.push('台词 ' + wbPreviewText(e.say, 28));
    card.appendChild(wbMake('div', 'wb-collapsed-preview', '正文：' + (txt || '（空）') + (meta.length ? ' · ' + meta.join(' · ') : '')));
    return card;
  }
  const r1 = wbMake('div', 'wb-row');
  r1.appendChild(wbMake('span', 'wb-lab', '标题'));
  r1.appendChild(wbTextInput(e.title, (v) => { e.title = v; wbChanged(); }, { className: 'wb-grow', placeholder: '结局标题' }));
  r1.appendChild(wbMake('span', 'wb-lab', '表情'));
  r1.appendChild(wbSelect(wbExprOptions(false), e.expr || '', (v) => { e.expr = v; wbChanged(); }, '进入结局时闪一下的表情；也可选「预设 · 名字」（只闪参数值，不播放预设动作）'));
  card.appendChild(r1);
  const r2 = wbMake('div', 'wb-row');
  r2.appendChild(wbMake('span', 'wb-lab', '台词'));
  r2.appendChild(wbTextInput(e.say, (v) => { e.say = v; wbChanged(); }, { className: 'wb-grow', placeholder: '结局台词（可留空）' }));
  card.appendChild(r2);
  card.appendChild(wbTextArea(e.text, (v) => { e.text = v; wbChanged(); }, 3, '结局正文（可多段换行）'));
  return card;
}
function storyWbRender() {
  const ui = storyUi;
  const wb = storyWb;
  if (!ui || !ui.wbBody || !wb) return;
  wbPruneExpanded(wb);
  const body = ui.wbBody;
  const sc = body.scrollTop || 0;
  body.innerHTML = '';
  const d = wb.draft;
  // 章节信息
  const head = wbMake('div', 'wb-card');
  const r1 = wbMake('div', 'wb-row');
  r1.appendChild(wbMake('span', 'wb-lab', '标题'));
  r1.appendChild(wbTextInput(d.title, (v) => { d.title = v; wbChanged(); }, { className: 'wb-grow', placeholder: '章节标题' }));
  head.appendChild(r1);
  const r2 = wbMake('div', 'wb-row');
  r2.appendChild(wbMake('span', 'wb-lab', '起始段'));
  r2.appendChild(wbSelect((d.nodes || []).map((n) => ({ value: n.id, label: n.id })), d.start || '', (v) => { d.start = v; wbChanged(); }, '从哪一段开始'));
  r2.appendChild(wbMake('span', 'wb-lab', '默认结局阈值'));
  r2.appendChild(wbNumInput(d.goodAt, (v) => { d.goodAt = (v === '') ? undefined : Number(v); wbChanged(); }, { title: '羁绊达到该值走 good，否则 normal（默认 9）', min: 0 }));
  r2.appendChild(wbMake('span', 'wb-dim', '没写结局的末段按羁绊走 good / normal'));
  head.appendChild(r2);
  body.appendChild(head);
  // 段落
  const sec = wbMake('div', 'wb-sec wb-sec-node');
  sec.appendChild(wbMake('span', 'wb-sec-t', '段落（按顺序排列；默认收起，点 ▸ 展开；没有选项的段会自动接下一段）'));
  sec.appendChild(wbBtn('＋ 添加段落', '在最后添加一个新段落', () => storyWbAddNode()));
  sec.appendChild(wbBtn('全部展开', '展开所有段落卡片（方便批量编辑）', () => wbSetSectionExpanded('node', (d.nodes || []).map((x) => x.id), true)));
  sec.appendChild(wbBtn('全部收起', '收起所有段落卡片（快速浏览长章节）', () => wbSetSectionExpanded('node', (d.nodes || []).map((x) => x.id), false)));
  body.appendChild(sec);
  (d.nodes || []).forEach((n, idx) => body.appendChild(wbNodeCard(n, idx)));
  // 结局
  const esec = wbMake('div', 'wb-sec wb-sec-ending');
  esec.appendChild(wbMake('span', 'wb-sec-t', '结局（至少保留 good / normal 作兜底；默认收起，点 ▸ 展开）'));
  esec.appendChild(wbBtn('＋ 添加结局', '添加一个结局', () => storyWbAddEnding()));
  esec.appendChild(wbBtn('全部展开', '展开所有结局卡片', () => wbSetSectionExpanded('ending', (d.endings || []).map((x) => x.id), true)));
  esec.appendChild(wbBtn('全部收起', '收起所有结局卡片', () => wbSetSectionExpanded('ending', (d.endings || []).map((x) => x.id), false)));
  body.appendChild(esec);
  (d.endings || []).forEach((e, idx) => body.appendChild(wbEndingCard(e, idx)));
  const err = storyValidate(storyWbBuildChapter(d));
  storyWbSetStatus(err ? ('✗ ' + err) : '✓ 格式正确，可以保存', !!err);
  storyWbRenderInfo();
  storyWbUpdateUndoBtns();
  body.scrollTop = sc;
}

// ---------------- 场景图应用（淡入淡出） ----------------
function storySceneBgReset() {
  const ui = storyUi;
  if (!ui) return;
  clearTimeout(ui.sceneTimer);
  ui.sceneUrl = '';
  ui.sceneIdx = -1;
  if (ui.sceneBg) ui.sceneBg.style.display = 'none';
  for (const el of (ui.sceneLayers || [])) { try { el.classList.remove('on'); el.style.backgroundImage = ''; } catch { /* ignore */ } }
}
function applyStorySceneBg(url, instant) {
  const ui = storyUi;
  if (!ui || !ui.sceneBg) return;
  const u = String(url || '');
  if ((ui.sceneUrl || '') === u) return;
  const layers = ui.sceneLayers || [];
  const show = () => {
    const ui2 = storyUi;
    if (!ui2 || !ui2.sceneBg) return;
    if ((ui2.sceneUrl || '') === u) return;
    if (!u) {
      ui2.sceneUrl = '';
      ui2.sceneIdx = -1;
      for (const el of layers) el.classList.remove('on');
      clearTimeout(ui2.sceneTimer);
      ui2.sceneTimer = setTimeout(() => {
        if (storyUi && !storyUi.sceneUrl && storyUi.sceneBg) storyUi.sceneBg.style.display = 'none';
      }, instant ? 0 : 360);
      return;
    }
    let nextIdx = (ui2.sceneIdx == null || ui2.sceneIdx < 0) ? 0 : (ui2.sceneIdx === 0 ? 1 : 0);
    const next = layers[nextIdx];
    const prev = (ui2.sceneIdx != null && ui2.sceneIdx >= 0) ? layers[ui2.sceneIdx] : null;
    if (!next) return;
    next.style.backgroundImage = 'linear-gradient(rgba(6,8,14,.42), rgba(4,6,11,.72)), url("' + u.replace(/"/g, '%22') + '")';
    ui2.sceneBg.style.display = 'block';
    if (instant) {
      try { next.style.transition = 'none'; } catch { /* ignore */ }
      next.classList.add('on');
      if (prev && prev !== next) prev.classList.remove('on');
      try { void next.offsetWidth; next.style.transition = ''; } catch { /* ignore */ }
    } else {
      try { void next.offsetWidth; } catch { /* ignore */ }
      next.classList.add('on');
      if (prev && prev !== next) prev.classList.remove('on');
    }
    ui2.sceneIdx = nextIdx;
    ui2.sceneUrl = u;
    clearTimeout(ui2.sceneTimer);
  };
  if (instant) { show(); return; }
  if (!u) { show(); return; }   // 清除：直接走淡出（不要用 Image 加载空 URL）
  try {
    const existing = storySceneImgCache.get(u);
    if (existing && existing.complete && existing.naturalWidth > 0) { show(); return; }
    const img = new Image();
    img.onload = show;
    img.onerror = () => { console.warn('[story] 场景图加载失败：' + u); };
    img.src = u;
    storySceneImgCache.set(u, img);
    if (storySceneImgCache.size > 40) { try { storySceneImgCache.delete(storySceneImgCache.keys().next().value); } catch { /* ignore */ } }
  } catch { show(); }
}
/** 剧情当前保持的场景图（raw = 图片名）：空 = 回默认背景；解析不到也回默认背景 */
function storySetBg(raw) {
  let url = '';
  try {
    const s = String(raw == null ? '' : raw).trim();
    if (s) {
      const it = storyImgFind(s);
      if (it && it.url) url = it.url;
      else if (storyImgLoaded) console.warn('[story] 图片库里没有这张场景图：' + s);
    }
  } catch { /* ignore */ }
  applyStorySceneBg(url);
}
function storyPreloadBgName(name) {
  try {
    const s = String(name || '').trim();
    if (!s) return;
    const it = storyImgFind(s);
    if (!it || !it.url) return;
    if (!storySceneImgCache.has(it.url)) {
      const img = new Image(); img.src = it.url;
      storySceneImgCache.set(it.url, img);
      if (storySceneImgCache.size > 40) { try { storySceneImgCache.delete(storySceneImgCache.keys().next().value); } catch { /* ignore */ } }
    }
  } catch { /* ignore */ }
}
function storyPreloadNextBgs(node) {
  try {
    const d = storyData();
    if (!d || !node) return;
    const targets = [];
    if (Array.isArray(node.choices)) for (const c of node.choices) if (c && c.next && d.nodes[c.next]) targets.push(c.next);
    const nx = storyNextTarget(node);
    if (nx && d.nodes[nx]) targets.push(nx);
    for (const id of targets) {
      const n = d.nodes[id];
      if (n && typeof n.bg === 'string') storyPreloadBgName(n.bg);
    }
  } catch { /* ignore */ }
}

function refreshChapterSel() {
  if (!storyUi || !storyUi.chapterSel) return;
  const list = storyCatalog();
  const cur = story ? story.chapter : storyChapterId;
  storyUi.chapterSel.innerHTML = list.map((c) =>
    '<option value="' + c.id + '"' + (c.id === cur ? ' selected' : '') + '>' + c.title + '</option>').join('');
}

function storyValidate(data) {
  if (!data || typeof data !== 'object') return '不是 JSON 对象';
  if (!data.nodes || typeof data.nodes !== 'object') return '缺少 nodes';
  const ids = Object.keys(data.nodes);
  if (!ids.length) return 'nodes 是空的';
  const badEndRef = (fromId, t) => {
    const eid = t.slice(4);
    if (!eid || !data.endings || !data.endings[eid]) return '节点 ' + fromId + ' 指向了不存在的结局：' + t;
    return '';
  };
  const badNext = (fromId, nxt) => {
    if (typeof nxt !== 'string') return '节点 ' + fromId + ' 的 next 应该是字符串';
    const t = nxt.trim();
    if (!t || t === 'end') return '';
    if (t.indexOf('end:') === 0) return badEndRef(fromId, t);
    return data.nodes[t] ? '' : '节点 ' + fromId + ' 指向了不存在的 next：' + t;
  };
  for (const id of ids) {
    const n = data.nodes[id];
    if (!n || typeof n !== 'object') return '节点 ' + id + ' 不是对象';
    if (Array.isArray(n.text)) {
      if (!n.text.length) return '节点 ' + id + ' 的 text 数组是空的';
      for (const t of n.text) if (typeof t !== 'string') return '节点 ' + id + ' 的 text 数组应该全是字符串';
    } else if (typeof n.text !== 'string') {
      return '节点 ' + id + ' 缺少 text';
    }
    if (n.choices != null && !Array.isArray(n.choices)) return '节点 ' + id + ' 的 choices 应该是数组';
    if (n.choices) {
      for (const c of n.choices) {
        if (!c || typeof c.label !== 'string' || typeof c.next !== 'string') return '节点 ' + id + ' 的选项缺少 label/next';
        const ct = c.next.trim();
        if (ct.indexOf('end:') === 0) { const ee = badEndRef(id, ct); if (ee) return ee; }
        else if (ct !== 'end' && !data.nodes[ct]) return '节点 ' + id + ' 指向了不存在的 next：' + c.next;
      }
    }
    if (n.next != null) {
      const e = badNext(id, n.next);
      if (e) return e;
    }
    if (n.expr != null && typeof n.expr !== 'string') return '节点 ' + id + ' 的 expr 应该是字符串';
    if (n.bg != null && typeof n.bg !== 'string') return '节点 ' + id + ' 的 bg 应该是字符串';
  }
  if (data.endings) {
    for (const k of Object.keys(data.endings)) {
      if (!data.endings[k] || typeof data.endings[k].text !== 'string') return '结局 ' + k + ' 缺少 text';
    }
  } else {
    return '缺少 endings';
  }
  if (data.start && !data.nodes[data.start]) return 'start 指向了不存在的节点：' + data.start;
  return '';
}

// 简单剧本格式（.txt / .md），方便手写或让 AI 直接输出：
// // 注释（整行忽略）
// #title 标题
// #start n1
// @n1
// 旁白/台词每一行一段（一屏）
// ---                     分屏：同一节点里一屏一屏点过去（讲完最后一屏才出选项/下一段）
// -> n2                   显式下一段（或 -> end:结局id / -> end）；不写就按书写顺序接下一段
// > 选项文字 | 羁绊 | 表情 | 她的台词 | 下一个节点（或 end:结局id）
// 只有写了 > 的节点才会出现选项（分支点）；不写 > 的节点讲完就自动接下一段
// #ending good 结局名 | 表情 | 台词
// 结局正文……
function storyParseDsl(text) {
  const out = { title: '未命名章节', start: '', nodes: {}, endings: {} };
  const lines = String(text || '').replace(/\r\n/g, '\n').split('\n');
  let node = null;      // 当前节点 id
  let ending = null;    // 当前结局 id
  let curText = [];
  let pages = [];
  let locked = false;   // 出现过 > 或 -> 之后，后面的文字不再接收（文字都写在它们前面）
  const pendingText = () => pages.length > 0 || curText.some((x) => x.trim() !== '');
  const splitPage = () => {
    const s = curText.join('\n').trim();
    curText = [];
    if (s !== '') pages.push(s);
  };
  const finalizeNode = () => {
    if (!node) return;
    if (!pendingText()) { curText = []; pages = []; return; }
    const s = curText.join('\n').trim();
    curText = [];
    if (s !== '' || !pages.length) pages.push(s);
    const obj = out.nodes[node];
    obj.text = pages.length > 1 ? pages.slice() : (pages[0] || '');
    pages = [];
  };
  const flushEnding = () => {
    if (!ending) return;
    out.endings[ending] = out.endings[ending] || { title: ending, text: '', expr: '', say: '' };
    if (curText.length) out.endings[ending].text = curText.join('\n').trim();
    curText = [];
  };
  for (const raw of lines) {
    const line = raw.replace(/\s+$/, '');
    const t = line.trim();
    if (t.indexOf('//') === 0) continue;                 // 注释
    if (!t) { if (node || ending) curText.push(''); continue; }
    if (t.indexOf('#title') === 0) { out.title = t.slice(6).trim() || out.title; continue; }
    if (t.indexOf('#start') === 0) { out.start = t.slice(6).trim(); continue; }
    if (t.indexOf('#goodAt') === 0) { const gv = Number(t.slice(7).trim()); if (isFinite(gv)) out.goodAt = gv; continue; }
    if (node && !locked && t.indexOf('#expr') === 0) { out.nodes[node].expr = t.slice(5).trim(); continue; }
    if (node && !locked && t.indexOf('#bg') === 0) { out.nodes[node].bg = t.slice(3).trim(); continue; }
    if (t.indexOf('#ending') === 0) {
      finalizeNode(); flushEnding(); node = null; ending = null; pages = []; locked = false;
      const parts = t.slice(7).split('|').map((x) => x.trim());
      const head = parts[0].split(/\s+/);
      ending = head[0] || 'ending';
      out.endings[ending] = { title: head.slice(1).join(' ') || ending, text: '', expr: parts[1] || '', say: parts[2] || '' };
      continue;
    }
    if (t.charAt(0) === '@') {
      finalizeNode(); flushEnding(); ending = null; pages = []; locked = false;
      node = t.slice(1).trim();
      out.nodes[node] = { text: '' };
      curText = [];
      continue;
    }
    if (t === '---') {                                    // 分屏
      if (node && !locked) splitPage();
      else if (ending) curText.push('');
      continue;
    }
    if (t.indexOf('->') === 0) {                          // 线性下一段 / 结局
      if (node && !locked) {
        finalizeNode();
        out.nodes[node].next = t.slice(2).trim();
        locked = true;
      }
      continue;
    }
    if (t.charAt(0) === '>') {
      if (!node) continue;
      if (!locked) { finalizeNode(); locked = true; }
      const parts = t.slice(1).split('|').map((x) => x.trim());
      const label = parts[0] || '继续';
      const next = parts[4] || (out.nodes[label] ? label : '');
      if (!Array.isArray(out.nodes[node].choices)) out.nodes[node].choices = [];
      out.nodes[node].choices.push({
        label: label,
        bond: Number(parts[1] || 0) || 0,
        expr: parts[2] || '',
        say: parts[3] || '',
        next: next || (out.start || Object.keys(out.nodes)[0]),
      });
      continue;
    }
    if (node && locked) continue;                         // -> / > 之后不再收文字
    curText.push(line);
  }
  finalizeNode(); flushEnding();
  if (!out.start) out.start = Object.keys(out.nodes)[0] || 'n1';
  return out;
}

/** 剧情数据 → 剧本格式（.md/.txt）文本（与 storyParseDsl 往返兼容；// 注释会被忽略） */
function storyToDsl(data) {
  if (!data || typeof data !== 'object') return '';
  const out = [];
  const oneLine = (s) => String(s == null ? '' : s).replace(/\r?\n/g, ' ').trim();
  const cell = (s) => oneLine(s).replace(/\|/g, '｜');
  // 正文行如果以保留符号开头，加一个零宽空格转义，避免被解析成指令
  const safeLine = (s) => {
    const str = String(s == null ? '' : s);
    return /^\s*(\/\/|@|>|->|---|#title\b|#start\b|#ending\b|#goodAt\b)/.test(str) ? '\u200b' + str : str;
  };
  out.push('// 由桌面宠物剧情模式导出（剧本格式；// 开头的行是注释，导入时忽略）');
  out.push('#title ' + oneLine(data.title || '未命名章节'));
  if (data.start) out.push('#start ' + oneLine(data.start));
  if (data.goodAt != null && isFinite(Number(data.goodAt))) out.push('#goodAt ' + Number(data.goodAt));
  out.push('');
  const nodes = data.nodes || {};
  for (const id of Object.keys(nodes)) {
    const n = nodes[id] || {};
    out.push('@' + oneLine(id));
    if (typeof n.expr === 'string') out.push('#expr' + (n.expr.trim() ? ' ' + oneLine(n.expr) : ''));
    if (typeof n.bg === 'string') out.push('#bg' + (n.bg.trim() ? ' ' + oneLine(n.bg) : ''));
    const pages = Array.isArray(n.text) ? n.text : [n.text == null ? '' : n.text];
    pages.forEach((pg, i) => {
      if (i > 0) out.push('---');
      const lines = String(pg == null ? '' : pg).split(/\r?\n/);
      for (const ln of lines) out.push(safeLine(ln));
    });
    if (typeof n.next === 'string' && n.next.trim()) out.push('-> ' + oneLine(n.next));
    if (Array.isArray(n.choices)) {
      for (const c of n.choices) {
        if (!c) continue;
        out.push('> ' + cell(c.label || '继续') + ' | ' + (Number(c.bond) || 0) + ' | ' + cell(c.expr || '') + ' | ' + cell(c.say || '') + ' | ' + cell(c.next || ''));
      }
    }
    out.push('');
  }
  const endings = data.endings || {};
  for (const id of Object.keys(endings)) {
    const e = endings[id] || {};
    out.push('#ending ' + oneLine(id) + ' ' + cell(e.title || id) + ' | ' + cell(e.expr || '') + ' | ' + cell(e.say || ''));
    const lines = String(e.text == null ? '' : e.text).split(/\r?\n/);
    for (const ln of lines) out.push(safeLine(ln));
    out.push('');
  }
  return out.join('\n').replace(/\n{3,}/g, '\n\n').trimEnd() + '\n';
}

function storyImport(text, nameHint) {
  let data;
  const raw = String(text == null ? '' : text);
  try {
    if (typeof text !== 'string') data = text;
    else if (raw.trim().charAt(0) === '{') data = JSON.parse(raw);
    else data = storyParseDsl(raw);
  } catch (e) { return { ok: false, error: '解析失败：' + e.message }; }
  const err = storyValidate(data);
  if (err) return { ok: false, error: err };
  const name = String(data.title || nameHint || ('自定义' + (Object.keys(storyCustomAll()).length + 1))).slice(0, 40);
  const all = storyCustomAll();
  all[name] = data;
  try { KV.set(STORY_CUSTOM_KEY, JSON.stringify(all)); } catch (e) { return { ok: false, error: '存不下了（剧情太大）' }; }
  refreshChapterSel();
  storyChapterId = 'custom:' + name;
  try { KV.set('pet.story.chapter', storyChapterId); } catch { /* ignore */ }
  if (story) storySwitchChapter(storyChapterId);
  return { ok: true, name: name };
}

function storyDeleteCustom() {
  const msg = (t) => { if (storyUi) storyUi.step.textContent = t; };
  const id = story ? story.chapter : storyChapterId;
  if (!id || id.indexOf('custom:') !== 0) { msg('当前不是自定义章节'); return; }
  const name = id.slice(7);
  const all = storyCustomAll();
  delete all[name];
  try { KV.set(STORY_CUSTOM_KEY, JSON.stringify(all)); } catch { /* ignore */ }
  storyChapterId = 'evening';
  try { KV.set('pet.story.chapter', 'evening'); } catch { /* ignore */ }
  if (story) storySwitchChapter('evening');
  refreshChapterSel();
  msg('已删除自定义章节：' + name);
}

function storyExportFmtSaved() {
  try { return KV.get('pet.story.exportFmt') === 'json' ? 'json' : 'md'; } catch { return 'md'; }
}function storyExportFormat() {
  try {
    const el = storyUi && storyUi.box && storyUi.box.querySelector('#storyExportFmt');
    if (el) return el.value === 'json' ? 'json' : 'md';
  } catch { /* ignore */ }
  return storyExportFmtSaved();
}
function storyDownload(name, content, mime) {
  const blob = new Blob([content], { type: mime });
  const a = document.createElement('a');
  a.href = URL.createObjectURL(blob);
  a.download = name;
  document.body.appendChild(a);
  a.click();
  setTimeout(() => { URL.revokeObjectURL(a.href); a.remove(); }, 800);
}

function storyExport() {
  const d = storyData();
  if (!d) return;
  try {
    const isJson = storyExportFormat() === 'json';
    storyDownload('剧情-' + (d.title || '自定义') + '.' + (isJson ? 'json' : 'md'),
      isJson ? JSON.stringify(d, null, 2) : storyToDsl(d),
      isJson ? 'application/json' : 'text/markdown;charset=utf-8');
    if (storyUi) storyUi.step.textContent = isJson
      ? '已导出当前章节 JSON（备份/修改用；写新故事请用「导出模板」）'
      : '已导出当前章节剧本（.md）；改完再「导入剧情」即可';
  } catch (e) {
    if (storyUi) storyUi.step.textContent = '导出失败';
  }
}

/** 可编辑的剧情模板 JSON（字段说明放在 _说明 里，导入时会被忽略） */
function storyTemplateJson() {
  return JSON.stringify({
    _说明: [
      '剧情模板（JSON）：导入时 _说明 会被忽略，可以删掉无关项。',
      'title: 章节名；start: 起始节点 id；goodAt(可选): 默认结局的羁绊阈值（默认 9，够则 good，否则 normal）',
      'nodes: { 节点id: { text: 字符串 或 字符串数组(多屏), choices(可选): [{label,bond,expr,say,next}], next(可选): 节点id 或 "end:结局id" } }',
      '没有 choices 的节点：有 next 就跳 next，否则按书写顺序接下一个节点；只有写了 choices 的节点才会出现选项',
      '有 choices 的节点如果 text 是多屏：讲完最后一屏才显示选项',
      '节点 expr(可选,字符串): 持续保持的表情（模型表情名/标签，或 "preset:预设名" 使用「表情微调」预设——只写参数值、不播放预设动作）；写 "" 清除；整个字段不写 = 沿用上一个保持的',
      '节点 bg(可选,字符串): 场景图（图片库里的图片名）；写 "" 清除回默认背景；不写 = 沿用上一张；图片不存在会回退默认背景',
      '选项/结局里的 expr 是「闪一下」；节点级 expr 是一直保持到改/清除/退出剧情',
      'endings: { 结局id: { title, text, expr, say } }；请保留 good 和 normal 两个兜底结局',
      'expr 可写表情名，或「表情控制」里给表情设的标签（如 脸红）；写错/不存在会静默跳过',
    ],
    title: '我的章节',
    start: 's1',
    goodAt: 9,
    nodes: {
      s1: { text: ['第一屏旁白或台词。', '第二屏（点继续翻屏）。'], next: 's2' },
      s2: { text: '普通段：没有 choices，也没有 next，所以按书写顺序接到下面 s3。', expr: '脸红' },
      s3: {
        text: '分支点：这一段讲完（最后一屏）才会出现下面的选项。（这里沿用 s2 保持的「脸红」）',
        choices: [
          { label: '选项 A：温柔地回答', bond: 2, expr: '脸红', say: '她害羞地笑了。', next: 's4' },
          { label: '选项 B：敷衍地回答', bond: 0, expr: '', say: '', next: 'end:good' },
        ],
      },
      s4: { text: 'A 线的后续剧情……（清除保持的表情）', expr: '', next: 'end:normal' },
    },
    endings: {
      good: { title: '好结局', text: '这里写好结局的正文。', expr: '脸红', say: '谢谢你。' },
      normal: { title: '普通结局', text: '这里写普通结局的正文。', expr: '', say: '' },
    },
  }, null, 2) + '\n';
}

/** 可编辑的剧情模板（.md 剧本格式；// 是注释，导入时忽略） */
function storyTemplateMd() {
  return [
    '// ============ 剧情模板（桌面宠物 · 剧情模式） ============',
    '// 用法：复制/照着改 → 另存为 .md 或 .txt → 剧情界面右上角 ⋯ → 导入剧情',
    '// 写法速查：',
    '//   @段名                 开一段；没写选项的段按书写顺序自动接下一段（点对话框任意处继续）',
    '//   > 文字 | 羁绊 | 表情 | 她的台词 | 下一段',
    '//                         只有写了 > 的节点才是分支点：讲完这一段的最后一屏才在右边出选项',
    '//   ---                   单独一行：把同一段分成多屏，点一下翻一屏',
    '//   -> 段名 / -> end:结局id',
    '//                         单独一行：显式指定下一段或结局；不写就按书写顺序接下一段',
    '//   #ending 结局id 结局名 | 表情 | 她的台词',
    '//                         开一个结局，结局正文从下一行开始写',
    '//   #goodAt 9             可选：没写结局时按羁绊走默认结局的阈值（默认 9）',
    '//   #expr 表情名          可选：从这个节点起「持续保持」这个表情（不写则沿用上一个；#expr 留空 = 清除）',
    '//   #expr preset:预设名   可选：保持「表情微调」里的预设（只写参数值、不播放预设动作；预设名按当前模型）',
    '//                         选项/结局里的「表情」栏是「闪一下」，这里是一直保持到改/清除/退出',
    '//   #bg 图片名            可选：从这个节点起切换场景图（先在 ⋯ → 图片库 导入图片；不写沿用；#bg 留空 = 清除回默认背景）',
    '//   // 开头是注释，不会当成剧情文字',
    '//   表情 expr 填本模型可用的表情名，或「表情控制」里给表情设的标签（如 脸红）；或留空',
    '#title 我的章节',
    '#start s1',
    '',
    '// —— 第一段：线性推进（没写 >，讲完自动接下一段）——',
    '@s1',
    '【旁白】这里写第一屏的旁白。',
    '可以换行把这一段写长一点。',
    '',
    '「第一屏她的话。」',
    '---',
    '「第二屏她的话。」',
    '// 上面的 --- 把 s1 分成两屏：点一下继续翻到这一屏；讲完最后一屏才会接下一段',
    '',
    '@s2',
    '#expr 脸红',
    '【旁白】第二段：没有选项也没有 ->，所以自动接到下面的 s3。',
    '// #expr 脸红 = 从这里起持续保持「脸红」，直到被清除（下面 s4b 的 #expr 留空就是清除）',
    '可以在这里写一小段铺垫……',
    '',
    '// —— 分支点：这一段讲完（最后一屏）才会出现下面的选项 ——',
    '@s3',
    '【旁白】到了要选择的地方。',
    '「你打算怎么做？」',
    '',
    '> 选项 A：温柔地回答 | 2 | 脸红 | 她害羞地笑了。 | s4a',
    '> 选项 B：敷衍地回答 | 0 | 屑屑眼 | 她有点不高兴。 | s4b',
    '',
    '@s4a',
    '【旁白】A 线的后续剧情……',
    '-> end:good',
    '',
    '@s4b',
    '#expr',
    '【旁白】B 线的后续剧情……',
    '-> end:normal',
    '',
    '// —— 结局 ——',
    '#ending good 好结局 | 脸红 | 谢谢你。',
    '这里写好结局的正文。',
    '',
    '可以写多段。',
    '',
    '#ending normal 普通结局 |  | ',
    '这里写普通结局的正文。',
    '',
  ].join('\n');
}

function storyExportTemplate() {
  try {
    const isJson = storyExportFormat() === 'json';
    storyDownload('剧情模板.' + (isJson ? 'json' : 'md'),
      isJson ? storyTemplateJson() : storyTemplateMd(),
      isJson ? 'application/json' : 'text/markdown;charset=utf-8');
    if (storyUi) storyUi.step.textContent = '已导出剧情模板（' + (isJson ? '.json：用编辑器改字段；照着改完 → 导入剧情' : '.md：照着改完 → 导入剧情') + '）';
  } catch (e) {
    if (storyUi) storyUi.step.textContent = '导出模板失败';
  }
}

function storyAiPrompt() {
  const isDafeiyu = !!(modelProfile && modelProfile.id === 'dafeiyu');
  const who = isDafeiyu
    ? '桌面宠物"大肥鱼"（一只蓝发鲸鱼女仆，性格：温柔、有点屑、会撒娇、容易害羞）'
    : '桌面宠物"' + (modelFileName || '她') + '"';
  const exprs = expressionNames();
  const exprChoices = (() => {
    try {
      return exprs.map((n) => {
        const tag = exprTagGet(modelFileName, n) || '';
        return (tag && tag !== n) ? (tag + ' / ' + n) : n;
      }).filter(Boolean).join(' / ');
    } catch { return exprs.join(' / '); }
  })();
  const exprLine = exprs.length
    ? '5. expr 只能从这些选（表情名，或「表情控制」里设的标签；照抄，别翻译）：' + exprChoices + '；或留空'
    : '5. 这套模型没有表情文件，expr 一律留空';
  const presetNames = (() => {
    try { return (typeof tunePresets !== 'undefined' && tunePresets) ? Object.keys(tunePresets).filter(Boolean) : []; } catch { return []; }
  })();
  const ex1 = exprs[0] || '';
  const ex2 = exprs[1] || ex1;
  return [
    '你是视觉小说（galgame）编剧。请为' + who + '写一段短篇剧情。',
    '',
    '只输出一个 JSON 对象，不要任何解释或代码块标记。格式：',
    '{',
    '  "title": "章节名（4~8 字）",',
    '  "start": "n1",',
    '  "nodes": {',
    '    "n1": { "text": ["第一屏旁白/她的台词", "第二屏（点继续翻屏）"], "next": "n2" },',
    '    "n2": { "text": "铺垫段（不写 choices；不写 next 就按节点书写顺序自动接下一段）" },',
    '    "n3": { "text": "分支点：这段讲完最后一屏才会显示选项", "choices": [',
    '        { "label": "选项文字", "bond": 2, "expr": "' + ex1 + '", "say": "她的一句回应（可留空）", "next": "n4" },',
    '        { "label": "选项文字", "bond": 1, "expr": "", "say": "", "next": "end:good" }',
    '      ] },',
    '    "n4": { "text": "分支后续段", "next": "end:normal" }',
    '  },',
    '  "endings": {',
    '    "good": { "title": "结局名", "text": "结局文本", "expr": "' + ex2 + '", "say": "" },',
    '    "normal": { "title": "结局名", "text": "结局文本", "expr": "", "say": "" }',
    '  }',
    '}',
    '',
    '要求：',
    '1. 8~14 个节点、2~4 个结局。像 galgame：大部分节点**不要写 choices**（读者点一下一段一段往下读），只在 2~3 个关键时刻写 choices（每次 2~3 个选项，每个选项给不同 bond）。',
    '2. 没有 choices 的节点：有 next 就跳到 next；没写 next 就按书写顺序接下一个节点；最后一个节点没写 next 会按羁绊走默认结局。',
    '3. text 可以是字符串，也可以是字符串数组（一屏一个元素，点一下翻一屏；讲完最后一屏才出选项/走 next）。next 用 "end:<结局id>" 指向结局。',
    '4. 想让某个表情持续保持（例如好几段里一直脸红）：在节点对象里加 "expr": "表情名/标签"；想清除就写 "expr": ""；不写则沿用上一个节点保持的（选项/结局里的 expr 只是闪一下，不会持续）。' + (presetNames.length ? ('节点 expr 还可以写 "preset:预设名" 使用「表情微调」预设（只保持参数、不播放动作；仅在节点级有效；当前有：' + presetNames.join(' / ') + '）。') : ''),
    '5. 想切换场景图：在节点对象里加 "bg": "图片库里的图片名"；想回默认背景就写 "bg": ""；不写则沿用上一张（图不存在会静默回退默认背景）。',
    exprLine,
    '7. 主题：深夜（她陪你熬夜、窗外、想睡又不想睡）',
    '8. 中文，温馨日常，避免直白暴力；台词口语化，带一点小动作描写',
  ].join('\n');
}

function storyFontCss() {
  const f = STORY_FONTS.find((x) => x.id === storyFont.family);
  return (f && f.css) || '';
}

function applyStoryFont() {
  if (!storyUi) return;
  const fam = storyFontCss();
  const st = storyUi.text.style;
  st.fontFamily = fam || '';
  st.fontSize = (Number(storyFont.size) || 13.5) + 'px';
  st.lineHeight = String(Number(storyFont.line) || 1.75);
  // 选项和章节栏也跟着用同一字体（字号略小）
  storyUi.box.style.fontFamily = fam || '';
  storyUi.choices.querySelectorAll('button').forEach((b) => { b.style.fontFamily = fam || ''; });
}

function storySave() {
  if (!story) return;
  try {
    KV.set(storyProgressKey(), JSON.stringify({
      node: story.node, page: story.page || 0, score: story.score, done: story.done, pos: story.pos, ending: story.ending,
      chapter: story.chapter, log: Array.isArray(story.log) ? story.log.slice(-120) : [],
      expr: story.expr || null,
      bg: story.bg || null,
      reply: story.reply || null,
    }));
  } catch { /* ignore */ }
}
function storyLoadProgress() {
  const base = {};
  try {
    // 旧版本的单 key 存档迁移到"傍晚"章节
    const legacy = KV.get('pet.story.v1');
    if (legacy) {
      const eveningKey = STORY_PROGRESS_PREFIX + 'evening';
      if (!KV.get(eveningKey)) KV.set(eveningKey, legacy);
      KV.del('pet.story.v1');
    }
    const raw = KV.get(STORY_PROGRESS_PREFIX + storyChapterId);
    return raw ? JSON.parse(raw) : base;
  } catch { return base; }
}

function storyFinishTyping() {
  if (!story || !storyUi) return;
  if (storyTypeTimer) { clearInterval(storyTypeTimer); storyTypeTimer = null; }
  talkingUntil = 0;
  story.shown = true;
  storyUi.text.textContent = story.full;
  storyBuildChoices();
}

function storyType(text, done, speakAll) {
  const ui = storyBuildUi();
  story.full = text;
  storyLogPush(text);
  // 剧情台词口型：
  // - 页面文本只让「」里的她的话动嘴，旁白不动嘴；
  // - 选项的「她的台词」整句都由她说（speakAll=true）；
  // - 每句按「固定说话时长 / 自动 4.5 字/秒」计算，不再按打字速度（以前 18ms/2 字导致嘴只动几十毫秒）。
  const quoteRanges = [];
  try {
    if (speakAll) {
      if (!isSilentText(text)) quoteRanges.push({ start: 0, end: String(text).length, ms: talkMsForText(text), started: false });
    } else {
      const req = /「([^」]*)」/g;
      let mq;
      while ((mq = req.exec(String(text)))) {
        if (!isSilentText(mq[1])) {
          quoteRanges.push({ start: mq.index, end: mq.index + mq[0].length, ms: talkMsForText(mq[1]), started: false });
        }
      }
    }
  } catch { /* ignore */ }
  talkingUntil = 0;
  story.shown = false;
  if (storyTypeTimer) { clearInterval(storyTypeTimer); storyTypeTimer = null; }
  ui.text.textContent = '';
  let i = 0;
  storyTypeTimer = setInterval(() => {
    if (!story || !storyUi) { clearInterval(storyTypeTimer); storyTypeTimer = null; return; }
    i += 2;
    storyUi.text.textContent = text.slice(0, i);
    try {
      for (const q of quoteRanges) {
        if (!q.started && i >= q.start - 2) {
          q.started = true;
          talkingUntil = Math.max(talkingUntil, performance.now() + Math.max(120, q.ms || 600));
        }
      }
    } catch { /* ignore */ }
    if (i >= text.length) {
      clearInterval(storyTypeTimer);
      storyTypeTimer = null;
      story.shown = true;
      if (done) done();
    }
  }, 18);
}

function storyLogEntryLabel(e, i) {
  if (e.kind === 'ending') return '结局：' + (e.title || e.ending || '');
  const d = storyData();
  const ids = d ? Object.keys(d.nodes) : [];
  const idx = e.node ? ids.indexOf(e.node) + 1 : 0;
  return '第 ' + (idx > 0 ? idx : '?') + ' / ' + (ids.length || '?') + ' 段' + (e.total > 1 ? ' · ' + ((e.page || 0) + 1) + '/' + e.total : '');
}

/** 记一条「回顾」：每显示一屏就记；同一屏重复显示（恢复进度/重绘）不重复记；最多保留最近 120 条 */
function storyLogPush(text) {
  if (!story) return;
  const log = Array.isArray(story.log) ? story.log : (story.log = []);
  let entry;
  if (story.done) {
    const d = storyData();
    const e = d && d.endings ? d.endings[story.ending] : null;
    entry = { kind: 'ending', ending: story.ending || '', title: (e && e.title) || story.ending || '', text: String(text == null ? '' : text) };
  } else {
    entry = { kind: 'node', node: story.node || '', page: story.page || 0, total: (story.pages || []).length || 1, text: String(text == null ? '' : text) };
  }
  const last = log[log.length - 1];
  if (last && last.kind === entry.kind && last.node === entry.node && last.page === entry.page && last.ending === entry.ending) { last.text = entry.text; return; }
  log.push(entry);
  if (log.length > 120) log.splice(0, log.length - 120);
}

function storyLogRender() {
  const ui = storyUi;
  if (!ui || !ui.logList) return;
  const log = (story && Array.isArray(story.log)) ? story.log : [];
  ui.logList.innerHTML = '';
  if (!log.length) {
    const d = document.createElement('div');
    d.style.cssText = 'color:#7f95b3;font-size:12px';
    d.textContent = '还没有剧情文本。';
    ui.logList.appendChild(d);
    return;
  }
  log.forEach((e) => {
    const item = document.createElement('div');
    item.className = 'log-item';
    const meta = document.createElement('div');
    meta.className = 'log-meta';
    meta.textContent = storyLogEntryLabel(e);
    const body = document.createElement('div');
    body.className = 'log-text';
    body.textContent = e.text || '';
    item.appendChild(meta);
    item.appendChild(body);
    ui.logList.appendChild(item);
  });
}

function storyLogShow() {
  const ui = storyUi;
  if (!ui || !ui.log) return;
  try { storyImgLibHide(); } catch { /* ignore */ }
  storyLogRender();
  ui.log.style.display = 'flex';
  try { ui.logList.scrollTop = ui.logList.scrollHeight; } catch { /* ignore */ }
}

function storyLogHide() {
  if (storyUi && storyUi.log) storyUi.log.style.display = 'none';
}

function storyLogToggle() {
  if (!storyUi || !storyUi.log) return;
  if (storyUi.log.style.display === 'flex' || storyUi.log.style.display === 'block') storyLogHide(); else storyLogShow();
}

function storyNodePages(node) {
  if (!node) return [''];
  if (Array.isArray(node.text)) {
    const arr = node.text.map((s) => String(s == null ? '' : s));
    return arr.length ? arr : [''];
  }
  return [String(node.text == null ? '' : node.text)];
}

function storyCurrentNode() {
  const d = storyData();
  return (d && story && story.node) ? d.nodes[story.node] : null;
}

/** 没有 choices 时的下一段：显式 next > 按书写顺序的下一个节点 > ''（按羁绊走默认结局） */
function storyNextTarget(node) {
  const d = storyData();
  if (!d || !node) return '';
  if (typeof node.next === 'string' && node.next.trim()) return node.next.trim();
  const ids = Object.keys(d.nodes);
  const i = ids.indexOf(story.node);
  if (i >= 0 && i + 1 < ids.length) return ids[i + 1];
  return '';
}

function storyCanGoBack() { return !!(story && Array.isArray(story.past) && story.past.length); }

/** 记一个回退点（当前屏的状态；只在本局内存里，重进/换章/再玩一次清空） */
function storyPushPast() {
  if (!story) return;
  if (!Array.isArray(story.past)) story.past = [];
  story.past.push({
    node: story.node, page: story.page || 0, score: story.score || 0,
    expr: story.expr || null,
    bg: story.bg || null,
    logLen: Array.isArray(story.log) ? story.log.length : 0,
  });
  if (story.past.length > 200) story.past.splice(0, story.past.length - 200);
}

function storyBackButton() {
  const b = document.createElement('button');
  b.className = 'story-back';
  b.textContent = '回退';
  b.title = '回到上一段 / 上一屏（本局有效）';
  if (!storyCanGoBack()) b.disabled = true;
  b.addEventListener('click', (e) => { try { e.stopPropagation(); } catch { /* ignore */ } if (!b.disabled) storyGoBack(); });
  return b;
}

/** 回退：恢复上一屏的节点/屏/羁绊，并把回顾截回当时；本局有效 */
function storyGoBack() {
  if (!story || !storyUi) return false;
  if (!storyCanGoBack()) return false;
  if (storyTypeTimer) { clearInterval(storyTypeTimer); storyTypeTimer = null; }
  talkingUntil = 0;
  const snap = story.past.pop();
  story.reply = null;
  story.score = Number(snap.score) || 0;
  story.done = false;
  story.ending = null;
  story.expr = (typeof snap.expr === 'string' && snap.expr) ? snap.expr : null;
  storySetExpr(story.expr || '');
  story.bg = (typeof snap.bg === 'string' && snap.bg) ? snap.bg : null;
  storySetBg(story.bg || '');
  if (Array.isArray(story.log) && typeof snap.logLen === 'number') {
    const keep = Math.max(0, Math.min(snap.logLen, story.log.length));
    story.log = story.log.slice(0, keep);
  }
  storyLogHide();
  const d = storyData();
  if (!d || !d.nodes[snap.node]) return false;
  storyEnterNode(snap.node, snap.page);
  return true;
}

function storyEndingButtons() {
  const ui = storyUi;
  if (!ui) return;
  ui.choices.innerHTML = '';
  const b1 = document.createElement('button');
  b1.textContent = '再玩一次';
  b1.addEventListener('click', () => {
    const ch = storyData();
    if (!ch || !story) return;
    story.score = 0; story.done = false; story.ending = null; story.log = []; story.past = [];
    story.expr = null; storySetExpr(''); clearFlashExpression();
    story.bg = null; storySetBg('');
    storyNode(ch.start || Object.keys(ch.nodes)[0]);
  });
  const b2 = document.createElement('button');
  b2.textContent = '退出剧情';
  b2.addEventListener('click', () => exitStoryMode());
  ui.choices.appendChild(b1);
  ui.choices.appendChild(b2);
  if (storyCanGoBack()) {
    const row = document.createElement('div');
    row.className = 'story-actions';
    row.appendChild(storyBackButton());
    ui.choices.appendChild(row);
  }
}

function storyOnLastPage() {
  return !(story && Array.isArray(story.pages) && (story.page || 0) + 1 < story.pages.length);
}

function storyBuildChoices() {
  const ui = storyUi;
  if (!ui) return;
  ui.choices.innerHTML = '';
  // 选项的「她的台词」：先显示她的回复，点继续/对话框再进入下一段（或结局）
  if (story.reply) {
    const row = document.createElement('div');
    row.className = 'story-actions';
    row.appendChild(storyBackButton());
    const b = document.createElement('button');
    b.textContent = '继续 ▸';
    b.className = 'story-continue';
    b.title = '点这里或对话框任意处继续';
    b.addEventListener('click', (e) => { try { e.stopPropagation(); } catch { /* ignore */ } storyAdvance(); });
    row.appendChild(b);
    ui.choices.appendChild(row);
    return;
  }
  // 有选项的段如果分了多屏：先把最后一屏讲完，才显示选项（前面的屏只给「继续 ▸」）
  if (story.waiting && story.waiting.length && storyOnLastPage()) {
    story.waiting.forEach((c) => {
      const b = document.createElement('button');
      b.textContent = c.label;
      b.addEventListener('click', () => storyChoose(c));
      ui.choices.appendChild(b);
    });
    const row = document.createElement('div');
    row.className = 'story-actions';
    row.appendChild(storyBackButton());
    ui.choices.appendChild(row);
    return;
  }
  if (story.done) { storyEndingButtons(); return; }
  // 线性推进（这段没有选项或还没到最后一屏）：[回退] [继续 ▸]；点继续或点对话框任意处都能继续
  const row = document.createElement('div');
  row.className = 'story-actions';
  row.appendChild(storyBackButton());
  const b = document.createElement('button');
  b.textContent = '继续 ▸';
  b.className = 'story-continue';
  b.title = '点这里或对话框任意处继续';
  b.addEventListener('click', (e) => { try { e.stopPropagation(); } catch { /* ignore */ } storyAdvance(); });
  row.appendChild(b);
  ui.choices.appendChild(row);
}

/** 推进：翻下一屏 / 接下一段 / 显式 next / 默认结局；有选项时必须点选项（不推进） */
function storyAdvance() {
  if (!story || !storyUi) return false;
  if (story.done) return false;
  if (story.reply) {
    if (!story.shown) { storyFinishTyping(); return true; }
    return storyChoiceReplyDone();
  }
  const pages = story.pages || [];
  const morePages = (story.page || 0) + 1 < pages.length;
  // 只有「最后一屏 + 有选项」才必须点选项；有选项的段前面几屏仍可继续翻屏
  if (!morePages && story.waiting && story.waiting.length) return false;
  if (!story.shown) { storyFinishTyping(); return true; }
  if (morePages) {
    storyPushPast();
    story.page++;
    storyType(pages[story.page], () => storyBuildChoices());
    storySave();
    return true;
  }
  const target = storyNextTarget(storyCurrentNode());
  if (!target || target === 'end') { storyPushPast(); storyEnding(null); return true; }
  if (target.indexOf('end:') === 0) { storyPushPast(); storyEnding(target.slice(4)); return true; }
  storyPushPast();
  storyNode(target);
  return true;
}

function storyChoose(c) {
  if (!story) return;
  storyPushPast();
  story.score += c.bond || 0;
  try { gainBond(c.bond || 0); } catch { /* ignore */ }
  if (c.expr) { try { flashStoryExpr(c.expr, 2400); } catch { /* ignore */ } }
  story.waiting = null;
  const next = (typeof c.next === 'string') ? c.next : '';
  const say = (typeof c.say === 'string') ? c.say.trim() : '';
  if (storyUi) storyUi.bond.textContent = '羁绊 +' + story.score;
  if (say) {
    // 选项的「她的台词」：先展示回复，再继续到下一段/结局（与手机端一致）
    story.reply = { text: say, next };
    storySave();
    storyType(say, () => storyBuildChoices(), true);
    return;
  }
  story.node = next;
  storySave();
  if (next.indexOf('end:') === 0) storyEnding(next.slice(4));
  else if (next === 'end') storyEnding(null);
  else storyNode(next);
}
/** 选项「她的台词」播完：按选项的 next 进入下一段/结局（进入选择时已 storyPushPast，回退仍回原段） */
function storyChoiceReplyDone() {
  if (!story || !story.reply) return false;
  const next = story.reply.next;
  story.reply = null;
  if (typeof next === 'string' && next.indexOf('end:') === 0) { storyEnding(next.slice(4)); return true; }
  if (next === 'end' || !next) { storyEnding(null); return true; }
  storyNode(next);
  return true;
}

/** 设置剧情「持续保持」的表情（raw：表情名或标签；空 = 清除）；解析不到就跳过 */
/** 取「表情微调」预设的纯参数值：只接受有限数字；忽略 motion（剧情不使用预设动作） */
function storyPresetPartsRaw(name) {
  try {
    if (typeof tunePresets === 'undefined' || !tunePresets || !name) return null;
    const p = tunePresets[name];
    if (!p) return null;
    const parts = (typeof presetParts === 'function') ? presetParts(p) : { vals: (p && p.vals) || p };
    const vals = parts && parts.vals && typeof parts.vals === 'object' ? parts.vals : null;
    if (!vals) return null;
    const out = {};
    for (const id of Object.keys(vals)) {
      const n = Number(vals[id]);
      if (Number.isFinite(n)) out[id] = n;
    }
    return Object.keys(out).length ? out : null;
  } catch { return null; }
}
/** 解析剧情 expr：普通表情名/标签（exp3）优先；否则 preset:名字 / 同名预设（节点保持、选项/结局闪一下共用） */
function storyResolveExpr(raw) {
  const s = String(raw == null ? '' : raw).trim();
  if (!s) return null;
  if (s.indexOf('preset:') === 0) {
    const nm = s.slice(7).trim();
    const vals = nm ? storyPresetPartsRaw(nm) : null;
    return vals ? { kind: 'preset', name: nm, vals } : null;
  }
  const name = resolveExprName(s);
  if (name) return { kind: 'expr', name };
  const vals = storyPresetPartsRaw(s);
  if (vals) return { kind: 'preset', name: s, vals };
  return null;
}
/** 选项/结局的「闪一下」：普通表情走 flashExpression；预设则临时覆盖参数（不播放动作） */
function flashStoryExpr(raw, ms) {
  if (!raw) return false;
  const r = storyResolveExpr(raw);
  if (!r) return false;
  // 新一次选项/结局闪一下先收掉上一轮临时层（含标准表情/预设），避免旧闪层继续盖新内容
  try { clearFlashExpression(); } catch { /* ignore */ }
  if (r.kind === 'expr') {
    try { flashExpression(r.name, ms); } catch { /* ignore */ }
    return true;
  }
  if (r.kind === 'preset') {
    storyFlashPreset = { name: r.name, vals: r.vals, until: performance.now() + Math.max(100, Number(ms) || 2400) };
    return true;
  }
  return false;
}

/** 剧情预设每帧写参数：节点「保持」+ 选项/结局临时闪一下；同一参数先合并再写一次（避免眼睛被乘两次） */
function applyStoryPresetVals(core, mouthBusy) {
  if (!core) return;
  try {
    let flash = null;
    if (typeof storyFlashPreset !== 'undefined' && storyFlashPreset) {
      if (performance.now() >= storyFlashPreset.until) storyFlashPreset = null;
      else flash = storyFlashPreset;
    }
    const base = (typeof storyPresetVals !== 'undefined' && storyPresetVals && storyPresetVals.vals) ? storyPresetVals.vals : null;
    if (!base && !(flash && flash.vals)) return;
    // 临时闪一下优先于节点保持（选完选项/进结局先看到它，2.4s 后回到节点预设）
    const vals = base ? Object.assign({}, base) : {};
    if (flash && flash.vals) Object.assign(vals, flash.vals);
    for (const id of Object.keys(vals)) {
      const v = Number(vals[id]);
      if (!Number.isFinite(v)) continue;
      if (mouthBusy && (id === 'ParamMouthOpenY' || id === 'ParamMouthForm')) continue;   // 说话/口型时让口型系统驱动嘴
      const i = core.getParameterIndex(id);
      if (i < 0) continue;
      if (id === 'ParamEyeLOpen' || id === 'ParamEyeROpen') {
        const cur = core.getParameterValueByIndex(i);
        core.setParameterValueByIndex(i, cur * v, 1);   // 眯/闭眼也保留眨眼（只乘一次）
      } else {
        core.setParameterValueByIndex(i, v, 1);
      }
    }
  } catch { /* ignore */ }
}
function storySetExpr(raw) {
  let resolved = '';
  let preset = null;
  try {
    const r = storyResolveExpr(raw);
    if (r) { if (r.kind === 'expr') resolved = r.name; else preset = r; }
  } catch { resolved = ''; preset = null; }
  storyExpr = resolved || '';
  storyPresetVals = preset ? { name: preset.name, vals: preset.vals } : null;
  if (storyExpr) { try { ensureExprLoaded(storyExpr); } catch { /* ignore */ } }
}

function storyEnterNode(id, page) {
  const d = storyData();
  if (!d) { exitStoryMode(); return; }
  const node = d.nodes[id];
  if (!node) { storyEnding(); return; }
  story.node = id;
  story.reply = null;
  story.pages = storyNodePages(node);
  story.page = Math.max(0, Math.min(story.pages.length - 1, Number(page) || 0));
  story.waiting = Array.isArray(node.choices) && node.choices.length ? node.choices.slice() : null;
  // 节点级 expr：持续保持的表情。有写就更新（'' = 清除），没写就沿用上一个保持的
  if (typeof node.expr === 'string') {
    const wanted = node.expr.trim();
    story.expr = wanted || null;
    storySetExpr(wanted);
  }
  // 节点级 bg：场景图（图片库里的名字）。有写就换/清除，没写沿用上一张
  if (typeof node.bg === 'string') {
    const wantedBg = node.bg.trim();
    story.bg = wantedBg || null;
    storySetBg(wantedBg);
  }
  try { storyPreloadNextBgs(node); } catch { /* ignore */ }
  const ids = Object.keys(d.nodes);
  const stepIdx = ids.indexOf(id) + 1;
  storyUi.step.textContent = '第 ' + stepIdx + ' / ' + ids.length + ' 段' + (story.pages.length > 1 ? ' · ' + (story.page + 1) + '/' + story.pages.length : '');
  storyUi.bond.textContent = '羁绊 +' + story.score;
  storyType(story.pages[story.page] || '', () => storyBuildChoices());
  storySave();
}

function storyNode(id, page) { storyEnterNode(id, page); }

function storyEnding(endingId) {
  const d = storyData();
  if (!d) { exitStoryMode(); return; }
  let id = endingId;
  if (!id) {
    id = story.score >= (d.goodAt || 9) ? 'good' : 'normal';
  }
  const ends = (d && d.endings) || {};
  const fbTitle = id === 'good' ? '好结局' : (id === 'normal' ? '普通结局' : (id || '结局'));
  const e = ends[id] || ends.normal || ends.good || ends[Object.keys(ends)[0]] || { title: fbTitle, text: '', expr: '', say: '' };
  story.done = true;
  story.ending = id;
  story.node = 'end';
  story.reply = null;
  story.waiting = null;
  story.page = 0;
  story.pages = [];
  storySave();
  if (storyUi) {
    storyUi.step.textContent = '结局：' + (e.title || id);
    storyUi.bond.textContent = '羁绊 +' + story.score;
  }
  storyType(e.text, () => {
    const ui = storyUi;
    if (!ui) return;
    storyEndingButtons();
    try {
      if (e.expr) flashStoryExpr(e.expr, 2600);
      /* 剧情模式下不冒气泡（对话框已经承载文本） */
    } catch { /* ignore */ }
  });
  storySave();
}

function startStoryMode(pos, chapterId) {
  const d = storyData();
  if (!d) { say('剧情数据没加载', 3000); return false; }
  if (story) return true;
  if (chatSession) chatClose();   // 进剧情即关聊天（不同时开两层）
  if (storyTypeTimer) { clearInterval(storyTypeTimer); storyTypeTimer = null; }
  clearDshExpression();   // 进剧情前把 DSH 挂的"加载/工具表情"清掉，别让剧情里顶着它
  clearFlashExpression(); // 进剧情前把之前「闪一下」的临时表情收掉（避免带进剧情/和剧情表情叠）
  // 剧情模式不做鼠标视线追踪/发呆漫游/悬停歪头：进场立即回正（不改用户保存的滑杆值，退出恢复）
  try { gazeTarget.x = 0; gazeTarget.y = 0; gaze.x = 0; gaze.y = 0; tiltTarget = 0; hoverSince = 0; } catch { /* ignore */ }
  storyPrev = { framing: framing, zoom: zoom };
  if (chapterId) storyChapterId = chapterId;
  const chapter = storyData();
  if (!chapter) { say('这个章节找不到', 3000); storyPrev = null; return false; }
  const saved = storyLoadProgress();
  story = {
    chapter: storyChapterId,
    node: (saved && saved.node) || chapter.start || Object.keys(chapter.nodes)[0],
    page: 0,
    pages: [],
    score: (saved && saved.score) || 0,
    done: !!(saved && saved.done),
    pos: pos || (saved && saved.pos) || 0.5,
    typeTimer: null, full: '', shown: false, waiting: null, ending: (saved && saved.ending) || null,
    log: (saved && Array.isArray(saved.log)) ? saved.log.slice(-120) : [],
    past: [],
    expr: (saved && typeof saved.expr === 'string') ? saved.expr : null,
    bg: (saved && typeof saved.bg === 'string') ? saved.bg : null,
    reply: (saved && saved.reply && typeof saved.reply.text === 'string') ? saved.reply : null,
  };
  storySetExpr(story.expr || '');
  storySetBg(story.bg || '');
  framing = 'bust';
  zoom = Math.max(1, Math.min(1.15, zoom));
  layout();
  setIgnore(false);
  setPanel(false);
  loadStoryBg();
  const ui = storyBuildUi();
  applyStoryBg();
  try { storySceneBgReset(); } catch { /* ignore */ }
  try { storySetBg(story.bg || ''); } catch { /* ignore */ }
  ui.backdrop.style.display = 'block';
  ui.frame.style.display = 'block';
  ui.box.style.display = 'block';
  if (bubbleEl) bubbleEl.classList.remove('show');
  try { if (statusEl) statusEl.style.display = 'none'; } catch { /* ignore */ }
  applyStoryFont();
  if (story.done) storyEnding(story.ending);
  else if (story.reply) { storyType(story.reply.text, () => storyBuildChoices(), true); }
  else storyNode(story.node, saved && saved.page);
  // 单人剧情：不再自动切多人剧场 / 不显示第二模型（进入多人剧场只走「多人剧场」入口）
  console.log('[story] enter pos=' + story.pos + ' node=' + story.node);
  return true;
}

function exitStoryMode() {
  if (!story) return;
  if (storyTypeTimer) { clearInterval(storyTypeTimer); storyTypeTimer = null; }
  talkingUntil = 0;
  multiTyping = null;
  try { multiSpeechClear(); } catch { /* ignore */ }
  try { multiLook = null; } catch { /* ignore */ }
  try { autoExpr = null; } catch { /* ignore */ }   // 退出剧情/多人剧场：清掉 AI 自动挂的表情（回到手动/默认；如薇薇安伞关闭）
  storySetExpr('');
  clearFlashExpression();
  try { storyImgLibHide(); storySceneBgReset(); } catch { /* ignore */ }
  try { if (storyUi && storyUi.wb) storyUi.wb.style.display = 'none'; } catch { /* ignore */ }
  storyWb = null;
  story = null;
  if (storyUi) {
    storyUi.backdrop.style.display = 'none';
    storyUi.frame.style.display = 'none';
    storyUi.box.style.display = 'none';
    storyUi.text.textContent = '';
    storyUi.choices.innerHTML = '';
    try { storyLogHide(); } catch { /* ignore */ }
    if (storyUi.settings) storyUi.settings.style.display = 'none';   // 退出时收起 ⋯ 设置面板，下次进来不自动摊开
  }
  if (storyPrev) { framing = storyPrev.framing; zoom = storyPrev.zoom; storyPrev = null; }
  try { if (statusEl) statusEl.style.display = showStatus ? '' : 'none'; } catch { /* ignore */ }
  layout();
  if (multiStory.on || multiMode) {
    multiChatHide();
    multiShow(false).catch(() => { /* ignore */ });
    multiStory.on = false;
    try { destroyModelB(); } catch { /* ignore */ }   // 退剧场释放第二模型内存
    try { multiStoryRefreshUi(); } catch { /* ignore */ }
  }
  try { if (lastPointerPos) updateHit(lastPointerPos.x, lastPointerPos.y); } catch { /* ignore */ }
  console.log('[story] exit');
}

// ---------------- 鼠标交互 ----------------
let dragging = false;
let moved = 0;
let lastX = 0;
let lastY = 0;
let winDrag = null;   // { x, y }：剧情/聊天模式下拖动窗口

/** 让某个元素可以拖动窗口（标题栏手感；按钮/输入框上不触发） */
function enableWinDrag(el) {
  if (!el) return;
  try { el.style.cursor = 'move'; } catch { /* ignore */ }
  el.addEventListener('pointerdown', (e) => {
    if (e.button !== 0) return;
    if (e.target && e.target.closest && e.target.closest('button,input,select,textarea')) return;
    winDrag = { x: e.screenX, y: e.screenY };
    try { el.setPointerCapture(e.pointerId); } catch { /* ignore */ }
    e.stopPropagation();
  });
  el.addEventListener('pointermove', (e) => {
    if (!winDrag) return;
    const dx = e.screenX - winDrag.x;
    const dy = e.screenY - winDrag.y;
    winDrag.x = e.screenX;
    winDrag.y = e.screenY;
    if (dx || dy) { try { window.petApi.drag(dx, dy); } catch { /* ignore */ } }
  });
  const end = () => { winDrag = null; };
  el.addEventListener('pointerup', end);
  el.addEventListener('pointercancel', end);
}

view.addEventListener('pointerdown', (e) => {
  if (e.button !== 0) return;
  if (multiMode && modelB && modelB.visible) {
    // 多人剧情/多模型模式：点在角色身上 = 选中并拖动该角色；点背景 = 拖动窗口
    const onA = !!(model && Math.abs(e.clientX - model.x) < model.width * 0.5 &&
      e.clientY > model.y - model.height && e.clientY < model.y + 2);
    const onB = !!(modelB && Math.abs(e.clientX - modelB.x) < modelB.width * 0.5 &&
      e.clientY > modelB.y - modelB.height && e.clientY < modelB.y + 2);
    noteInteract();
    if (onA || onB) {
      const which = onB && !onA ? 'B' : 'A';
      multiSel = which;
      try { if (storyUi) { const s = storyUi.box.querySelector('#multiSelSel'); if (s) s.value = which; } } catch { /* ignore */ }
      try {
        if (storyUi && storyUi.step) {
          storyUi.step.textContent = '选中：' + (which === 'B' ? charName('B') : charName('A'));
          clearTimeout(view.__selTip);
          view.__selTip = setTimeout(() => { try { if (storyUi && !multiStory.busy) storyUi.step.textContent = ''; } catch { /* ignore */ } }, 1600);
        }
      } catch { /* ignore */ }
      multiDrag = { which, startX: e.clientX, startY: e.clientY, pos: which === 'B' ? multiPosB : multiPosA, off: which === 'B' ? multiOffB : multiOffA };
      try { view.setPointerCapture(e.pointerId); } catch { /* ignore */ }
      return;
    }
    winDrag = { x: e.screenX, y: e.screenY };
    try { view.setPointerCapture(e.pointerId); } catch { /* ignore */ }
    return;
  }
  if (story || chatSession) {
    // 剧情/聊天模式：拖动画面区域移动窗口（不然窗口钉死在屏幕上，挡住别的页面）
    winDrag = { x: e.screenX, y: e.screenY };
    try { view.setPointerCapture(e.pointerId); } catch { /* ignore */ }
    return;
  }
  const wasSleeping = sleepStage === 'asleep';
  noteInteract();
  if (wasSleeping) return;   // 睡着/打盹时的第一下只负责叫醒
  leftDown = true;
  dragging = true;
  moved = 0;
  lastDragSpeed = 0;
  lastDragAt = performance.now();
  lastX = e.screenX;
  lastY = e.screenY;
  try { view.setPointerCapture(e.pointerId); } catch { /* ignore */ }
  document.body.classList.add('dragging');
  ruaMaybeStart(e);   // 头部区域内 → 开始 0.4 秒长按判定
});

// 指针移动挂在 window 上：鼠标移到设置面板上时 canvas 收不到事件，
// 会导致点击穿透状态卡死（面板变成点击穿透，点哪儿都没反应）。
window.addEventListener('pointermove', (e) => {
  lastPointerMove = performance.now();
  lastPointerPos = { x: e.clientX, y: e.clientY };
  if (!window.__lastPtrLog || performance.now() - window.__lastPtrLog > 8000) {
    window.__lastPtrLog = performance.now();
    console.log('[ptr] ' + Math.round(e.clientX) + ',' + Math.round(e.clientY) + ' screen=' + Math.round(app.screen.width) + 'x' + Math.round(app.screen.height));
  }
  const w = app.screen.width;
  const h = app.screen.height;
  const overPanel = panelOpen && (panelEl.contains(e.target) || (panelSubBox() && panelSubBox().contains(e.target)));

  if (overPanel || multiMouseGazeSuppressed()) {
    // 鼠标在面板上 / 多人剧场：视线回正前方，避免"调完滑条一直盯着某个方向"或干扰 AI 对视
    gazeTarget.x = 0;
    gazeTarget.y = 0;
  } else {
    const c = headCenter();
    const nx = Math.max(-1, Math.min(1, (e.clientX - c.x) / (w * 0.30)));
    const ny = Math.max(-1, Math.min(1, (e.clientY - c.y) / (h * 0.22)));
    gazeTarget.x = nx * gazeGain;
    gazeTarget.y = ny * gazeGain;
  }

  updateHit(e.clientX, e.clientY);
  updateHover();
});

// ---- 状态挂件 / 番茄钟 / 速记 ----
const statusEl = document.getElementById('status');
const noteEl = document.getElementById('note');
const noteText = document.getElementById('noteText');
let showStatus = true;
let sysInfo = { cpu: 0, mem: 0 };
let batteryInfo = { level: 1, charging: false };
let lastToolName = '';
let lastClickAt = 0;
let pomo = { running: false, endAt: 0, minutes: 25, fired: false };

if (window.petApi && window.petApi.onSysInfo) {
  window.petApi.onSysInfo((d) => { if (d) sysInfo = d; });
}
try {
  if (navigator.getBattery) {
    navigator.getBattery().then((b) => {
      const upd = () => { batteryInfo = { level: b.level, charging: b.charging }; };
      upd();
      b.addEventListener('levelchange', upd);
      b.addEventListener('chargingchange', upd);
    }).catch(() => {});
  }
} catch { /* ignore */ }

function fmtClock(ms) {
  const t = Math.max(0, Math.ceil(ms / 1000));
  return String(Math.floor(t / 60)).padStart(2, '0') + ':' + String(t % 60).padStart(2, '0');
}

function dshLine() {
  if (dshPhase === 'thinking') return '思考中';
  if (dshPhase === 'tool') return '运行 ' + (lastToolName || '工具');
  if (dshPhase === 'done') return '完成';
  return '空闲';
}

function renderStatus() {
  if (!statusEl) return;
  if (!showStatus) { statusEl.classList.remove('show'); return; }
  statusEl.classList.add('show');
  const bat = batteryInfo.charging
    ? '⚡' + Math.round(batteryInfo.level * 100) + '%'
    : Math.round(batteryInfo.level * 100) + '%';
  const lines = [
    '<span class="k">DSH</span> ' + escHTML(dshLine()),
    '<span class="k">CPU</span> ' + sysInfo.cpu + '%  <span class="k">内存</span> ' + sysInfo.mem + '%  <span class="k">电量</span> ' + bat,
  ];
  if (pomo.running) lines.push('<span class="tomato">🍅 ' + fmtClock(pomo.endAt - Date.now()) + '</span>');
  statusEl.innerHTML = lines.join('\n');
}
setInterval(renderStatus, 1000);

function startPomo(min) {
  pomo = { running: true, endAt: Date.now() + min * 60000, minutes: min, fired: false };
  say('专注 ' + min + ' 分钟，开始。', 2600);
  renderStatus();
}
function stopPomo() {
  pomo.running = false;
  renderStatus();
}
// 番茄钟到点提醒
setInterval(() => {
  if (!pomo.running || pomo.fired) return;
  if (Date.now() >= pomo.endAt) {
    pomo.fired = true;
    pomo.running = false;
    say('时间到，起来走两步～', 6000);
    try { window.petApi && window.petApi.notify && window.petApi.notify({ title: '番茄钟结束', body: '起来活动一下吧' }); } catch { /* ignore */ }
    renderStatus();
  }
}, 1000);

async function openNote() {
  if (!noteEl) return;
  noteEl.classList.add('show');
  if (noteText) {
    noteText.value = '';
    noteText.placeholder = '读取中…';
    try {
      const r = window.petApi && window.petApi.getMemo ? await window.petApi.getMemo() : null;
      noteText.value = (r && r.ok && r.text) ? r.text : '';
      noteText.placeholder = '随手记点什么…\n\nCtrl+Enter 保存 · Esc 关闭';
    } catch { /* ignore */ }
    noteText.focus();
    noteText.setSelectionRange(noteText.value.length, noteText.value.length);
  }
}
function closeNote() {
  if (noteEl) noteEl.classList.remove('show');
}
async function saveNote() {
  const t = noteText ? noteText.value : '';
  try {
    const r = window.petApi && window.petApi.saveMemo ? await window.petApi.saveMemo(t) : { ok: false };
    say(r && r.ok ? '备忘录已保存。' : '桌面版才能保存哦。', 2400);
  } catch { say('保存失败了…', 2400); }
  closeNote();
}

// ---- 使用说明 ----
const helpEl = document.getElementById('help');

// 极简 markdown → HTML（只支持我们说明书里用到的语法）
function mdToHtml(md) {
  const esc = (t) => t.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
  const inline = (t) => esc(t)
    .replace(/\*\*(.+?)\*\*/g, '<b>$1</b>')
    .replace(/\`([^\`]+)\`/g, '<code>$1</code>');
  const lines = String(md || '').split('\n');
  const out = [];
  let inTable = false;
  let inList = false;
  let inOl = false;          // 有序列表（使用说明里的 1. 2. 3. 步骤）
  let inFence = false;       // ``` 代码块（使用说明里的 JSON / 命令示例）
  let fenceBuf = [];
  const closeAll = () => {
    if (inTable) { out.push('</div>'); inTable = false; }
    if (inList) { out.push('</ul>'); inList = false; }
    if (inOl) { out.push('</ol>'); inOl = false; }
  };
  for (let i = 0; i < lines.length; i++) {
    let line = lines[i];
    if (/^\s*```/.test(line)) {                                // 代码块开/关
      if (!inFence) {
        closeAll();
        inFence = true;
        fenceBuf = [];
      } else {
        out.push('<pre>' + esc(fenceBuf.join('\n')) + '</pre>');
        inFence = false;
        fenceBuf = [];
      }
      continue;
    }
    if (inFence) { fenceBuf.push(line); continue; }
    if (/^\|\s*[-:| ]+\|?\s*$/.test(line)) continue;           // 表格分隔行
    if (/^\|/.test(line)) {                                     // 表格
      if (inList) { out.push('</ul>'); inList = false; }
      if (!inTable) { out.push('<div class="md-table">'); inTable = true; }
      const cells = line.split('|').slice(1, -1).map((c) => '<span>' + inline(c.trim()) + '</span>');
      out.push('<div class="md-tr">' + cells.join('') + '</div>');
      continue;
    }
    closeAll();
    if (/^###\s+/.test(line)) out.push('<h3>' + inline(line.replace(/^###\s+/, '')) + '</h3>');
    else if (/^##\s+/.test(line)) out.push('<h2>' + inline(line.replace(/^##\s+/, '')) + '</h2>');
    else if (/^#\s+/.test(line)) out.push('<h1>' + inline(line.replace(/^#\s+/, '')) + '</h1>');
    else if (/^>\s?/.test(line)) out.push('<blockquote>' + inline(line.replace(/^>\s?/, '')) + '</blockquote>');
    else if (/^\s*-\s+/.test(line)) {
      if (inOl) { out.push('</ol>'); inOl = false; }
      if (!inList) { out.push('<ul>'); inList = true; }
      out.push('<li>' + inline(line.replace(/^\s*-\s+/, '')) + '</li>');
    }
    else if (/^\s*\d+\.\s+/.test(line)) {
      if (inList) { out.push('</ul>'); inList = false; }
      if (!inOl) { out.push('<ol>'); inOl = true; }
      out.push('<li>' + inline(line.replace(/^\s*\d+\.\s+/, '')) + '</li>');
    }
    else if (/^---\s*$/.test(line)) out.push('<hr>');
    else if (line.trim() === '') out.push('');
    else out.push('<p>' + inline(line) + '</p>');
  }
  closeAll();
  if (inFence) out.push('<pre>' + esc(fenceBuf.join('\n')) + '</pre>');   // 未闭合也兜底
  return out.join('');
}

/** 当前模型的参数说明（按皮套实时生成：中文名来自 cdi3，范围/默认来自运行时） */
function buildParamDocMarkdown() {
  try {
    if (!model || !model.internalModel) return null;
    const core = model.internalModel.coreModel;
    const ids = (core && core._parameterIds) ? Array.from(core._parameterIds).map((x) => String(x)) : [];
    if (!ids.length) return null;
    const name = modelFileName || (model.internalModel.settings && model.internalModel.settings.name) || '当前模型';
    const refs = new Set(APP_PARAM_REFS);
    const names = modelParamNames || {};
    const named = ids.filter((id) => names[id]).length;
    const rows = [];
    let refCount = 0;
    for (let i = 0; i < ids.length; i++) {
      const id = ids[i];
      let min = '';
      let max = '';
      let def = '';
      try { min = +core.getParameterMinimumValue(i); } catch { /* ignore */ }
      try { max = +core.getParameterMaximumValue(i); } catch { /* ignore */ }
      try { def = +core.getParameterDefaultValue(i); } catch { /* ignore */ }
      const zh = names[id] || '';
      const used = refs.has(id);
      if (used) refCount++;
      rows.push('| ' + (i + 1) + ' | ' + escHTML(zh || '（无中文名）') + ' | `' + escHTML(id) + '` | ' +
        min + ' ~ ' + max + ' | ' + def + ' | ' + (used ? '★' : '') + ' |');
    }
    return [
      '# ' + name + ' · 参数说明',
      '',
      '> 按**当前皮套**实时生成：中文名来自 `.cdi3.json`，范围 / 默认值来自运行时，★ = 桌宠程序功能会引用的标准参数。',
      '> 用法：设置面板 → 「模型参数（自动）」→ 展开 → 搜索（中文名 / ID 都能搜）→ 拖滑杆即时看效果。',
      '> 手动拖的数值只影响本次运行，不会写进设置。',
      '',
      '统计：**' + ids.length + '** 个参数' +
        (named ? '（' + named + ' 个有中文名）' : '（这个模型没有 cdi3 中文名）') +
        '，其中程序引用 **' + refCount + '** 个（标 ★）。',
      '',
      '| # | 中文名 | 参数 ID | 范围 | 默认 | 用 |',
      '|---|---|---|---|---|---|',
      ...rows,
    ].join('\n');
  } catch { return null; }
}

async function openHelp(fileName) {
  if (!helpEl) return;
  const file = fileName || '使用说明.md';
  const isParam = file === '参数说明.md';
  const title = isParam ? '参数说明' : '使用说明';
  const tEl = document.getElementById('helpTitle');
  if (tEl) tEl.textContent = title;
  helpEl.classList.add('show');
  const body = document.getElementById('helpBody');
  body.innerHTML = '<p>读取中…</p>';
  try {
    let text = '';
    // 「参数说明」：大肥鱼保留静态版（含分组目录 + 更全的 ★ 统计）；
    // 其他模型按当前皮套实时生成（静态文件只在没有模型时兜底）
    if (isParam) {
      const isDafeiyu = (modelProfile && modelProfile.id === 'dafeiyu') || /大肥鱼/.test(modelFileName || '');
      if (!isDafeiyu) text = buildParamDocMarkdown() || '';
    }
    if (!text && window.petApi && window.petApi.getHelp) {
      const r = await window.petApi.getHelp(file);
      if (r && r.ok && r.text) text = r.text;
      else body.innerHTML = '<p style="color:#ff9a9a">没读到文件（' + escHTML(r && r.error ? r.error : 'desk-pet/' + file + ' 不存在') + '）</p>';
    } else if (!text) {
      // 浏览器调试：devserver 的 /doc/ 路由
      const resp = await fetch('/doc/' + encodeURIComponent(file));
      if (resp.ok) text = await resp.text();
      else body.innerHTML = '<p style="color:#ff9a9a">没读到文件（浏览器调试请用 devserver 打开）</p>';
    }
    if (text) body.innerHTML = mdToHtml(text);
  } catch (e) { body.innerHTML = '<p style="color:#ff9a9a">读取失败：' + e.message + '</p>'; }
}
function closeHelp() { if (helpEl) helpEl.classList.remove('show'); }

// ---- 电脑清理 ----
const cleanEl = document.getElementById('clean');
const cleanList = document.getElementById('cleanList');
const cleanTotal = document.getElementById('cleanTotal');
const cleanBarEl = document.getElementById('cleanBar');
const cleanBarFill = document.getElementById('cleanBarFill');
let cleanItems = [];
let cleanScanning = false;   // 扫描中（迟到的进度事件不能覆盖正式列表）
let cleanRows = [];          // 扫描过程中的临时行（名字先出来，大小边扫边填）
let cleanTimer = null;       // 计时器：让用户看到"还在动"
let cleanStartAt = 0;

function fmtSec(ms) { return (Math.max(0, ms) / 1000).toFixed(1) + ' 秒'; }

/** 开始计时 + 显示进度条（kind 是前缀文案，如「扫描中」） */
function startCleanProgress(kind, indeterminate) {
  cleanStartAt = performance.now();
  if (cleanTimer) clearInterval(cleanTimer);
  cleanTimer = setInterval(() => {
    // 面板已经关了 → 停掉，别让它空转（体检发现的定时器泄漏）
    if (!cleanEl || !cleanEl.classList.contains('show')) {
      clearInterval(cleanTimer);
      cleanTimer = null;
      return;
    }
    if (cleanTotal) cleanTotal.textContent = kind + '… ' + ((performance.now() - cleanStartAt) / 1000).toFixed(1) + 's';
  }, 200);
  if (cleanTotal) cleanTotal.textContent = kind + '… 0.0s';
  if (cleanBarEl) {
    cleanBarEl.classList.add('show');
    cleanBarEl.classList.toggle('indet', !!indeterminate);
  }
  if (cleanBarFill && indeterminate) cleanBarFill.style.width = '35%';
  if (cleanBarFill && !indeterminate) cleanBarFill.style.width = '0%';
}

/** 结束计时：label 为空就只清掉进度条 */
function endCleanProgress(label) {
  if (cleanTimer) { clearInterval(cleanTimer); cleanTimer = null; }
  if (cleanBarEl) cleanBarEl.classList.remove('show', 'indet');
  if (cleanBarFill) cleanBarFill.style.width = '0%';
  if (label && cleanTotal) cleanTotal.textContent = label;
}

/** 扫描中的骨架列表：名字先出，大小扫到一个填一个 */
function renderCleanSkeleton(ratio) {
  if (!cleanList) return;
  cleanList.innerHTML = cleanRows.length
    ? cleanRows.map((it) => {
      const known = typeof it.bytes === 'number';
      const right = known
        ? (it.exists ? '<span class="sz">' + fmtSize(it.bytes) + '</span>' : '<span class="none">无</span>')
        : '<span class="none">扫描中…</span>';
      return '<div class="item"><span class="cwrap"><input type="checkbox" disabled> '
        + '<span class="nm">' + escHTML(it.name) + '</span><span class="pth">' + escHTML(it.path || '') + '</span></span>'
        + '<span class="rwrap">' + right + '</span></div>';
    }).join('')
    : '<div class="item">扫描中…</div>';
  if (cleanBarFill && typeof ratio === 'number') cleanBarFill.style.width = Math.round(ratio * 100) + '%';
}

// 主进程逐项推来的进度
try {
  if (window.petApi && window.petApi.onCleanProgress) {
    window.petApi.onCleanProgress((m) => {
      if (!m || !cleanEl || !cleanEl.classList.contains('show')) return;
      if (m.phase === 'start') {
        // 扫描已经结束（正式列表已渲染）时，迟到的事件直接丢弃，
        // 否则会用「骨架」覆盖正式列表，勾选框变成 disabled → 用户会以为"勾不上"
        if (!cleanScanning) return;
        cleanRows = (m.items || []).map((it) => ({ ...it, bytes: null, exists: null }));
        renderCleanSkeleton(0);
      } else if (m.phase === 'item') {
        if (!cleanScanning) return;
        const row = cleanRows.find((r) => r.id === (m.item && m.item.id));
        if (row) { row.bytes = m.item.bytes; row.exists = m.item.exists; }
        renderCleanSkeleton(m.total ? m.index / m.total : undefined);
      } else if (m.phase === 'clean-start') {
        startCleanProgress('清理中（共 ' + (m.total || 0) + ' 项）', false);
      } else if (m.phase === 'clean-item') {
        if (cleanTotal) cleanTotal.textContent = '清理中 ' + m.index + '/' + m.total
          + ' · 已释放 ' + fmtSize(m.freed || 0) + ' · ' + ((m.elapsedMs || 0) / 1000).toFixed(1) + 's';
        if (cleanBarFill) cleanBarFill.style.width = (m.total ? m.index / m.total * 100 : 0) + '%';
      }
    });
  }
} catch { /* 浏览器调试无此 API */ }

function fmtSize(b) {
  if (b >= 1073741824) return (b / 1073741824).toFixed(2) + ' GB';
  if (b >= 1048576) return (b / 1048576).toFixed(1) + ' MB';
  if (b >= 1024) return (b / 1024).toFixed(0) + ' KB';
  return b + ' B';
}

function renderCleanList() {
  if (!cleanList) return;
  cleanList.innerHTML = cleanItems.map((it, i) => {
    const size = it.exists && it.bytes > 0
      ? '<span class="sz">' + fmtSize(it.bytes) + '</span>'
      : '<span class="none">无可清理</span>';
    const hasData = it.exists && it.bytes > 0;
    const defChecked = hasData && it.id !== 'temp';   // Temp 默认不勾，但仍可手动勾
    // 包一层 <label>：只点 14px 的小方框很容易觉得"打不了勾"，点名字也要能勾
    const why = hasData ? '' : (it.exists ? ' title="这个目录是空的"' : ' title="这个目录不存在"');
    return '<div class="item"><span class="cwrap"><label class="ck"' + why + '>'
      + '<input type="checkbox" data-clean="' + i + '"'
      + (hasData ? '' : ' disabled') + (defChecked ? ' checked' : '') + '> '
      + '<span class="nm">' + escHTML(it.name) + '</span></label>'
      + '<span class="pth" title="' + escHTML(it.path) + '">' + escHTML(it.path) + '</span></span>'
      + '<span class="rwrap">' + size
      + ' <button class="mini" data-open="' + i + '" title="在资源管理器打开">↗</button></span></div>';
  }).join('');
  const total = cleanItems.reduce((a, b) => a + (b.bytes || 0), 0);
  if (cleanTotal) cleanTotal.textContent = total > 0 ? '可清理 ' + fmtSize(total) : '未发现垃圾';
}

async function scanClean() {
  if (!cleanList) return;
  cleanRows = [];
  cleanItems = [];
  cleanScanning = true;         // 之后迟到的进度事件才会被接受
  cleanList.innerHTML = '<div class="item">扫描中…</div>';
  startCleanProgress('扫描中', false);
  try {
    const r = window.petApi && window.petApi.cleanScan ? await window.petApi.cleanScan() : null;
    if (!r) {
      cleanScanning = false;
      cleanList.innerHTML = '<div class="item">扫描失败（桌面版可用）</div>';
      endCleanProgress('未扫描');
      return;
    }
    cleanScanning = false;      // 先关闸，再渲染正式列表（顺序很重要）
    cleanItems = r.items || [];
    renderCleanList();          // renderCleanList 会把 cleanTotal 写成「可清理 xxx」
    const secs = fmtSec(r.elapsedMs);
    const total = cleanItems.reduce((a, b) => a + (b.bytes || 0), 0);
    endCleanProgress((total > 0 ? '可清理 ' + fmtSize(total) : '未发现垃圾') + ' · 用时 ' + secs);
  } catch (e) {
    cleanScanning = false;
    cleanList.innerHTML = '<div class="item">扫描失败（桌面版可用）</div>';
    endCleanProgress('扫描失败');
  }
}

async function runClean() {
  const ids = [...(cleanList ? cleanList.querySelectorAll('input[data-clean]') : [])]
    .filter((c) => c.checked)
    .map((c) => cleanItems[Number(c.dataset.clean)].id);
  if (!ids.length) { say('没勾选要清理的东西。', 2400); return; }
  startCleanProgress('清理中', false);
  try {
    const r = window.petApi && window.petApi.cleanRun ? await window.petApi.cleanRun(ids) : null;
    if (r && r.ok) {
      const skipTxt = (r.failed || r.skipped) ? '（跳过 ' + (r.failed + (r.skipped || 0)) + ' 项' + (r.skipped ? '，含 DSH 正在使用的' : '') + '）' : '';
      endCleanProgress('已释放 ' + fmtSize(r.freed) + ' · 用时 ' + fmtSec(r.elapsedMs));
      say('清理完成，释放 ' + fmtSize(r.freed) + skipTxt, 4500);
      await scanClean();
    } else {
      endCleanProgress('未清理');
    }
  } catch { endCleanProgress('清理失败'); say('清理失败了…', 2600); }
}

async function renderDrives() {
  const box = document.getElementById('driveRow');
  if (!box) return;
  try {
    const drives = window.petApi && window.petApi.listDrives ? await window.petApi.listDrives() : ['C:'];
    box.innerHTML = drives.map((d) => '<label><input type="checkbox" data-drive="' + d + '" checked> ' + d + '</label>').join('');
  } catch { box.innerHTML = '<span style="color:#5c7189">盘符列表不可用</span>'; }
}

function openClean() {
  if (!cleanEl) return;
  cleanEl.classList.add('show');
  renderDrives();
  scanClean();
}
function closeClean() {
  if (cleanEl) cleanEl.classList.remove('show');
}

// ---- 文字气泡 ----
const bubbleEl = document.getElementById('bubble');
let bubbleTimer = null;
let bubbleCooldownUntil = 0;
let bubbleEnabled = true;
let toolGesture = true;      // 工具动作联动开关
let motionBusyUntil = 0;     // 自动动作的占位时间：避免多个来源互相抢动作

/**
 * 连播一串动作（利用模型自带的"切出来 / 切回默认"成对过渡，拼出新动作）
 * 例：竖手指切出来 → 竖手指切回默认 = 伸手翻一下再收回（翻书感）
 */
function playGestureChain(names, stepMs = 700) {
  if (!Array.isArray(names) || !names.length || !model) return false;
  const now = performance.now();
  if (now < motionBusyUntil) return false;
  const total = names.length * stepMs + 400;
  motionBusyUntil = now + total;
  names.forEach((n, i) => {
    setTimeout(() => { playTransitionMotion(n); }, i * stepMs);
  });
  setTimeout(() => {
    if (autoMode && !manualMotion) playIdle();
  }, total);
  return true;
}

/**
 * 播一个"自动"动作（不是用户手动选的）。
 * 有占位期内直接跳过；插播会打断正在进行的自动动作 → 统一走这里就不会打架。
 */
function playAutoMotion(name, ms = 2600) {
  name = resolveMotionName(name);
  if (!name) return;
  if (!name || !model) return false;
  const now = performance.now();
  if (now < motionBusyUntil) return false;
  motionBusyUntil = now + ms;
  model.motion(name).catch(() => {});
  setTimeout(() => {
    if (autoMode && !manualMotion && performance.now() >= motionBusyUntil - 50) playIdle();
  }, ms);
  return true;
}      // 工具动作联动开关    // 闲聊气泡开关
let bubblePeriod = 150;      // 平均多少秒冒一句（秒）

/** 冒一句话（嘴不动，只弹气泡） */
function say(text, ms = 4200) {
  if (story) return;                 // 剧情模式：对话框在下面，不要再冒气泡
  if (chatSession) return;           // 聊天模式：回复在聊天框里，不冒气泡
  if (!bubbleEl || !text) return;
  // 说话口型：纯标点/省略号不出声；其余按文字长度估时长（不超过气泡本身）
  try {
    if (!isSilentText(text)) {
      const talkMs = Math.min(ms, 500 + String(text).length * 85);
      talkingUntil = Math.max(talkingUntil, performance.now() + Math.min(4000, talkMs));
    }
  } catch { /* ignore */ }
  bubbleEl.textContent = text;
  bubbleEl.classList.add('show');
  if (bubbleTimer) clearTimeout(bubbleTimer);
  bubbleTimer = setTimeout(() => {
    bubbleEl.classList.remove('show');
    bubbleTimer = null;
  }, ms);
}

// 平时偶尔冒一句（90–240 秒一次，35% 概率）
const IDLE_LINES = [
  '……', '在忙吗', '喝口水吧', '这行代码谁写的', '眼睛酸了…',
  '偷个小懒', '先歇口气吧', '随叫随到~', '盯~', '还没好吗',
];
function scheduleChatter() {
  setTimeout(() => {
    try {
      if (bubbleEnabled && autoMode && model && !hoverOver && manualExprs.size === 0 && dshPhase === 'idle'
          && performance.now() > bubbleCooldownUntil) {
        say(pickLine('idle'));
        bubbleCooldownUntil = performance.now() + 30000;
      }
    } catch { /* ignore */ }
    scheduleChatter();
  }, bubblePeriod * 1000 * (0.6 + Math.random() * 0.8));
}

// ---- 生动化 ----
// 待机小动作：每 20–60 秒随机做一个短动作
// 动作是成对的：xxx切出来 ↔ xxx切回默认。后者只是"收尾过渡"，
// 单独随机播会出现"手臂凭空回位"的怪相，所以从随机池里剔除（只勾了它时换成对应的"切出来"）。
const MOTION_PAIRS = {
  默认手切举手: '举手切默认手',
  狗尾草切换出来: '狗尾草切回默认手',
  竖手指切出来动画: '竖手指切回默认',
};
const MOTION_BACKS = new Set(Object.values(MOTION_PAIRS));
const BACK_TO_OUT = Object.fromEntries(Object.entries(MOTION_PAIRS).map(([out, back]) => [back, out]));

const idleMotionPool = new Set(['狗尾草切换出来', '竖手指切出来动画', '脱捕']);
const idleExprPool = new Set();
const idleSmilePool = new Set();   // 待机时随机露的笑容（空 = 不随机笑）
let idleSmileTimer = null;

/**
 * 待机时临时套用一个笑容预设：
 * 会同步更新「表情控制」里的笑容滑杆；3.2 秒后自动收回（除非这期间用户自己调过滑杆）。
 */
function playIdleSmile(name) {
  const p = SMILE_PRESETS[name];
  if (!p) return false;
  const prev = { on: smileOn, v: { mouth: smileValue.mouth, eyes: smileValue.eyes, brow: smileValue.brow } };
  smileValue = { mouth: p.mouth, eyes: p.eyes, brow: p.brow };
  smileOn = true;
  syncSwitches();          // ← 「表情控制」里的滑杆/开关跟着变
  UIStore.saveSoon();
  if (idleSmileTimer) clearTimeout(idleSmileTimer);
  idleSmileTimer = setTimeout(() => {
    idleSmileTimer = null;
    const untouched = Math.abs(smileValue.mouth - p.mouth) < 0.001 &&
                      Math.abs(smileValue.eyes - p.eyes) < 0.001 &&
                      Math.abs(smileValue.brow - p.brow) < 0.001;
    if (untouched && autoMode) {
      smileOn = prev.on;
      smileValue = prev.v;
      syncSwitches();
      UIStore.saveSoon();
    }
  }, 3200);
  return true;
}

function scheduleIdleAction() {
  if (idleActionTimer) clearTimeout(idleActionTimer);
  idleActionTimer = setTimeout(() => {
    try {
      // 多人剧情/聊天：保持活泼——不被剧情模式 / DSH 干活状态压制。
      // （否则剧情里只剩细微呼吸和视线，看着就像"卡死"；第二模型有独立呼吸眨眼，对比更明显）
      const lively = !!(multiStory.on || chatSession);
      if (autoMode && model && (!story || lively) && !manualMotion && manualExprs.size === 0 && !hoverOver &&
          (dshPhase === 'idle' || lively) && !rua && !ruaRel &&
          sleepStage === 'awake' && !wakeSeq) {
        const smiles = [...idleSmilePool];
        // 聊天/多人剧情时别用「加载」这类 DSH 状态表情做待机动作（会让人以为还在联动 DSH）
        const exprs = [...idleExprPool].filter((n) => !(lively && /^加载/.test(n)));
        let motions = [...idleMotionPool].filter((n) => !MOTION_BACKS.has(n));
        if (!motions.length && idleMotionPool.size) {
          // 只勾了"切回默认" → 换成它对应的"切出来"，播完自然回位
          motions = [...idleMotionPool].map((n) => BACK_TO_OUT[n]).filter(Boolean);
        }
        const poses = [...idlePosePool].filter((n) => tunePresets[n]);
        // 有预设候选时 45% 套一个（带可调曲线，从当前状态过渡过去）
        if (poses.length && Math.random() < 0.45) {
          const pick = poses[Math.floor(Math.random() * poses.length)];
          const pp = presetParts(tunePresets[pick]);
          startPoseTween(pp.vals, { holdMs: 2600 });
          if (pp.motion) playAutoMotion(pp.motion, 2800);
        } else if (smiles.length && Math.random() < 0.35) {
          playIdleSmile(smiles[Math.floor(Math.random() * smiles.length)]);
        } else if (motions.length || exprs.length) {
          // 有表情候选时，35% 概率随机换表情，其余播动作
          const useExpr = exprs.length > 0 && (motions.length === 0 || Math.random() < 0.35);
          if (useExpr) {
            loadExpression(exprs[Math.floor(Math.random() * exprs.length)]);
            setTimeout(() => {
              if (autoMode && manualExprs.size === 0) resetExpression();
            }, 2000);
          } else {
            playAutoMotion(motions[Math.floor(Math.random() * motions.length)], 3500);
          }
        }
      }
    } catch { /* ignore */ }
    scheduleIdleAction();
  }, 20000 + Math.random() * 40000);
}

// 悬停 2 秒 → 歪头看你 + 小表情
function updateHover() {
  if (multiMouseGazeSuppressed()) {   // 剧情/多人剧场：不触发悬停歪头（避免和 AI 对视/剧情演出抢头部）
    hoverSince = 0;
    hoverReacted = false;
    hoverOver = false;
    return;
  }
  if (!autoMode || !model || !tiltEnabled) { hoverSince = 0; hoverReacted = false; return; }
  if (dragging) { hoverSince = 0; hoverReacted = false; return; }

  const now = performance.now();
  // 每 120ms 主动测一次（鼠标停住不动时没有 pointermove，必须自己测）
  if (now - lastHoverCheck > 120) {
    lastHoverCheck = now;
    if (lastPointerPos.x >= 0) hoverOver = alphaAt(lastPointerPos.x, lastPointerPos.y) > 12;
  }

  if (!hoverOver) { hoverSince = 0; hoverReacted = false; return; }
  if (!hoverSince) { hoverSince = now; return; }
  if (now - hoverSince < hoverDelay) return;   // 先停够设定时间
  if (now < hoverCooldownUntil) return;  // 冷却中

  hoverReacted = true;
  if (Math.random() < 0.35) say(pickLine('hover'), 2000);
  const dir = Math.random() < 0.5 ? -1 : 1;
  tiltTarget = dir * tiltAmp;
  tiltHoldUntil = now + 2200;
  hoverCooldownUntil = now + 6000;       // 6 秒后可再触发
}

// 鼠标离开窗口 → 视线回正
window.addEventListener('pointerleave', () => {
  gazeTarget.x = 0;
  gazeTarget.y = 0;
});
view.addEventListener('pointerleave', () => {
  gazeTarget.x = 0;
  gazeTarget.y = 0;
});

view.addEventListener('pointermove', (e) => {
  if (multiDrag) {
    const w = app.screen.width || 1;
    const dpos = (e.clientX - multiDrag.startX) / w;
    const doff = multiDrag.startY - e.clientY;
    if (multiDrag.which === 'B') {
      multiPosB = Math.max(0.05, Math.min(0.95, multiDrag.pos + dpos));
      multiOffB = Math.max(-260, Math.min(260, multiDrag.off + doff));
    } else {
      multiPosA = Math.max(0.05, Math.min(0.95, multiDrag.pos + dpos));
      multiOffA = Math.max(-260, Math.min(260, multiDrag.off + doff));
    }
    layout();
    layoutB();
    return;
  }
  if (winDrag) {
    const dx = e.screenX - winDrag.x;
    const dy = e.screenY - winDrag.y;
    winDrag.x = e.screenX;
    winDrag.y = e.screenY;
    if (dx || dy) { try { window.petApi.drag(dx, dy); } catch { /* ignore */ } }
    return;
  }
  if (!dragging) return;
  // rua 进行中：揉（不拖窗口）
  if (rua) {
    lastX = e.screenX;
    lastY = e.screenY;
    ruaMove(e.clientX, e.clientY);
    return;
  }
  // 长按/揉动判定期：先不动窗口
  if (ruaPending) {
    const state = ruaTrackMove(e.screenX, e.screenY);
    if (rua) {   // 刚进入 rua：这一下算揉
      lastX = e.screenX;
      lastY = e.screenY;
      ruaMove(e.clientX, e.clientY);
      return;
    }
    if (state !== 'cancel') {
      lastX = e.screenX;
      lastY = e.screenY;
      return;
    }
  }
  const dx = e.screenX - lastX;
  const dy = e.screenY - lastY;
  if (dx || dy) {
    lastX = e.screenX;
    lastY = e.screenY;
    moved += Math.abs(dx) + Math.abs(dy);
    // 记录拖动速度（甩动用）：指数平滑，避免单帧抖动误判
    const now = performance.now();
    const dt = Math.max(1, now - lastDragAt);
    lastDragAt = now;
    lastDragSpeed = lastDragSpeed * 0.55 + (Math.hypot(dx, dy) / dt * 1000) * 0.45;
    window.petApi.drag(dx, dy);
  }
});

view.addEventListener('pointerup', (e) => {
  leftDown = false;
  if (multiDrag) {
    multiDrag = null;
    try { view.releasePointerCapture(e.pointerId); } catch { /* ignore */ }
    try { saveMultiPrefs(); } catch { /* ignore */ }
    return;
  }
  if (winDrag) {
    winDrag = null;
    try { view.releasePointerCapture(e.pointerId); } catch { /* ignore */ }
    return;
  }
  if (ruaHoldTimer) { clearTimeout(ruaHoldTimer); ruaHoldTimer = null; }
  // rua 结束：只 wink，不触发戳/备忘录
  if (rua) {
    ruaEnd();
    dragging = false;
    document.body.classList.remove('dragging');
    try { view.releasePointerCapture(e.pointerId); } catch { /* ignore */ }
    moved = 0;
    lastDragSpeed = 0;
    return;
  }
  ruaCancelPending();
  if (!dragging) return;
  dragging = false;
  document.body.classList.remove('dragging');
  try { view.releasePointerCapture(e.pointerId); } catch { /* ignore */ }
  if (moved < 6) {
    const now = performance.now();
    if (now - lastClickAt < 320) {
      lastClickAt = 0;
      openNote();              // 双击 = 备忘录
      return;
    }
    lastClickAt = now;
    onPetClick(e);             // 单击 = 戳一戳
  } else if (lastDragSpeed > 1500) {
    startDizzy(lastDragSpeed);
  }
  lastDragSpeed = 0;
});

view.addEventListener('pointercancel', () => {
  leftDown = false;
  multiDrag = null;
  winDrag = null;
  ruaCancelPending();
  if (rua) { rua = null; ruaRel = null; }
  dragging = false;
  document.body.classList.remove('dragging');
});

// 滚轮 = 缩放（回退摸头时被误删，这里恢复）
view.addEventListener('wheel', (e) => {
  e.preventDefault();
  noteInteract();
  if (multiMode && modelB && modelB.visible && multiSel === 'B') {
    // 多人模式：选中 B 时滚轮调 B 的大小（不影响 A）
    multiScaleB = Math.max(0.45, Math.min(1.7, multiScaleB * (e.deltaY > 0 ? 0.94 : 1.06)));
    layoutB();
    try { saveMultiPrefs(); } catch { /* ignore */ }
    return;
  }
  setZoom(zoom * (e.deltaY > 0 ? 0.92 : 1.08));
}, { passive: false });

// 右键 → 开/关设置面板
/** 右键目标是不是可编辑控件（输入框内保留原生右键：粘贴/复制/剪切） */
function inEditableField(t) {
  return !!(t && (t.tagName === 'INPUT' || t.tagName === 'TEXTAREA' || t.tagName === 'SELECT' ||
    t.isContentEditable || (t.closest && t.closest('input,textarea,select,[contenteditable="true"]'))));
}
document.addEventListener('contextmenu', (e) => {
  if (inEditableField(e.target)) { noteInteract(); return; }
  e.preventDefault();
  if (story) { noteInteract(); return; }   // 剧情/剧场里不开桌宠设置面板（设置用剧情框右上角 ⋯）
  if (!frameMode) setPanel(!panelOpen);
  noteInteract();
});

// 点面板以外的地方关闭面板
document.addEventListener('pointerdown', (e) => {
  if (!panelOpen) return;
  if (panelEl.contains(e.target)) return;
  const sub = panelSubBox();
  if (sub && sub.contains(e.target)) return;
  setPanel(false);
  window.__panelClosedAt = performance.now();
}, true);

window.addEventListener('keydown', (e) => {
  // 输入框/文本框里不抢快捷键（否则改名/聊天时打 b 会切取景、Esc 会关面板）
  try {
    const t = e.target;
    if (t && (t.tagName === 'INPUT' || t.tagName === 'TEXTAREA' || t.tagName === 'SELECT' || t.isContentEditable || (t.closest && t.closest('input,textarea,select,[contenteditable="true"]')))) return;
  } catch { /* ignore */ }
  if (e.key === 'Escape') {
    if (panelSubGroup) closeGroupPop();   // 先收弹出子卡片，再按一次才关整个面板
    else if (panelOpen) setPanel(false);
    closeClean();
    closeHelp();
    if (frameMode) exitFrameModeCancel();
  }
  if (e.key === 'b') { setFraming(framing === 'full' ? 'bust' : 'full'); }
});

// 窗口尺寸变化 / 拖动面板时：弹出的子卡片跟着重新定位
window.addEventListener('resize', () => { if (panelSubGroup) positionPanelSub(); });

// 窗口尺寸变化时重排
window.addEventListener('resize', () => {
  if (!model) return;
  requestAnimationFrame(() => {
    try { layout(); } catch { /* ignore */ }
    try { if (modelB) layoutB(); } catch { /* ignore */ }   // 第二模型也要跟着窗口重排
  });
});

// VTS 键盘热键（模型带 *.vtube.json 时生效；需要桌宠窗口有焦点，输入框里打字不触发）
/** 找热键：优先精确匹配（code+修饰键）；仅 DigitN 无精确匹配时单向兜底 NumpadN */
function vtsFindHotkey(list, code, ev) {
  if (!list || !list.length) return null;
  const H = window.DpliveHotkeys;
  if (H && typeof H.findHotkey === 'function') return H.findHotkey(list, code, ev);
  let hk = list.find((h) => h.trigger && vtsTriggerToCode(h.trigger) === code);
  if (hk) return hk;
  const m = String(code || '').match(/^Digit(\d)$/);
  if (!m) return null;
  // 只做 DigitN → NumpadN 单向兜底：避免按小键盘时误触其他模型的 DigitN 热键
  const alt = 'Numpad' + m[1];
  return list.find((h) => h.trigger && vtsTriggerToCode(h.trigger) === alt) || null;
}
window.addEventListener('keydown', (e) => {
  try {
    const tag = e.target && e.target.tagName;
    if (tag === 'INPUT' || tag === 'TEXTAREA' || (e.target && e.target.isContentEditable)) return;
    const hkA = (model && vtsHotkeys.length) ? vtsFindHotkey(vtsHotkeys, e.code, e) : null;
    const hkB = (multiMode && modelB && vtsHotkeysB.length) ? vtsFindHotkey(vtsHotkeysB, e.code, e) : null;
    if (multiMode && modelB && multiSel === 'B') {
      if (!hkB) return;
      e.preventDefault();
      vtsHotkeyB(hkB);
      return;
    }
    if (hkA) { e.preventDefault(); vtsHotkey(hkA); return; }
    // 单人/多人选中 A 时：A 没有该热键但 B 有（如 B=miku 的小键盘1去水印），则作用到 B
    if (hkB) { e.preventDefault(); vtsHotkeyB(hkB); }
  } catch { /* ignore */ }
});

// ---------------- 自动模式 ----------------
// 注意：这里以前每 18 秒随机放一个表情，会出现「没开表情却突然卖萌」的观感，
// 现在自动模式只响应明确交互（点击），不再自己乱放表情。

// ---------------- DSH 状态桥 ----------------
// 主进程读 DSH 会话日志，把"在思考 / 在调工具 / 说完了"推过来。
// 只在自动模式下生效：手动选了表情/动作时（自动模式关闭）不打扰。
let dshDecayTimer = null;
let dshSpeakTimer = null;
let dshPhase = 'idle';   // 当前 DSH 状态（thinking/tool/done），用于和待机动作互斥
let talkingPose = false;

// 不同工具用不同表情：读文件戴单镜片、搜索戴黑框、跑命令屑屑眼、写代码圈圈眼
// 工具 → 手势动作（模型自带的 8 个动作里挑最贴的）
function toolMotion(name) {
  const n = String(name || '').toLowerCase();
  // 返回动作序列：借用模型自带的成对过渡，连起来就是一个完整手势
  if (/read|grep|glob/.test(n)) return ['竖手指切出来动画', '竖手指切回默认'];      // 伸手翻一下再收回 = 翻书
  if (/web_search|web_fetch|search|fetch/.test(n)) return ['默认手切举手', '举手切默认手']; // 举手查一下再放下
  if (/pwsh|bash|shell|terminal/.test(n)) return ['狗尾草切换出来', '狗尾草切回默认手']; // 动手干活
  if (/write|edit|apply_patch/.test(n)) return ['狗尾草切换出来', '狗尾草切回默认手'];
  return null;
}

function toolExpression(name) {
  const n = String(name || '').toLowerCase();
  if (/read|grep|glob/.test(n)) return '单片眼镜';
  if (/web_search|web_fetch|search|fetch/.test(n)) return '黑框眼镜';
  if (/pwsh|bash|shell|terminal/.test(n)) return '屑屑眼';
  if (/write|edit|apply_patch/.test(n)) return '圈圈眼';
  return '加载';
}

function applyDshState(st) {
  if (story || chatSession) return;  // 剧情/聊天模式不让 DSH 状态插进来改表情
  if (!dshLinkOn) { clearDshExpression(); return; }   // 用户关掉了 DSH 状态联动（顺手清掉挂着的 DSH 表情）
  if (!model || !st) return;
  console.log('[dsh] ' + st.phase + (st.tool ? ' / ' + st.tool : ''));
  dshPhase = st.phase;   // 供待机动作互斥用
  if (st.phase === 'done') {
    setTimeout(() => { if (dshPhase === 'done') dshPhase = 'idle'; }, 3000);
  }
  if (!autoMode) {
    // 自动模式只是"让她自己切换表情/动作"，DSH 联动是核心功能：
    // 只有用户手动钉了表情/动作时才不打扰，否则照常反应（以前这里直接 return，导致联动像"断了"）
    if (manualExprs.size > 0 || manualMotion) return;
  }

  // 正文和 turn/end 在日志里紧挨着：正在"说话"时收到 done 不打断，
  // 由说话计时器结束后自己切到屑屑眼。（必须放在清理计时器之前）
  if (st.phase === 'done' && talkingPose) return;

  if (dshDecayTimer) { clearTimeout(dshDecayTimer); dshDecayTimer = null; }
  if (dshSpeakTimer) { clearTimeout(dshSpeakTimer); dshSpeakTimer = null; }

  const core = model.internalModel.coreModel;

  if (st.phase === 'speaking') {
    // 说话：默认表情 + 口型开合 + 手放到胸口
    speaking = true;
    dshExprName = '';
    loadExpression(null);
    if (!talkingPose && !manualMotion) {   // 手动动作在保持时不去抢姿势/覆盖它的 hold
      talkingPose = true;
      clearPose();
      poseBaseline = snapshotParams(core);
      playTransitionMotion('默认手切举手');
    }
    const ms = Math.max(1200, Math.min(4000, Number(st.ms) || 2000));
    dshSpeakTimer = setTimeout(() => {
      finishSpeaking();
      if (autoMode && manualExprs.size === 0) resetExpression(); // 说完 → 默认
    }, ms);
    return;
  }

  // 其余状态都先收掉"说话"姿态
  finishSpeaking();

  if (st.phase === 'idle') {
    // 空闲：回默认表情（通用状态源/CPU 源会发这个；以前会掉进下面的 else 变成"加载中"）
    dshExprName = '';
    resetExpression();
    lastToolName = '';
    return;
  }

  if (st.phase === 'done') {
    dshExprName = '';
    resetExpression();                      // 答完了 → 回到默认表情
    if (Math.random() < 0.45) say('搞定。');   // 偶尔冒一句
    try { gainBond(0.2); } catch { /* ignore */ }   // 陪干一次活也算陪伴
    dshDecayTimer = null;
  } else if (st.phase === 'error') {
    // 通用状态源可以发"出错"（DSH 不会发）→ 流冷汗
    dshExprName = '流冷汗';
    loadExpression('流冷汗');
  } else if (st.phase === 'tool') {
    lastToolName = st.tool || '';
    dshExprName = toolExpression(st.tool);
    loadExpression(dshExprName);            // 按工具类型选表情
    if (toolGesture && model && !manualMotion) {
      const chain = toolMotion(st.tool);
      if (chain) playGestureChain(chain, 700);
    }
  } else {
    dshExprName = '加载';
    loadExpression('加载');                  // 思考中 → 加载中
  }
}

let dshExprName = '';   // DSH 最后设置的表情名（只清理 DSH 自己设的表情，避免误清 AI/用户设的表情）
/** 清掉 DSH 驱动的自动表情与说话姿态（不动用户手动勾的表情，也不动 AI 设的其它表情） */
function clearDshExpression() {
  try { dshPhase = 'idle'; } catch { /* ignore */ }
  try { finishSpeaking(); } catch { /* ignore */ }
  try { if (dshExprName && autoExpr === dshExprName) loadExpression(null); } catch { /* ignore */ }
  dshExprName = '';
}

/** 结束说话姿态：口型停、手放回默认 */
function finishSpeaking() {
  if (speaking) speaking = false;
  if (talkingPose) {
    talkingPose = false;
    // 手动动作在保持时：不要清掉它的姿势，也不要播"放下手"把它打断
    if (manualMotion) return;
    clearPose();
    // 得播"放下"的过渡动作，光切 Idle 是放不下来的（手臂参数没人写）
    playTransitionMotion('举手切默认手');
  }
}

try {
  if (window.petApi && window.petApi.onStoryEffect) {
    window.petApi.onStoryEffect((p) => {
      try {
        if (!p) return;
        if (p.bond) gainBond(p.bond);
        if (p.expr) flashExpression(p.expr, 2600);
        if (p.say) say(p.say, 3600);
      } catch { /* ignore */ }
    });
  }
  if (window.petApi && window.petApi.onDshState) window.petApi.onDshState(applyDshState);
  // 通用状态源可以在 payload 里带 text，让她冒个气泡
  if (window.petApi.onSay) window.petApi.onSay((t) => { try { say(String(t || '')); } catch { /* ignore */ } });
  // Agent 正文里的〔动作〕→ 表情/动作/手势
  if (window.petApi.onActions) {
    window.petApi.onActions((list) => { try { executeActions(list); } catch { /* ignore */ } });
  }
  if (window.petApi.onOpenNote) {
    window.petApi.onOpenNote(() => { try { openNote(); } catch { /* ignore */ } });
  }
} catch { /* 浏览器调试环境没有 petApi */ }

// ---------------- 对外 API（供状态桥使用） ----------------
window.pet = {
  setAutoMode,
  setMotion,
  setFraming,
  setZoom,
  setSpeaking: (v) => { speaking = !!v; },
  openPanel: () => setPanel(true),
  setPanel: (open) => setPanel(!!open),
  closePanel: () => setPanel(false),
  getModel: () => model,
  // 兼容旧调用：setExpression(name) / setExpression(name, false)
  setExpression: (name, on) => {
    if (on === undefined) setManualExpression(name, true);
    else setManualExpression(name, !!on);
  },
  clearExpressions: clearAllExpressions,
  reloadExpressions,
  // 互动（脚本/冒烟用）
  react: (list) => { noteInteract(); return executeActions(Array.isArray(list) ? list : [list]); },
  bondInfo: () => ({ pts: bondPts, level: bondLevelIndex(), name: BOND_LEVELS[bondLevelIndex()].name }),
  frameErrors: () => frameErrs.slice(),
  debugEyes: () => lastFrameEyes,
  sleepInfo: () => ({
    stage: sleepStage,
    waking: !!wakeSeq,
    idleMs: Math.round(performance.now() - lastInteractAt),
    ticks: sleepTicks,
  }),
  setIdle: (ms) => { lastInteractAt = performance.now() - Math.max(0, ms); },
  partAt: (x, y) => partAt(x, y),
  debugParams: (obj) => { dbgParams = obj || null; },
  tuneInfo: () => ({ on: tuneOn, vals: Object.assign({}, tuneVals), presets: Object.keys(tunePresets) }),
  setTune: (vals, on) => {
    tuneVals = Object.assign({}, vals || {});
    tuneOn = on !== false;
    saveTune();
    return true;
  },
  // 触发一个姿势预设（目前有：cheeky = 单眼眨 + 屑屑眼 + 歪头）
  setPose: async (name) => {
    const p = POSES[name];
    if (!p || !model) return false;
    for (const e of p.exprs) await setManualExpression(e, true);   // 多表情叠加用 manual 槽
    startPoseTween(p.params, { holdMs: p.holdMs || POSE_CFG.holdMs });
    return true;
  },
  // 按"预设名"应用（表情微调里保存的那些）
  applyPreset: async (name, opts) => {
    const p = tunePresets && tunePresets[name];
    if (!p) return false;
    const { vals, motion } = presetParts(p);
    startPoseTween(vals, opts);
    if (motion) {
      // 预设自带动作 = 自动动作：先清掉手动动作选择/保持姿势，避免开关还亮着但实际在播预设动作、旧 hold 压着参数
      if (manualMotion) {
        manualMotion = null;
        clearPose();
        try { syncSwitches(); } catch { /* ignore */ }
        try { UIStore.saveSoon(); } catch { /* ignore */ }
      }
      const hold = (opts && opts.holdMs) || POSE_CFG.holdMs;
      playAutoMotion(motion, Math.max(1200, hold));
    }
    return true;
  },
  startStory: (pos, chapterId) => startStoryMode(pos, chapterId),
  exitStory: () => exitStoryMode(),
  storyState: () => (story ? { chapter: story.chapter, node: story.node, score: story.score, done: story.done, pos: story.pos, ending: story.ending } : null),
  storyCatalog: () => storyCatalog(),
  modelScan: () => scanModel(),
  uiInfo: () => ({ mode: uiMode, profile: modelProfile && modelProfile.id, marks: modelProfile ? modelProfile.marks : [] }),
  personaInfo: () => ({ overridden: !!personaLines, keys: personaLines ? Object.keys(personaLines) : [] }),
  setPersonaLines: (obj) => {
    personaLines = (obj && typeof obj === 'object' && !Array.isArray(obj)) ? obj : null;
    return { overridden: !!personaLines, keys: personaLines ? Object.keys(personaLines) : [] };
  },
  getPersonaLines: (key) => getLines(key || ''),
  setPersonaMaps: (exprMap, motionMap) => {
    personaExprMap = (exprMap && typeof exprMap === 'object' && !Array.isArray(exprMap)) ? exprMap : null;
    personaMotionMap = (motionMap && typeof motionMap === 'object' && !Array.isArray(motionMap)) ? motionMap : null;
    return { exprMap: !!personaExprMap, motionMap: !!personaMotionMap };
  },
  resolveExpr: (name) => resolveExprName(name),
  resolveMotion: (name) => resolveMotionName(name),
  ovInfo: () => Object.assign({}, OV),
  aliasInfo: () => ({ aliases: personaAliasMap || {}, via: Object.fromEntries(Object.keys(ROLES).map((r) => [r, (() => { try { return ((modelScan || lastScan || {}).roles || {})[r] || null; } catch { return null; } })()])) }),
  setPersonaAliases: (map) => {
    personaAliasMap = (map && typeof map === 'object' && !Array.isArray(map)) ? map : null;
    try { refreshModelScan(false); } catch { /* ignore */ }
    try { if (model && model.internalModel) { OV.ready = false; ovInit(model.internalModel.coreModel); } } catch { /* ignore */ }
    return { aliases: personaAliasMap || {} };
  },
  storyAiPrompt: () => storyAiPrompt(),
  // 聊天 A1 测试/配置 API
  llmInfo: () => Object.assign({}, llmConfig, { hasKey: !!llmConfig.apiKey }),
  llmConfig: (patch) => saveLlmConfig(patch),
  llmTest: (text) => llmChat([{ role: 'user', content: String(text || '你好') }]),
  // 聊天 A2 测试 API
  chatOpen: () => { chatOpen(); return true; },
  chatClose: () => { chatClose(); return true; },
  chatSend: (t) => chatSend(t),
  chatHistory: () => chatHist.map((m) => ({ role: m.role, content: m.content })),
  chatCfgGet: () => Object.assign({}, chatCfg),
  chatCfgSet: (p) => { Object.assign(chatCfg, p || {}); chatCfgSave(); return Object.assign({}, chatCfg); },
  chatBusy: () => chatBusy,
  // 多模型（B1）测试 API
  multiLoadB: () => multiLoadB().then((m) => !!m),
  multiShow: (on) => multiShow(!!on),
  multiSetPos: (which, pos) => multiSetPos(which, pos),
  multiSelect: (s) => { multiSel = s === 'B' ? 'B' : 'A'; return multiSel; },
  multiInfo: () => ({
    mode: multiMode, hasB: !!modelB, sel: multiSel,
    a: model ? { x: Math.round(model.x), visible: model.visible } : null,
    b: modelB ? { x: Math.round(modelB.x), visible: modelB.visible } : null,
  }),
  // 多人剧情（B2/B3）测试 API
  multiStoryInfo: () => ({ on: multiStory.on, mode: multiStory.mode, busy: multiStory.busy, nameA: charName('A'), nameB: charName('B'), hist: multiStory.hist, bgOn: multiBgOn, gazeOn: multiGazeOn, exprOn: multiExprOn, sceneBg: multiStory.sceneBg, sceneNames: multiBgAvailableNames(), looking: !!(multiLook && performance.now() < multiLook.until), lookDir: multiLook ? multiLook.dir : 0 }),
  multiStoryToggle: (on) => multiStoryToggle(on),
  multiStorySend: (t) => multiSend(t),
  multiStoryMode: (mode) => { multiStory.mode = String(mode || 'random'); return multiStory.mode; },
  multiStoryHistClear: () => { multiStory.hist = []; multiHistSave(); multiChatRender(); return true; },
  personaEditor: () => ({
    exists: !!document.querySelector('.persona-group'),
    keys: Array.from(document.querySelectorAll('.persona-ta')).map((t) => t.dataset.key),
  }),
  setParamNames: (m) => { modelParamNames = m || {}; buildModelParamPanel(); return Object.keys(modelParamNames).length; },
  modelReport: () => showModelReport(scanModel()),
  modelParam: (id, v) => {
    if (id == null) { modelParamOverride = {}; } else { modelParamOverride[id] = Number(v) || 0; }
    return Object.assign({}, modelParamOverride);
  },
  storyFontInfo: () => ({ family: storyFont.family, size: storyFont.size, line: storyFont.line }),
  setStoryFont: (patch) => { Object.assign(storyFont, patch || {}); applyStoryFont(); return { family: storyFont.family, size: storyFont.size, line: storyFont.line }; },
  storyChapter: () => storyChapterId,
  setStoryChapter: (id) => storySwitchChapter(id),
  importStory: (json, name) => storyImport(json, name),
  debugDsh: (phase, tool) => { applyDshState({ phase: String(phase || 'thinking'), tool: tool || '' }); return { phase, tool: tool || '' }; },
  wakeCfg: (patch) => {
    Object.assign(WAKE_CFG, patch || {});
    saveTune();
    return { inMs: WAKE_CFG.inMs, holdMs: WAKE_CFG.holdMs, outMs: WAKE_CFG.outMs, easing: WAKE_CFG.easing, hopPx: WAKE_CFG.hopPx, hopMs: WAKE_CFG.hopMs };
  },
  poseCfg: (patch) => {
    Object.assign(POSE_CFG, patch || {});
    return { easing: POSE_CFG.easing, bezier: (POSE_CFG.bezier || []).slice(), inMs: POSE_CFG.inMs, holdMs: POSE_CFG.holdMs, outMs: POSE_CFG.outMs, hist: poseHist.length };
  },
  clearPosePreset: () => { endPoseOverride(); },
  partFx: (part, dir) => { partFx = { part, start: performance.now(), dir: dir || 1 }; },   // 测试用
  debugPose: () => ({ hold: poseHold ? poseHold.size : 0, manualMotion: manualMotion || null }),
  physicsInfo: () => {
    const f = model && model.__physFeed;
    return f ? { active: !!f.active, raw: Object.keys(f.raw || {}), state: Object.assign({}, f.state || {}), warn: f.warn || 0 } : { active: false, raw: [] };
  },
  // 测试用：把"松手过渡"钉在第 ms 毫秒（自动化检查逐帧核对用；正常交互不会调用）
  setRelT: (ms) => { ruaPinT = ms == null ? null : ms; },
  ruaInfo: () => ({
    enabled: ruaEnabled, autoMode: !!autoMode, active: !!rua, pending: !!ruaPending,
    releasing: !!ruaRel, pose: false, open: Math.round(ruaLastOpen * 100) / 100,
    winking: false,
    winkT: ruaRel ? Math.round(ruaPinT != null ? ruaPinT : (performance.now() - ruaRel.start)) : -1, lastDown: ruaLastDown,
    px: rua ? rua.px : null, moveMs: rua ? Math.round(rua.moveMs) : 0, side: rua ? rua.side : 0,
    headX: Math.round(ruaHeadX * 10) / 10,
  }),
  setInteract: (kind, on) => setInteractToggle(kind, on),
  getState: () => ({ autoMode, autoExpr, bondExpr, manualExpressions: [...manualExprs], manualMotion, framing, bustCrop, zoom, mouthRate, talkFixedOn, talkFixedSec, shadowOpacity: multiplyShadowOpacity }),
  talkInfo: () => ({ rate: mouthRate, fixedOn: talkFixedOn, fixedSec: talkFixedSec, talking: performance.now() < talkingUntil, speaking }),
  setShadowOpacity: (v) => { multiplyShadowOpacity = Math.max(0, Math.min(1, Number(v) || 0)); return multiplyShadowOpacity; },
  setShadowMode: (m) => { multiplyShadowMode = (m === 'all' || m === 'masked') ? m : 'off'; return multiplyShadowMode; },
  shadowInfo: () => ({ fix: multiplyShadowFix, opacity: multiplyShadowOpacity, mode: multiplyShadowMode }),
  silentText: (t) => isSilentText(t),
  setTalkRate: (v) => { mouthRate = Math.max(1.5, Math.min(8, Number(v) || 4.5)); return mouthRate; },
};

function sendAssets() {
  try {
    window.petApi.reportAssets({
      expressions: expressionNames(),
      motions: motionNames(),
    });
  } catch { /* 浏览器调试环境无此 API */ }
}

loadModel().then(() => {
  try {
    refreshModelScan(false);
    let switched = false;
    try { switched = sessionStorage.getItem('pet.modelSwitched') === '1'; sessionStorage.removeItem('pet.modelSwitched'); } catch { /* ignore */ }
    if (switched) showModelReport(modelScan);
  } catch (e) {
    console.error(e);
    showDialog('模型扫描失败', '<pre style="white-space:pre-wrap;color:#ffb4b4">' + escHTML(String((e && e.stack) || e)) + '</pre>');
  }
  // 多人剧场不再随启动恢复（「开」= 在剧场里；只有从「多人剧场」入口进入时才加载第二模型，打开桌宠时不再常驻加载）
  try { KV.del('desk-pet:multi.on'); } catch { /* ignore */ }
  // 剧场里切换第二模型触发了整页重载（WASM 堆兜底）→ 重载后自动回到剧场
  try {
    if (sessionStorage.getItem('pet.multiResume') === '1') {
      sessionStorage.removeItem('pet.multiResume');
      setTimeout(() => { enterMultiTheater().catch(() => { /* ignore */ }); }, 300);
    }
  } catch { /* ignore */ }
}).catch((e) => {
  log('模型加载失败:\n' + (e && e.stack ? e.stack : e));
  console.error(e);
  showModelMissing(e);
});

// ---------------- 模型扫描：换了皮套后告诉用户"能用什么、缺什么" ----------------
let modelScan = null;
let modelParamNames = {};        // ID → 中文名（从 cdi3 读取）
let modelFileName = '';          // 原始 model3 文件名（/model/name；settings.name 很多模型是 "model"）
async function fetchModelFileName() {
  try {
    const r = await fetch('/model/name');
    if (r.ok) { const t = String(await r.text()).trim(); if (t) modelFileName = t; }
  } catch { /* 路由不存在 → 沿用 settings.name */ }
}

function scanModel() {
  if (!model || !model.internalModel) return { ok: false, error: '模型没有加载成功' };
  const core = model.internalModel.coreModel;
  const ids = (core && core._parameterIds) ? Array.from(core._parameterIds).map((x) => String(x)) : [];
  // 存在性判定 = ID ∈ 参数表（不用 getParameterIndex >= 0：幽灵索引恒真，旧能力报告因此恒显「参数齐全」）
  const idSet = new Set(ids);
  const expr = expressionNames();
  const motions = motionNames();
  const missing = [];
  const roles = {};
  for (const label of Object.keys(ROLES)) {
    const via = roleCandidates(label).find((id) => idSet.has(id)) || null;
    roles[label] = { ok: !!via, via };
    if (!via) missing.push(label);
  }
  return {
    ok: true,
    name: modelFileName || (model.internalModel.settings && model.internalModel.settings.name) || '(未命名模型)',
    exprCount: expr.length,
    motionCount: motions.length,
    paramCount: ids.length,
    parameters: ids,
    expressions: expr,
    motions: motions,
    missing: missing,
    roles: roles,
  };
}

// ---------------- 双模式：legacy（大肥鱼现有面板）/ generic（能力驱动面板） ----------------
// 默认：大肥鱼（profile=dafeiyu）→ legacy，现有面板一字不改；其他模型 → generic（缺能力控件隐藏+提示）。
// 开发/回退覆盖：URL ?ui=legacy / ?ui=generic，或 localStorage 'pet.uiMode'。
const DAFEIYU_MARKS = ['key7', 'key9', 'Clothes1', 'Param_Angle_Rotation86'];  // 大肥鱼特征参数（实测 Mavuika/薇薇安 均无）
let modelProfile = null;
let lastScan = null;
let uiMode = 'legacy';
function detectProfile(scan) {
  const ids = new Set((scan && scan.parameters) || []);
  const marks = DAFEIYU_MARKS.filter((m) => ids.has(m));
  return { id: marks.length === DAFEIYU_MARKS.length ? 'dafeiyu' : 'generic', marks };
}
function resolveUiMode() {
  let ov = null;
  try { ov = new URLSearchParams(location.search).get('ui'); } catch { /* ignore */ }
  if (!ov) { try { ov = localStorage.getItem('pet.uiMode'); } catch { /* ignore */ } }
  if (ov === 'legacy' || ov === 'generic') return ov;
  return modelProfile && modelProfile.id === 'dafeiyu' ? 'legacy' : 'generic';
}
function roleGate() {
  // generic 门控用：label → 是否具备（基于 P1-2 roles 报告，含别名命中）
  const gate = {};
  const roles = (modelScan || lastScan || {}).roles || {};
  for (const label of Object.keys(ROLES)) gate[label] = !!(roles[label] && roles[label].ok);
  return gate;
}

// FeatureRegistry：功能声明表（功能 → 所需参数角色 / 子部件角色）。
// 渲染端（buildPanel）用 featureState(id) 查询；增删功能、调整门控只改这张表。
// requires = 角色列表（见 ROLES）；parts = 功能内部子部件各自的角色（笑容的嘴/眼/眉分开门控）。
// legacy（大肥鱼）一律放行；generic 按 ROLES 报告判定。
const FEATURE_DEFS = {
  gaze:      { label: '鼠标视线追踪', requires: ['头部角度'] },
  headFollow:{ label: '头部跟随幅度', requires: ['头部角度'] },
  smile:     { label: '笑容（嘴 / 眼 / 眉）', requires: ['嘴部表情'], parts: { mouth: '嘴部表情', eyes: '笑眼', brow: '眉毛' } },
  sway:      { label: '随风摇摆', requires: ['身体角度'] },
  talk:      { label: '说话口型', requires: ['张嘴'] },
  rua:       { label: 'rua鱼交互', requires: ['眼睛开合', '头部角度', '身体角度'] },
  tilt:      { label: '悬停歪头', requires: ['头部角度'] },
  wander:    { label: '眼神飘', requires: ['头部角度'] },
  idleSmile: { label: '待机笑容池', requires: ['嘴部表情'] },
};
function featureState(id) {
  const def = FEATURE_DEFS[id];
  const pass = { ok: true, missing: [], partOk: () => true };
  if (!def || uiMode !== 'generic') return pass;
  const gate = roleGate();
  const missing = (def.requires || []).filter((r) => !gate[r]);
  return {
    ok: !missing.length,
    missing,
    partOk: (part) => {
      const role = def.parts && def.parts[part];
      return role ? !!gate[role] : true;
    },
  };
}

function showDialog(title, html, extraButtons) {
  let box = document.getElementById('genericDialog');
  if (!box) {
    box = document.createElement('div');
    box.id = 'genericDialog';
    box.style.cssText = 'position:fixed;inset:0;z-index:10005;display:none;align-items:center;justify-content:center;background:rgba(4,6,10,.6)';
    box.innerHTML = '<div style="width:min(560px,92%);max-height:78%;display:flex;flex-direction:column;' +
      'background:#141a26;border:1px solid rgba(255,255,255,.14);border-radius:14px;color:#e6eefc;' +
      'box-shadow:0 20px 60px rgba(0,0,0,.6);font:13px/1.7 system-ui,Microsoft YaHei">' +
      '<div id="gdTitle" style="padding:12px 16px 6px;font-size:14px;color:#7fd4ff"></div>' +
      '<div id="gdBody" style="padding:0 16px 12px;overflow:auto;white-space:normal"></div>' +
      '<div id="gdBtns" style="padding:10px 16px 14px;display:flex;gap:8px;justify-content:flex-end;border-top:1px solid rgba(255,255,255,.08)"></div>' +
      '</div>';
    document.body.appendChild(box);
    // 点暗色遮罩（卡片外）也能关闭
    box.addEventListener('click', (e) => { if (e.target === box) box.style.display = 'none'; });
  }
  box.querySelector('#gdTitle').textContent = title;
  box.querySelector('#gdBody').innerHTML = html;
  const btns = box.querySelector('#gdBtns');
  btns.innerHTML = '';
  const addBtn = (label, fn, primary) => {
    const b = document.createElement('button');
    b.textContent = label;
    b.style.cssText = 'padding:4px 14px;border-radius:8px;cursor:pointer;font:12.5px system-ui;' +
      (primary ? 'background:#2f6fb3;color:#fff;border:1px solid #4b8fd9' : 'background:#232c40;color:#e6eefc;border:1px solid rgba(255,255,255,.16)');
    b.addEventListener('click', fn);
    btns.appendChild(b);
  };
  (extraButtons || []).forEach((x) => addBtn(x.label, x.fn, x.primary));
  addBtn('关闭', () => { box.style.display = 'none'; }, true);
  box.style.display = 'flex';
}

function showModelReport(info) {
  if (!info || !info.ok) {
    showDialog('模型扫描失败', '<pre style="white-space:pre-wrap;color:#ffb4b4">' + escHTML(String((info && info.error) || '未知错误')) + '</pre>');
    return;
  }
  const lines = [
    '模型：<b>' + escHTML(info.name) + '</b>',
    '表情：' + info.exprCount + ' 个 · 动作：' + info.motionCount + ' 组 · 参数：' + info.paramCount + ' 个',
  ];
  if (info.missing.length) {
    lines.push('<span style="color:#ffd166">这个模型缺少这些参数，对应互动会降级（不报错，只是没反应）：</span>');
    lines.push('<ul style="margin:6px 0 0 18px;color:#ffd166">' + info.missing.map((x) => '<li>' + escHTML(x) + '</li>').join('') + '</ul>');
  } else {
    lines.push('<span style="color:#8be28b">大肥鱼需要的参数都在，全部互动可用。</span>');
  }
  lines.push('<div style="margin-top:10px;color:#9fb0cc;font-size:11.5px">表情/动作/参数控件已按这个模型重新生成；剧情、预设等其它功能不受影响。</div>');
  showDialog('模型检查结果', lines.join('<br>'));
}

function buildModelParamPanel() {
  const mount = document.getElementById('modelParamMount');
  // 正在弹出的就是「模型参数」这张卡时先收起来（别组的弹出不受影响）
  if (panelSubGroup && mount && mount.contains(panelSubGroup)) { try { closeGroupPop(); } catch { /* ignore */ } }
  if (!mount || !modelScan || !modelScan.parameters) return;
  const ids = modelScan.parameters;
  const named = ids.filter((id) => modelParamNames[id]).length;
  mount.innerHTML = '';
  const group = document.createElement('div');
  group.className = 'group collapsible collapsed';
  group.innerHTML =
    '<div class="gtitle" data-toggle><span><span class="caret">▸</span>模型参数（自动）</span>' +
    '<span class="tip">' + ids.length + ' 个' + (named ? ' · 中文名 ' + named : '') + '</span></div>' +
    '<div class="body">' +
      '<div class="hint">按这个皮套的参数生成，可搜索（中文名 / 参数 ID 都能搜）；手动调只影响本次运行</div>' +
      '<div class="btnrow"><input id="mpFilter" placeholder="搜索参数…" style="flex:1">' +
      '<button id="mpReset">全部归零</button><button id="mpDoc">参数说明</button></div>' +
      '<div id="mpList" style="max-height:240px;overflow:auto"></div>' +
    '</div>';
  mount.appendChild(group);
  // 动态创建的组：折叠/弹出交给 panelDelegatedClick（面板级委托），这里不再单独绑 toggle

  const list = group.querySelector('#mpList');
  const render = (filter) => {
    const q = String(filter || '').toLowerCase();
    const matched = ids.filter((id) => {
      const zh = modelParamNames[id] || '';
      return !q || id.toLowerCase().indexOf(q) >= 0 || zh.toLowerCase().indexOf(q) >= 0;
    });
    list.innerHTML = '';
    if (!matched.length) {
      list.innerHTML = '<div class="hint">没有匹配的参数</div>';
      return;
    }
    const isMarker = (zh) => /^[\s■<>\-—─═◆●○]+/.test(zh) || /下面|到此|结束|分组|说明/.test(zh);
    matched.slice(0, 250).forEach((id) => {
      const zh = modelParamNames[id] || '';
      // 分组标记（作者用 ■/<</-- 标的分区标题）只当小标题，不给滑杆
      if (zh && isMarker(zh)) {
        const cap = document.createElement('div');
        cap.className = 'hint';
        cap.style.cssText = 'margin:8px 0 2px;color:#7fb2e8;font-size:11px;letter-spacing:.5px';
        cap.textContent = zh.replace(/[■<>\-—─═]{2,}/g, ' ').trim() || zh;
        cap.title = id + ' = ' + zh;
        list.appendChild(cap);
        return;
      }
      const row = document.createElement('div');
      row.className = 'row';
      row.style.cssText = 'margin-top:3px;display:flex;align-items:center;gap:6px';
      row.innerHTML = '<span class="label" style="flex:1;font-size:11.5px;white-space:normal;line-height:1.3;word-break:break-word" title="' +
        escHTML(id + (zh ? ' = ' + zh : '')) + '">' +
        (zh ? escHTML(zh) + ' <span style="color:#5c7189">' + escHTML(id) + '</span>' : escHTML(id)) + '</span>';
      const rng = document.createElement('input');
      rng.type = 'range'; rng.min = '-30'; rng.max = '30'; rng.step = '0.5';
      rng.value = String(modelParamOverride[id] || 0);
      rng.style.width = '108px';
      const tip = document.createElement('span');
      tip.className = 'tip';
      tip.style.cssText = 'width:34px;text-align:right;font-size:11px';
      tip.textContent = rng.value;
      rng.addEventListener('input', () => {
        modelParamOverride[id] = Number(rng.value);
        tip.textContent = rng.value;
      });
      row.appendChild(rng);
      row.appendChild(tip);
      list.appendChild(row);
    });
    if (matched.length > 250) {
      const more = document.createElement('div');
      more.className = 'hint';
      more.textContent = '还有 ' + (matched.length - 250) + ' 个参数，用搜索缩小范围';
      list.appendChild(more);
    }
  };
  render('');
  const filter = group.querySelector('#mpFilter');
  if (filter) filter.addEventListener('input', () => render(filter.value));
  const docBtn = group.querySelector('#mpDoc');
  if (docBtn) docBtn.addEventListener('click', () => {
    openHelp('参数说明.md');
  });
  const reset = group.querySelector('#mpReset');
  if (reset) reset.addEventListener('click', () => {
    modelParamOverride = {};
    groupScope(group).querySelectorAll('input[type=range]').forEach((r) => {
      r.value = '0';
      const tip = r.parentElement.querySelector('.tip');
      if (tip) tip.textContent = '0';
    });
  });
}

async function loadModelParamNames() {
  try {
    if (window.petApi && window.petApi.getParamNames) {
      const r = await window.petApi.getParamNames();
      if (r && r.ok && r.names) {
        modelParamNames = r.names;
        return true;
      }
      console.warn('[model] 参数名读取失败:', r && r.error);
    }
  } catch (e) { console.warn('[model] 参数名读取异常', e); }
  // 兜底：直接从模型目录的 cdi3 读（浏览器调试 / 主进程读不到时）
  try {
    const s = model && model.internalModel && model.internalModel.settings;
    const fr = (s && s.json && s.json.FileReferences) || {};
    const rel = fr.DisplayInfo;
    if (rel) {
      const resp = await fetch('/model/' + String(rel).split('/').map(encodeURIComponent).join('/'), { cache: 'no-store' });
      if (resp.ok) {
        const j = await resp.json();
        const map = {};
        for (const p of (j.Parameters || [])) if (p && p.Id) map[p.Id] = String(p.Name || '').trim();
        if (Object.keys(map).length) {
          modelParamNames = map;
          return true;
        }
      }
    }
  } catch (e) { console.warn('[model] cdi3 兜底读取失败', e); }
  return false;
}

function refreshModelScan(report) {
  modelScan = scanModel();
  const el = document.getElementById('modelScanInfo');
  if (el) {
    if (modelScan.ok) {
      el.innerHTML = '名称：<b>' + escHTML(modelScan.name) + '</b><br>表情 ' + modelScan.exprCount +
        ' · 动作 ' + modelScan.motionCount + ' · 参数 ' + modelScan.paramCount +
        (modelScan.missing.length
          ? '<br><span style="color:#ffd166">缺少：' + modelScan.missing.map(escHTML).join('、') + '</span>'
          : '<br><span style="color:#8be28b">参数齐全（大肥鱼全部功能可用）</span>');
    } else {
      el.textContent = '扫描失败：' + (modelScan.error || '未知');
    }
  }
  buildModelParamPanel();
  if (report) showModelReport(modelScan);
  loadModelParamNames().then((got) => {
    if (got) buildModelParamPanel();
  });
  return modelScan;
}

// ---------------- 没有皮套时的向导 ----------------
async function showModelMissing(err) {
  const box = document.getElementById('modelMissing');
  if (!box) return;
  let info = null;
  try { info = window.petApi && window.petApi.getModelInfo ? await window.petApi.getModelInfo() : null; } catch { /* ignore */ }
  const title = box.querySelector('.mm-title');
  const body = box.querySelector('.mm-body');
  const none = !!(info && !info.ok);
  if (title) title.textContent = none ? '还没有设置皮套（模型）' : '皮套加载失败';
  if (body) {
    body.innerHTML = none
      ? '这个程序<b>不带模型文件</b>（模型作者的授权要求：不能重新分发模型文件）。<br>'
        + '请先从作者发布的原始页面下载「大肥鱼」模型并<b>解压</b>，'
        + '再点下面的按钮，选中解压后「包含 model3.json 的那一层」文件夹。'
      : '读取模型时出错了：<br><pre style="white-space:pre-wrap;max-height:200px;overflow:auto">' +
        escHTML(String((err && err.stack) || (err && err.message) || err || '')) + '</pre>';
  }
  box.classList.add('show');
  try { setPanel(false); } catch { /* ignore */ }
}

(function bindModelMissingUI() {
  const box = document.getElementById('modelMissing');
  if (!box) return;
  const hint = box.querySelector('.mm-hint');
  const pick = box.querySelector('#mmPick');
  if (pick) {
    pick.addEventListener('click', async () => {
      if (!window.petApi || !window.petApi.pickModelDir) {
        if (hint) hint.textContent = '目录选择只在桌面版可用（浏览器调试请设 PET_MODEL_DIR 环境变量）';
        return;
      }
      if (hint) hint.textContent = '等你选文件夹…';
      try {
        const r = await window.petApi.pickModelDir();
        if (r && r.ok) { if (hint) hint.textContent = '已切换：' + r.name + '，正在重载…'; location.reload(); }
        else if (r && r.error) { if (hint) hint.textContent = r.error; }
        else if (hint) hint.textContent = '';
      } catch (e) { if (hint) hint.textContent = '选择失败：' + e.message; }
    });
  }
  const help = box.querySelector('#mmHelp');
  if (help) help.addEventListener('click', () => { try { openHelp(); } catch { /* ignore */ } });
})();


// ---- 使用说明：事件委托兜底（防止绑定遗漏） ----
document.addEventListener('click', (ev) => {
  const t = ev.target;
  if (!t || !t.closest) return;
  if (t.closest('#helpClose')) { closeHelp(); return; }
  if (t.closest('#btnHelpTop') || t.closest('#btnHelp')) {
    try { setPanel(false); } catch { /* ignore */ }
    openHelp();
    return;
  }
  if (t.closest('#btnMemo')) {
    try { setPanel(false); } catch { /* ignore */ }
    openNote();
  }
});
