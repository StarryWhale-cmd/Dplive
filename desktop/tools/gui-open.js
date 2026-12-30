// 启动无头 Edge（保持运行），加载 devserver 页面，并把 CDP 端点写进 debug/gui-target.json
// 需要启动子进程权限（沙箱会 EPERM）。只需跑一次，之后用 tools/gui.js 连接。
'use strict';
const { spawn } = require('child_process');
const http = require('http');
const fs = require('fs');
const path = require('path');
const os = require('os');

const EDGE = 'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe';
const PORT = Number(process.env.GUI_PORT || 9223);
const URL = process.argv[2] || 'http://127.0.0.1:8907/';
const OUT = path.join(__dirname, '..', 'debug');

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
function getJson(p) {
  return new Promise((resolve, reject) => {
    http.get({ host: '127.0.0.1', port: PORT, path: p }, (res) => {
      let b = '';
      res.on('data', (d) => { b += d; });
      res.on('end', () => { try { resolve(JSON.parse(b)); } catch (e) { reject(e); } });
    }).on('error', reject);
  });
}

(async () => {
  fs.mkdirSync(OUT, { recursive: true });
  // 已经有端点就直接复用
  try {
    const old = JSON.parse(fs.readFileSync(path.join(OUT, 'gui-target.json'), 'utf8'));
    await getJson('/json/version');
    console.log('[gui] 复用已运行的 Edge：', old.ws);
    process.exit(0);
  } catch { /* 没有就启动 */ }

  const userData = path.join(os.tmpdir(), 'dsh-edge-gui');
  // GUI_HEADED=1 → 开一个真正可见的窗口（人能看到过程）；默认无头（快，但只有 AI 看截图）
  const headed = process.env.GUI_HEADED === '1';
  const args = [
    ...(headed ? ['--app=' + URL, '--window-position=60,60'] : ['--headless=new', URL]),
    '--remote-debugging-port=' + PORT,
    '--user-data-dir=' + userData,
    '--no-first-run', '--no-default-browser-check', '--disable-extensions',
    '--enable-unsafe-swiftshader', '--use-angle=swiftshader',
    '--window-size=520,760',
    '--autoplay-policy=no-user-gesture-required',
  ];
  const child = spawn(EDGE, args, { detached: true, stdio: 'ignore' });
  child.unref();
  console.log('[gui] edge pid', child.pid);

  let ver = null;
  for (let i = 0; i < 60; i++) {
    try { ver = await getJson('/json/version'); break; } catch { await sleep(250); }
  }
  if (!ver) { console.log('[gui] FAIL 调试端口没起来'); process.exit(1); }
  console.log('[gui] version', ver.Browser);

  for (let i = 0; i < 60; i++) {
    const list = await getJson('/json/list').catch(() => []);
    const page = list.find((t) => t.type === 'page' && t.webSocketDebuggerUrl);
    if (page) {
      fs.writeFileSync(path.join(OUT, 'gui-target.json'), JSON.stringify({
        ws: page.webSocketDebuggerUrl, url: page.url, pid: child.pid, port: PORT,
      }, null, 2));
      console.log('[gui] ready', page.url);
      console.log('[gui] target', page.webSocketDebuggerUrl);
      process.exit(0);
    }
    await sleep(250);
  }
  console.log('[gui] FAIL 没有 page target');
  process.exit(1);
})().catch((e) => { console.log('[gui] error', (e && e.stack) || e); process.exit(1); });
