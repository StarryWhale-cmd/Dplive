// Dplive 桌面版 —— Electron 主进程
// 职责：透明置顶窗、内置静态服务（渲染器 + 模型）、窗口拖拽/缩放/穿透、模型清单注入
const { app, BrowserWindow, ipcMain, Menu, Tray, nativeImage, shell } = require('electron');
const path = require('path');
const os = require('os');
const zlib = require('zlib');
const fs = require('fs');
const http = require('http');
const { parseVtsHotkey } = require('./renderer/hotkey-parse');

const ROOT = __dirname;
const RENDERER = path.join(ROOT, 'renderer');

// ---------------- 皮套（Live2D 模型）目录 ----------------
// 授权约束：模型作者明确「禁止擅自重新分发模型文件」，
// 所以**程序不内置模型**，只认用户自己下载解压的目录。发给别人时只发程序。
// 解析顺序：PET_MODEL_DIR 环境变量 → settings.json 的 modelDir → 历史路径（仅开发者可用 PET_LEGACY_MODEL_DIR 显式指定）
const LEGACY_MODEL_DIR = process.env.PET_LEGACY_MODEL_DIR || '';
let modelDir = '';   // 模型所在目录（= model3.json 那一层）
let modelPath = '';  // *.model3.json 的绝对路径
// 第二模型（多模型同屏 B1/B2）：多模型剧情用
let modelDir2 = '';
let modelPath2 = '';
let modelManifest2 = null;
// 第二模型切换候选：选目录时只登记，不改变当前 modelDir2、不写 settings；
// 渲染器预检并成功加载候选模型后再 IPC 提交，失败/取消都不会破坏旧 B。
const model2Candidates = new Map();   // token -> { dir, file, manifest }
let model2CandidateSeq = 0;
// 冒烟测试写独立配置文件，别把测试用的滑杆值写进用户真实设置
const SETTINGS_PATH = path.join(ROOT, process.env.PET_SMOKE === '1' ? 'settings.smoke.json' : 'settings.json');

/** 持久化设置：目前只有画质档位 */
function loadSettings() {
  try { return JSON.parse(fs.readFileSync(SETTINGS_PATH, 'utf8')); } catch { return {}; }
}
function saveSettings(patch) {
  const cur = loadSettings();
  const next = { ...cur, ...patch };
  try { fs.mkdirSync(ROOT, { recursive: true }); fs.writeFileSync(SETTINGS_PATH, JSON.stringify(next, null, 2)); } catch { /* ignore */ }
  return next;
}
let quality = loadSettings().quality === 'low' ? 'low' : 'high';

/** 在 dir 里（最多往下钻 2 层）找 *.model3.json，优先名字带「大肥鱼」的 */
function findModel3(dir, depth) {
  const d = depth || 0;
  let entries;
  try { entries = fs.readdirSync(dir, { withFileTypes: true }); } catch { return null; }
  const jsons = entries
    .filter((e) => e.isFile() && /\.model3\.json$/i.test(e.name))
    .map((e) => path.join(dir, e.name));
  if (jsons.length) {
    const best = jsons.find((f) => path.basename(f).indexOf('大肥鱼') >= 0) || jsons[0];
    return { dir, file: best };
  }
  if (d >= 2) return null;
  for (const e of entries) {
    if (!e.isDirectory()) continue;
    // 别为了找模型去遍历整个盘
    if (/^(node_modules|\.git|System Volume Information|\$Recycle)/i.test(e.name)) continue;
    const r = findModel3(path.join(dir, e.name), d + 1);
    if (r) return r;
  }
  return null;
}

/** 按 环境变量 → 已保存设置 → 历史默认路径 找模型 */
function resolveModel() {
  const tries = [];
  if (process.env.PET_MODEL_DIR) tries.push(process.env.PET_MODEL_DIR);
  const saved = loadSettings().modelDir;
  if (saved) tries.push(saved);
  if (LEGACY_MODEL_DIR) tries.push(LEGACY_MODEL_DIR);
  for (const t of tries) {
    const found = findModel3(t, 0);
    if (found) {
      modelDir = found.dir;
      modelPath = found.file;
      return true;
    }
  }
  modelDir = '';
  modelPath = '';
  return false;
}

/** 用户选好目录后应用（选择框和启动共用） */
function applyModelDir(dir) {
  const found = findModel3(dir, 0);
  if (!found) {
    return { ok: false, error: '没在这个文件夹里找到 *.model3.json —— 要选解压后「包含 model3.json 的那一层」' };
  }
  modelDir = found.dir;
  modelPath = found.file;
  modelManifest = null;                 // 下次请求重新生成清单
  saveSettings({ modelDir });
  flog('[model] ->', modelDir, '|', path.basename(modelPath));
  return { ok: true, dir: modelDir, file: modelPath, name: path.basename(modelPath) };
}

/** 第二模型：解析（环境变量 → 设置） */
function resolveModel2() {
  const tries = [];
  if (process.env.PET_MODEL_DIR2) tries.push(process.env.PET_MODEL_DIR2);
  const saved = loadSettings().modelDir2;
  if (saved) tries.push(saved);
  for (const t of tries) {
    const found = findModel3(t, 0);
    if (found) {
      modelDir2 = found.dir;
      modelPath2 = found.file;
      return true;
    }
  }
  modelDir2 = '';
  modelPath2 = '';
  return false;
}

/** 第二模型：登记候选目录（不落盘、不切换当前模型） */
function makeModelDir2Candidate(dir) {
  const found = findModel3(dir, 0);
  if (!found) {
    return { ok: false, error: '没在这个文件夹里找到 *.model3.json —— 要选解压后「包含 model3.json 的那一层」' };
  }
  const token = 'c' + (++model2CandidateSeq) + '-' + Date.now().toString(36);
  model2Candidates.set(token, { dir: found.dir, file: found.file, manifest: null });
  flog('[model2-candidate] +', token, '|', path.basename(found.file));
  return { ok: true, candidate: true, token, dir: found.dir, file: found.file, name: path.basename(found.file) };
}
function getModel2Candidate(token) {
  return model2Candidates.get(String(token || '')) || null;
}

/** 第二模型：用户确认加载成功后提交目录（此时才切换并保存 settings） */
function applyModelDir2(dir) {
  const found = findModel3(dir, 0);
  if (!found) {
    return { ok: false, error: '没在这个文件夹里找到 *.model3.json —— 要选解压后「包含 model3.json 的那一层」' };
  }
  modelDir2 = found.dir;
  modelPath2 = found.file;
  modelManifest2 = null;
  saveSettings({ modelDir2 });
  flog('[model2] ->', modelDir2, '|', path.basename(modelPath2));
  return { ok: true, dir: modelDir2, file: modelPath2, name: path.basename(modelPath2) };
}

resolveModel();
resolveModel2();

// 本机 Chromium 的 GPU 进程在默认沙箱下起不来（launch-failed / error_code=18），
// 启动脚本已经带了 --no-sandbox，这里再兜一层（npm start 时也能生效）。
// 桌宠只加载本地文件，不访问外部网页，风险可控。
app.commandLine.appendSwitch('no-sandbox');
// 本地调试端口（127.0.0.1 CDP）：默认关闭。开发/自动化时用环境变量 PET_DEBUG_PORT=9222 才打开；
// 发布版不开（开着本机任意进程都能连 CDP 读 localStorage 里的 API Key / 调 llmChat，见开发记录 §105、§132）。
if (process.env.PET_DEBUG_PORT) {
  const dp = String(process.env.PET_DEBUG_PORT).replace(/[^0-9]/g, '') || '9222';
  app.commandLine.appendSwitch('remote-debugging-port', dp);
}

// ---- 启动日志：闪退时这里是唯一线索 ----
const LOG_DIR = path.join(ROOT, 'logs');
const LOG_FILE = path.join(LOG_DIR, 'main.log');

function flog(...args) {
  try {
    fs.mkdirSync(LOG_DIR, { recursive: true });
    const line = args
      .map((a) => (a instanceof Error ? a.stack || a.message : typeof a === 'string' ? a : JSON.stringify(a)))
      .join(' ');
    fs.appendFileSync(LOG_FILE, `[${new Date().toISOString()}] ${line}\n`);
  } catch {
    /* 日志失败不能影响启动 */
  }
}

flog('=== boot ===', process.execPath, process.argv.join(' '));

process.on('uncaughtException', (e) => {
  flog('UNCAUGHT_EXCEPTION', e);
  console.error(e);
});
process.on('unhandledRejection', (e) => {
  flog('UNHANDLED_REJECTION', e);
  console.error(e);
});

// userData 决定 Chromium 把 profile / 单实例锁 / 缓存放哪儿。
// · 启动器传了 --user-data-dir（推荐）：Chromium 在 JS 之前就用它建 profile 了，
//   这里绝对不能再改，否则两边不一致。
// · PET_USERDATA：冒烟测试/自动化用，避免污染真实 profile。
// · 都没有：默认放 %APPDATA%\dplive-desktop（工作区外，避开 DSH 的继承 ACE）；
//   若旧名 %APPDATA%\dsh-desk-pet 已有数据且新目录还没建，则沿用旧目录（升级不丢数据）。
try {
  const cliUserData = (process.argv.find((a) => a.startsWith('--user-data-dir=')) || '').slice('--user-data-dir='.length);
  if (cliUserData) {
    flog('userData = (cli)', cliUserData);
  } else {
    let userData = process.env.PET_USERDATA || path.join(app.getPath('appData'), 'dplive-desktop');
    try {
      const legacyData = path.join(app.getPath('appData'), 'dsh-desk-pet');
      if (!process.env.PET_USERDATA && !fs.existsSync(userData) && fs.existsSync(legacyData)) userData = legacyData;
    } catch { /* ignore */ }
    try { fs.mkdirSync(userData, { recursive: true }); } catch { /* 已存在/无权限 */ }
    app.setPath('userData', userData);
    flog('userData =', userData);
  }
} catch (e) {
  flog('setPath failed', e);
}

if (process.env.PET_SOFTWARE_GL === '1') {
  app.disableHardwareAcceleration();
  flog('hardware acceleration disabled');
}

const MIME = {
  '.html': 'text/html; charset=utf-8',
  '.js': 'application/javascript; charset=utf-8',
  '.css': 'text/css; charset=utf-8',
  '.json': 'application/json; charset=utf-8',
  '.png': 'image/png',
  '.jpg': 'image/jpeg',
  '.jpeg': 'image/jpeg',
  '.webp': 'image/webp',
  '.moc3': 'application/octet-stream',
};

/**
 * 原始 model3.json 里没有 Expressions / Motions（VTube Studio 是另外登记的），
 * 这里在内存里补全成可被 pixi-live2d-display 直接消费的清单，不修改用户的模型目录。
 */
// ---- 省显存用的 2K 贴图：本地生成，不随程序分发 ----
// 模型授权禁止重新分发模型文件，降采样贴图也属于模型资源。
// 放到 userData（install/.userdata/tex2k）而不是程序目录：
// 这样把程序目录整个压缩发给别人时，不会把模型贴图一起带出去。
function texCandidates() {
  const out = [];
  try { out.push(path.join(app.getPath('userData'), 'tex2k')); } catch { /* ignore */ }
  out.push(path.join(ROOT, 'assets', 'tex'));   // 老版本留下的位置，兼容读取
  return out;
}
function texDirWrite() { return texCandidates()[0]; }
function texDirServing() {
  for (const d of texCandidates()) {
    try { if (fs.existsSync(path.join(d, 'texture_00.png'))) return d; } catch { /* ignore */ }
  }
  return texDirWrite();
}
let lowTexSig = '';

