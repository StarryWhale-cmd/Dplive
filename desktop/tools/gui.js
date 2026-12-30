// 通过 CDP 驱动无头 Edge 里的桌宠渲染器：看状态 / 截图 / 模拟鼠标 / 执行 JS
// 用法：
//   node tools/gui.js state
//   node tools/gui.js shot idle
//   node tools/gui.js eval "window.pet.ruaInfo()"
//   node tools/gui.js hold 260 150 600            # 在(260,150)按住 600ms（测 rua）
//   node tools/gui.js click 260 150
//   node tools/gui.js reload
'use strict';
const fs = require('fs');
const path = require('path');
const http = require('http');

const OUT = path.join(__dirname, '..', 'debug');
const TARGET = JSON.parse(fs.readFileSync(path.join(OUT, 'gui-target.json'), 'utf8'));
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

async function connect() {
  const ws = new WebSocket(TARGET.ws);
  let id = 0;
  const pending = new Map();
  ws.addEventListener('message', (ev) => {
    const m = JSON.parse(ev.data);
    if (m.id && pending.has(m.id)) { pending.get(m.id).resolve(m); pending.delete(m.id); }
  });
  await new Promise((res, rej) => { ws.addEventListener('open', res); ws.addEventListener('error', rej); });
  const send = (method, params) => new Promise((resolve, reject) => {
    const mid = ++id;
    pending.set(mid, { resolve, reject });
    ws.send(JSON.stringify({ id: mid, method, params: params || {} }));
  });
  return { ws, send };
}

const STATE_EXPR = `JSON.stringify({
  url: location.href,
  pet: typeof window.pet,
  model: !!(window.pet && window.pet.getModel()),
  canvas: (() => { const c = document.querySelector('#view'); return c ? [c.clientWidth, c.clientHeight, c.width, c.height] : null; })(),
  rua: window.pet && window.pet.ruaInfo ? window.pet.ruaInfo() : null,
  autoMode: (() => { try { return window.pet.getState().autoMode; } catch { return null; } })(),
  eyes: (() => {
    try {
      const c = document.querySelector('#view');
      const m = window.pet.getModel();
      const core = m.internalModel.coreModel;
      const f = (id) => { const i = core.getParameterIndex(id); return i >= 0 ? +core.getParameterValueByIndex(i).toFixed(2) : null; };
      return { L: f('ParamEyeLOpen'), R: f('ParamEyeROpen'), smile: f('EyeSmile'), ax: f('ParamAngleX'), az: f('ParamAngleZ') };
    } catch { return null; }
  })(),
})`;

(async () => {
  const cmd = process.argv[2] || 'state';
  const arg = process.argv[3];
  const { ws, send } = await connect();
  await send('Runtime.enable');
  await send('Page.enable');

  const evalExpr = async (expr) => {
    const r = await send('Runtime.evaluate', { expression: expr, returnByValue: true, awaitPromise: true });
    return r.result && r.result.result ? r.result.result.value : undefined;
  };

  if (cmd === 'state') {
    console.log(await evalExpr(STATE_EXPR));
  } else if (cmd === 'eval') {
    console.log(JSON.stringify(await evalExpr(arg), null, 2));
  } else if (cmd === 'reload') {
    await send('Page.reload', { ignoreCache: true });
    await sleep(2500);
    console.log('reloaded');
  } else if (cmd === 'shot') {
    const name = arg || 'shot';
    const r = await send('Page.captureScreenshot', { format: 'png' });
    const file = path.join(OUT, name + '.png');
    fs.writeFileSync(file, Buffer.from(r.result.data, 'base64'));
    console.log(file, fs.statSync(file).size, 'bytes');
  } else if (cmd === 'headshot') {
    // 头部特写：x y w h [name]
    const x = Number(process.argv[3] || 0);
    const y = Number(process.argv[4] || 0);
    const w = Number(process.argv[5] || 260);
    const h = Number(process.argv[6] || 220);
    const name = process.argv[7] || 'head';
    const r = await send('Page.captureScreenshot', { format: 'png', clip: { x, y, width: w, height: h, scale: 2 } });
    const file = path.join(OUT, name + '.png');
    fs.writeFileSync(file, Buffer.from(r.result.data, 'base64'));
    console.log(file, fs.statSync(file).size, 'bytes');
  } else if (cmd === 'click') {
    const x = Number(process.argv[3]);
    const y = Number(process.argv[4]);
    await send('Input.dispatchMouseEvent', { type: 'mousePressed', x, y, button: 'left', buttons: 1, clickCount: 1 });
    await sleep(60);
    await send('Input.dispatchMouseEvent', { type: 'mouseReleased', x, y, button: 'left', buttons: 0, clickCount: 1 });
    await sleep(300);
    console.log('clicked', x, y);
  } else if (cmd === 'press' || cmd === 'release') {
    const x = Number(process.argv[3]);
    const y = Number(process.argv[4]);
    const type = cmd === 'press' ? 'mousePressed' : 'mouseReleased';
    await send('Input.dispatchMouseEvent', { type, x, y, button: 'left', buttons: cmd === 'press' ? 1 : 0, clickCount: 1 });
    await sleep(150);
    console.log(cmd, x, y, await evalExpr(STATE_EXPR));
  } else if (cmd === 'hold') {
    const x = Number(process.argv[3]);
    const y = Number(process.argv[4]);
    const ms = Number(process.argv[5] || 600);
    await send('Input.dispatchMouseEvent', { type: 'mouseMoved', x, y, button: 'none', buttons: 0 });
    await sleep(80);
    await send('Input.dispatchMouseEvent', { type: 'mousePressed', x, y, button: 'left', buttons: 1, clickCount: 1 });
    // 按住期间轻微抖动（模拟真实手）
    const steps = Math.max(1, Math.round(ms / 100));
    for (let i = 1; i <= steps; i++) {
      const dx = Math.sin(i * 1.7) * 6;
      const dy = Math.cos(i * 1.3) * 4;
      await sleep(100);
      await send('Input.dispatchMouseEvent', { type: 'mouseMoved', x: x + dx, y: y + dy, button: 'left', buttons: 1 });
    }
    console.log('state during hold:', await evalExpr(STATE_EXPR));
    const rubs = Number(process.env.RUBS || 6);
    for (let i = 0; i < rubs; i++) {
      await send('Input.dispatchMouseEvent', { type: 'mouseMoved', x: x + (i % 2 ? -18 : 18), y, button: 'left', buttons: 1 });
      await sleep(90);
    }
    console.log('state during rub:', await evalExpr(STATE_EXPR));
    await send('Input.dispatchMouseEvent', { type: 'mouseReleased', x, y, button: 'left', buttons: 0, clickCount: 1 });
    await sleep(120);
    console.log('state after release:', await evalExpr(STATE_EXPR));
  } else {
    console.log('unknown cmd', cmd);
  }
  ws.close();
})().catch((e) => { console.log('gui.js error', (e && e.stack) || e); process.exit(1); });
