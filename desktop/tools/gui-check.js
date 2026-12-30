// 自动化 GUI 检查：连到已运行的 headless Edge（tools/gui-open.js 启动），
// 用真实鼠标事件 + 截图 + 帧内状态断言，替 AI 做"真机冒烟"。
// 用法: node tools/gui-check.js
'use strict';
const fs = require('fs');
const path = require('path');

const OUT = path.join(__dirname, '..', 'debug');
const TARGET = JSON.parse(fs.readFileSync(path.join(OUT, 'gui-target.json'), 'utf8'));
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

const results = [];
function step(name, ok, detail) {
  results.push({ name, ok: !!ok, detail: detail === undefined ? '' : String(detail) });
  console.log((ok ? '  ✓ ' : '  ✗ ') + name + (detail !== undefined && detail !== '' ? '  (' + detail + ')' : ''));
}

(async () => {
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
  const evalExpr = async (expr) => {
    const r = await send('Runtime.evaluate', { expression: expr, returnByValue: true, awaitPromise: true });
    if (r.result && r.result.exceptionDetails) return { __err: r.result.exceptionDetails.text };
    return r.result && r.result.result ? r.result.result.value : undefined;
  };
  const shot = async (name) => {
    const r = await send('Page.captureScreenshot', { format: 'png' });
    const f = path.join(OUT, name + '.png');
    fs.writeFileSync(f, Buffer.from(r.result.data, 'base64'));
    return f;
  };
  // 等浏览器真跑一帧（无头环境靠它拿"刚写完"的帧内值）
  const raf = () => evalExpr('new Promise(r => requestAnimationFrame(() => r(1)))');
  const mouse = (type,x, y, buttons) => send('Input.dispatchMouseEvent', {
    type, x, y, button: type === 'mouseMoved' && !buttons ? 'none' : 'left', buttons: buttons || 0, clickCount: 1,
  });

  await send('Runtime.enable');
  await send('Page.enable');
  try { await send('Page.bringToFront'); } catch { /* 无头环境可能不支持 */ }

  // 0) 重新加载，确保用的是当前源码
  await send('Page.reload', { ignoreCache: true });
  await sleep(3000);

  // 1) 基本状态
  const st0 = await evalExpr(`(() => {
    const m = window.pet && window.pet.getModel();
    const core = m && m.internalModel.coreModel;
    return {
      model: !!m,
      errors: window.pet ? window.pet.frameErrors().length : -1,
      rua: window.pet ? window.pet.ruaInfo() : null,
      head: (() => { try { const c = document.querySelector('#view');
        const hc = { x: c.clientWidth / 2, y: m.y - m.height * 0.82 }; return hc; } catch { return null; } })(),
    };
  })()`);
  step('模型加载', st0 && st0.model, st0 && st0.head && ('head=' + Math.round(st0.head.x) + ',' + Math.round(st0.head.y)));
  step('没有帧错误（core.update）', st0 && st0.errors === 0, 'errors=' + (st0 && st0.errors));

  const hx = st0.head.x;
  const hy = st0.head.y;

  // 2) rua：移动 → 按住 → 检查
  const px0 = hx + 70;   // 按在头部右侧，验证"朝鼠标蹭"
  await mouse('mouseMoved', px0, hy, 0);
  await sleep(120);
  await mouse('mousePressed', px0, hy, 1);
  await sleep(700);
  await raf();
  const during = await evalExpr(`(() => ({
    rua: window.pet.ruaInfo(),
    eyes: window.pet.debugEyes(),
    hand: document.getElementById('ruaHand'),
  }))()`);
  step('rua：长按进入抚摸', during.rua.active === true, JSON.stringify(during.rua).slice(0, 120));
  step('rua：眼睛正在淡入半眯', during.eyes && during.eyes.L > 0.5 && during.eyes.L < 0.98,
    during.eyes && ('L=' + during.eyes.L.toFixed(2) + ' R=' + during.eyes.R.toFixed(2)));
  step('rua：笑眼亮起', during.eyes && during.eyes.smile > 0.5, during.eyes && during.eyes.smile.toFixed(2));
  step('rua：头跟着手转', during.eyes && during.eyes.ax > 4, during.eyes && ('ax=' + during.eyes.ax.toFixed(1)));
  {
    // 摆幅：手移到另一边，头应该摆到另一边（弹簧，等几帧）
    await mouse('mouseMoved', px0 - 150, hy, 1);
    await sleep(500);
    await raf();
    const sw = await evalExpr('window.pet.debugEyes()');
    step('rua：头能摆到另一边', sw && sw.ax < -3, sw && ('ax=' + sw.ax.toFixed(1)));
    await mouse('mouseMoved', px0, hy, 1);
    await sleep(300);
  }
  step('rua：没有多余的手套元素（按用户要求移除）', during.hand === null, during.hand === null ? 'none' : JSON.stringify(during.hand));
  await shot('check-rua');

  // 2.5) 手往下移：脖子/肩要跟着动（不是只有头在原地转）
  await mouse('mouseMoved', px0, hy + 60, 1);
  await sleep(450);
  await raf();
  const neck = await evalExpr('window.pet.debugEyes()');
  step('rua：手在下 → 低头 + 肩/胸腔一起动',
    neck && neck.ay < -3 && neck.bodyY < -2 && neck.shoulderY > 1.5,
    neck && ('ay=' + neck.ay.toFixed(1) + ' bodyY=' + neck.bodyY.toFixed(1) + ' shoulderY=' + neck.shoulderY.toFixed(1)));
  await mouse('mouseMoved', px0, hy, 1);
  await sleep(250);

  // 3) 揉几下，然后长时间抚摸（验证渐变闭眼笑 + 摸久抬手）
  for (let i = 0; i < 60; i++) {
    await mouse('mouseMoved', px0 + (i % 2 ? -24 : 24), hy, 1);
    await sleep(100);
  }
  await raf();
  const closed = await evalExpr('({ rua: window.pet.ruaInfo(), eyes: window.pet.debugEyes() })');
  step('rua：摸久了渐变到闭眼笑', closed.eyes && closed.rua.open < 0.2,
    closed.eyes && ('open=' + closed.rua.open + ' L=' + closed.eyes.L.toFixed(2)));

  // 4) 松手：眼睛一起慢慢睁开（不做 wink），随后手慢慢放下
  await evalExpr('window.pet.setRelT(null)');
  await mouse('mouseReleased', px0, hy, 0);
  // 头：松手后应平滑交班给视线（不是从 0 瞬间跳到视线角度）
  const settle = await evalExpr(`new Promise(res => {
    const seq = [];
    const t0 = performance.now();
    const tick = () => {
      const e = window.pet.debugEyes() || {};
      seq.push(Math.round((e.ax || 0) * 10) / 10);
      if (performance.now() - t0 > 1500) {
        let maxJump = 0;
        for (let i = 1; i < seq.length; i++) maxJump = Math.max(maxJump, Math.abs(seq[i] - seq[i - 1]));
        const n = seq.length;
        res({
          first: seq[0], last: seq[n - 1], maxJump: Math.round(maxJump * 10) / 10, n,
          tailSpread: Math.round(Math.abs(seq[n - 1] - seq[Math.max(0, n - 4)]) * 10) / 10,
        });
      } else {
        requestAnimationFrame(tick);
      }
    };
    tick();
  })`);
  step('rua：松手后头平滑交班给视线（无瞬间跳变）',
    settle && settle.maxJump < 14 && settle.tailSpread < 2 &&
    Math.abs(settle.first - settle.last) > 1,
    JSON.stringify(settle));
  const frameAt = async (ms) => {
    await evalExpr(`window.pet.setRelT(${ms})`);
    await raf();
    return await evalExpr('window.pet.debugEyes()');
  };
  const e250 = await frameAt(250);
  step('rua：松手后眼睛慢慢睁开（过渡中）',
    e250 && e250.L > 0.15 && e250.L < 0.95,
    e250 && ('L=' + e250.L.toFixed(2) + ' R=' + e250.R.toFixed(2)));
  const e700 = await frameAt(700);
  step('rua：眼睛睁开', e700 && e700.L > 0.85 && e700.R > 0.85,
    e700 && ('L=' + e700.L.toFixed(2) + ' R=' + e700.R.toFixed(2)));
  step('rua：两只眼一起睁开（不是 wink）',
    e700 && Math.abs(e700.L - e700.R) < 0.05,
    e700 && ('L=' + e700.L.toFixed(2) + ' R=' + e700.R.toFixed(2)));
  step('rua：笑眼已淡出', e700 && e700.smile < 0.25, e700 && ('smile=' + e700.smile.toFixed(2)));
  await evalExpr('window.pet.setRelT(null)');   // 取消时间钉，让过渡自然走完
  await sleep(500);

  await sleep(2000);
  const after = await evalExpr('({ rua: window.pet.ruaInfo(), eyes: window.pet.debugEyes(), bond: window.pet.bondInfo(), dp: window.pet.debugPose() })');
  step('rua：恢复后眼睛保持睁开', after.eyes && after.eyes.L > 0.9 && after.eyes.R > 0.9,
    after.eyes && ('L=' + after.eyes.L.toFixed(2) + ' R=' + after.eyes.R.toFixed(2)));
  step('rua：恢复后笑眼为 0', after.eyes && after.eyes.smile < 0.25, after.eyes && ('smile=' + after.eyes.smile.toFixed(2)));
  step('rua：涨了羁绊', after.bond && after.bond.pts > 0, after.bond && after.bond.pts.toFixed(1));

  // 5) 戳一戳（真实点击）
  const bondBefore = after.bond ? after.bond.pts : 0;
  await mouse('mouseMoved', hx, hy + 160, 0);
  await sleep(80);
  await mouse('mousePressed', hx, hy + 160, 1);
  await sleep(50);
  await mouse('mouseReleased', hx, hy + 160, 0);
  await sleep(400);
  const pokeState = await evalExpr(`({ bond: window.pet.bondInfo(), err: window.pet.frameErrors().length })`);
  step('单击戳一戳：涨羁绊', pokeState.bond && pokeState.bond.pts > bondBefore,
    before0(bondBefore) + '→' + (pokeState.bond && pokeState.bond.pts.toFixed(1)));
  step('戳完没有帧错误', pokeState.err === 0, 'errors=' + pokeState.err);

  // 6) 面板
  await evalExpr('window.pet.openPanel()');
  await sleep(400);
  const panel = await evalExpr(`(() => { const p = document.getElementById('panel');
    if (!p) return null; const r = p.getBoundingClientRect();
    return { open: !p.classList.contains('hidden'), w: Math.round(r.width), h: Math.round(r.height), x: Math.round(r.x) }; })()`);
  step('面板能打开', panel && panel.open && panel.w > 200, panel && JSON.stringify(panel));
  await shot('check-panel');
  await evalExpr('window.pet.closePanel()');

  // 6.9) 睡意与作息 + 部位判定
  await evalExpr('window.pet.setIdle(0)');
  const awake = await evalExpr('window.pet.sleepInfo()');
  step('sleep：初始是清醒', awake && awake.stage === 'awake', JSON.stringify(awake));

  await evalExpr('window.pet.setIdle(250000)');
  await sleep(700);
  await raf();
  const asleep = await evalExpr('({ s: window.pet.sleepInfo(), e: window.pet.debugEyes() })');
  step('sleep：久不互动会睡着', asleep && asleep.s.stage === 'asleep', JSON.stringify(asleep && asleep.s));
  step('sleep：睡着时眼睛闭着、头低着', asleep && asleep.e.L < 0.1 && asleep.e.ay < -8,
    JSON.stringify(asleep && { L: asleep.e.L.toFixed(2), ay: asleep.e.ay.toFixed(1) }));

  await mouse('mouseMoved', hx, hy + 40, 0);
  await mouse('mousePressed', hx, hy + 40, 1);
  await sleep(40);
  await mouse('mouseReleased', hx, hy + 40, 0);
  await sleep(300);
  const waking = await evalExpr('({ s: window.pet.sleepInfo(), e: window.pet.debugEyes() })');
  step('sleep：点一下会惊醒（眼睛睁开）', waking && waking.s.waking === true && waking.e.L > 0.6,
    JSON.stringify(waking && { waking: waking.s.waking, L: waking.e.L.toFixed(2) }));
  await sleep(1900);
  const woke = await evalExpr('window.pet.sleepInfo()');
  step('sleep：苏醒序列结束后恢复清醒', woke && woke.stage === 'awake' && woke.waking === false, JSON.stringify(woke));

  const zones = await evalExpr(`(() => {
    const m = window.pet.getModel(); const top = m.y - m.height;
    const c = (v, u) => window.pet.partAt(m.x + u * m.width, top + v * m.height);
    return { ear: c(0.10, 0.20), hair: c(0.05, 0), face: c(0.20, 0), chest: c(0.36, 0), skirt: c(0.50, 0), tail: c(0.75, 0.30), leg: c(0.80, 0) };
  })()`);
  step('part：7 个部位都能正确判定',
    zones && zones.ear === 'ear' && zones.hair === 'hair' && zones.face === 'face' && zones.chest === 'chest' &&
    zones.skirt === 'skirt' && zones.tail === 'tail' && zones.leg === 'leg',
    JSON.stringify(zones));

  // 戳尾巴：应给出尾巴专属台词
  const geo2 = await evalExpr(`(() => { const m = window.pet.getModel(); return { x: m.x + 0.30 * m.width, y: m.y - m.height + 0.75 * m.height }; })()`);
  await mouse('mouseMoved', Math.round(geo2.x), Math.round(geo2.y), 0);
  await mouse('mousePressed', Math.round(geo2.x), Math.round(geo2.y), 1);
  await sleep(30);
  await mouse('mouseReleased', Math.round(geo2.x), Math.round(geo2.y), 0);
  await sleep(200);
  const tailSay = await evalExpr(`(() => { const b = document.getElementById('bubble'); return b ? b.textContent : ''; })()`);
  step('part：戳尾巴有尾巴专属反应', /尾巴/.test(tailSay), tailSay.slice(0, 20));

  // 7) 〔动作〕
  await evalExpr(`window.pet.react(['眯眼笑'])`);
  await sleep(500);
  const act = await evalExpr(`(() => ({ state: window.pet.getState(), eyes: window.pet.debugEyes() }))()`);
  step('〔动作〕能触发笑容', act.eyes && act.eyes.smile > 0.3, act.eyes && act.eyes.smile.toFixed(2));

  // 8) 收尾：帧错误
  const finalErrs = await evalExpr('window.pet.frameErrors()');
  step('全程没有帧错误', Array.isArray(finalErrs) && finalErrs.length === 0, JSON.stringify(finalErrs).slice(0, 160));

  const fail = results.filter((r) => !r.ok).length;
  console.log('\n通过 ' + (results.length - fail) + ' / ' + results.length + ' 项');
  fs.writeFileSync(path.join(OUT, 'gui-check.json'), JSON.stringify({ when: new Date().toISOString(), results }, null, 2));
  ws.close();
  process.exit(fail ? 1 : 0);
})().catch((e) => { console.log('gui-check error', (e && e.stack) || e); process.exit(2); });

function before0(v) { return typeof v === 'number' ? v.toFixed(1) : String(v); }