/** 从 model3.json 里拿到贴图的原图路径 */
function modelTextureFiles() {
  if (!modelPath) return [];
  try {
    const raw = JSON.parse(fs.readFileSync(modelPath, 'utf8'));
    const list = (raw.FileReferences && raw.FileReferences.Textures) || [];
    return list.map((rel) => path.resolve(modelDir, rel));
  } catch { return []; }
}

/** 用用户自己的贴图生成 2K 版本（源文件变了就重新生成） */
function ensureLowTextures() {
  const srcs = modelTextureFiles();
  if (!srcs.length) return false;
  const sig = srcs.map((f) => {
    try { const st = fs.statSync(f); return f + ':' + st.size + ':' + st.mtimeMs; } catch { return f + ':0'; }
  }).join('|');
  const out = texDirWrite();
  const stamp = path.join(out, 'source.txt');
  try {
    const have = fs.readdirSync(out).filter((f) => /^texture_\d+\.png$/.test(f));
    if (have.length === srcs.length && fs.readFileSync(stamp, 'utf8').trim() === sig) return true;
  } catch { /* 没有就生成 */ }

  const { nativeImage } = require('electron');
  fs.mkdirSync(out, { recursive: true });
  let made = 0;
  srcs.forEach((src, i) => {
    try {
      if (!fs.existsSync(src)) return;
      let img = nativeImage.createFromPath(src);
      if (img.isEmpty()) { flog('[tex] 读不出来', src); return; }
      const size = img.getSize();
      if (size.width > 2048) img = img.resize({ width: 2048, quality: 'best' });
      fs.writeFileSync(path.join(out, 'texture_' + String(i).padStart(2, '0') + '.png'), img.toPNG());
      made++;
    } catch (e) { flog('[tex] 生成失败', src, e.message); }
  });
  if (made) {
    try { fs.writeFileSync(stamp, sig, 'utf8'); } catch { /* ignore */ }
    flog('[tex] 已用本机模型生成', made, '张 2K 贴图 ->', out);
  }
  return made > 0;
}

function buildModelManifestFor(dir, file, useLowTex) {
  const raw = JSON.parse(fs.readFileSync(file, 'utf8'));
  raw.FileReferences = raw.FileReferences || {};

  // 优先用预降采样的贴图（4K/8K 原图在几百像素的窗口里是浪费，还容易锯齿；只对主模型）
  if (useLowTex) {
    let texDir = texDirServing();
    if (quality === 'low') {
      try { ensureLowTextures(); } catch (e) { flog('[tex] ensure failed', e); }
      texDir = texDirServing();
    }
    if (quality === 'low' && fs.existsSync(path.join(texDir, 'texture_00.png'))) {
      raw.FileReferences.Textures = fs
        .readdirSync(texDir)
        .filter((f) => /^texture_\d+\.png$/.test(f))
        .sort()
        .map((f) => 'tex/' + f);
    }
  }

  // 表情/动作：model3.json 已有引用就尊重（作者意图优先）；没有才扫目录注入。
  // 扫描范围 = Exp3/ / Animation/ 子目录（传统约定）+ 模型根目录（不少模型把资源散放在根目录）。
  // 只按统一的 .exp3.json / .motion3.json 扩展名匹配——文件名/目录名各家随意，扩展名是 Cubism 规范。
  if (!raw.FileReferences.Expressions || !raw.FileReferences.Expressions.length) {
    const exps = [];
    const seen = new Set();
    const pushExp = (f, prefix) => {
      const n = path.basename(f, '.exp3.json');
      if (!seen.has(n)) { seen.add(n); exps.push({ Name: n, File: prefix + f }); }
    };
    const expDir = path.join(dir, 'Exp3');
    if (fs.existsSync(expDir)) {
      for (const f of fs.readdirSync(expDir).filter((x) => x.endsWith('.exp3.json')).sort()) pushExp(f, 'Exp3/');
    }
    for (const f of fs.readdirSync(dir).filter((x) => x.endsWith('.exp3.json')).sort()) pushExp(f, '');
    if (exps.length) raw.FileReferences.Expressions = exps;
  }
  if (!raw.FileReferences.Motions || !Object.keys(raw.FileReferences.Motions).length) {
    const motions = {};
    const pushMot = (f, prefix) => {
      const n = path.basename(f, '.motion3.json');
      const key = n === 'IDLE' ? 'Idle' : n;
      if (!(key in motions)) motions[key] = [{ File: prefix + f, FadeInTime: 0.3, FadeOutTime: 0.3 }];
    };
    const motionDir = path.join(dir, 'Animation');
    if (fs.existsSync(motionDir)) {
      for (const f of fs.readdirSync(motionDir).filter((x) => x.endsWith('.motion3.json')).sort()) pushMot(f, 'Animation/');
    }
    for (const f of fs.readdirSync(dir).filter((x) => x.endsWith('.motion3.json')).sort()) pushMot(f, '');
    if (Object.keys(motions).length) raw.FileReferences.Motions = motions;
  }
  return raw;
}

function buildModelManifest() {
  if (!modelPath) throw new Error('还没有设置皮套（模型）目录');
  return buildModelManifestFor(modelDir, modelPath, true);
}
function buildModelManifest2() {
  if (!modelPath2) throw new Error('还没设置第二个模型目录');
  return buildModelManifestFor(modelDir2, modelPath2, false);
}

// VTube Studio 键盘热键：从模型目录的 *.vtube.json 读 Hotkeys（如"小键盘1去水印"）
function buildHotkeysFor(dir) {
  const out = [];
  if (!dir) return out;
  let files = [];
  try { files = fs.readdirSync(dir).filter((f) => /\.vtube\.json$/i.test(f)); } catch { return out; }
  for (const f of files) {
    try {
      const j = JSON.parse(fs.readFileSync(path.join(dir, f), 'utf8'));
      for (const h of (j.Hotkeys || [])) {
        if (!h) continue;
        out.push(parseVtsHotkey(h));
      }
    } catch { /* 单个文件坏掉不影响其他 */ }
  }
  return out;
}

let modelManifest = null;
let win = null;
let server = null;

// ---------------- 窗口边界约束 ----------------
// 以前「调整边框大小」没有上限：窗口能被拉成 2516×1648、坐标 (-952,-336)，
// 比屏幕还大且大半在屏幕外 —— 桌宠只露出一点点，挂件/面板也跟着飘走。
// 这里统一夹紧：尺寸不超过工作区，位置必须在工作区内。
function workAreaDip() {
  try {
    const { screen } = require('electron');
    return screen.getPrimaryDisplay().workArea;
  } catch {
    return { x: 0, y: 0, width: 1280, height: 800 };
  }
}

function clampWinBounds(b) {
  const wa = workAreaDip();
  const w = Math.max(MIN_W, Math.min(Math.round(Number(b.width) || 460), wa.width));
  const h = Math.max(MIN_H, Math.min(Math.round(Number(b.height) || 720), wa.height));
  const x = Math.max(wa.x, Math.min(Math.round(Number(b.x) || 0), wa.x + wa.width - w));
  const y = Math.max(wa.y, Math.min(Math.round(Number(b.y) || 0), wa.y + wa.height - h));
  return { x, y, width: w, height: h };
}

/** 把窗摆回右下角（大小也夹紧）——托盘菜单和「窗口跑丢」时用 */
function bringBackOnScreen() {
  if (!win || win.isDestroyed()) return;
  const wa = workAreaDip();
  const b = win.getBounds();
  const w = Math.min(Math.max(MIN_W, b.width), wa.width);
  const h = Math.min(Math.max(MIN_H, b.height), wa.height);
  win.setBounds({ x: wa.x + wa.width - w - 40, y: wa.y + wa.height - h - 12, width: w, height: h }, false);
  win.show();
  win.focus();
  flog('[window] 叫回屏幕', JSON.stringify(win.getBounds()));
}

