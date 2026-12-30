// 启动"真实桌宠"（便携版 exe）并打开远程调试口，方便人和 AI 同时看/验。
// 用独立 user-data-dir，避免和正在运行的那只抢单实例锁。
// 用法（需要启动进程权限）: node tools/pet-debug-open.js
'use strict';
const { spawn } = require('child_process');
const http = require('http');
const fs = require('fs');
const path = require('path');
const os = require('os');

const PORT = Number(process.env.PET_DEBUG_PORT || 9222);
let EXE = process.env.PET_EXE || path.join(process.env.LOCALAPPDATA, 'Dplive', 'Dplive.exe');
try {
  const legacyExe = path.join(process.env.LOCALAPPDATA, 'DSH-DeskPet', 'DSH桌宠.exe');
  if (!process.env.PET_EXE && !fs.existsSync(EXE) && fs.existsSync(legacyExe)) EXE = legacyExe;
} catch { /* ignore */ }
const OUT = path.join(__dirname, '..', 'debug');
const USERDATA = path.join(os.tmpdir(), 'dplive-pet-debug');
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
  if (!fs.existsSync(EXE)) { console.log('[pet] 找不到 exe:', EXE); process.exit(1); }

  // 已经开着就直接复用
  try {
    const st = await getJson('/json/list');
    const page = st.find((t) => t.type === 'page' && t.webSocketDebuggerUrl);
    if (page) {
      fs.writeFileSync(path.join(OUT, 'pet-debug-target.json'), JSON.stringify({ ws: page.webSocketDebuggerUrl, url: page.url }, null, 2));
      console.log('[pet] 复用已启用的调试口:', page.url);
      process.exit(0);
    }
  } catch { /* 没开 */ }

  const child = spawn(EXE, ['--remote-debugging-port=' + PORT, '--user-data-dir=' + USERDATA], {
    detached: true,
    stdio: 'ignore',
    // DSH 会话环境会带 ELECTRON_RUN_AS_NODE=1，会让 Electron 退化成纯 Node 直接退出（见 启动桌宠.bat）
    env: Object.assign({}, process.env, { ELECTRON_RUN_AS_NODE: '' }),
  });
  child.unref();
  console.log('[pet] started pid', child.pid, 'debug port', PORT);

  for (let i = 0; i < 80; i++) {
    try {
      const st = await getJson('/json/list');
      const page = st.find((t) => t.type === 'page' && t.webSocketDebuggerUrl && !/devtools/i.test(t.url));
      if (page) {
        fs.writeFileSync(path.join(OUT, 'pet-debug-target.json'), JSON.stringify({ ws: page.webSocketDebuggerUrl, url: page.url, pid: child.pid, exe: EXE }, null, 2));
        console.log('[pet] ready', page.url);
        process.exit(0);
      }
    } catch { /* 端口还没起 */ }
    await sleep(400);
  }
  console.log('[pet] FAIL 调试端口没起来（可能被已有实例抢了单实例锁）');
  process.exit(1);
})().catch((e) => { console.log('[pet] error', (e && e.stack) || e); process.exit(1); });
