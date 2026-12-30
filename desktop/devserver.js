// 开发用静态服务器：在浏览器里直接验证渲染，不必启动 Electron
// 用法: node devserver.js [port]
const http = require('http');
const fs = require('fs');
const path = require('path');
const { parseVtsHotkey } = require('./renderer/hotkey-parse');

const ROOT = __dirname;
const RENDERER = path.join(ROOT, 'renderer');
const SAVED = (() => {
  try { return JSON.parse(fs.readFileSync(path.join(ROOT, 'settings.json'), 'utf8')); } catch { return {}; }
})();
const MODEL_DIR = process.env.PET_MODEL_DIR || SAVED.modelDir || '';
// 人设台词覆盖文件（测试用）：PET_PROFILE 指向的 json 会以 /model/profile.json 提供
const PROFILE_FILE = process.env.PET_PROFILE || '';
// 第二模型（多模型同屏，B1 测试用）：PET_MODEL_DIR2 指向另一个模型目录
const MODEL_DIR2 = process.env.PET_MODEL_DIR2 || SAVED.modelDir2 || '';
// 不写死模型文件名：优先 大肥鱼.model3.json，否则取目录里第一个 *.model3.json
// （Mavuika / 薇薇安 这类模型目录也能直接指过来测）
const MODEL3 = (() => {
  const pref = path.join(MODEL_DIR, '大肥鱼.model3.json');
  if (fs.existsSync(pref)) return pref;
  try {
    const hit = fs.readdirSync(MODEL_DIR).filter((f) => f.endsWith('.model3.json')).sort()[0];
    if (hit) return path.join(MODEL_DIR, hit);
  } catch { /* 目录不存在就让 buildManifest 报错 */ }
  return pref;
})();
// 第二模型（多模型同屏 B1）：目录里找第一个 *.model3.json
const MODEL32 = (() => {
  if (!MODEL_DIR2) return '';
  const pref = path.join(MODEL_DIR2, '大肥鱼.model3.json');
  if (fs.existsSync(pref)) return pref;
  try {
    const hit = fs.readdirSync(MODEL_DIR2).filter((f) => f.endsWith('.model3.json')).sort()[0];
    if (hit) return path.join(MODEL_DIR2, hit);
  } catch { /* ignore */ }
  return '';
})();
const PORT = Number(process.argv[2] || 8901);

const MIME = {
  '.html': 'text/html; charset=utf-8',
  '.js': 'application/javascript; charset=utf-8',
  '.css': 'text/css; charset=utf-8',
  '.json': 'application/json; charset=utf-8',
  '.png': 'image/png',
  '.moc3': 'application/octet-stream',
};