function startServer() {
  return new Promise((resolve, reject) => {
    const srv = http.createServer((req, res) => {
      let url;
      try {
        url = decodeURIComponent(req.url.split('?')[0]);
      } catch {
        res.writeHead(400).end('bad url');
        return;
      }

      // ---- 剧情图片库（场景图）：/storyimg/<id>.webp 原图、/storyimg/t/<thumb> 缩略图 ----
      if (url.startsWith('/storyimg/')) {
        let rel = url.slice('/storyimg/'.length);
        if (rel.startsWith('t/')) rel = rel.slice(2);
        if (!/^[a-zA-Z0-9_.-]+$/.test(rel)) { res.writeHead(404).end('404'); return; }
        const dir = storyImgDir();
        const file = path.resolve(dir, rel);
        if (!file.startsWith(path.resolve(dir) + path.sep)) { res.writeHead(403).end('forbidden'); return; }
        fs.readFile(file, (err, data) => {
          if (err) { res.writeHead(404).end('404 ' + url); return; }
          const ext = path.extname(file).toLowerCase();
          res.writeHead(200, {
            'Content-Type': MIME[ext] || 'application/octet-stream',
            'Cache-Control': 'public, max-age=31536000, immutable',
          });
          res.end(data);
        });
        return;
      }

      // ---- 通用状态源的 HTTP 接口 ----
      if (url === '/state' || url === '/pet-state') {
        // CORS 只放行本机来源（curl/Node 脚本没有 Origin；浏览器只认 loopback 页面）：
        // 外网网页发起的一律 403 —— 不让任意网站隔着浏览器改桌宠状态/读状态（开发记录 §133）。
        const origin = String((req.headers && req.headers.origin) || '');
        const localOrigin = !origin || /^https?:\/\/(127\.0\.0\.1|localhost|\[::1\])(:\d+)?$/i.test(origin);
        if (!localOrigin) {
          res.writeHead(403, { 'Content-Type': 'text/plain; charset=utf-8' }).end('origin not allowed');
          return;
        }
        const CORS = {
          'Access-Control-Allow-Origin': origin || '*',
          'Access-Control-Allow-Methods': 'GET, POST, OPTIONS',
          'Access-Control-Allow-Headers': 'Content-Type',
        };
        if (req.method === 'OPTIONS') {
          res.writeHead(204, CORS).end();
          return;
        }
        if (req.method === 'GET') {
          res.writeHead(200, { ...CORS, 'Content-Type': MIME['.json'], 'Cache-Control': 'no-store' });
          res.end(JSON.stringify({
            ok: true,
            dshActive: dshActive(),
            dshPhase: lastDsh.phase,
            generic: lastGeneric,
            enabled: genericEnabled,
            phases: Object.keys(GENERIC_PHASES),
            toolExamples: ['read', 'write', 'pwsh', 'web_search'],
          }));
          return;
        }
        if (req.method === 'POST') {
          let body = '';
          let tooBig = false;
          req.on('data', (c) => {
            if (tooBig) return;
            body += c;
            if (body.length > 4096) {
              tooBig = true;
              try { res.writeHead(413).end('too big'); } catch { /* ignore */ }
              req.destroy();
            }
          });
          req.on('end', () => {
            if (tooBig) return;
            let payload;
            try { payload = JSON.parse(body || '{}'); } catch { payload = String(body || '').trim(); }
            const obj = payload && typeof payload === 'object' ? payload : { phase: payload };
            const ok = applyGenericState({ ...obj, source: 'http' });
            res.writeHead(ok ? 200 : 409, { ...CORS, 'Content-Type': MIME['.json'], 'Cache-Control': 'no-store' });
            res.end(JSON.stringify({ ok, phase: lastGeneric.phase, dshActive: dshActive() }));
          });
          return;
        }
        res.writeHead(405, { 'Content-Type': 'text/plain; charset=utf-8' }).end('method not allowed');
        return;
      }

      if (url === '/model/pet.model3.json') {
        try {
          if (!modelManifest) modelManifest = buildModelManifest();
          res.writeHead(200, { 'Content-Type': MIME['.json'], 'Cache-Control': 'no-store' });
          res.end(JSON.stringify(modelManifest));
        } catch (e) {
          flog('manifest error', e);
          res.writeHead(500).end('manifest error: ' + e.message);
        }
        return;
      }

      if (url === '/model/name') {
        // 模型显示名：原始 model3 文件名（很多模型 settings.name 是 "model"，不可用）
        res.writeHead(200, { 'Content-Type': 'text/plain; charset=utf-8', 'Cache-Control': 'no-store' });
        res.end(modelPath ? path.basename(modelPath, '.model3.json') : '');
        return;
      }

      if (url === '/model/hotkeys.json') {
        // VTube Studio 键盘热键（*.vtube.json 的 Hotkeys：小键盘/数字键 → 表情开关，如"小键盘1去水印"）
        res.writeHead(200, { 'Content-Type': MIME['.json'], 'Cache-Control': 'no-store' });
        res.end(JSON.stringify({ hotkeys: buildHotkeysFor(modelDir) }));
        return;
      }

      // 第二模型候选资源：供渲染器在提交前预检/临时加载，不影响正在使用的 /model2
      const candMatch = url.match(/^\/model2-candidate\/([^/]+)\/(.*)$/);
      if (candMatch) {
        const cand = getModel2Candidate(candMatch[1]);
        if (!cand) { res.writeHead(404, { 'Content-Type': 'text/plain; charset=utf-8' }).end('no candidate'); return; }
        const rest = candMatch[2];
        if (rest === 'pet.model3.json') {
          try {
            if (!cand.manifest) cand.manifest = buildModelManifestFor(cand.dir, cand.file, false);
            res.writeHead(200, { 'Content-Type': MIME['.json'], 'Cache-Control': 'no-store' });
            res.end(JSON.stringify(cand.manifest));
          } catch (e) {
            flog('candidate manifest error', e);
            res.writeHead(500).end('manifest error: ' + e.message);
          }
          return;
        }
        if (rest === 'name') {
          res.writeHead(200, { 'Content-Type': 'text/plain; charset=utf-8', 'Cache-Control': 'no-store' });
          res.end(path.basename(cand.file, '.model3.json'));
          return;
        }
        if (rest === 'hotkeys.json') {
          res.writeHead(200, { 'Content-Type': MIME['.json'], 'Cache-Control': 'no-store' });
          res.end(JSON.stringify({ hotkeys: buildHotkeysFor(cand.dir) }));
          return;
        }
        const baseDir = path.resolve(cand.dir);
        const file = path.resolve(baseDir, rest);
        if (!file.startsWith(baseDir + path.sep)) { res.writeHead(403).end('forbidden'); return; }
        fs.readFile(file, (err, data) => {
          if (err) { res.writeHead(404).end('404 ' + url); return; }
          res.writeHead(200, {
            'Content-Type': MIME[path.extname(file).toLowerCase()] || 'application/octet-stream',
            'Cache-Control': 'no-store',
          });
          res.end(data);
        });
        return;
      }

      if (url === '/model2/hotkeys.json') {
        // 第二模型也支持模型自带的 VTS 热键（如 miku 的小键盘1去水印）
        res.writeHead(200, { 'Content-Type': MIME['.json'], 'Cache-Control': 'no-store' });
        res.end(JSON.stringify({ hotkeys: buildHotkeysFor(modelDir2) }));
        return;
      }

      // 第二模型（多模型同屏 B1/B2）
      if (url === '/model2/pet.model3.json') {
        if (!modelPath2) { res.writeHead(404, { 'Content-Type': 'text/plain; charset=utf-8' }).end('no model2'); return; }
        try {
          if (!modelManifest2) modelManifest2 = buildModelManifest2();
          res.writeHead(200, { 'Content-Type': MIME['.json'], 'Cache-Control': 'no-store' });
          res.end(JSON.stringify(modelManifest2));
        } catch (e) {
          flog('manifest2 error', e);
          res.writeHead(500).end('manifest2 error: ' + e.message);
        }
        return;
      }

      if (url === '/model2/name') {
        res.writeHead(200, { 'Content-Type': 'text/plain; charset=utf-8', 'Cache-Control': 'no-store' });
        res.end(modelPath2 ? path.basename(modelPath2, '.model3.json') : '');
        return;
      }

      let base;
      let rel;
      if (url.startsWith('/model/tex/')) {
        base = texDirServing();
        rel = url.slice('/model/tex/'.length);
      } else if (url.startsWith('/model2/')) {
        if (!modelDir2) {
          res.writeHead(404, { 'Content-Type': 'text/plain; charset=utf-8' }).end('no model2 dir');
          return;
        }
        base = modelDir2;
        rel = url.slice('/model2/'.length);
      } else if (url.startsWith('/model/')) {
        if (!modelDir) {
          res.writeHead(404, { 'Content-Type': 'text/plain; charset=utf-8' }).end('no model dir');
          return;
        }
        base = modelDir;
        rel = url.slice('/model/'.length);
      } else {
        base = RENDERER;
        rel = url === '/' ? 'index.html' : url.slice(1);
      }

      const file = path.resolve(base, rel);
      if (!file.startsWith(path.resolve(base))) {
        res.writeHead(403).end('forbidden');
        return;
      }

      fs.readFile(file, (err, data) => {
        if (err) {
          res.writeHead(404).end('404 ' + url);
          return;
        }
        res.writeHead(200, {
          'Content-Type': MIME[path.extname(file).toLowerCase()] || 'application/octet-stream',
          'Cache-Control': 'no-store',
        });
        res.end(data);
      });
    });

    // 通用状态源需要一个稳定端口：优先 18780（被占用就退回随机端口）。
    // 实际端口写到 state-port.txt，脚本可以读它。
    const preferred = Number(process.env.PET_STATE_PORT || 18780);
    const listenOnce = (port) => new Promise((res2, rej2) => {
      const onErr = (e) => { srv.removeListener('listening', onOk); rej2(e); };
      const onOk = () => {
        srv.removeListener('error', onErr);
        const p = srv.address() && srv.address().port;
        stateServerPort = p;
        try { fs.writeFileSync(path.join(ROOT, 'state-port.txt'), String(p), 'utf8'); } catch { /* ignore */ }
        res2(p);
      };
      srv.once('error', onErr);
      srv.once('listening', onOk);
      srv.listen(port, '127.0.0.1');
    });
    listenOnce(preferred)
      .then((p) => { flog('[state] http://127.0.0.1:' + p + '/state'); resolve(srv); })
      .catch(() => listenOnce(0)
        .then((p) => { flog('[state] 18780 被占用，改随机端口', p); resolve(srv); })
        .catch(reject));
  });
}

async function createWindow() {
  // screen 只能用 app ready 之后取，不要在文件顶部解构
  const { screen } = require('electron');

  server = await startServer();
  const port = server.address().port;
  flog('server on port', port);

  const { workArea } = screen.getPrimaryDisplay();
  // 记住上次的位置和大小，但必须夹在工作区内；存档明显超过屏幕说明以前被拉坏了 → 重置
  const savedWin = loadSettings().window || null;
  let width = 460;
  let height = 720;
  let posX = workArea.x + workArea.width - width - 40;
  let posY = workArea.y + workArea.height - height - 10;
  if (savedWin) {
    const c = clampWinBounds(savedWin);
    const oversized = Math.abs(c.width - Number(savedWin.width || 0)) > 2 ||
                      Math.abs(c.height - Number(savedWin.height || 0)) > 2;
    if (oversized) {
      flog('[window] 存档窗口超出屏幕，重置为默认大小', JSON.stringify(savedWin), '->', JSON.stringify(c));
    } else {
      width = c.width;
      height = c.height;
      posX = c.x;
      posY = c.y;
    }
  }

  win = new BrowserWindow({
    width,
    height,
    x: posX,
    y: posY,
    transparent: true,
    frame: false,
    resizable: true,
    movable: true,
    alwaysOnTop: true,
    skipTaskbar: true,
    hasShadow: false,
    focusable: true,
    backgroundColor: '#00000000',
    webPreferences: {
      preload: path.join(ROOT, 'preload.js'),
      contextIsolation: true,
      nodeIntegration: false,
      backgroundThrottling: false,
    },
  });
  flog('window created');

  win.setAlwaysOnTop(true, 'screen-saver');
  win.setVisibleOnAllWorkspaces(true, { visibleOnFullScreen: true });

  // 拖动/缩放后防抖写回 settings.json（拖拽时 setPosition 很频繁，不能每次都写盘）
  let boundsTimer = null;
  const persistBounds = () => {
    clearTimeout(boundsTimer);
    boundsTimer = setTimeout(() => {
      if (!win || win.isDestroyed()) return;
      const b = clampWinBounds(win.getBounds());
      saveSettings({ window: b });
    }, 700);
  };
  win.on('move', persistBounds);
  win.on('resize', persistBounds);

  win.webContents.on('did-finish-load', () => flog('did-finish-load'));
  win.webContents.on('did-fail-load', (_e, code, desc, url) => flog('did-fail-load', code, desc, url));
  win.webContents.on('render-process-gone', (_e, d) => flog('render-process-gone', d));
  win.webContents.on('console-message', (_e, level, message) => flog('renderer[' + level + ']', message));

  // 输入框右键：弹原生编辑菜单（复制/剪切/粘贴/全选），让聊天/API 输入框能用右键粘贴
  win.webContents.on('context-menu', (_ev, params) => {
    try {
      if (!params || !params.isEditable) return;
      const { Menu } = require('electron');
      const items = [];
      if (params.selectionText) items.push({ role: 'copy', label: '复制' });
      items.push({ role: 'cut', label: '剪切' }, { role: 'paste', label: '粘贴' }, { type: 'separator' }, { role: 'selectAll', label: '全选' });
      Menu.buildFromTemplate(items).popup({ window: win });
    } catch (e) { flog('[ctxmenu]', e.message); }
  });

  win.on('closed', () => {
    flog('window closed');
    win = null;
  });

  win.loadURL(`http://127.0.0.1:${port}/`);

  // 冒烟测试模式（PET_SMOKE=1）：跑 tools/smoke-in-renderer.js，
  // 结果写 debug/smoke.json、截图写 debug/*.png，然后自动退出。
  if (process.env.PET_SMOKE === '1') setupSmokeTest();

  buildTray();

  // 启动 DSH 会话轮询（状态桥）
  if (!global.__dshPoll) {
    global.__dshPoll = setInterval(pollSessions, 800);
    flog('[dsh] poll started, decoder=' + zstdSource);
  }
  if (!global.__genericPoll) {
    global.__genericPoll = setInterval(pollGenericSources, 1000);
    flog('[state] 通用状态源轮询已启动（文件=' + STATE_FILE + '）');
  }
  flog('loadURL issued');

  if (process.env.PET_CAPTURE === '1') {
    win.webContents.once('did-finish-load', () => {
      setTimeout(async () => {
        try {
          const img = await win.webContents.capturePage();
          const dir = path.join(ROOT, 'debug');
          fs.mkdirSync(dir, { recursive: true });
          fs.writeFileSync(path.join(dir, 'shot.png'), img.toPNG());
          flog('captured debug/shot.png', JSON.stringify(img.getSize()));
        } catch (e) {
          flog('capture failed', e);
        }
      }, Number(process.env.PET_CAPTURE_DELAY || 6000));
    });
  }
}

/**
 * 冒烟测试：改完代码先跑这个，不用让用户重启验证。
 * 结果落 debug/smoke.json（结构化）+ logs/main.log（renderer 的 console 也会进这里）。
 */
