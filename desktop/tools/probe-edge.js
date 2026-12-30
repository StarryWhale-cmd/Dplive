// 探针：能不能在本机用无头 Edge + CDP 真实渲染并截图（给 AI 自己看 GUI 用）
'use strict';
const { spawn } = require('child_process');
const http = require('http');
const fs = require('fs');
const path = require('path');
const os = require('os');

const EDGE = 'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe';
const PORT = 9223;
const OUT = path.join(__dirname, '..', 'debug', 'probe.png');
const URL = process.argv[2] || 'http://127.0.0.1:8907/';

function getJson(p) {
  return new Promise((resolve, reject) => {
    http.get({ host: '127.0.0.1', port: PORT, path: p }, (res) => {
      let b = '';
      res.on('data', (d) => { b += d; });
      res.on('end', () => { try { resolve(JSON.parse(b)); } catch (e) { reject(e); } });
    }).on('error', reject);
  });
}

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

(async () => {
  const userData = path.join(os.tmpdir(), 'dsh-edge-probe-' + Date.now());
  const args = [
    '--headless=new',
    '--remote-debugging-port=' + PORT,
    '--user-data-dir=' + userData,
    '--no-first-run',
    '--no-default-browser-check',
    '--disable-extensions',
    '--enable-unsafe-swiftshader',
    '--use-angle=swiftshader',
    '--window-size=520,760',
    URL,
  ];
  console.log('[probe] spawn edge', args.join(' '));
  const child = spawn(EDGE, args, { stdio: ['ignore', 'pipe', 'pipe'], detached: false });
  child.stderr.on('data', (d) => {
    const s = String(d).trim();
    if (s) console.log('[edge]', s.slice(0, 300));
  });
  child.on('exit', (code) => console.log('[probe] edge exited', code));

  let ver = null;
  for (let i = 0; i < 40; i++) {
    try { ver = await getJson('/json/version'); break; } catch { await sleep(250); }
  }
  if (!ver) { console.log('[probe] FAIL: 调试端口没起来'); process.exit(1); }
  console.log('[probe] version', ver.Browser);

  let targets = [];
  for (let i = 0; i < 40; i++) {
    targets = await getJson('/json/list').catch(() => []);
    const page = targets.find((t) => t.type === 'page' && t.webSocketDebuggerUrl);
    if (page) {
      console.log('[probe] page', page.url);
      const ws = new WebSocket(page.webSocketDebuggerUrl);
      let id = 0;
      const pending = new Map();
      const send = (method, params) => new Promise((res, rej) => {
        const mid = ++id;
        pending.set(mid, { res, rej });
        ws.send(JSON.stringify({ id: mid, method, params: params || {} }));
      });
      ws.addEventListener('message', (ev) => {
        const m = JSON.parse(ev.data);
        if (m.id && pending.has(m.id)) { pending.get(m.id).res(m); pending.delete(m.id); }
      });
      await new Promise((res, rej) => { ws.addEventListener('open', res); ws.addEventListener('error', rej); });
      await send('Runtime.enable');
      await send('Page.enable');
      await sleep(3000);   // 等模型加载
      const r = await send('Runtime.evaluate', {
        expression: 'JSON.stringify({pet: typeof window.pet, model: !!(window.pet && window.pet.getModel()), w: innerWidth, h: innerHeight, gl: !!document.querySelector("canvas")})',
        returnByValue: true,
      });
      console.log('[probe] page state', r.result && r.result.result && r.result.result.value);
      const shot = await send('Page.captureScreenshot', { format: 'png' });
      fs.mkdirSync(path.dirname(OUT), { recursive: true });
      fs.writeFileSync(OUT, Buffer.from(shot.result.result.data, 'base64'));
      console.log('[probe] screenshot saved', OUT, fs.statSync(OUT).size, 'bytes');
      ws.close();
      child.kill();
      process.exit(0);
    }
    await sleep(250);
  }
  console.log('[probe] FAIL: 没有 page target');
  child.kill();
  process.exit(1);
})().catch((e) => { console.log('[probe] error', e && e.stack || e); process.exit(1); });
