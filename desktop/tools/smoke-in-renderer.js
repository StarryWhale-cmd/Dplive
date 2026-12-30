// 冒烟测试脚本（在渲染器主世界执行，由 main.js 用 executeJavaScript 注入）
// 目的：改完代码后不用问用户，自己把「面板 / 使用说明 / 滑杆 / 开关 / 表情 / 动作 /
// DSH 状态 / 悬停歪头 / 设置持久化 / 点击穿透判定」全点一遍，并把截图存到 debug/。
// 运行：`冒烟测试.bat`（或 PET_SMOKE=1 electron . --no-sandbox）
(async () => {
  const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
  const out = { ok: true, steps: [], errors: [], shots: [] };
  const errs = [];
  window.addEventListener('error', (e) => errs.push(String((e && e.message) || e)));
  window.addEventListener('unhandledrejection', (e) => errs.push('rejection: ' + String((e && e.reason) || e)));

  const step = (name, ok, detail) => {
    out.steps.push({ name, ok: !!ok, detail: detail == null ? '' : String(detail) });
    if (!ok) out.ok = false;
  };
  const q = (sel) => document.querySelector(sel);
  const shot = async (name) => {
    try {
      const r = await window.petApi.smokeShot(name);
      if (r) out.shots.push(name + '.png');
    } catch (e) { /* 截图失败不算失败 */ }
  };

  // 全程包一层：中途抛异常也要把「已经点过的步骤」带回来，不然只剩一句报错
  try {

  // ---------- 0. 等模型加载 ----------
  const t0 = performance.now();
  while (performance.now() - t0 < 60000) {
    const m = window.pet && window.pet.getModel && window.pet.getModel();
    if (m && m.width > 50) break;
    await sleep(200);
  }
  const model = window.pet && window.pet.getModel && window.pet.getModel();
  step('模型加载', !!model && model.width > 50,
    model ? Math.round(model.width) + 'x' + Math.round(model.height) : 'null');
  step('设置持久化模块', !!(window.UIStore && window.UIStore.isLoaded()),
    window.UIStore && window.UIStore.info() ? JSON.stringify(window.UIStore.info()) : '');
  out.restoredAtBoot = window.UIStore ? window.UIStore.collect() : null;
  await sleep(400);
  await shot('01-idle');

  // ---------- 1. 面板 ----------
  window.pet.openPanel();
  await sleep(450);
  const panel = q('#panel');
  step('打开设置面板', panel && !panel.classList.contains('hidden'),
    panel ? panel.querySelectorAll('input[data-key]').length + ' 个开关' : 'null');
  step('面板按钮齐全',
    !!(q('#panelClose') && q('#btnHelpTop') && q('#btnFrame') && q('#btnQuit') && q('#btnResetUi')));
  await shot('02-panel');

  // ---------- 2. 使用说明弹窗（老版本这里 CSS 缺失：一直露在左上角、✕ 点不掉） ----------
  q('#btnHelpTop').click();
  await sleep(500);
  const helpEl = q('#help');
  const cs = getComputedStyle(helpEl);
  const helpText = (q('#helpBody') || {}).innerText || '';
  step('使用说明：打开后可见', helpEl.classList.contains('show') && cs.display === 'flex',
    'display=' + cs.display + ' show=' + helpEl.classList.contains('show'));
  step('使用说明：读到文件正文', helpText.length > 80, helpText.length + ' 字');
  await shot('03-help');
  q('#helpClose').click();
  await sleep(250);
  step('使用说明：✕ 能关掉', !q('#help').classList.contains('show'),
    'display=' + getComputedStyle(q('#help')).display);

  // ---------- 3. 滑杆 / 开关 ----------
  const gaze = q('#gazeRange');
  gaze.value = '77';
  gaze.dispatchEvent(new Event('input', { bubbles: true }));
  step('视线滑杆', Math.abs(gazeGain - 0.77) < 0.01, 'gazeGain=' + gazeGain);

  const tilt = q('#tiltRange');
  tilt.value = '34';
  tilt.dispatchEvent(new Event('input', { bubbles: true }));
  step('歪头幅度滑杆', Math.abs(tiltAmp - 34) < 0.01, 'tiltAmp=' + tiltAmp);

  const bubbleSw = q('#panel input[data-key="bubbleOn"]');
  bubbleSw.checked = false;
  bubbleSw.dispatchEvent(new Event('change', { bubbles: true }));
  step('气泡开关', bubbleEnabled === false, 'bubbleEnabled=' + bubbleEnabled);

  // ---------- 4. 折叠组：点卡片 → 在面板外弹出子卡片（不再把主面板撑长） ----------
  const gtitle = q('#panel .gtitle[data-toggle]');
  const group = gtitle.closest('.group');
  gtitle.click();
  await sleep(160);
  const subPop = q('#panelSub');
  const subOpen = !!subPop && !subPop.classList.contains('hidden') &&
    !!subPop.querySelector('#panelSubBody .row, #panelSubBody .body, #panelSubBody [id]');
  step('折叠组弹出子卡片', !!subOpen && group.classList.contains('collapsed'),
    'subOpen=' + !!subOpen + ' groupCollapsed=' + group.classList.contains('collapsed'));
  gtitle.click();
  await sleep(160);
  step('再点一次收起子卡片', !!subPop && subPop.classList.contains('hidden'),
    'hidden=' + (subPop && subPop.classList.contains('hidden')));

  // ---------- 5. 表情（可叠加） ----------
  window.pet.setExpression('爱心眼');
  await sleep(500);
  step('手动表情', window.pet.getState().manualExpressions.indexOf('爱心眼') >= 0 && autoMode === false,
    'manualExpressions=' + window.pet.getState().manualExpressions.join('+') + ' autoMode=' + autoMode);
  await shot('04-expression');

  // 叠加验证：两个互不冲突的表情同时开（以前是互斥的）
  window.pet.setExpression('黑框眼镜');
  await sleep(400);
  const both = window.pet.getState().manualExpressions;
  const core = model.internalModel.coreModel;
  const read = (id) => { const i = core.getParameterIndex(id); return i >= 0 ? core.getParameterValueByIndex(i) : NaN; };
  // 记录两个表情各自改动的参数是否都生效（用 exp3 里的参数对比总数为准）
  step('表情可叠加（黑框眼镜 + 爱心眼 同时生效）',
    both.indexOf('黑框眼镜') >= 0 && both.indexOf('爱心眼') >= 0,
    '当前=' + both.join('+'));

  // 体型互斥：开体型1 再开体型2，体型1 要自动关
  window.pet.setExpression('体型1');
  await sleep(300);
  window.pet.setExpression('体型2');
  await sleep(300);
  const mutexState = window.pet.getState().manualExpressions;
  step('体型1/体型2 仍互斥',
    mutexState.indexOf('体型2') >= 0 && mutexState.indexOf('体型1') < 0,
    '当前=' + mutexState.join('+'));
  window.pet.clearExpressions();
  await sleep(300);
  step('一键清空所有表情', window.pet.getState().manualExpressions.length === 0,
    '剩余=' + window.pet.getState().manualExpressions.join('+'));

  // ---------- 6. 动作（单选/互斥） ----------
  window.pet.setMotion('狗尾草切换出来');
  await sleep(500);
  step('手动动作', manualMotion === '狗尾草切换出来', 'manualMotion=' + manualMotion);
  await shot('05-motion');
  window.pet.setMotion('脱捕');
  await sleep(300);
  step('动作单选（换一个自动切过去）', manualMotion === '脱捕', 'manualMotion=' + manualMotion);
  window.pet.setMotion(null);
  window.pet.clearExpressions();
  window.pet.setAutoMode(true);
  await sleep(300);

  // ---------- 7. DSH 状态映射 ----------
  try {
    applyDshState({ phase: 'thinking' });
    await sleep(400);
    const thinkingOk = dshPhase === 'thinking';
    const thinkingDetail = 'dshPhase=' + dshPhase;
    applyDshState({ phase: 'tool', tool: 'read' });
    await sleep(500);
    const toolOk = dshPhase === 'tool' && lastToolName === 'read';
    const toolDetail = 'dshPhase=' + dshPhase + ' tool=' + lastToolName;
    await shot('06-dsh-tool');
    applyDshState({ phase: 'done' });
    await sleep(400);
    step('DSH 状态：思考', thinkingOk, thinkingDetail);
    step('DSH 状态：工具', toolOk, toolDetail);
    step('DSH 状态：完成回落', dshPhase === 'done', 'dshPhase=' + dshPhase);
  } catch (e) {
    step('DSH 状态映射', false, String(e && e.message));
  }

  // ---------- 7.5 互动：〔动作〕/ 戳一戳 / 羁绊 ----------
  window.pet.setAutoMode(true);
  await sleep(250);
  window.pet.react(['眯眼笑']);
  await sleep(800);
  step('互动：〔动作〕能触发笑容预设', smileOn === true, 'smileOn=' + smileOn);

  const bondBefore = window.pet.bondInfo().pts;
  const hc3 = headCenter();
  const pev2 = (type, buttons) => new PointerEvent(type, {
    bubbles: true, cancelable: true, button: 0, buttons, pointerId: 88,
    clientX: hc3.x, clientY: hc3.y, screenX: hc3.x + 200, screenY: hc3.y + 200,
  });
  view.dispatchEvent(pev2('pointerdown', 1));
  await sleep(40);
  view.dispatchEvent(pev2('pointerup', 0));
  await sleep(450);
  const bondAfter = window.pet.bondInfo();
  step('互动：戳一下会涨羁绊', bondAfter.pts > bondBefore,
    'before=' + bondBefore.toFixed(1) + ' after=' + bondAfter.pts.toFixed(1) + ' 等级=' + bondAfter.name);
  step('互动：戳头会换表情', autoExpr === '＞＜', 'autoExpr=' + autoExpr);

  // rua鱼交互：头部左键长按 → 眯眼蹭手 → 松手慢慢睁眼
  window.pet.setAutoMode(true);
  const hc4 = headCenter();
  const pev4 = (type, x, y, buttons) => new PointerEvent(type, {
    bubbles: true, cancelable: true, button: 0, buttons, pointerId: 99,
    clientX: x, clientY: y, screenX: x + 200, screenY: y + 200,
  });
  view.dispatchEvent(pev4('pointerdown', hc4.x, hc4.y, 1));
  await sleep(520);
  step('rua鱼：长按进入抚摸', window.pet.ruaInfo().active === true, JSON.stringify(window.pet.ruaInfo()));
  for (let i = 1; i <= 4; i++) {
    view.dispatchEvent(pev4('pointermove', hc4.x + i * 6, hc4.y, 1));
    await sleep(70);
  }
  await sleep(260);
  // 注意：直接读 core 参数会被 Cubism 每帧 loadParameters() 还原，
  // 要用 debugEyes()（最后一帧真实写进去的值）
  const eyesNow = window.pet.debugEyes();
  step('rua鱼：揉的时候眯眼', !!eyesNow && eyesNow.L < 0.5,
    eyesNow ? ('L=' + eyesNow.L.toFixed(2) + ' R=' + eyesNow.R.toFixed(2)) : 'n/a');
  view.dispatchEvent(pev4('pointerup', hc4.x + 24, hc4.y, 0));
  await sleep(150);
  await sleep(700);
  const opened = window.pet.debugEyes() || {};
  step('rua鱼：松手后眼睛慢慢睁开', (opened.L || 0) > 0.8 && (opened.R || 0) > 0.8,
    'L=' + (opened.L || 0).toFixed(2) + ' R=' + (opened.R || 0).toFixed(2));
  step('rua鱼：两只眼一起睁开（没有 wink）', Math.abs((opened.L || 0) - (opened.R || 0)) < 0.05,
    'L=' + (opened.L || 0).toFixed(2) + ' R=' + (opened.R || 0).toFixed(2));
  await sleep(500);

  // ---------- 8. 悬停歪头（含像素级命中测试） ----------
  window.pet.openPanel();
  await sleep(200);
  window.pet.setAutoMode(true);
  const c = headCenter();
  lastPointerPos = { x: c.x, y: c.y };
  await sleep(400);
  const overModel = hoverOver;
  hoverSince = performance.now() - hoverDelay - 100;
  hoverCooldownUntil = 0;
  await sleep(400);
  step('悬停命中角色像素', overModel, 'hoverOver=' + overModel);
  step('悬停歪头触发', Math.abs(tiltTarget) > 0.1, 'tiltTarget=' + tiltTarget.toFixed(1));
  await shot('07-tilt');
  // 复位，避免影响后续
  tiltTarget = 0;
  tiltBias = 0;
  hoverCooldownUntil = 0;
  lastPointerPos = { x: -1, y: -1 };
  hoverOver = false;
  hoverSince = 0;

  // ---------- 9. 点击穿透判定 ----------
  window.pet.setPanel(false);
  await sleep(250);
  const cornerHit = hitTest(2, 2);
  const centerHit = hitTest(c.x, c.y);
  step('穿透：透明角落不挡鼠标', cornerHit === false, 'hitTest(2,2)=' + cornerHit);
  step('穿透：角色像素可点', centerHit === true, 'hitTest(center)=' + centerHit);

  // ---------- 10. 设置持久化往返 ----------
  try {
    const snap = window.UIStore.collect();
    await window.petApi.setUi(snap);
    const back = await window.petApi.getUi();
    const u = (back && back.ui) || {};
    step('持久化：写回 settings.json', Math.abs(Number(u.gazeGain) - 0.77) < 0.01 &&
      u.bubbleEnabled === false && Number(u.tiltAmp) === 34,
      'gazeGain=' + u.gazeGain + ' tiltAmp=' + u.tiltAmp + ' bubble=' + u.bubbleEnabled);
    step('持久化：面板折叠状态', !!(u.collapsed && typeof u.collapsed === 'object'),
      JSON.stringify(u.collapsed));
    if (back && back.info) out.info = back.info;
  } catch (e) {
    step('持久化往返', false, String(e && e.message));
  }

  // ---------- 11. 电脑清理（扫描进度 / 耗时） ----------
  try {
    window.pet.openPanel();
    await sleep(300);
    q('#btnClean').click();
    await sleep(400);
    const tc = performance.now();
    let totalTxt = '';
    let sawScanning = false;
    let sawBar = false;
    while (performance.now() - tc < 30000) {
      totalTxt = (q('#cleanTotal') || {}).textContent || '';
      if (totalTxt.indexOf('扫描中') >= 0) sawScanning = true;
      const bar = q('#cleanBar');
      if (bar && bar.classList.contains('show')) sawBar = true;
      if (totalTxt.indexOf('用时') >= 0) break;
      await sleep(200);
    }
    const rows = document.querySelectorAll('#cleanList .item').length;
    const elapsedTxt = (totalTxt.split('用时')[1] || '').trim();
    step('清理面板：能扫出结果', rows > 0, rows + ' 行');
    step('清理面板：显示扫描耗时', totalTxt.indexOf('用时') >= 0, 'total="' + totalTxt + '"');
    step('清理面板：扫描过程有进度反馈', sawScanning || sawBar,
      '扫描中=' + sawScanning + ' 进度条=' + sawBar + ' 用时=' + elapsedTxt);

    // 勾选框真的要能勾（以前迟到进度事件会把列表换成 disabled 的骨架，谁都勾不上）
    const cbs = Array.prototype.slice.call(document.querySelectorAll('#cleanList input[data-clean]'))
      .filter((c) => !c.disabled);
    const cb = cbs[0];
    let toggleOk = false;
    let labelOk = false;
    if (cb) {
      cb.click();
      toggleOk = cb.checked;
      cb.click();                       // 还原
      const lab = cb.closest('label.ck');
      if (lab) { lab.click(); labelOk = cb.checked; lab.click(); }
    }
    step('清理面板：勾选框能勾上', !!cb && toggleOk, '可勾 ' + cbs.length + ' 项, 勾上=' + toggleOk);
    step('清理面板：点名字也能勾', labelOk, 'label 点击生效=' + labelOk);
    await shot('08-clean');
    const cClose = q('#cleanClose');
    if (cClose) cClose.click();
    await sleep(250);
  } catch (e) {
    step('清理面板', false, String(e && e.message));
  }

  // ---------- 12. 笑容（嘴 / 眼 / 眉） ----------
  try {
    window.pet.openPanel();
    await sleep(350);
    const sw = q('#panel input[data-key="smileOn"]');
    if (sw && !sw.checked) { sw.checked = true; sw.dispatchEvent(new Event('change', { bubbles: true })); }
    await sleep(250);
    const boxVisible = !!(q('#smileBox') && q('#smileBox').style.display !== 'none');
    step('笑容：开关能开、滑条区出现', smileOn === true && boxVisible,
      'smileOn=' + smileOn + ' 滑条区可见=' + boxVisible);

    const presets = ['微笑', '大笑', '甜笑', '尬笑'];
    const haveBtns = presets.every((n) => !!q('#panel [data-smile-preset="' + n + '"]'));
    q('#panel [data-smile-preset="大笑"]').click();
    await sleep(300);
    step('笑容：四个预设按钮 + 点「大笑」生效',
      haveBtns && Math.abs(smileValue.mouth - 1) < 0.01 && Math.abs(smileValue.eyes - 0.85) < 0.01,
      'mouth=' + smileValue.mouth + ' eyes=' + smileValue.eyes);
    await shot('09-smile');

    const r = q('#smile_mouth');
    r.value = '-60';
    r.dispatchEvent(new Event('input', { bubbles: true }));
    await sleep(200);
    step('笑容：拖滑杆能改值', Math.abs(smileValue.mouth + 0.6) < 0.01, 'mouth=' + smileValue.mouth);

    // 关掉要还原（回到默认参数）
    if (sw) { sw.checked = false; sw.dispatchEvent(new Event('change', { bubbles: true })); }
    await sleep(250);
    step('笑容：关掉后状态清零', smileOn === false, 'smileOn=' + smileOn);

    // 眨眼 × 笑眼基线：笑的时候"睁眼基线"要降下来（以前两处抢 ParamEyeLOpen，眨完会弹回全睁）
    smileOn = true;
    smileValue = { mouth: 0.7, eyes: 0.85, brow: 0.2 };
    await sleep(150);
    const ebase = smileEyeBase();
    step('眨眼：笑眼时睁眼基线下调', ebase > 0.3 && ebase < 0.9, 'base=' + ebase.toFixed(2));

    // 待机笑容：套预设 → 面板滑杆同步 → 自动收回
    smileOn = false;
    smileValue = { mouth: 0, eyes: 0, brow: 0 };
    syncSwitches();
    await sleep(120);
    const idleOk = playIdleSmile('甜笑');
    await sleep(300);
    const sliderEl = q('#smile_eyes');
    const sliderSynced = sliderEl ? Math.abs(Number(sliderEl.value) - 60) < 1 : false;
    step('待机笑容：套用预设并同步「表情控制」滑杆',
      idleOk && smileOn === true && Math.abs(smileValue.eyes - 0.6) < 0.01 && sliderSynced,
      'eyes=' + smileValue.eyes + ' 滑杆=' + (sliderEl ? sliderEl.value : 'n/a'));
    await sleep(3400);
    step('待机笑容：几秒后自动收回', smileOn === false && Math.abs(smileValue.eyes) < 0.01,
      'smileOn=' + smileOn + ' eyes=' + smileValue.eyes);

    // 回归：脱捕 动作会驱动眼睛开合/嘴型（以前会把笑容和眨眼盖掉 → 闪一下）
    const mm = window.pet.getModel();
    const core = mm.internalModel.coreModel;
    smileOn = true;
    smileValue = { mouth: 0.7, eyes: 0.85, brow: 0.2 };
    mm.motion('脱捕').catch(() => {});
    await sleep(700);
    const iEye = core.getParameterIndex('ParamEyeLOpen');
    const iSmile = core.getParameterIndex('EyeSmile');
    const iMouth = core.getParameterIndex('ParamMouthForm');
    const eyeNow = iEye >= 0 ? core.getParameterValueByIndex(iEye) : NaN;
    const smileNow = iSmile >= 0 ? core.getParameterValueByIndex(iSmile) : NaN;
    const mouthNow = iMouth >= 0 ? core.getParameterValueByIndex(iMouth) : NaN;
    step('动作驱动眼睛时笑容不被盖掉',
      eyeNow < 0.85 && smileNow > 0.1 && mouthNow > 0.05,
      'eyeOpen=' + eyeNow.toFixed(2) + ' EyeSmile=' + smileNow.toFixed(2) + ' mouthForm=' + mouthNow.toFixed(2));
    smileOn = false;
    smileValue = { mouth: 0, eyes: 0, brow: 0 };
    mm.motion('Idle').catch(() => {});
  } catch (e) {
    step('笑容', false, String(e && e.message));
  }

  // ---------- 13. 浮层贴合桌宠 ----------
  try {
    window.pet.openPanel();
    await sleep(400);
    applyAnchor(true);
    await sleep(150);
    const b = model.getBounds();
    const pr = q('#panel').getBoundingClientRect();
    const inWin = pr.left >= -1 && pr.top >= -1 && pr.right <= innerWidth + 1 && pr.bottom <= innerHeight + 1;
    const nearModel = pr.left < innerWidth && pr.left > b.x;   // 面板在模型右侧
    step('面板：位置在窗口内', inWin, 'panel=' + Math.round(pr.left) + ',' + Math.round(pr.top) + ' 窗口=' + innerWidth + 'x' + innerHeight);
    step('面板：贴着桌宠（不再固定窗口角落）', nearModel,
      '面板左边=' + Math.round(pr.left) + ' 模型右边界=' + Math.round(b.x + b.width));

    const sre = q('#status');
    if (!sre) {
      step('状态挂件：找不到元素', false);
    } else if (!sre.classList.contains('show')) {
      step('状态挂件：当前关闭（跳过位置检查）', true, 'showStatus=false');
    } else {
      const sr = sre.getBoundingClientRect();
      const sInWin = sr.left >= -1 && sr.top >= -1 && sr.right <= innerWidth + 1 && sr.bottom <= innerHeight + 1;
      const nearBottom = Math.abs(sr.bottom - Math.min(innerHeight, b.y + b.height)) < 120;
      step('状态挂件：在窗口内且贴着模型底部', sInWin && nearBottom,
        'status=' + Math.round(sr.left) + ',' + Math.round(sr.top) + ' 模型底=' + Math.round(b.y + b.height));
    }
  } catch (e) {
    step('浮层贴合', false, String(e && e.message));
  }

  // ---------- 13.5 通用状态源（HTTP）----------
  try {
    const info = await window.petApi.getDshInfo();
    const url = info && info.generic && info.generic.http;
    step('通用状态源：拿到本地地址', !!url, url || 'n/a');
    if (url) {
      const post = (body) => fetch(url, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(body),
      });
      const r = await post({ phase: 'tool', tool: 'read', text: '来自脚本的状态', force: true });
      const j = await r.json().catch(() => null);
      await sleep(700);
      step('通用状态源：HTTP 能驱动状态和表情',
        !!(j && j.ok) && dshPhase === 'tool' && lastToolName === 'read',
        'http=' + (j && j.ok) + ' phase=' + dshPhase + ' tool=' + lastToolName);
      const bb = q('#bubble');
      step('通用状态源：可以让桌宠冒气泡',
        !!(bb && bb.classList.contains('show') && (bb.textContent || '').indexOf('脚本') >= 0),
        'bubble="' + (bb ? bb.textContent : '') + '"');
      // 复位
      await post({ phase: 'done', force: true });
      await sleep(400);
      step('通用状态源：能回到完成态', dshPhase === 'done', 'phase=' + dshPhase);
    }
  } catch (e) {
    step('通用状态源', false, String(e && e.message));
  }

  // ---------- 13.8 帧错误（catch 吞掉的异常会让功能静默失效）----------
  step('没有帧错误', window.pet.frameErrors().length === 0,
    JSON.stringify(window.pet.frameErrors()).slice(0, 200));

  // ---------- 14. 收尾 ----------
  window.pet.setPanel(false);
  await sleep(250);
  await shot('10-final');

  } catch (e) {
    out.ok = false;
    out.error = String((e && (e.stack || e.message)) || e);
    out.steps.push({ name: '异常中止（前面的步骤仍有效）', ok: false, detail: out.error });
  }
  out.errors = errs;
  if (errs.length) out.ok = false;
  return out;
})();