function setupSmokeTest() {
  flog('[smoke] armed, delay=' + (process.env.PET_SMOKE_DELAY || 5000));
  win.webContents.once('did-finish-load', () => {
    setTimeout(async () => {
      let result = { ok: false, steps: [], error: 'not started' };
      try {
        const code = fs.readFileSync(path.join(ROOT, 'tools', 'smoke-in-renderer.js'), 'utf8');
        result = await win.webContents.executeJavaScript(code, true);
        flog('[smoke] done ok=' + result.ok);
      } catch (e) {
        result = {
          ok: false,
          error: String((e && e.stack) || e),
          steps: [{ name: 'executeJavaScript', ok: false, detail: String(e && e.message) }],
        };
        flog('[smoke] executeJavaScript FAILED', e);
      }
      try {
        const dir = path.join(ROOT, 'debug');
        fs.mkdirSync(dir, { recursive: true });
        fs.writeFileSync(path.join(dir, 'smoke.json'), JSON.stringify(result, null, 2), 'utf8');
        const steps = (result && result.steps) || [];
        flog('[smoke] steps ' + steps.filter((s) => s.ok).length + '/' + steps.length + ' passed');
        for (const s of steps) if (!s.ok) flog('[smoke] FAIL ' + s.name + ' :: ' + s.detail);
      } catch (e) {
        flog('[smoke] write result failed', e);
      }
      if (process.env.PET_SMOKE_KEEP !== '1') setTimeout(() => app.quit(), 500);
    }, Number(process.env.PET_SMOKE_DELAY || 5000));
  });
}

ipcMain.handle('pet:smokeShot', async (_e, name) => {
  if (process.env.PET_SMOKE !== '1' || !win || win.isDestroyed()) return false;
  try {
    const dir = path.join(ROOT, 'debug');
    fs.mkdirSync(dir, { recursive: true });
    const img = await win.webContents.capturePage();
    fs.writeFileSync(path.join(dir, String(name || 'shot') + '.png'), img.toPNG());
    return true;
  } catch (e) {
    flog('[smoke] shot failed', name, e);
    return false;
  }
});

// ---- 剧情窗口（独立小窗口，单例） ----
let storyWin = null;
function openStoryWindow() {
  if (storyWin && !storyWin.isDestroyed()) {
    storyWin.show();
    storyWin.focus();
    return { ok: true, reused: true };
  }
  storyWin = new BrowserWindow({
    width: 430,
    height: 580,
    minWidth: 360,
    minHeight: 460,
    frame: false,
    resizable: true,
    alwaysOnTop: true,
    backgroundColor: '#141822',
    show: false,
    webPreferences: {
      preload: path.join(ROOT, 'preload-story.js'),
      contextIsolation: true,
      nodeIntegration: false,
      backgroundThrottling: false,
    },
  });
  storyWin.loadFile(path.join(ROOT, 'renderer', 'story.html'));
  storyWin.once('ready-to-show', () => { try { storyWin.show(); } catch { /* ignore */ } });
  storyWin.on('closed', () => { storyWin = null; });
  flog('[story] window opened');
  return { ok: true, reused: false };
}

ipcMain.handle('pet:openStory', () => openStoryWindow());

// 剧情里做的选择 → 转给桌宠渲染层（表情/台词/羁绊）
ipcMain.on('pet:storyEffect', (_e, payload) => {
  const p = payload && typeof payload === 'object' ? payload : {};
  flog('[story] effect', JSON.stringify(p));
  try { if (win && !win.isDestroyed()) win.webContents.send('pet:story-effect', p); } catch { /* ignore */ }
});

ipcMain.on('pet:closeStory', () => {
  try { if (storyWin && !storyWin.isDestroyed()) storyWin.close(); } catch { /* ignore */ }
});

ipcMain.on('pet:storyDrag', (_e, d) => {
  try {
    if (!storyWin || storyWin.isDestroyed() || !d) return;
    const [x, y] = storyWin.getPosition();
    storyWin.setPosition(Math.round(x + d.dx), Math.round(y + d.dy), false);
  } catch { /* ignore */ }
});

// ---- IPC：窗口控制 ----
const MIN_W = 220;
const MIN_H = 260;

ipcMain.handle('pet:drag', (_e, { dx, dy }) => {
  if (!win || win.isDestroyed()) return;
  const [x, y] = win.getPosition();
  win.setPosition(Math.round(x + dx), Math.round(y + dy), false);
});

ipcMain.handle('pet:setIgnoreMouse', (_e, ignore) => {
  if (!win || win.isDestroyed()) return;
  win.setIgnoreMouseEvents(!!ignore, { forward: true });
});

ipcMain.handle('pet:getBounds', () => (win && !win.isDestroyed() ? win.getBounds() : null));

ipcMain.handle('pet:setBounds', (_e, b) => {
  if (!win || win.isDestroyed() || !b) return;
  win.setBounds(clampWinBounds(b), false);
});

/** 拖动边框把手时按方向调整窗口，left/top 侧要同步移动窗口原点 */
ipcMain.handle('pet:resizeBy', (_e, { edge, dx, dy }) => {
  if (!win || win.isDestroyed()) return;
  const b = win.getBounds();
  let { x, y, width, height } = b;

  if (String(edge).includes('e')) width = Math.max(MIN_W, width + dx);
  if (String(edge).includes('s')) height = Math.max(MIN_H, height + dy);
  if (String(edge).includes('w')) {
    const nx = Math.min(x + dx, x + width - MIN_W);
    width = width - (nx - x);
    x = nx;
  }
  if (String(edge).includes('n')) {
    const ny = Math.min(y + dy, y + height - MIN_H);
    height = height - (ny - y);
    y = ny;
  }
  win.setBounds(clampWinBounds({ x, y, width, height }), false);
});

ipcMain.handle('pet:assets', (_e, assets) => {
  if (assets && Array.isArray(assets.expressions)) {
    flog('assets:', assets.expressions.length, 'expressions,', (assets.motions || []).length, 'motions');
  }
});

function getAutoStart() {
  try { return !!app.getLoginItemSettings().openAtLogin; } catch { return false; }
}

function setAutoStart(v) {
  try {
    app.setLoginItemSettings({
      openAtLogin: !!v,
      path: process.execPath,
      args: ['--no-sandbox', app.getAppPath()],
    });
    saveSettings({ autoStart: !!v });
    flog('[autoStart] ->', !!v);
  } catch (e) { flog('[autoStart] error', e.message); }
  return getAutoStart();
}

let tray = null;
function buildTray() {
  if (tray) return;
  try {
    const iconPath = path.join(ROOT, 'assets', 'icon.png');
    let img = nativeImage.createFromPath(iconPath);
    if (img.isEmpty()) img = nativeImage.createEmpty();
    tray = new Tray(img);
    tray.setToolTip('Dplive 桌面版');
    const rebuild = () => {
      const menu = Menu.buildFromTemplate([
        { label: '显示 / 隐藏', click: () => { if (!win) return; win.isVisible() ? win.hide() : win.show(); } },
        { label: '把桌宠叫回屏幕', click: () => bringBackOnScreen() },
        {
          label: '打开备忘录',
          click: () => {
            if (!win) return;
            win.show();
            win.focus();
            try { win.webContents.send('pet:open-note'); } catch { /* ignore */ }
          },
        },
        { type: 'separator' },
        {
          label: '开机自启',
          type: 'checkbox',
          checked: getAutoStart(),
          click: (item) => { setAutoStart(item.checked); rebuild(); },
        },
        { type: 'separator' },
        { label: '退出桌宠', click: () => app.quit() },
      ]);
      tray.setContextMenu(menu);
    };
    rebuild();
    tray.on('double-click', () => { if (win) { win.show(); win.focus(); } });
    flog('[tray] created');
    // 第一次创建时提示位置（托盘图标可能藏在 ^ 里，很多人找不到）
    try { tray.displayBalloon({ title: 'Dplive 桌面版', content: '我在这里。右键可以显示/隐藏、开机自启、退出。' }); } catch { /* 非 Windows 忽略 */ }
  } catch (e) { flog('[tray] error', e.message); }
}

ipcMain.handle('pet:getSettings', () => ({ quality, autoStart: getAutoStart() }));

// ---- 界面设置持久化（滑杆 / 开关 / 手动表情动作 / 折叠状态）----
// 以前只有画质会存，重启就全丢；现在统一走 settings.json 的 ui 段。
ipcMain.handle('pet:getUi', () => {
  const s = loadSettings();
  return {
    ok: true,
    ui: s.ui || {},
    info: {
      appVersion: app.getVersion(),
      electron: process.versions.electron,
      chrome: process.versions.chrome,
      node: process.versions.node,
      root: ROOT,
      userData: app.getPath('userData'),
      modelDir: modelDir || LEGACY_MODEL_DIR,
      modelFile: modelPath,
      quality,
      autoStart: getAutoStart(),
    },
  };
});

ipcMain.handle('pet:setUi', (_e, patch) => {
  if (!patch || typeof patch !== 'object') return { ok: false };
  const cur = loadSettings().ui || {};
  saveSettings({ ui: { ...cur, ...patch } });
  return { ok: true };
});

// ---- 按模型的界面设置（P3-2：切模型不串预设）----
// settings.json 结构：{ ui: {…全局}, uiModels: { "<modelKey>": {…该模型专属} } }
ipcMain.handle('pet:getUiModel', (_e, key) => {
  const s = loadSettings();
  const models = s.uiModels || {};
  return { ok: true, ui: (key && models[key]) || null };
});

ipcMain.handle('pet:setUiModel', (_e, key, data) => {
  if (!key || !data || typeof data !== 'object') return { ok: false };
  const s = loadSettings();
  const models = s.uiModels || {};
  models[key] = data;
  saveSettings({ uiModels: models });
  return { ok: true };
});

// 退出前同步落盘按模型段（与 pet:setUiSync 同理由）
ipcMain.on('pet:setUiModelSync', (_e, key, data) => {
  if (!key || !data || typeof data !== 'object') return;
  const s = loadSettings();
  const models = s.uiModels || {};
  models[key] = data;
  saveSettings({ uiModels: models });
});

// 退出前同步落盘（渲染器 beforeunload 用 ipcRenderer.send）
ipcMain.on('pet:setUiSync', (_e, patch) => {
  if (!patch || typeof patch !== 'object') return;
  const cur = loadSettings().ui || {};
  saveSettings({ ui: { ...cur, ...patch } });
  flog('[ui] flushed on exit');
});

// ---- 皮套（模型）目录 ----
// DSH 联动状态（面板里显示"连没连上"）
ipcMain.handle('pet:setGenericState', (_e, opts) => {
  const o = opts || {};
  if (typeof o.enabled === 'boolean') {
    genericEnabled = o.enabled;
    saveSettings({ genericState: genericEnabled });
  }
  if (typeof o.system === 'boolean') {
    systemStateEnabled = o.system;
    saveSettings({ systemState: systemStateEnabled });
    if (!systemStateEnabled) { loadBusy = false; loadBusySince = 0; }
  }
  flog('[state] 通用源', genericEnabled ? '开' : '关', '| CPU 负载源', systemStateEnabled ? '开' : '关');
  return { enabled: genericEnabled, system: systemStateEnabled };
});

ipcMain.handle('pet:getDshInfo', () => {
  const now = Date.now();
  return {
    dir: SESSION_ROOT,
    exists: dshBridge.exists,
    files: dshBridge.files,
    decoder: zstdSource,
    watching: dshBridge.watching ? path.basename(dshBridge.watching) : '',
    phase: lastDsh.phase,
    lastEventAgoMs: dshBridge.lastEventAt ? now - dshBridge.lastEventAt : -1,
    lastFileAgoMs: dshBridge.lastFileAt ? now - dshBridge.lastFileAt : -1,
    env: {
      PET_DSH_DIR: process.env.PET_DSH_DIR || '',
      DSH_SESSION_DIR: process.env.DSH_SESSION_DIR || '',
      DSH_HOME: process.env.DSH_HOME || '',
    },
    generic: {
      enabled: genericEnabled,
      system: systemStateEnabled,
      file: STATE_FILE,
      fileExists: fs.existsSync(STATE_FILE),
      http: stateServerPort ? ('http://127.0.0.1:' + stateServerPort + '/state') : '',
      last: lastGeneric,
      phases: Object.keys(GENERIC_PHASES),
      toolExamples: ['read', 'write', 'pwsh', 'web_search'],
    },
  };
});

