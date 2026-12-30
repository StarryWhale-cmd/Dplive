// 模型体检：排查"部件缺失 / 透明度异常"（复用薇薇安 Part46 排查的手法）
// 用法：node debug/model-audit.js 8911 [cdpPort]
// 输出：部件透明度<0.05 的清单（含其图元数）、透明图元按混合模式分组、混合模式分布、blend2 图元明细
'use strict';
const http = require('http');
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const PORT = Number(process.argv[2] || 8911);
const CDP_PORT = Number(process.argv[3] || process.env.CDP_PORT || 9226);
const getJson = (p) => new Promise((res, rej) => {
  http.get({ host: '127.0.0.1', port: CDP_PORT, path: p }, (r) => {
    let b = ''; r.on('data', (d) => b += d);
    r.on('end', () => { try { res(JSON.parse(b)); } catch (e) { rej(e); } });
  }).on('error', rej);
});

(async () => {
  const list = await getJson('/json/list');
  const page = list.find((t) => t.type === 'page' && t.webSocketDebuggerUrl);
  if (!page) { console.log('FAIL no page target'); process.exit(1); }
  const ws = new WebSocket(page.webSocketDebuggerUrl);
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
    if (r.result && r.result.exceptionDetails) return 'EVAL_ERR ' + JSON.stringify(r.result.exceptionDetails).slice(0, 300);
    return r.result && r.result.result ? r.result.result.value : undefined;
  };
  await send('Runtime.enable'); await send('Page.enable');
  await send('Page.navigate', { url: 'http://127.0.0.1:' + PORT + '/' });
  let ok = false;
  for (let i = 0; i < 120; i++) {
    if (await evalJS('!!(window.pet && window.pet.getModel && window.pet.getModel())') === true) { ok = true; break; }
    await sleep(500);
  }
  if (!ok) { console.log('FAIL 模型没加载（端口 ' + PORT + '）'); process.exit(1); }
  await sleep(Number(process.env.AUDIT_WAIT_MS || 4500));

  const report = JSON.parse(await evalJS(`(() => {
    const im = window.pet.getModel().internalModel;
    const core = im.coreModel;
    const ids = core._drawableIds || [];
    const parts = core._partIds || [];
    const parent = (core._model && core._model.drawables && core._model.drawables.parentPartIndices) || [];
    const partDrawables = (pi) => {
      const out = [];
      for (let di = 0; di < parent.length; di++) if (parent[di] === pi) out.push(ids[di]);
      return out;
    };
    // 1) 不透明度 < 0.05 的部件（含图元归属）
    const lowParts = [];
    for (let pi = 0; pi < parts.length; pi++) {
      let op = 1;
      try { op = core.getPartOpacityById(parts[pi]); } catch (e) { continue; }
      if (op < 0.05) {
        const dr = partDrawables(pi);
        lowParts.push({ id: parts[pi], opacity: Math.round(op * 100) / 100, drawables: dr.length, sample: dr.slice(0, 6) });
      }
    }
    // 2) 透明图元按混合模式分组 + blend2 明细
    const zeroByBlend = {};
    const blend2 = [];
    for (let di = 0; di < ids.length; di++) {
      try {
        const bm = core.getDrawableBlendMode(di);
        if (bm === 2) blend2.push(ids[di]);
        const op = core.getDrawableOpacity(di);
        if (op < 0.01) zeroByBlend[bm] = (zeroByBlend[bm] || 0) + 1;
      } catch (e) { /* ignore */ }
    }
    // 3) 混合模式分布
    const blendDist = {};
    for (let di = 0; di < ids.length; di++) {
      try { const bm = core.getDrawableBlendMode(di); blendDist[bm] = (blendDist[bm] || 0) + 1; } catch (e) { /* ignore */ }
    }
    return JSON.stringify({
      name: (window.pet.modelScan && window.pet.modelScan().name) || '',
      modelFile: '',
      drawables: ids.length,
      parts: parts.length,
      lowParts,
      zeroByBlend,
      blendDist,
      blend2Count: blend2.length,
      blend2: blend2.slice(0, 20),
      shadow: window.pet.shadowInfo ? window.pet.shadowInfo() : null,
    });
  })()`));

  console.log('\n=== 模型体检 :' + PORT + ' ===');
  console.log('模型:', report.name, '| 图元', report.drawables, '| 部件', report.parts);
  console.log('混合模式分布:', JSON.stringify(report.blendDist), '（blend2=乘法层，阴影补丁默认压 0）');
  console.log('阴影补丁状态:', JSON.stringify(report.shadow));
  console.log('\n[1] 不透明度≈0 的部件（' + report.lowParts.length + ' 个）:');
  if (!report.lowParts.length) console.log('  无');
  report.lowParts.forEach((p) => console.log('  - ' + p.id + '  opacity=' + p.opacity + '  图元 ' + p.drawables + ' 个  例: ' + p.sample.join(',')));
  console.log('\n[2] 透明图元按混合模式分组:', JSON.stringify(report.zeroByBlend));
  console.log('\n[3] blend2（乘法层）图元 ' + report.blend2Count + ' 个:', report.blend2.slice(0, 12).join(', ') + (report.blend2Count > 12 ? ' …' : ''));
  console.log('\n排查提示：');
  console.log('  · 部件 opacity=0 且不是我们主动隐藏的 → 检查 hideParts / HIDDEN_PARTS 是否误伤（HIDDEN_PARTS 只应在 dafeiyu 生效）');
  console.log('  · 图元透明集中在某个 blend → 检查 multiplyShadowFix / 前倾阴影滑杆（shadowOpacity）');
  console.log('  · 某部件有图元但看不见 → 用 #view 分块像素对比（隐藏/显示该部件）确认区域，再对照作者原图');
  ws.close();
  process.exit(0);
})().catch((e) => { console.log('[error]', (e && e.stack) || e); process.exit(1); });
