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
  await sleep(800);

  // 1) 主界面
  await evalJS('window.pet.setPanel(false); window.pet.exitStory && window.pet.exitStory(); "ok"');
  await sleep(600);
  await shot('desktop-01-main');

  // 2) 面板（默认折叠）
  await evalJS('window.pet.setPanel(true); "ok"');
  await sleep(800);
  await shot('desktop-02-panel');

  // 3) 展开表情控制
  await evalJS(`
    (() => {
      const titles = [...document.querySelectorAll('#panel .gtitle[data-toggle]')];
      const t = titles.find((x) => x.textContent.includes('表情控制'));
      if (t) t.click();
      return 'ok';
    })()`);
  await sleep(600);
  await shot('desktop-03-expr');

  // 4) 展开互动
  await evalJS(`
    (() => {
      const titles = [...document.querySelectorAll('#panel .gtitle[data-toggle]')];
      const t = titles.find((x) => x.textContent.includes('互动'));
      if (t) t.click();
      return 'ok';
    })()`);
  await sleep(600);
  await shot('desktop-04-interact');

  // 5) 剧情模式
  await evalJS('window.pet.setPanel(false); window.pet.startStory(0.5, "evening"); "ok"');
  await sleep(1500);
  await shot('desktop-05-story');

  // 6) 剧情 ⋯ 设置
  await evalJS('document.getElementById("storySettingsBtn").click(); "ok"');
  await sleep(600);
  await shot('desktop-06-story-settings');
  await evalJS('window.pet.exitStory(); "ok"');
  await sleep(500);

  await send('Emulation.clearDeviceMetricsOverride');
  ws.close();
  console.log('done');
})();