function buildManifestFor(dir, model3Path, useLowTex) {
  const raw = JSON.parse(fs.readFileSync(model3Path, 'utf8'));
  raw.FileReferences = raw.FileReferences || {};
  // 优先用预降采样的贴图（只对主模型；第二模型用原图）
  const texDir = path.join(ROOT, 'assets', 'tex');
  if (useLowTex && process.env.DSH_PET_LOW_TEX === '1' && fs.existsSync(path.join(texDir, 'texture_00.png'))) {
    raw.FileReferences.Textures = fs.readdirSync(texDir)
      .filter((f) => /^texture_\d+\.png$/.test(f)).sort()
      .map((f) => 'tex/' + f);
  }
  // 表情/动作：model3.json 已有引用就尊重；没有才扫目录注入。
  // 扫描范围 = Exp3/ / Animation/ 子目录 + 模型根目录（不少模型把资源散放在根目录）。
  // 只按统一的 .exp3.json / .motion3.json 扩展名匹配——文件名各家随意，扩展名是 Cubism 规范。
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
function buildManifest() { return buildManifestFor(MODEL_DIR, MODEL3, true); }
function buildManifest2() { return buildManifestFor(MODEL_DIR2, MODEL32, false); }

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

let manifest = null;
let manifest2 = null;

function createServer() {
  return http.createServer((req, res) => {
    const qs = req.url.split('?')[1] || '';
    const params = new URLSearchParams(qs);
    const url = decodeURIComponent(req.url.split('?')[0]);

    // 渲染结果回传：页面自己导出 PNG 后 POST 过来，便于无头核对
    if (req.method === 'POST' && url === '/upload') {
      const chunks = [];
      req.on('data', (c) => chunks.push(c));
      req.on('end', () => {
        try {
          const body = Buffer.concat(chunks).toString('utf8');
          const b64 = body.replace(/^data:image\/png;base64,/, '');
          const dir = path.join(ROOT, 'debug');
          fs.mkdirSync(dir, { recursive: true });
          const name = (params.get('name') || 'render').replace(/[^\w\u4e00-\u9fa5-]/g, '_');
          fs.writeFileSync(path.join(dir, name + '.png'), Buffer.from(b64, 'base64'));
          res.writeHead(200, { 'Content-Type': 'application/json' });
          res.end(JSON.stringify({ ok: true }));
        } catch (e) {
          res.writeHead(500).end(String(e));
        }
      });
      return;
    }

    // 文档回传：页面生成 Markdown 后 POST 过来（只在开发服务器里有，打包版没有）
    if (req.method === 'POST' && url === '/save-md') {
      const chunks = [];
      req.on('data', (c) => chunks.push(c));
      req.on('end', () => {
        try {
          const body = Buffer.concat(chunks).toString('utf8');
          const raw = params.get('name') || '参数说明.md';
          const name = raw.replace(/[^\w\u4e00-\u9fa5.-]/g, '_');
          const file = path.join(ROOT, name.endsWith('.md') ? name : name + '.md');
          fs.writeFileSync(file, body, 'utf8');
          res.writeHead(200, { 'Content-Type': 'application/json' });
          res.end(JSON.stringify({ ok: true, file, bytes: Buffer.byteLength(body) }));
        } catch (e) { res.writeHead(500).end(String(e)); }
      });
      return;
    }

    if (url === '/model/pet.model3.json') {
      if (!manifest) manifest = buildManifest();
      res.writeHead(200, { 'Content-Type': MIME['.json'], 'Cache-Control': 'no-store' });
      return res.end(JSON.stringify(manifest));
    }
    if (url === '/model/profile.json') {
      // Electron 路径直接读模型目录里的 profile.json；devserver 用 PET_PROFILE 指定测试文件
      if (PROFILE_FILE && fs.existsSync(PROFILE_FILE)) {
        res.writeHead(200, { 'Content-Type': MIME['.json'], 'Cache-Control': 'no-store' });
        return res.end(fs.readFileSync(PROFILE_FILE));
      }
      res.writeHead(404);
      return res.end('404');
    }
    if (url === '/model/name') {
      // 模型显示名：原始 model3 文件名（很多模型 settings.name 是 "model"，不可用）
      res.writeHead(200, { 'Content-Type': 'text/plain; charset=utf-8', 'Cache-Control': 'no-store' });
      return res.end(path.basename(MODEL3, '.model3.json'));
    }
    if (url === '/model/hotkeys.json') {
      // VTube Studio 键盘热键（*.vtube.json 的 Hotkeys，如"小键盘1去水印"）
      res.writeHead(200, { 'Content-Type': MIME['.json'], 'Cache-Control': 'no-store' });
      return res.end(JSON.stringify({ hotkeys: buildHotkeysFor(MODEL_DIR) }));
    }
    // 第二模型（多模型同屏 B1）
    if (url === '/model2/pet.model3.json') {
      if (!MODEL_DIR2 || !MODEL32) { res.writeHead(404); return res.end('404 no model2'); }
      if (!manifest2) manifest2 = buildManifest2();
      res.writeHead(200, { 'Content-Type': MIME['.json'], 'Cache-Control': 'no-store' });
      return res.end(JSON.stringify(manifest2));
    }
    if (url === '/model2/name') {
      res.writeHead(200, { 'Content-Type': 'text/plain; charset=utf-8', 'Cache-Control': 'no-store' });
      return res.end(MODEL32 ? path.basename(MODEL32, '.model3.json') : '');
    }
    if (url === '/model2/hotkeys.json') {
      res.writeHead(200, { 'Content-Type': MIME['.json'], 'Cache-Control': 'no-store' });
      return res.end(JSON.stringify({ hotkeys: buildHotkeysFor(MODEL_DIR2) }));
    }
    let base, rel;
    if (url.startsWith('/doc/')) { base = ROOT; rel = url.slice(5); }
    else if (url.startsWith('/model2/')) { base = MODEL_DIR2 || MODEL_DIR; rel = url.slice(8); }
    else if (url.startsWith('/model/tex/')) { base = path.join(ROOT, 'assets', 'tex'); rel = url.slice(11); }
    else if (url.startsWith('/model/')) { base = MODEL_DIR; rel = url.slice(7); }
    else { base = RENDERER; rel = url === '/' ? 'index.html' : url.slice(1); }
    const file = path.resolve(base, rel);
    if (!file.startsWith(path.resolve(base))) { res.writeHead(403); return res.end('403'); }
    fs.readFile(file, (err, data) => {
      if (err) { res.writeHead(404); return res.end('404 ' + url); }
      res.writeHead(200, { 'Content-Type': MIME[path.extname(file).toLowerCase()] || 'application/octet-stream', 'Cache-Control': 'no-store' });
      res.end(data);
    });
  });
}

function start(port) {
  return new Promise((resolve, reject) => {
    const srv = createServer();
    srv.on('error', reject);
    srv.listen(port, '127.0.0.1', () => resolve(srv));
  });
}

module.exports = { start, createServer, buildManifest };

if (require.main === module) {
  start(PORT).then((srv) => {
    console.log('dev server: http://127.0.0.1:' + srv.address().port);
  });
}