ipcMain.handle('pet:getModelInfo', () => ({
  ok: !!modelPath,
  dir: modelDir,
  file: modelPath,
  name: modelPath ? path.basename(modelPath) : '',
  legacy: LEGACY_MODEL_DIR,
  model2: modelPath2
    ? { ok: true, dir: modelDir2, file: modelPath2, name: path.basename(modelPath2) }
    : { ok: false },
}));

ipcMain.handle('pet:pickModelDir', async () => {
  const { dialog } = require('electron');
  let r;
  try {
    r = await dialog.showOpenDialog(win || null, {
      title: '选择皮套文件夹（解压后、里面有 model3.json 的那一层）',
      buttonLabel: '用这个文件夹',
      properties: ['openDirectory'],
    });
  } catch (e) { return { ok: false, error: e.message }; }
  if (!r || r.canceled || !r.filePaths || !r.filePaths.length) return { ok: false, canceled: true };
  const res = applyModelDir(r.filePaths[0]);
  if (res.ok && win && !win.isDestroyed()) {
    try { win.webContents.reload(); } catch { /* ignore */ }
  }
  return res;
});

// 第二模型：选择文件夹（多模型剧情用）
ipcMain.handle('pet:pickModelDir2', async () => {
  const { dialog } = require('electron');
  let r;
  try {
    r = await dialog.showOpenDialog(win || null, {
      title: '选择第二个模型文件夹（解压后、里面有 model3.json 的那一层）',
      buttonLabel: '用这个文件夹',
      properties: ['openDirectory'],
    });
  } catch (e) { return { ok: false, error: e.message }; }
  if (!r || r.canceled || !r.filePaths || !r.filePaths.length) return { ok: false, canceled: true };
  // 只登记候选目录；渲染器预检并成功加载后才调用 commitModelDir2 落盘/切换
  return makeModelDir2Candidate(r.filePaths[0]);
});

ipcMain.handle('pet:commitModelDir2', (_e, token) => {
  const cand = getModel2Candidate(token);
  if (!cand) return { ok: false, error: '第二模型候选目录已失效，请重新选择' };
  if (!fs.existsSync(cand.file)) return { ok: false, error: '候选模型配置已不存在，请重新选择' };
  const res = applyModelDir2(cand.dir);
  if (res.ok) res.token = String(token);
  return res;
});

// 人设台词：把编辑器内容写成模型目录下的 profile.json（P3-4 人设编辑器）
ipcMain.handle('pet:savePersona', (_e, json) => {
  if (!modelDir) return { ok: false, error: '还没有设置模型目录' };
  try {
    const obj = typeof json === 'string' ? JSON.parse(json) : json;
    if (!obj || typeof obj !== 'object' || Array.isArray(obj)) return { ok: false, error: '内容必须是 JSON 对象' };
    const file = path.join(modelDir, 'profile.json');
    fs.writeFileSync(file, JSON.stringify(obj, null, 2), 'utf8');
    flog('[persona] 写入', file);
    return { ok: true, file };
  } catch (e) { return { ok: false, error: e.message }; }
});

// 获取可用模型列表（OpenAI 兼容 GET {baseUrl}/models；OpenAI/DeepSeek/Ollama/LM Studio/vLLM 都支持）
ipcMain.handle('pet:llmModels', async (_e, payload) => {
  const p = payload || {};
  const baseUrl = String(p.baseUrl || '').replace(/\/+$/, '');
  if (!baseUrl) return { ok: false, error: '没配置 API 地址' };
  let url;
  try { url = new URL(baseUrl + '/models'); } catch (e) { return { ok: false, error: 'API 地址格式不对：' + e.message }; }
  const mod = url.protocol === 'https:' ? require('https') : require('http');
  return new Promise((resolve) => {
    const req = mod.request(url, {
      method: 'GET',
      headers: p.apiKey ? { Authorization: 'Bearer ' + String(p.apiKey) } : {},
      timeout: Math.max(5000, Math.min(60000, Number(p.timeoutMs) || 15000)),
    }, (res) => {
      let buf = '';
      res.setEncoding('utf8');
      res.on('data', (c) => { buf += c; });
      res.on('end', () => {
        try {
          const j = JSON.parse(buf);
          if (res.statusCode < 200 || res.statusCode >= 300) {
            return resolve({ ok: false, error: 'HTTP ' + res.statusCode + ': ' + ((j.error && j.error.message) || buf.slice(0, 200)) });
          }
          const ids = [];
          if (Array.isArray(j.data)) {
            for (const m of j.data) { if (m && m.id) ids.push(String(m.id)); }
          } else if (Array.isArray(j.models)) {
            for (const m of j.models) { if (m && (m.id || m.name)) ids.push(String(m.id || m.name)); }
          }
          resolve({ ok: true, models: [...new Set(ids)] });
        } catch (e) {
          resolve({ ok: false, error: '解析失败：' + e.message + ' / ' + buf.slice(0, 200) });
        }
      });
    });
    req.on('timeout', () => { req.destroy(new Error('请求超时')); });
    req.on('error', (e) => resolve({ ok: false, error: e.message }));
    req.end();
  });
});

// ---- 聊天：OpenAI 兼容大模型调用（A1 传输层）----
// 配置存 settings.json 的 llm 段（全局默认；按模型覆盖由渲染侧重叠加）
ipcMain.handle('pet:getLlm', () => ({ ok: true, llm: loadSettings().llm || {} }));

// ---- 渲染层数据文件存储：<userData>/data/<key 编码>.json ----
// 聊天历史、多人历史、人设/API 配置、聊天背景图、剧情存档/背景图等都放这里：
// 避开 localStorage 配额（背景 base64 + 长历史会撑爆且静默失败），也方便备份和排查。
// 键名编码成文件名（含中文/冒号等）；超长键改用 sha1 文件名。
function kvDataDir() {
  const dir = path.join(app.getPath('userData'), 'data');
  try { fs.mkdirSync(dir, { recursive: true }); } catch { /* 已存在/无权限 */ }
  return dir;
}
function kvDataFile(key) {
  const k = String(key == null ? '' : key);
  let name = encodeURIComponent(k);
  if (name.length > 120) name = 'h-' + require('crypto').createHash('sha1').update(k).digest('hex');
  return path.join(kvDataDir(), name + '.json');
}
ipcMain.on('pet:kvGet', (e, key) => {
  try {
    const f = kvDataFile(key);
    if (!fs.existsSync(f)) { e.returnValue = null; return; }
    const j = JSON.parse(fs.readFileSync(f, 'utf8'));
    e.returnValue = (j && typeof j.v === 'string') ? j.v : null;
  } catch (err) {
    flog('[kv] 读取失败', String(key), err);
    e.returnValue = null;
  }
});
ipcMain.on('pet:kvSet', (e, key, val) => {
  try {
    const f = kvDataFile(key);
    const tmp = f + '.tmp';
    fs.writeFileSync(tmp, JSON.stringify({ v: String(val == null ? '' : val) }), 'utf8');
    fs.renameSync(tmp, f);   // 先写临时文件再改名，避免写一半崩溃留下坏文件
    e.returnValue = true;
  } catch (err) {
    flog('[kv] 写入失败', String(key), err);
    e.returnValue = false;
  }
});
ipcMain.on('pet:kvDel', (e, key) => {
  try {
    const f = kvDataFile(key);
    if (fs.existsSync(f)) fs.unlinkSync(f);
    e.returnValue = true;
  } catch { e.returnValue = false; }
});
ipcMain.on('pet:kvDir', (e) => { try { e.returnValue = kvDataDir(); } catch { e.returnValue = ''; } });

