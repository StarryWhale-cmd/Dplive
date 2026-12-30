'use strict';
const fs = require('fs');
const path = require('path');
const OUT = path.join(__dirname, '..', 'debug');
const T = JSON.parse(fs.readFileSync(path.join(OUT, 'gui-target.json'), 'utf8'));
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
(async () => {
  const ws = new WebSocket(T.ws);
  let id = 0; const pending = new Map();
  ws.addEventListener('message', (ev) => {
    const m = JSON.parse(ev.data);
    if (m.id && pending.has(m.id)) { pending.get(m.id).resolve(m); pending.delete(m.id); }
  });
  await new Promise((res, rej) => { ws.addEventListener('open', res); ws.addEventListener('error', rej); });
  const send = (method, params) => new Promise((resolve) => {
    const mid = ++id; pending.set(mid, { resolve });
    ws.send(JSON.stringify({ id: mid, method, params: params || {} }));
  });
  const evalJS = async (expr) => {
    const r = await send('Runtime.evaluate', { expression: expr, returnByValue: true, awaitPromise: true });
    return r.result && r.result.result ? r.result.result.value : undefined;
  };
  const shot = async (name) => {
    const r = await send('Page.captureScreenshot', { format: 'png' });
    const f = path.join(OUT, name + '.png');
    fs.writeFileSync(f, Buffer.from(r.result.data, 'base64'));
    console.log('shot', name, fs.statSync(f).size);
  };
  await send('Runtime.enable'); await send('Page.enable');
  await send('Emulation.setDeviceMetricsOverride', { width: 1000, height: 900, deviceScaleFactor: 1, mobile: false });
  await evalJS('window.pet.setPanel(true); "ok"');
  await sleep(800);
  const info = await evalJS('JSON.stringify({ sh: document.getElementById("panel").scrollHeight, ch: document.getElementById("panel").clientHeight })');
  console.log('panel scroll', info);
  for (const [name, ratio] of [['desktop-10-panel-a', 0.32], ['desktop-11-panel-b', 0.62], ['desktop-12-panel-c', 0.92]]) {
    await evalJS(`(() => { const p = document.getElementById('panel'); p.scrollTop = (p.scrollHeight - p.clientHeight) * ${ratio}; return p.scrollTop; })()`);
    await sleep(400);
    await shot(name);
  }
  await evalJS('window.pet.setPanel(false); "ok"');
  await send('Emulation.clearDeviceMetricsOverride');
  ws.close();
  console.log('done');
})();
