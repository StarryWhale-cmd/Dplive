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
  await sleep(500);

  const scrollInfo = await evalJS(`
    (() => {
      const cands = [...document.querySelectorAll('#panel *')].filter((e) => e.scrollHeight > e.clientHeight + 20);
      return JSON.stringify(cands.map((e) => ({ cls: e.className, id: e.id, sh: e.scrollHeight, ch: e.clientHeight })));
    })()`);
  console.log('scrollables', scrollInfo);

  await evalJS('window.pet.setPanel(true); "ok"');
  await sleep(600);
  // 展开全部组，便于截完整功能
  await evalJS(`
    (() => {
      [...document.querySelectorAll('#panel .gtitle[data-toggle]')].forEach((t) => {
        const g = t.closest('.group');
        if (g && g.classList.contains('collapsed')) t.click();
      });
      return 'ok';
    })()`);
  await sleep(800);
  const toBottom = await evalJS(`
    (() => {
      const el = [...document.querySelectorAll('#panel *')].find((e) => e.scrollHeight > e.clientHeight + 20);
      if (!el) return 'no-scroll';
      el.scrollTop = 260;
      return el.scrollTop + '/' + el.scrollHeight;
    })()`);
  console.log('scroll mid', toBottom);
  await sleep(400);
  await shot('desktop-07-panel-mid');
  await evalJS(`
    (() => {
      const el = [...document.querySelectorAll('#panel *')].find((e) => e.scrollHeight > e.clientHeight + 20);
      if (el) el.scrollTop = el.scrollHeight;
      return 'ok';
    })()`);
  await sleep(400);
  await shot('desktop-08-panel-bottom');

  // 剧情：点两次推进，展示选项被选后的台词
  await evalJS('window.pet.setPanel(false); window.pet.startStory(0.5, "evening"); "ok"');
  await sleep(1200);
  await evalJS('document.getElementById("storyText").click(); "ok"');
  await sleep(300);
  await evalJS('document.querySelectorAll("#storyChoices button")[0].click(); "ok"');
  await sleep(1500);
  await shot('desktop-09-story-choice');

  await evalJS('window.pet.exitStory(); "ok"');
  await sleep(300);
  await send('Emulation.clearDeviceMetricsOverride');
  ws.close();
  console.log('done');
})();