// ---- 剧情图片库（场景图）：<userData>/story-img/ + index.json；图片只在渲染层压缩后以 dataURL 传入 ----
function storyImgDir() {
  const dir = path.join(app.getPath('userData'), 'story-img');
  try { fs.mkdirSync(dir, { recursive: true }); } catch { /* ignore */ }
  return dir;
}
function storyImgIndexFile() { return path.join(storyImgDir(), 'index.json'); }
function storyImgLoad() {
  try {
    const j = JSON.parse(fs.readFileSync(storyImgIndexFile(), 'utf8'));
    return Array.isArray(j) ? j.filter((x) => x && x.id && x.name && x.file) : [];
  } catch { return []; }
}
function storyImgSave(items) {
  try { fs.writeFileSync(storyImgIndexFile(), JSON.stringify(items, null, 2), 'utf8'); return true; } catch { return false; }
}
function storyImgSanitizeName(s, fallback) {
  const n = String(s == null ? '' : s).replace(/[\r\n|\\/:*?"<>]/g, ' ').replace(/\s+/g, ' ').trim().slice(0, 40);
  return n || fallback || '图片';
}
function storyImgUniqueName(items, base, exceptId) {
  const used = new Set(items.filter((x) => x.id !== exceptId).map((x) => x.name));
  let name = base; let i = 2;
  while (used.has(name)) { name = base + ' (' + i + ')'; i++; }
  return name;
}
function storyImgPublic(it) {
  return {
    id: it.id, name: it.name, w: it.w || 0, h: it.h || 0, size: it.size || 0, addedAt: it.addedAt || 0,
    url: '/storyimg/' + it.file, thumbUrl: '/storyimg/t/' + it.thumb,
  };
}
ipcMain.handle('pet:storyImgList', () => {
  try { return { ok: true, dir: storyImgDir(), items: storyImgLoad().map(storyImgPublic) }; }
  catch (e) { return { ok: false, error: e.message, items: [] }; }
});
ipcMain.handle('pet:storyImgPick', async () => {
  const { dialog } = require('electron');
  let r;
  try {
    r = await dialog.showOpenDialog(win || null, {
      title: '选择剧情场景图片（可多选）',
      buttonLabel: '导入',
      properties: ['openFile', 'multiSelections'],
      filters: [{ name: '图片', extensions: ['png', 'jpg', 'jpeg', 'webp', 'bmp'] }],
    });
  } catch (e) { return { ok: false, error: e.message }; }
  if (!r || r.canceled || !r.filePaths || !r.filePaths.length) return { ok: true, files: [], skipped: [] };
  const M = { '.png': 'image/png', '.jpg': 'image/jpeg', '.jpeg': 'image/jpeg', '.webp': 'image/webp', '.bmp': 'image/bmp' };
  const files = []; const skipped = [];
  for (const p of r.filePaths.slice(0, 60)) {
    try {
      const st = fs.statSync(p);
      if (!st.isFile()) continue;
      if (st.size > 30 * 1024 * 1024) { skipped.push({ name: path.basename(p), reason: '文件超过 30MB' }); continue; }
      const ext = path.extname(p).toLowerCase();
      const mime = M[ext];
      if (!mime) { skipped.push({ name: path.basename(p), reason: '不支持的格式' }); continue; }
      const buf = fs.readFileSync(p);
      files.push({ name: path.basename(p, path.extname(p)), dataUrl: 'data:' + mime + ';base64,' + buf.toString('base64'), bytes: buf.length });
    } catch (e) { skipped.push({ name: path.basename(p), reason: e.message }); }
  }
  return { ok: true, files, skipped };
});
ipcMain.handle('pet:storyImgAdd', (_e, items) => {
  try {
    const list = storyImgLoad();
    const added = []; const errors = [];
    const arr = Array.isArray(items) ? items.slice(0, 40) : [];
    for (const it of arr) {
      try {
        if (!it || typeof it.dataUrl !== 'string') { errors.push('图片数据无效'); continue; }
        const m = /^data:image\/(webp|png|jpeg);base64,([A-Za-z0-9+/=]+)$/.exec(it.dataUrl);
        if (!m) { errors.push('图片格式不支持（仅 webp/png/jpeg）'); continue; }
        const buf = Buffer.from(m[2], 'base64');
        if (buf.length > 12 * 1024 * 1024) { errors.push('处理后的图片过大（>12MB）'); continue; }
        if (list.length >= 300) { errors.push('图片库已满（最多 300 张）'); break; }
        const id = 'img_' + Date.now().toString(36) + '_' + Math.random().toString(36).slice(2, 8);
        const ext = m[1] === 'png' ? '.png' : (m[1] === 'jpeg' ? '.jpg' : '.webp');
        const file = id + ext;
        const thumb = 'tn_' + id + '.webp';
        fs.writeFileSync(path.join(storyImgDir(), file), buf);
        // 缩略图（渲染层给；没有就复用原图，列表仍能显示）
        let thumbOk = false;
        if (typeof it.thumbDataUrl === 'string') {
          const tm = /^data:image\/(webp|png|jpeg);base64,([A-Za-z0-9+/=]+)$/.exec(it.thumbDataUrl);
          if (tm) {
            try { fs.writeFileSync(path.join(storyImgDir(), thumb), Buffer.from(tm[2], 'base64')); thumbOk = true; } catch { /* ignore */ }
          }
        }
        const base = storyImgSanitizeName(it.name, '图片');
        const name = storyImgUniqueName(list, base);
        const entry = {
          id, name, file, thumb: thumbOk ? thumb : file,
          w: Math.max(0, Math.round(Number(it.w) || 0)), h: Math.max(0, Math.round(Number(it.h) || 0)),
          size: buf.length, addedAt: Date.now(),
        };
        list.push(entry);
        added.push(storyImgPublic(entry));
      } catch (e) { errors.push(e.message); }
    }
    if (added.length) storyImgSave(list);
    return { ok: true, added, items: list.map(storyImgPublic), errors };
  } catch (e) { return { ok: false, error: e.message, items: [] }; }
});
ipcMain.handle('pet:storyImgDelete', (_e, id) => {
  try {
    const list = storyImgLoad();
    const it = list.find((x) => x.id === id);
    if (!it) return { ok: false, error: '找不到这张图片', items: list.map(storyImgPublic) };
    const rest = list.filter((x) => x.id !== id);
    for (const f of [it.file, it.thumb]) {
      if (!f) continue;
      try { fs.unlinkSync(path.join(storyImgDir(), path.basename(f))); } catch { /* ignore */ }
    }
    storyImgSave(rest);
    return { ok: true, items: rest.map(storyImgPublic) };
  } catch (e) { return { ok: false, error: e.message, items: storyImgLoad().map(storyImgPublic) }; }
});
ipcMain.handle('pet:storyImgRename', (_e, id, name) => {
  try {
    const list = storyImgLoad();
    const it = list.find((x) => x.id === id);
    if (!it) return { ok: false, error: '找不到这张图片', items: list.map(storyImgPublic) };
    const nn = storyImgSanitizeName(name, '');
    if (!nn) return { ok: false, error: '名字不能为空', items: list.map(storyImgPublic) };
    if (list.some((x) => x.id !== id && x.name === nn)) return { ok: false, error: '已有同名图片：' + nn, items: list.map(storyImgPublic) };
    it.name = nn;
    storyImgSave(list);
    return { ok: true, item: storyImgPublic(it), items: list.map(storyImgPublic) };
  } catch (e) { return { ok: false, error: e.message, items: storyImgLoad().map(storyImgPublic) }; }
});

// 聊天/多人历史归档：当前列表超 200 条时，最老的记录剪到这里（同一个 data 文件夹，key 形如 desk-pet:chat.archive.<模型>）
// 文件内容与 kv 相同 {"v":"<JSON 数组字符串>"}；每次裁剪追加一截，渲染层不用把整个归档读进内存。
ipcMain.on('pet:histAppend', (e, key, itemsJson) => {
  try {
    const f = kvDataFile(key);
    let arr = [];
    if (fs.existsSync(f)) {
      try {
        const j = JSON.parse(fs.readFileSync(f, 'utf8'));
        const v = (j && typeof j.v === 'string') ? JSON.parse(j.v) : [];
        if (Array.isArray(v)) arr = v;
      } catch {
        // 归档文件损坏：另存一份 .corrupt-<时间> 再从空开始（不静默吞掉用户的历史文件）
        try { fs.renameSync(f, f + '.corrupt-' + Date.now()); } catch { /* ignore */ }
        arr = [];
      }
    }
    const items = JSON.parse(String(itemsJson || '[]'));
    if (Array.isArray(items)) arr.push(...items);
    const tmp = f + '.tmp';
    fs.writeFileSync(tmp, JSON.stringify({ v: JSON.stringify(arr) }), 'utf8');
    fs.renameSync(tmp, f);
    e.returnValue = true;
  } catch (err) {
    flog('[histArchive] 写入失败', String(key), err);
    e.returnValue = false;
  }
});

ipcMain.handle('pet:setLlm', (_e, patch) => {
  if (!patch || typeof patch !== 'object') return { ok: false };
  const cur = loadSettings().llm || {};
  saveSettings({ llm: { ...cur, ...patch } });
  return { ok: true };
});

ipcMain.handle('pet:llmChat', async (_e, payload) => {
  const p = payload || {};
  const baseUrl = String(p.baseUrl || '').replace(/\/+$/, '');
  if (!baseUrl) return { ok: false, error: '没配置 API 地址' };
  const model = String(p.model || '').trim();
  if (!model) return { ok: false, error: '没填模型名：DeepSeek 填 deepseek-chat，OpenAI 填 gpt-4o-mini 之类' };
  const messages = Array.isArray(p.messages) ? p.messages : [];
  if (!messages.length) return { ok: false, error: '没有消息' };
  let url;
  try { url = new URL(baseUrl + '/chat/completions'); } catch (e) { return { ok: false, error: 'API 地址格式不对：' + e.message }; }
  const mod = url.protocol === 'https:' ? require('https') : require('http');
  const body = JSON.stringify({
    model,
    messages,
    temperature: typeof p.temperature === 'number' ? p.temperature : 0.85,
    max_tokens: typeof p.maxTokens === 'number' ? p.maxTokens : 512,
    stream: false,
  });
  return new Promise((resolve) => {
    const req = mod.request(url, {
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
        'Content-Length': Buffer.byteLength(body),
        ...(p.apiKey ? { Authorization: 'Bearer ' + String(p.apiKey) } : {}),
      },
      timeout: Math.max(5000, Math.min(180000, Number(p.timeoutMs) || 60000)),
    }, (res) => {
      let buf = '';
      res.setEncoding('utf8');
      res.on('data', (c) => { buf += c; });
      res.on('end', () => {
        try {
          const j = JSON.parse(buf);
          if (res.statusCode < 200 || res.statusCode >= 300) {
            return resolve({ ok: false, error: 'HTTP ' + res.statusCode + ': ' + ((j.error && j.error.message) || buf.slice(0, 200)) });
          }
          const content = j.choices && j.choices[0] && j.choices[0].message ? String(j.choices[0].message.content || '') : '';
          resolve({ ok: true, content });
        } catch (e) {
          resolve({ ok: false, error: '解析失败：' + e.message + ' / ' + buf.slice(0, 200) });
        }
      });
    });
    req.on('timeout', () => { req.destroy(new Error('请求超时')); });
    req.on('error', (e) => resolve({ ok: false, error: e.message }));
    req.write(body);
    req.end();
  });
});

// 读取皮套的 cdi3 参数名（中文名），给"模型参数"面板做翻译
ipcMain.handle('pet:paramNames', () => {
  try {
    if (!modelDir) return { ok: false, error: '还没有设置模型目录' };
    let files = [];
    try { files = fs.readdirSync(modelDir).filter((f) => /\.cdi3\.json$/i.test(f)); } catch (e) { return { ok: false, error: e.message }; }
    if (!files.length) return { ok: false, error: '这个皮套没有 .cdi3.json（没有参数中文名）' };
    const j = JSON.parse(fs.readFileSync(path.join(modelDir, files[0]), 'utf8'));
    const map = {};
    for (const p of (j.Parameters || [])) {
      if (p && p.Id) map[p.Id] = String(p.Name || '').trim();
    }
    return { ok: true, count: Object.keys(map).length, names: map };
  } catch (e) { return { ok: false, error: e.message }; }
});

// 打开文档（只允许白名单内的 md）
ipcMain.handle('pet:openDoc', async (_e, name) => {
  try {
    const allow = {
      '参数说明.md': path.join(ROOT, '参数说明.md'),
      '使用说明.md': path.join(ROOT, '使用说明.md'),
    };
    const f = allow[String(name || '')];
    if (!f) return { ok: false, error: '不允许打开这个文件' };
    if (!fs.existsSync(f)) return { ok: false, error: '文件不存在：' + path.basename(f) };
    const err = await shell.openPath(f);
    return err ? { ok: false, error: err } : { ok: true, file: f };
  } catch (e) { return { ok: false, error: e.message }; }
});

ipcMain.handle('pet:resetUi', () => {
  saveSettings({ ui: {}, uiModels: {} });
  // 窗口位置不清（用户手动摆的位置比默认值好用）
  return { ok: true };
});

ipcMain.handle('pet:setAutoStart', (_e, v) => {
  const r = setAutoStart(v);
  if (tray) { /* 菜单下次打开时刷新 */ }
  return { autoStart: r };
});

ipcMain.handle('pet:clearLowTextures', () => {
  for (const dir of texCandidates()) {
    try {
      for (const f of fs.readdirSync(dir)) {
        if (/^texture_\d+\.png$/.test(f) || f === 'source.txt') fs.rmSync(path.join(dir, f), { force: true });
      }
    } catch { /* ignore */ }
  }
  lowTexSig = '';
  modelManifest = null;
  return { ok: true };
});

ipcMain.handle('pet:setQuality', (_e, q) => {
  quality = q === 'low' ? 'low' : 'high';
  saveSettings({ quality });
  modelManifest = null; // 下次请求重新生成
  flog('[quality] ->', quality);
  return { quality };
});

// ---- 系统指标（每 2 秒推给渲染器）----
let lastCpuTimes = os.cpus().map((c) => c.times);
function cpuPercent() {
  const now = os.cpus();
  let idle = 0, total = 0;
  for (let i = 0; i < now.length; i++) {
    const a = lastCpuTimes[i] || now[i].times;
    const b = now[i].times;
    idle += b.idle - a.idle;
    total += (b.user + b.nice + b.sys + b.irq + b.idle) - (a.user + a.nice + a.sys + a.irq + a.idle);
  }
  lastCpuTimes = now.map((c) => c.times);
  return total > 0 ? Math.max(0, Math.min(100, Math.round((1 - idle / total) * 100))) : 0;
}
setInterval(() => {
  if (!win || win.isDestroyed()) return;
  try {
    const cpu = cpuPercent();
    lastCpuPct = cpu;
    win.webContents.send('pet:sysinfo', {
      cpu,
      mem: Math.round((1 - os.freemem() / os.totalmem()) * 100),
    });
  } catch { /* ignore */ }
}, 2000);

// 系统通知（托盘气泡）
ipcMain.handle('pet:notify', (_e, payload) => {
  const title = (payload && payload.title) || 'Dplive 桌面版';
  const body = (payload && payload.body) || '';
  try { if (tray) tray.displayBalloon({ title, content: body }); } catch { /* ignore */ }
  flog('[notify]', title, body);
  return true;
});

// ---------------- 电脑清理 ----------------
// 只扫「公认的垃圾目录」，绝不遍历系统盘；删除时跳过占用中的文件。
function cleanTargets() {
  const L = process.env.LOCALAPPDATA || '';
  const list = [
    { id: 'temp', name: '系统临时文件', paths: [os.tmpdir()] },
    { id: 'chrome', name: 'Chrome 缓存', paths: [path.join(L, 'Google', 'Chrome', 'User Data', 'Default', 'Cache')] },
    { id: 'edge', name: 'Edge 缓存', paths: [path.join(L, 'Microsoft', 'Edge', 'User Data', 'Default', 'Cache')] },
    { id: 'npm', name: 'npm 缓存', paths: [path.join(L, 'npm-cache')] },
    // 这两个以前没覆盖：CrashDumps 往往有几个 GB（Electron/Chromium 崩溃就写一份）
    { id: 'crash', name: '崩溃转储（CrashDumps）', paths: [path.join(L, 'CrashDumps')] },
    { id: 'inet', name: 'Windows 网络缓存', paths: [path.join(L, 'Microsoft', 'Windows', 'INetCache')] },
    { id: 'debug', name: '调试截图（本项目）', paths: [path.join(ROOT, 'debug')] },
  ];
  return list;
}

function dirSize(dir, budget = { files: 0 }) {
  let total = 0;
  let entries;
  try { entries = fs.readdirSync(dir, { withFileTypes: true }); } catch { return 0; }
  for (const e of entries) {
    if (budget.files > 200000) break;
    const full = path.join(dir, e.name);
    try {
      if (e.isSymbolicLink()) continue;              // 不跟随链接，防止删到外面
      if (e.isDirectory()) total += dirSize(full, budget);
      else { total += fs.statSync(full).size; budget.files++; }
    } catch { /* 占用/无权限跳过 */ }
  }
  return total;
}

ipcMain.handle('pet:openPath', async (_e, p) => {
  try {
    const target = String(p || '');
    if (!target) return { ok: false, error: '空路径' };
    let st = null;
    try { st = fs.statSync(target); } catch { st = null; }

    // 目录：直接打开这个文件夹
    if (!st || st.isDirectory()) {
      const dir = st ? target : path.dirname(target);
      if (!fs.existsSync(dir)) return { ok: false, error: '路径不存在' };
      const r = await shell.openPath(dir);
      return { ok: !r, error: r || '' };
    }

    // 文件：绝不能 openPath —— .dll / .bin 这类没有关联程序，
    // 会弹「该文件没有与之关联的应用来执行该操作」。要在资源管理器里定位并选中。
    shell.showItemInFolder(target);
    return { ok: true };
  } catch (e) { return { ok: false, error: e.message }; }
});

ipcMain.handle('pet:listDrives', () => {
  const out = [];
  for (let i = 67; i <= 90; i++) {
    const d = String.fromCharCode(i) + ':\\';
    try { if (fs.existsSync(d)) out.push(String.fromCharCode(i) + ':'); } catch { /* ignore */ }
  }
  return out;
});

ipcMain.handle('pet:bigFiles', (_e, driveList) => {
  const roots = [path.join(os.homedir())];
  const list = Array.isArray(driveList) && driveList.length ? driveList : ['C:', 'D:', 'E:'];
  for (const d of list) {
    const root = d + '\\';
    try { if (String(d).toUpperCase() !== 'C:' && fs.existsSync(root)) roots.push(root); } catch { /* ignore */ }
  }
  const found = [];
  let scanned = 0;
  const t0 = Date.now();
  const walk = (dir, depth) => {
    if (depth > 8 || scanned > 120000 || Date.now() - t0 > 15000) return;
    let es;
    try { es = fs.readdirSync(dir, { withFileTypes: true }); } catch { return; }
    for (const e of es) {
      if (scanned > 120000 || Date.now() - t0 > 15000) return;
      const full = path.join(dir, e.name);
      try {
        if (e.isSymbolicLink()) continue;
        if (e.isDirectory()) {
          if (/^(node_modules|\$Recycle|System Volume Information|Windows|Program Files)/i.test(e.name)) continue;
          walk(full, depth + 1);
        } else {
          scanned++;
          const st = fs.statSync(full);
          if (st.size > 50 * 1048576) found.push({ path: full, size: st.size, mtime: st.mtimeMs });
        }
      } catch { /* ignore */ }
    }
  };
  for (const r of roots) walk(r, 0);
  found.sort((a, b) => b.size - a.size);
  flog('[big]', found.length, 'files in', Date.now() - t0, 'ms');
  return { ok: true, files: found.slice(0, 40), scanned };
});

// 扫描时逐项把进度推给渲染器 —— 否则大目录扫十几秒，界面一点反应都没有
function pushCleanProgress(msg) {
  if (!win || win.isDestroyed()) return;
  try { win.webContents.send('pet:cleanProgress', msg); } catch { /* ignore */ }
}

ipcMain.handle('pet:cleanScan', () => {
  const targets = cleanTargets();
  const t0 = Date.now();
  pushCleanProgress({ phase: 'start', total: targets.length,
    items: targets.map((t) => ({ id: t.id, name: t.name, path: t.paths[0] })) });
  const out = [];
  targets.forEach((t, i) => {
    let bytes = 0;
    let exists = false;
    for (const d of t.paths) {
      try { if (fs.existsSync(d)) { exists = true; bytes += dirSize(d, { files: 0 }); } } catch { /* ignore */ }
    }
    const item = { id: t.id, name: t.name, bytes, exists, path: t.paths[0] };
    out.push(item);
    pushCleanProgress({ phase: 'item', item, index: i + 1, total: targets.length, elapsedMs: Date.now() - t0 });
  });
  const elapsedMs = Date.now() - t0;
  pushCleanProgress({ phase: 'done', elapsedMs });
  flog('[clean] scan', JSON.stringify(out.map((x) => [x.id, Math.round(x.bytes / 1048576) + 'MB'])), 'in', elapsedMs + 'ms');
  return { ok: true, items: out, elapsedMs };
});

ipcMain.handle('pet:cleanRun', (_e, ids) => {
  const want = new Set(Array.isArray(ids) ? ids : []);
  let freed = 0;
  let failed = 0;
  let skipped = 0;
  const t0 = Date.now();
  const list = cleanTargets().filter((t) => want.has(t.id));
  pushCleanProgress({ phase: 'clean-start', total: list.length });
  let doneCount = 0;
  for (const t of list) {
    if (!want.has(t.id)) continue;
    for (const d of t.paths) {
      let entries;
      try { entries = fs.readdirSync(d, { withFileTypes: true }); } catch { continue; }
      for (const e of entries) {
        const full = path.join(d, e.name);
        try {
          // 保险一：跳过 DSH / 本程序 / 编辑器工具的临时目录（正在被使用，删了会把别人的工具链搞挂）
          if (/^(dsh-|desk-pet|electron|\.dsh|vscode-|code-)/i.test(e.name)) {
            flog('[clean] protect', full);
            skipped++;
            continue;
          }
          // 保险二：跳过 30 分钟内还在被写的文件（避免打断进行中的任务）
          let st;
          try { st = fs.statSync(full); } catch { skipped++; continue; }
          if (Date.now() - st.mtimeMs < 30 * 60 * 1000) { skipped++; continue; }
          const before = e.isDirectory() ? dirSize(full) : st.size;
          fs.rmSync(full, { recursive: true, force: true, maxRetries: 1 });
          freed += before;
        } catch { failed++; }
      }
    }
    doneCount++;
    pushCleanProgress({ phase: 'clean-item', name: t.name, index: doneCount, total: list.length,
      freed, elapsedMs: Date.now() - t0 });
  }
  const elapsedMs = Date.now() - t0;
  pushCleanProgress({ phase: 'done', elapsedMs });
  flog('[clean] run', 'freed=' + Math.round(freed / 1048576) + 'MB', 'failed=' + failed,
    'skipped=' + skipped, 'in', elapsedMs + 'ms');
  return { ok: true, freed, failed, skipped, elapsedMs };
});

// 备忘录（读写同一个 md 文件，双击编辑）
const MEMO_PATH = () => path.join(ROOT, '备忘录.md');

ipcMain.handle('pet:getHelp', (_e, name) => {
  try {
    const allow = { '使用说明.md': path.join(ROOT, '使用说明.md'), '参数说明.md': path.join(ROOT, '参数说明.md') };
    const n = String(name || '使用说明.md');
    const f = allow[n] || allow['使用说明.md'];
    const exists = fs.existsSync(f);
    flog('[help] file=', f, 'exists=', exists);
    return { ok: true, text: exists ? fs.readFileSync(f, 'utf8') : '', name: path.basename(f) };
  } catch (e) { return { ok: false, error: e.message }; }
});

ipcMain.handle('pet:getMemo', () => {
  try {
    if (!fs.existsSync(MEMO_PATH())) return { ok: true, text: '', file: MEMO_PATH() };
    return { ok: true, text: fs.readFileSync(MEMO_PATH(), 'utf8'), file: MEMO_PATH() };
  } catch (e) { return { ok: false, error: e.message }; }
});

ipcMain.handle('pet:saveMemo', (_e, text) => {
  try {
    fs.mkdirSync(ROOT, { recursive: true });
    fs.writeFileSync(MEMO_PATH(), String(text || ''), 'utf8');
    flog('[memo] saved', String(text || '').length, 'chars');
    return { ok: true, file: MEMO_PATH() };
  } catch (e) { return { ok: false, error: e.message }; }
});

// 速记追加
ipcMain.handle('pet:appendNote', (_e, text) => {
  try {
    const t = String(text || '').trim();
    if (!t) return { ok: false };
    const f = path.join(ROOT, 'inbox.md');
    const line = '- [' + new Date().toLocaleString('zh-CN') + '] ' + t.replace(/\n/g, ' ') + '\n';
    fs.appendFileSync(f, line, 'utf8');
    flog('[note]', t);
    return { ok: true, file: f };
  } catch (e) { return { ok: false, error: e.message }; }
});

ipcMain.handle('pet:quit', () => app.quit());

// ---------------- DSH 会话监听（状态桥） ----------------
// DSH 的会话日志是「多帧 zstd 拼接的 jsonl」，Node 24 自带 zstd 解压。
// 桌宠只读这个文件就能知道 DSH 当前在干什么：思考 / 调工具 / 说完。
// DSH 的会话日志目录。默认是 %USERPROFILE%\.dsh\sessions，
// 但 DSH 支持用 DSH_HOME 改数据目录（本机实测就有这个环境变量），
// 所以按优先级解析；PET_DSH_DIR 留作手动兜底（别人把 DSH 装到别处时用）。
const SESSION_ROOT = (() => {
  if (process.env.PET_DSH_DIR) return process.env.PET_DSH_DIR;
  if (process.env.DSH_SESSION_DIR) return process.env.DSH_SESSION_DIR;
  if (process.env.DSH_HOME) return path.join(process.env.DSH_HOME, 'sessions');
  return path.join(os.homedir(), '.dsh', 'sessions');
})();

// 桥接状态：面板里要能看出"这台电脑上到底连没连上 DSH"
let dshBridge = { dir: SESSION_ROOT, exists: false, files: 0, watching: '', lastEventAt: 0, lastFileAt: 0 };

// ---------------- 通用状态源 ----------------
// 没装 DSH 的电脑也能让她有反应，三种来源都走同一条状态管线：
//   ① 状态文件 <应用目录>\pet-state.txt：一行关键词（或 JSON），改了文件就生效
//   ② 本地 HTTP：POST http://127.0.0.1:18780/state  {"phase":"tool","tool":"read","text":"..."}
//   ③ 系统负载：持续高 CPU → 忙碌（默认关）
// 规则：DSH 在活跃（5 分钟内有事件）时优先用 DSH，通用源让路；payload 里加 force:true 可强制。
const STATE_FILE = path.join(ROOT, 'pet-state.txt');
const GENERIC_PHASES = {
  idle: 'idle', 空闲: 'idle',
  thinking: 'thinking', 思考: 'thinking', 思考中: 'thinking',
  busy: 'thinking', 忙: 'thinking', 忙碌: 'thinking',
  tool: 'tool', 工具: 'tool', 调用工具: 'tool',
  done: 'done', 完成: 'done', 答完: 'done',
  error: 'error', 出错: 'error', 失败: 'error',
};
let genericEnabled = loadSettings().genericState !== false;
let systemStateEnabled = loadSettings().systemState === true;
let lastGeneric = { phase: 'idle', tool: '', text: '', source: '', at: 0 };
let stateFileMtime = 0;
let stateServerPort = 0;
let lastCpuPct = 0;
let loadBusySince = 0;
let loadBusy = false;

function dshActive() {
  return !!(dshBridge.lastEventAt && Date.now() - dshBridge.lastEventAt < 5 * 60 * 1000);
}

function mapGenericPhase(raw) {
  const k = String(raw || '').trim();
  if (!k) return '';
  return GENERIC_PHASES[k] || GENERIC_PHASES[k.toLowerCase()] || '';
}

/** 应用一条通用状态；返回是否生效 */
function applyGenericState(input) {
  const obj = input && typeof input === 'object' ? input : { phase: input };
  const force = !!obj.force;
  if (!genericEnabled && !force) return false;
  if (dshActive() && !force) {
    flog('[state] 忽略通用状态（DSH 活跃，优先 DSH；要覆盖请加 force:true）');
    return false;
  }
  const phase = mapGenericPhase(obj.phase || obj.state || obj.status);
  if (!phase) {
    flog('[state] 不认识的状态:', JSON.stringify(obj.phase || obj.state || obj.status || ''));
    return false;
  }
  const tool = String(obj.tool || '').trim();
  const text = String(obj.text || obj.message || obj.say || '').trim().slice(0, 120);
  lastGeneric = { phase, tool, text, source: String(obj.source || 'generic'), at: Date.now() };
  flog('[state]', JSON.stringify(lastGeneric));
  pushDshState({ phase, tool }, 'generic');
  if (text && win && !win.isDestroyed()) {
    try { win.webContents.send('pet:say', text); } catch { /* ignore */ }
  }
  return true;
}

/** 每秒检查状态文件 + CPU 负载 */
function pollGenericSources() {
  // ① 状态文件（这个开关关掉就完全不读，省 IO）
  if (genericEnabled) {
    try {
      const st = fs.statSync(STATE_FILE);
      if (st.mtimeMs !== stateFileMtime) {
        stateFileMtime = st.mtimeMs;
        const txt = fs.readFileSync(STATE_FILE, 'utf8').trim();
        if (txt) {
          let payload = txt;
          if (txt[0] === '{') { try { payload = JSON.parse(txt); } catch { payload = txt; } }
          if (payload && typeof payload === 'object') payload.source = 'file';
          applyGenericState(payload);
        }
      }
    } catch { /* 没有状态文件就算了 */ }
  }

  // ③ 系统负载（默认关，开了之后持续高 CPU 12 秒 → 忙碌）
  if (!systemStateEnabled) { loadBusy = false; loadBusySince = 0; return; }
  if (lastCpuPct >= 80) {
    if (!loadBusySince) loadBusySince = Date.now();
    if (!loadBusy && Date.now() - loadBusySince > 12000) {
      loadBusy = true;
      applyGenericState({ phase: 'thinking', source: 'load', text: '' });
    }
  } else {
    loadBusySince = 0;
    if (loadBusy && lastCpuPct < 45) {
      loadBusy = false;
      applyGenericState({ phase: 'idle', source: 'load' });
    }
  }
}
const ZSTD_MAGIC = Buffer.from([0x28, 0xb5, 0x2f, 0xfd]);

// Electron 33 内置 Node 20，没有 zlib.zstdDecompressSync（Node 22.15+ 才有），
// 所以用纯 JS 的 fzstd；有原生实现时优先用原生。
let zstdDecode = null;
let zstdSource = 'none';
try {
  const fz = require('fzstd');
  zstdDecode = (b) => Buffer.from(fz.decompress(b));
  zstdSource = 'fzstd';
} catch { /* 装不上再说 */ }
if (!zstdDecode && typeof zlib.zstdDecompressSync === 'function') {
  zstdDecode = (b) => zlib.zstdDecompressSync(b);
  zstdSource = 'zlib';
}
let watchFile = null;
let watchOffset = 0;
let lastDsh = { phase: 'idle', tool: '', at: 0 };

function findNewestSession() {
  let best = null;
  let count = 0;
  const stack = [SESSION_ROOT];
  while (stack.length) {
    const dir = stack.pop();
    let entries;
    try { entries = fs.readdirSync(dir, { withFileTypes: true }); } catch { continue; }
    for (const e of entries) {
      const full = path.join(dir, e.name);
      if (e.isDirectory()) { stack.push(full); continue; }
      if (!e.name.endsWith('.jsonl.zstd')) continue;
      count++;
      try {
        const st = fs.statSync(full);
        if (!best || st.mtimeMs > best.mtime) best = { path: full, mtime: st.mtimeMs, size: st.size };
      } catch { /* ignore */ }
    }
  }
  if (best) best.count = count;
  return best;
}

function decodeFrames(buf) {
  const starts = [];
  let i = 0;
  for (;;) {
    const idx = buf.indexOf(ZSTD_MAGIC, i);
    if (idx < 0) break;
    starts.push(idx);
    i = idx + 4;
  }
  const out = [];
  if (!zstdDecode) return out;
  let fail = 0;
  for (let k = 0; k < starts.length; k++) {
    const s0 = starts[k];
    const e0 = k + 1 < starts.length ? starts[k + 1] : buf.length;
    try {
      const text = zstdDecode(buf.subarray(s0, e0)).toString('utf8');
      for (const ln of text.split('\n')) if (ln.trim()) out.push(ln);
    } catch { fail++; /* 半截帧跳过 */ }
  }
  if (starts.length && fail === starts.length) {
    flog('[dsh] WARN 所有帧解码失败，decoder=' + zstdSource);
  }
  return out;
}

function pushDshState(state, source) {
  lastDsh = { ...state, at: Date.now() };
  // 只有来自 DSH 的事件才算"DSH 活跃"（通用源不能把自己伪装成 DSH，否则会互相锁死）
  if (!source || source === 'dsh') dshBridge.lastEventAt = lastDsh.at;
  if (win && !win.isDestroyed()) {
    try { win.webContents.send('pet:dsh-state', lastDsh); } catch { /* ignore */ }
  }
  flog('[dsh]', JSON.stringify(lastDsh));
}

let lastActionsAt = 0;

/** 从 Agent 正文里挑出〔动作〕：〔眯眼笑 竖手指〕 → ['眯眼笑','竖手指'] */
function extractActions(text) {
  if (!text) return [];
  // 先把代码块 / 行内代码抠掉：文档示例里的〔动作〕不该被执行
  const clean = String(text).replace(/```[\s\S]*?```/g, ' ').replace(/`[^`\n]*`/g, ' ');
  const out = [];
  const re = /〔([^〕]{1,40})〕/g;
  let m;
  while ((m = re.exec(clean))) {
    for (const part of m[1].split(/[\s、,，]+/)) {
      const t = part.trim();
      if (!t) continue;
      if (out.indexOf(t) < 0) out.push(t);
      if (out.length >= 4) return out;
    }
  }
  return out;
}

function handleSessionEvent(ev) {
  const t = ev && ev.type;
  if (t === 'turn/start' || t === 'user/message') pushDshState({ phase: 'thinking', tool: '' });
  else if (t === 'step/start') pushDshState({ phase: 'thinking', tool: '' });
  else if (t === 'tool/call') pushDshState({ phase: 'tool', tool: (ev.data && ev.data.name) || 'tool' });
  else if (t === 'tool/result') pushDshState({ phase: 'thinking', tool: '' });
  else if (t === 'assistant/message') {
    const c = ev.data && ev.data.message && ev.data.message.content;
    const hasTool = Array.isArray(c) && c.some((x) => x && (x.type === 'tool-call' || x.type === 'tool_call'));
    if (hasTool) {
      pushDshState({ phase: 'thinking', tool: '' });
    }
    // 正文：会话日志只有"整条写完"的记录，做不出逐字口型，
    // 之前的"事后模拟说话"体验不好，已移除（不再推送 speaking）。
    // 但正文里的〔动作〕要执行 —— 让 Agent 能控制她的身体（参考 DeepFish 的玩法）。
    let body = '';
    if (Array.isArray(c)) {
      for (const p of c) if (p && p.type === 'text' && p.text) body += p.text;
    }
    const actions = extractActions(body);
    if (actions.length && Date.now() - lastActionsAt > 1200) {
      lastActionsAt = Date.now();
      flog('[act]', JSON.stringify(actions));
      if (win && !win.isDestroyed()) {
        try { win.webContents.send('pet:actions', actions); } catch { /* ignore */ }
      }
    }
  }
  else if (t === 'turn/end') pushDshState({ phase: 'done', tool: '' });
}

function pollSessions() {
  let f;
  try { f = findNewestSession(); } catch { return; }
  // 桥接状态（面板显示用）：目录在不在、有几个日志、最新文件多新
  dshBridge.exists = fs.existsSync(SESSION_ROOT);
  dshBridge.files = f ? (f.count || 0) : 0;
  if (f) dshBridge.lastFileAt = f.mtime;
  if (!f) return;

  if (!watchFile || f.path !== watchFile) {
    watchFile = f.path;
    // 从文件末尾开始：只处理新发生的事件，不重放历史
    // （否则启动瞬间会把几百条旧事件刷一遍，表情乱闪）
    watchOffset = f.size;
    flog('[dsh] watching', watchFile, 'from', watchOffset);
  }
  if (f.size <= watchOffset) return;

  let buf;
  try {
    const fd = fs.openSync(f.path, 'r');
    buf = Buffer.alloc(f.size - watchOffset);
    fs.readSync(fd, buf, 0, buf.length, watchOffset);
    fs.closeSync(fd);
    watchOffset = f.size;
  } catch { return; }

  for (const ln of decodeFrames(buf)) {
    try { handleSessionEvent(JSON.parse(ln)); } catch { /* ignore */ }
  }
}

app.on('child-process-gone', (_e, d) => flog('child-process-gone', d));

// 单实例锁（安全版）：
// 拿不到锁时【绝不创建窗口】——上一次的 bug 是先建窗口再 async quit，导致"建了又关"的闪退。
// 这里把守卫放在 whenReady 回调最前面，直接 return。
const gotSingleLock = app.requestSingleInstanceLock();
if (!gotSingleLock) {
  app.quit();
} else {
  app.on('second-instance', () => {
    if (win && !win.isDestroyed()) {
      // 窗口可能在屏幕外 → 先夹回工作区，再显示
      try { win.setBounds(clampWinBounds(win.getBounds()), false); } catch { /* ignore */ }
      if (!win.isVisible()) win.show();
      win.focus();
      flog('[single] second-instance -> focus existing');
    }
  });
}

app.whenReady().then(() => {
  if (!gotSingleLock) { flog('[single] no lock, exit without window'); return; }
  flog('app ready');
  return createWindow().catch((e) => {
    flog('createWindow FAILED', e);
    console.error(e);
    app.quit();
  });
});

app.on('window-all-closed', () => {
  flog('window-all-closed -> quit');
  app.quit();
});

app.on('before-quit', () => {
  if (server) server.close();
  flog('=== quit ===');
});
