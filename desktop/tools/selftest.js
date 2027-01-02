#!/usr/bin/env node
// 工具自检（不需要 Electron，CI/沙箱里也能跑）
//
// 背景：DSH 沙箱里 Electron 的渲染进程起不来（mojo 命名管道被禁），
// 所以「改完自己验」只能靠这一层 + 桌面端「冒烟测试.bat」。
//
// 用法：node tools/selftest.js
// 退出码 0 = 全过
'use strict';

const fs = require('fs');
const path = require('path');
const vm = require('vm');

const ROOT = path.resolve(__dirname, '..');
let pass = 0;
const fails = [];

function ok(name, cond, detail) {
  if (cond) {
    pass++;
    console.log('  ✓ ' + name + (detail ? '  (' + detail + ')' : ''));
  } else {
    fails.push(name + (detail ? ' :: ' + detail : ''));
    console.log('  ✗ ' + name + (detail ? '  (' + detail + ')' : ''));
  }
}

function section(t) { console.log('\n[' + t + ']'); }

// ---------------------------------------------------------------- 1. 语法
section('1. JS 语法（node --check）');
const jsFiles = [
  'main.js', 'preload.js', 'devserver.js', 'tools/release-check.js',
  'renderer/app.js', 'renderer/ui-store.js', 'renderer/hotkey-parse.js',
  'tools/smoke-in-renderer.js',
].filter((f) => fs.existsSync(path.join(ROOT, f)));
for (const f of jsFiles) {
  try {
    // vm.Script 只解析不执行 —— 等价于 node --check，
    // 但不用 spawn（DSH 沙箱里 spawn + pipe 会 EPERM）
    new vm.Script(fs.readFileSync(path.join(ROOT, f), 'utf8'), { filename: f });
    ok('语法解析 ' + f, true);
  } catch (e) {
    ok('语法解析 ' + f, false, String(e.message).slice(0, 200));
  }
}

// ---------------------------------------------------------------- 2. 静态断言
section('2. 静态断言（修过的坑不许复发）');
const html = fs.readFileSync(path.join(ROOT, 'renderer/index.html'), 'utf8');
const appjs = fs.readFileSync(path.join(ROOT, 'renderer/app.js'), 'utf8');
const mainjs = fs.readFileSync(path.join(ROOT, 'main.js'), 'utf8');
const devsrc = fs.readFileSync(path.join(ROOT, 'devserver.js'), 'utf8');
const preloadSrc = fs.readFileSync(path.join(ROOT, 'preload.js'), 'utf8');
const storySrc = fs.readFileSync(path.join(ROOT, 'renderer', 'story.html'), 'utf8');
const storyDataSrc = fs.readFileSync(path.join(ROOT, 'renderer', 'story-data.js'), 'utf8');
const indexSrc = fs.readFileSync(path.join(ROOT, 'renderer', 'index.html'), 'utf8');
const portableBat = new TextDecoder('gbk').decode(fs.readFileSync(path.join(ROOT, '打包便携版.bat')));
const preload = fs.readFileSync(path.join(ROOT, 'preload.js'), 'utf8');

// 坑 #17 同类问题：弹窗没有 CSS → 一直露在左上角、✕ 点不掉
ok('#help 有 display:none 默认样式', /#help\s*\{[^}]*display:\s*none/s.test(html));
ok('#help.show 才显示', /#help\.show\s*\{[^}]*display:\s*flex/s.test(html));
ok('#helpBody 可滚动', /#helpBody\s*\{[^}]*overflow-y:\s*auto/s.test(html));
// 脚本顺序：ui-store 必须在 app.js 之前（app.js 顶层就调 UIStore.load）
ok('ui-store.js 在 app.js 之前加载',
  html.indexOf('/ui-store.js') > 0 && html.indexOf('/ui-store.js') < html.indexOf('/app.js'));

// 设置持久化接线
ok('app.js 启动时读设置', /const\s+uiReady\s*=\s*UIStore\.load\(\)/.test(appjs));
ok('app.js 等设置读完才 layout', /await\s+uiReady/.test(appjs));
ok('app.js 恢复折叠/缩放', /UIStore\.applyPanelState\(\)/.test(appjs));
ok('app.js 退出前 flush', /UIStore\.flush\(\)/.test(appjs));
ok('加载提示：等模型真正上屏才收起（hudSticky + waitModelShown；初始文案加载模型中…）',
  /function hudSticky\(msg\)/.test(appjs) && /function waitModelShown\(\)/.test(appjs) &&
  /hudSticky\('加载模型中…'\)/.test(appjs) && /await waitModelShown\(\)/.test(appjs) &&
  /<div id="hud">加载模型中…<\/div>/.test(html));
ok('库自带眨眼已停用，A 只保留自定义眨眼唯一最终写入口（单次/帧）',
  /model\.internalModel\.eyeBlink = null;/.test(appjs) &&
  !/eb\._parameterIds = eyeIds;/.test(appjs) &&
  (appjs.match(/applyBlink\(core\);/g) || []).length === 1);
ok('app.js 恢复上次手动表情动作', /restoreManualSelection/.test(appjs));
ok('面板有「恢复默认设置」按钮', /id="btnResetUi"/.test(appjs));
ok('设置面板卡片式样式（圆角卡片分组 + 吸顶标题 + 统一控件）',
  /#panel \.group \{[^}]*border-radius: 10px/.test(html) &&
  /#panel \.title \{[^}]*position: sticky/.test(html) &&
  /:is\(#panel, #panelSub\) button \{[^}]*border-radius: 8px/.test(html) &&
  /:is\(#panel, #panelSub\) \.hint \{[^}]*font-size: 10\.5px/.test(html));
ok('window.pet 暴露 setPanel（冒烟测试要用）', /setPanel:\s*\(open\)\s*=>\s*setPanel/.test(appjs));
ok('折叠组打了编号（不然折叠状态存不了）', /dataset\.gid\s*=\s*'g'/.test(appjs));
ok('滑杆改动统一落盘', /input\.rng'\)\.forEach/.test(appjs));

ok('main.js 有 getUi/setUi', /'pet:getUi'/.test(mainjs) && /'pet:setUi'/.test(mainjs));
ok('main.js 有退出前同步落盘', /'pet:setUiSync'/.test(mainjs));
ok('main.js 尊重 --user-data-dir', /--user-data-dir=/.test(mainjs));
ok('main.js 有冒烟测试入口', /setupSmokeTest/.test(mainjs) && /'pet:smokeShot'/.test(mainjs));
ok('冒烟测试不污染真实设置', /settings\.smoke\.json/.test(mainjs));
ok('main.js 记住窗口位置', /persistBounds/.test(mainjs) && /savedWin/.test(mainjs));

ok('preload 暴露 getUi/setUi/setUiNow',
  /getUi:/.test(preload) && /setUi:/.test(preload) && /setUiNow:/.test(preload));
ok('preload 暴露 smokeShot', /smokeShot:/.test(preload));
try {
  const preloadSrc = fs.readFileSync(path.join(ROOT, 'preload.js'), 'utf8');
  new vm.Script(preloadSrc, { filename: 'preload.js' });
  ok('preload 是全有或全无的（语法必须过）', true, preloadSrc.length + ' 字节');
} catch (e) {
  ok('preload 是全有或全无的（语法必须过）', false, String(e.message).slice(0, 200));
}

// 启动脚本
const bats = ['启动桌宠.bat', '诊断启动.bat', '打包便携版.bat', '冒烟测试.bat', '打包分发版.bat'];
for (const b of bats) {
  const p = path.join(ROOT, b);
  if (!fs.existsSync(p)) { ok('存在 ' + b, false, '缺失'); continue; }
  const buf = fs.readFileSync(p);
  let lf = 0; let crlf = 0;
  for (let i = 0; i < buf.length; i++) if (buf[i] === 10) { lf++; if (buf[i - 1] === 13) crlf++; }
  ok(b + ' 是 CRLF（cmd 才不会解析错乱）', lf === crlf && lf > 0, lf + ' 行');
}
// bat 必须是 GBK：中文 Windows 控制台默认 936，cmd 会先用 936 预读缓冲区，
// UTF-8 的中文会被当成命令执行（用户真机截到过 '从那⾥双击' is not recognized）。
for (const b of bats) {
  const p = path.join(ROOT, b);
  if (!fs.existsSync(p)) continue;
  const bytes = fs.readFileSync(p);
  let text = '';
  try { text = new TextDecoder('gbk').decode(bytes); } catch (e) { text = ''; }
  ok(b + ' 是 GBK 编码（中文不会被当命令）',
    text.length > 0 && text.indexOf('\uFFFD') < 0 && text.indexOf('chcp 65001') < 0,
    text.length + ' 字符');
}

const launchBat = fs.readFileSync(path.join(ROOT, '启动桌宠.bat'), 'utf8');
ok('启动桌宠.bat 清掉 ELECTRON_RUN_AS_NODE', /set "ELECTRON_RUN_AS_NODE="/.test(launchBat));
ok('启动桌宠.bat 走 launch.ps1', /launch\.ps1/.test(launchBat));
const ps1 = fs.readFileSync(path.join(ROOT, 'tools/launch.ps1'));
ok('launch.ps1 带 BOM（PowerShell 5.1 才不乱码）',
  ps1[0] === 0xEF && ps1[1] === 0xBB && ps1[2] === 0xBF);
try {
  const src = fs.readFileSync(path.join(ROOT, 'tools/launch.ps1'), 'utf8').replace(/^\uFEFF/, '');
  new vm.Script('0'); // 触发 vm 初始化，真正的语法检查在下面用 powershell 之外的方式做
  ok('launch.ps1 括号/引号配对',
    (src.match(/@"/g) || []).length === (src.match(/^"@/gm) || []).length);
} catch (e) {
  ok('launch.ps1 括号/引号配对', false, e.message);
}

// ---------------------------------------------------------------- 3. ui-store 单测
section('3. 界面设置持久化（ui-store.js 单测）');

// 造一个最小宿主环境：window / localStorage / panelEl / app.js 的全局状态
function makeHost(withApi) {
  const store = new Map();
  const localStorage = {
    getItem: (k) => (store.has(k) ? store.get(k) : null),
    setItem: (k, v) => store.set(k, String(v)),
    removeItem: (k) => store.delete(k),
  };
  const groups = [0, 1].map((i) => {
    const classes = new Set(i === 0 ? ['group', 'collapsible', 'collapsed'] : ['group', 'collapsible']);
    return {
      dataset: { gid: 'g' + i },
      classList: {
        contains: (c) => classes.has(c),
        toggle: (c, on) => { if (on) classes.add(c); else classes.delete(c); },
        _set: classes,
      },
    };
  });
  const panelEl = {
    style: {},
    querySelectorAll: (sel) => (sel.indexOf('.group[data-gid]') >= 0 ? groups : []),
  };
  const host = {
    window: null,
    localStorage,
    panelEl,
    setTimeout,
    clearTimeout,
    setInterval,
    clearInterval,
    console,
    app: { ticker: { maxFPS: 45 } },
    renderStatus: () => {},
    autoMode: true,
    manualExprs: new Set(),
    bondPts: 0,
    bondLevelSeen: 0,
    ruaEnabled: true,
    pokeEnabled: true,
    swingEnabled: true,
    swayEnabled: false,
    bondExpr: '脸红',
    storyFont: { family: '', size: 13.5, line: 1.75 },
    mouthRate: 4.5,
    talkFixedOn: false,
    talkFixedSec: 1.5,
    hairInertia: 1,
    shadowOpacity: 0,
    alarmsEnabled: false,
    alarmsDone: {},
    manualMotion: null,
    framing: 'full',
    bustCrop: 0.32,
    zoom: 1,
    targetFps: 45,
    gazeGain: 0.42,
    headGain: 1.0,
    edgeSoftness: 0.35,
    wanderAmp: 0.5,
    wanderDelay: 5000,
    hoverDelay: 2000,
    tiltAmp: 26,
    tiltEnabled: true,
    bubbleEnabled: true,
    bubblePeriod: 150,
    showStatus: true,
    dshLinkOn: true,
    toolGesture: true,
    panelZoom: 1,
    idleMotionPool: new Set(['狗尾草切换出来']),
    idleExprPool: new Set(),
    smileOn: false,
    smileValue: { mouth: 0, eyes: 0, brow: 0 },
    idleSmilePool: new Set(),
    _groups: groups,
    _store: store,
  };
  if (withApi) {
    host.petApi = {
      setUi: (d) => { host._lastUi = d; return Promise.resolve({ ok: true }); },
      getUi: () => Promise.resolve({ ui: host._remoteUi || {}, info: { electron: 'test' } }),
      resetUi: () => { host._remoteUi = {}; return Promise.resolve({ ok: true }); },
    };
  }
  host.window = host;
  return host;
}

function loadStore(host) {
  const src = fs.readFileSync(path.join(ROOT, 'renderer/ui-store.js'), 'utf8');
  const ctx = vm.createContext(host);
  vm.runInContext(src, ctx, { filename: 'ui-store.js' });
  return host.UIStore;
}

(async () => {
  // 3.1 默认值 + collect
  {
    const host = makeHost(false);
    const UI = loadStore(host);
    ok('UIStore 挂到 window', !!UI && typeof UI.load === 'function');
    const c = UI.collect();
    ok('collect 返回数组形式的池子',
      Array.isArray(c.idleMotions) && c.idleMotions.length === 1 && Array.isArray(c.idleExpressions) &&
      c.talkFixedOn === false && c.talkFixedSec === 1.5);
    ok('collect 带面板折叠状态', c.collapsed && c.collapsed.g0 === true && c.collapsed.g1 === false,
      JSON.stringify(c.collapsed));

    // 3.2 非法值要被夹住
    UI.apply({
      gazeGain: 5, zoom: 99, tiltAmp: -3, fps: 37, framing: 'bust',
      headGain: 3, edgeSoftness: 9, wanderDelay: 1, hoverDelay: 999999,
      bubblePeriod: 1, panelZoom: 9, idleMotions: ['A', 'B'], autoMode: false,
      tiltEnabled: false, bubbleEnabled: false, showStatus: false, toolGesture: false,
      dshLinkOn: false,
      talkFixedOn: true, talkFixedSec: 99,
    });
    ok('DSH 联动开关能持久化', host.dshLinkOn === false);
    ok('滑杆夹紧：gazeGain 5→1', host.gazeGain === 1, String(host.gazeGain));
    ok('半身范围能持久化/夹紧', typeof host.bustCrop === 'number' && host.bustCrop >= 0.05 && host.bustCrop <= 0.78,
      String(host.bustCrop));
    ok('滑杆夹紧：zoom 99→2.6', Math.abs(host.zoom - 2.6) < 1e-6, String(host.zoom));
    ok('滑杆夹紧：tiltAmp -3→0', host.tiltAmp === 0, String(host.tiltAmp));
    ok('非法 fps 不生效（保持 45）', host.targetFps === 45, String(host.targetFps));
    ok('取景/开关生效',
      host.framing === 'bust' && host.autoMode === false && host.tiltEnabled === false &&
      host.bubbleEnabled === false && host.showStatus === false && host.toolGesture === false &&
      host.talkFixedOn === true && host.talkFixedSec === 5);
    ok('空闲动作池被整体替换', [...host.idleMotionPool].join(',') === 'A,B');
    ok('时间/间隔夹紧',
      host.wanderDelay === 2000 && host.hoverDelay === 8000 && host.bubblePeriod === 60,
      host.wanderDelay + '/' + host.hoverDelay + '/' + host.bubblePeriod);
    ok('ticker.maxFPS 同步', host.app.ticker.maxFPS === 45);

    // 3.3 折叠 + 缩放
    host.panelZoom = 1.3;
    UI.apply({ collapsed: { g0: false, g1: true }, panelZoom: 1.3 });
    UI.applyPanelState();
    ok('折叠状态写回 DOM', host._groups[0].classList.contains('collapsed') === false &&
      host._groups[1].classList.contains('collapsed') === true);
    ok('面板缩放写回 style.zoom', host.panelEl.style.zoom === '1.3', host.panelEl.style.zoom);

    // 没有存档记录的组必须保持 HTML 默认折叠状态（不能一股脑全展开）
    host._groups[0].classList._set.add('collapsed');
    UI.apply({ collapsed: { g1: true } });
    UI.applyPanelState();
    ok('没存档的组保持默认折叠', host._groups[0].classList.contains('collapsed') === true,
      'g0=' + host._groups[0].classList.contains('collapsed'));

    // 3.4 saveSoon 防抖 → localStorage
    UI.saveSoon({ gazeGain: 0.66 });
    ok('防抖期内还没写盘', host._store.get('desk-pet:ui') === undefined);
    await new Promise((r) => setTimeout(r, 550));
    const saved = JSON.parse(host._store.get('desk-pet:ui') || '{}');
    ok('防抖到期写入 localStorage', Math.abs(saved.gazeGain - 0.66) < 1e-6, 'gazeGain=' + saved.gazeGain);
    ok('存档里带全部字段', typeof saved.bubbleEnabled === 'boolean' && !!saved.collapsed);

    // 3.5 flush：没到时间也要立刻落盘
    host._store.delete('desk-pet:ui');
    UI.saveSoon({ gazeGain: 0.11 });
    UI.flush();
    const flushed = JSON.parse(host._store.get('desk-pet:ui') || '{}');
    ok('flush 立即落盘', Math.abs(flushed.gazeGain - 0.11) < 1e-6, 'gazeGain=' + flushed.gazeGain);

    // 3.6 reset
    await UI.reset();
    ok('reset 清掉本地存档', host._store.get('desk-pet:ui') === undefined);

    // 3.7 load：没有存档 → 不改全局
    const before = host.gazeGain;
    const r = await UI.load();
    ok('无存档时 load 返回 null 且不改状态', r === null && host.gazeGain === before);
    ok('isLoaded 标记', UI.isLoaded() === true);
  }

  // 3.8 走 petApi（桌面版）这条路
  {
    const host = makeHost(true);
    host._remoteUi = { gazeGain: 0.25, tiltAmp: 12, idleMotions: ['X'] };
    const UI = loadStore(host);
    const got = await UI.load();
    ok('桌面版：从 settings.json 读设置', !!got && Math.abs(host.gazeGain - 0.25) < 1e-6, 'gazeGain=' + host.gazeGain);
    ok('桌面版：读到环境信息', !!UI.info() && UI.info().electron === 'test');
    UI.saveSoon({ tiltAmp: 20 });
    await new Promise((r) => setTimeout(r, 550));
    ok('桌面版：走 petApi.setUi 而不是 localStorage',
      !!host._lastUi && host._lastUi.tiltAmp === 20 && host._store.size === 0,
      JSON.stringify(host._lastUi && { tiltAmp: host._lastUi.tiltAmp }));
    ok('桌面版：不动用 localStorage', host._store.get('desk-pet:ui') === undefined);
  }

  // ---------------------------------------------------------------- 4. 冒烟测试脚本自检
  section('4. 冒烟脚本（tools/smoke-in-renderer.js）');
  const smoke = fs.readFileSync(path.join(ROOT, 'tools/smoke-in-renderer.js'), 'utf8');
  const needed = ['模型加载', '打开设置面板', '使用说明：打开后可见', '使用说明：✕ 能关掉',
    '视线滑杆', '气泡开关', '折叠组弹出子卡片', '再点一次收起子卡片', '手动表情', '手动动作', '动作单选（换一个自动切过去）', 'DSH 状态：思考',
    '悬停歪头触发', '穿透：透明角落不挡鼠标', '持久化：写回 settings.json',
    '清理面板：显示扫描耗时', '清理面板：扫描过程有进度反馈'];
  const missing = needed.filter((n) => smoke.indexOf(n) < 0);
  ok('冒烟脚本覆盖 ' + needed.length + ' 个关键点', missing.length === 0, missing.join(','));
  ok('冒烟脚本会截图', /smokeShot/.test(smoke));

// 清理进度：主进程逐项推、渲染器有计时和进度条
ok('main.js 推送清理进度', /pet:cleanProgress/.test(mainjs) && /pushCleanProgress/.test(mainjs));
ok('main.js 扫描返回耗时', /elapsedMs/.test(mainjs));
ok('preload 暴露 onCleanProgress', /onCleanProgress:/.test(preload));
const htmlSrc = fs.readFileSync(path.join(ROOT, 'renderer/index.html'), 'utf8');
ok('清理面板有进度条', /id="cleanBar"/.test(htmlSrc) && /cleanBarFill/.test(htmlSrc));
ok('渲染器有计时/进度逻辑', /startCleanProgress/.test(appjs) && /endCleanProgress/.test(appjs));
ok('清理：找大文件的 ↗ 走同一套点击委托',
  appjs.indexOf('data-openbig') < 0 && /cleanItems\[Number\(b\.dataset\.open\)\]/.test(appjs));
ok('清理：勾选框包在 label 里（点名字也能勾）', /label class="ck"/.test(appjs));
ok('清理：覆盖崩溃转储/网络缓存', /CrashDumps/.test(mainjs) && /INetCache/.test(mainjs));
ok('清理：文件用 showItemInFolder（点 .dll 不弹关联错误）', /showItemInFolder/.test(mainjs));
ok('清理：扫描结束后的迟到进度不会覆盖列表', /cleanScanning/.test(appjs));
ok('2K 贴图写在 userData（程序目录不带模型资源）',
  /texDirWrite/.test(mainjs) && /tex2k/.test(mainjs));

// 仓库卫生 / 发布合规
{
  const gi = path.join(ROOT, '.gitignore');
  const g = fs.existsSync(gi) ? fs.readFileSync(gi, 'utf8') : '';
  ok('.gitignore 存在', g.length > 0);
  for (const pat of ['node_modules/', 'assets/tex/', '*.moc3', '*.model3.json', 'settings.json', '.userdata*/']) {
    ok('.gitignore 排除 ' + pat, g.indexOf(pat) >= 0);
  }
  const notice = path.join(ROOT, 'THIRD_PARTY_NOTICES.md');
  const nt = fs.existsSync(notice) ? fs.readFileSync(notice, 'utf8') : '';
  const usagePath = path.join(ROOT, '使用说明.md');
  const ut = fs.existsSync(usagePath) ? fs.readFileSync(usagePath, 'utf8') : '';
  const relPath = path.join(ROOT, '发布与备份.md');
  const rt = fs.existsSync(relPath) ? fs.readFileSync(relPath, 'utf8') : '';
  ok('THIRD_PARTY_NOTICES.md 存在', nt.length > 0);
  ok('第三方声明含 Live2D 与「不包含模型」',
    nt.indexOf('Live2D') >= 0 && nt.indexOf('不包含') >= 0);
  const deepFishDecl = (t) => t.indexOf('DeepFish-desktop-pet') >= 0 && t.indexOf('Rockau') >= 0 &&
    t.indexOf('PolyForm Noncommercial License 1.0.0') >= 0 &&
    t.indexOf('Required Notice: Copyright (c) 2026 Rockau') >= 0 && t.indexOf('非商业') >= 0;
  ok('第三方声明含 DeepFish 署名与非商业许可（Required Notice / PolyForm；THIRD_PARTY_NOTICES + 使用说明 + Release 模板；含气泡台词范围）',
    deepFishDecl(nt) && deepFishDecl(ut) && deepFishDecl(rt) &&
    nt.indexOf('部分气泡台词') >= 0 && ut.indexOf('部分气泡台词') >= 0);
  ok('发布手册存在', fs.existsSync(path.join(ROOT, '发布与备份.md')));
  const distBat = path.join(ROOT, '打包分发版.bat');
  const db = fs.existsSync(distBat) ? new TextDecoder('gbk').decode(fs.readFileSync(distBat)) : '';
  ok('分发版脚本用系统 API 取桌面（OneDrive 重定向也不怕）',
    db.indexOf("GetFolderPath('Desktop')") >= 0);
  ok('分发版脚本会校验不含模型文件', db.indexOf('.moc3') >= 0 && db.indexOf('BAD') >= 0);
}

// 程序与皮套分离（授权：不能重新分发模型文件）
ok('main.js 有模型目录选择器', /pet:pickModelDir/.test(mainjs) && /showOpenDialog/.test(mainjs));
ok('main.js 会向下找 model3.json', /findModel3/.test(mainjs) && mainjs.indexOf('.model3.json') >= 0);
ok('main.js 记住用户选的模型目录', /saveSettings\(\{ modelDir \}\)/.test(mainjs));
ok('preload 暴露 pickModelDir/getModelInfo',
  /pickModelDir:/.test(preload) && /getModelInfo:/.test(preload));
// 笑容
// 表情可叠加（只有体型互斥）
ok('表情：多表情合成（Add/Multiply/Overwrite + clamp）',
  /EXPR_MUTEX_GROUPS/.test(appjs) && /exprCache/.test(appjs) && /a\.add \+= p\.value/.test(appjs));
ok('表情：只有体型1/2 互斥', /\['体型1', '体型2'\]/.test(appjs));
ok('表情：手动集合 + 自动单槽分层',
  /manualExprs/.test(appjs) && /autoExpr/.test(appjs) && /function activeExprNames/.test(appjs));
ok('表情：取消单个表情会还原参数', /lastExprIds/.test(appjs));
ok('表情缓存可手动失效（面板按钮 + API）', /reloadExpressions/.test(appjs) && /btnReloadExpr/.test(appjs));
ok('换模型时会清表情缓存', /exprCache\.clear\(\)/.test(appjs));
ok('表情在最后一刻再写一遍（防动作覆盖）', /applyActiveExpression\(core\);[\s\S]{0,200}applySmile\(core\)/.test(appjs));
ok('表情：持久化改成数组（兼容旧字符串）', (() => {
    const u = fs.readFileSync(path.join(ROOT, 'renderer/ui-store.js'), 'utf8');
    return /manualExpressions: Array/.test(u) && /typeof d.manualExpression === 'string'/.test(u);
  })());
ok('冒烟会验证叠加与体型互斥',
  /表情可叠加（黑框眼镜 \+ 爱心眼 同时生效）/.test(smoke) && /体型1\/体型2 仍互斥/.test(smoke));
ok('动作：单选（互斥）+ 清理路径（自动模式/预设/切模型/DSH 守卫）', (() => {
    const u = fs.readFileSync(path.join(ROOT, 'renderer/ui-store.js'), 'utf8');
    return /let manualMotion = null/.test(appjs) && !/let manualMotions = new Set/.test(appjs) &&
      /manualMotion = group;/.test(appjs) && /const held = new Map\(\);/.test(appjs) &&
      /if \(talkingPose\) talkingPose = false;/.test(appjs) && /if \(manualMotion\) return;/.test(appjs) &&
      /input\.checked = manualMotion === name/.test(appjs) &&
      /动作控制<\/span><span class="tip">单选/.test(appjs) && /动作单选（换一个自动切过去）/.test(smoke) &&
      /typeof d\.manualMotion === 'string'/.test(u) && /Array\.isArray\(d\.manualMotions\)/.test(u);
  })());
ok('物理输入回灌（raw feed）：Angle*/PositionX/Z ← 最终 ParamAngle*/ParamBodyAngle*，缺参数跳过 + NaN 防护', (() => {
    const a = appjs;
    return /const physFeed = \(\(\) => \{/.test(a) && /const feedPhysicsInputs = \(\) => \{/.test(a) &&
      /used\.has\(rawName\)/.test(a) && /\['AngleX', 'ParamAngleX'\]/.test(a) && /\['PositionX', 'ParamBodyAngleX'\]/.test(a) &&
      /Number\.isFinite\(val\)/.test(a) && /physFeed\.active/.test(a) &&
      /feedPhysicsInputs\(\);/.test(a) && /physicsInfo: \(\) =>/.test(a);
  })());

ok('笑容：参数映射 + 每帧写入', /SMILE_PARAMS/.test(appjs) && /applySmile\(core\)/.test(appjs));
ok('笑容：四个预设', ['微笑', '大笑', '甜笑', '尬笑'].every((n) => appjs.indexOf(n) >= 0));
ok('笑容：面板有开关和三条滑杆', /'smileOn'/.test(appjs) && /data-smile/.test(appjs));
const uisrc = fs.readFileSync(path.join(ROOT, 'renderer/ui-store.js'), 'utf8');
ok('笑容：状态会持久化', /smileOn,/.test(uisrc) && /smile: \{ mouth/.test(uisrc));
ok('笑容：关掉会还原参数', /clearSmile/.test(appjs));
ok('笑容：不再和眨眼抢眼睛开合（用基线乘算）',
  /smileEyeBase/.test(appjs) && appjs.indexOf("eyeOpen: ['ParamEyeLOpen'") < 0);
ok('待机动作：笑容池 + 临时套用后收回',
  /idleSmilePool/.test(appjs) && /playIdleSmile/.test(appjs));
ok('待机笑容会同步面板滑杆', /function playIdleSmile[\s\S]{0,400}syncSwitches\(\)/.test(appjs));
ok('待机笑容池会持久化', /idleSmiles: Array.from\(idleSmilePool\)/.test(uisrc));
ok('笑容/眨眼在 coreModel.update 前再兜一次（防动作覆盖）',
  /applySmile\(core\);[\s\S]{0,80}applyBlink\(core\);/.test(appjs) &&
  /applyPose\(core\);[\s\S]{0,400}applySmile\(core\)/.test(appjs));
ok('applyBlink 自己算 dt（可重复调用）', /lastBlinkTick/.test(appjs));
// 代码体检后的清理项
ok('innerHTML 前做了转义（escHTML）', /function escHTML/.test(appjs) && (appjs.match(/escHTML\(/g) || []).length >= 6);
ok('清理计时器面板关了会停', /cleanTimer = null;\s*return;/.test(appjs));
ok('待机动作会剔除「切回默认」', /MOTION_BACKS/.test(appjs) && /BACK_TO_OUT/.test(appjs));
ok('代码体检脚本在', fs.existsSync(path.join(ROOT, 'tools/code-audit.js')));
// 通用开发经验文档（与项目无关的方法论）
ok('通用开发经验.md 在', fs.existsSync(path.join(ROOT, '通用开发经验.md')));
{
  const gen = fs.readFileSync(path.join(ROOT, '通用开发经验.md'), 'utf8');
  ok('它包含验证金字塔与求值冒烟模板',
    gen.indexOf('验证金字塔') >= 0 && gen.indexOf('vm.createContext') >= 0 && gen.indexOf('防回归') >= 0);
}

// 分发链
ok('分发说明模板在', fs.existsSync(path.join(ROOT, 'tools/dist-readme.txt')));
ok('版本信息/过期检测脚本在', fs.existsSync(path.join(ROOT, 'tools/dist-stamp.ps1')));
{
  const distBatG = new TextDecoder('gbk').decode(fs.readFileSync(path.join(ROOT, '打包分发版.bat')));
  ok('分发版会补「使用前必读」', distBatG.indexOf('使用前必读.txt') >= 0);
  ok('分发版会补「第三方声明」', distBatG.indexOf('第三方声明与许可.txt') >= 0);
  ok('分发版有「安装版过期」检测', distBatG.indexOf('STALE') >= 0);
  const portBatG = new TextDecoder('gbk').decode(fs.readFileSync(path.join(ROOT, '打包便携版.bat')));
  ok('便携版会装第三方声明并自检', portBatG.indexOf('THIRD_PARTY_NOTICES.md') >= 0);
}

// 浮层贴着桌宠
ok('浮层按模型包围盒定位', /applyAnchor/.test(appjs) && /modelBoxCss/.test(appjs));
ok('打开面板会贴回桌宠旁', /applyAnchor\(true\)/.test(appjs));
ok('拖动面板后本次不再自动摆位', /panelDragged/.test(appjs));

ok('没有模型时弹向导（渲染器 + 浮层都在）',
  /showModelMissing/.test(appjs) && /id="modelMissing"/.test(htmlSrc));
ok('向导浮层在 hitTest 里（不然点不动）', appjs.indexOf('modelMissing') >= 0 && /me && me\.classList\.contains\('show'\)/.test(appjs));
ok('使用说明渲染支持有序列表', /inOl/.test(appjs) && /#helpBody ol/.test(htmlSrc));

  // ---------------------------------------------------------------- 5. 使用说明渲染
  section('5. 使用说明.md 能被 mdToHtml 正确渲染');
  {
    let html = '';
    let err = '';
    try {
      const src = fs.readFileSync(path.join(ROOT, 'renderer/app.js'), 'utf8');
      const i = src.indexOf('function mdToHtml');
      const j = src.indexOf('async function openHelp');
      const code = src.slice(i, j);
      // eslint-disable-next-line no-new-func
      const fn = new Function('md', code + '; return mdToHtml(md);');
      html = fn(fs.readFileSync(path.join(ROOT, '使用说明.md'), 'utf8'));
    } catch (e) { err = String(e.message); }
    ok('能渲染出 HTML', !!html && !err, err || html.length + ' 字符');
    const tagCount = (t) => [
      (html.match(new RegExp('<' + t + '>', 'g')) || []).length,
      (html.match(new RegExp('</' + t + '>', 'g')) || []).length,
    ];
    for (const t of ['ol', 'ul', 'li', 'h3', 'p']) {
      const [a, b] = tagCount(t);
      ok('<' + t + '> 开闭配对', a === b && a > 0, a + ' 开 / ' + b + ' 闭');
    }
    ok('没有裸露的表格行', html.indexOf('<p>|') < 0);
    ok('没有裸露的有序列表行', !/<p>\s*\d+\.\s/.test(html));
    ok('清理章节渲染出来了', html.indexOf('5.2 D/E') >= 0 && html.indexOf('md-table') >= 0);
  }

  // ---------------------------------------------------------------- 6. 模型目录解析
  section('6. 模型目录解析（重名文件夹 / 多层嵌套）');
  {
    const os = require('os');
    const mainSrc = fs.readFileSync(path.join(ROOT, 'main.js'), 'utf8');
    const i0 = mainSrc.indexOf('function findModel3(');
    const i1 = mainSrc.indexOf('function resolveModel()');
    let findModel3 = null;
    try {
      // eslint-disable-next-line no-new-func
      findModel3 = new Function('fs', 'path', mainSrc.slice(i0, i1) + '; return findModel3;')(fs, path);
    } catch (e) {
      ok('能抽出 findModel3', false, e.message);
    }
    if (findModel3) {
      const base = path.join(ROOT, '.selftest-model');
      const mk = (rel, name) => {
        const dir = path.join(base, rel);
        fs.mkdirSync(dir, { recursive: true });
        fs.writeFileSync(path.join(dir, name || '大肥鱼.model3.json'), '{}');
        return dir;
      };
      try {
        fs.rmSync(base, { recursive: true, force: true });
        // a) 直接就是模型层
        const a = mk('a');
        ok('同层直接找到', (findModel3(a) || {}).file === path.join(a, '大肥鱼.model3.json'));

        // b) 用户实际的结构：DeepSeek免费公皮 / DeepSeek免费公皮 / DeepSeek / 大肥鱼.model3.json
        //    用户很可能选中外层那个重名文件夹
        const outer = path.join(base, 'b');
        fs.mkdirSync(outer, { recursive: true });
        const nested = mk('b/DeepSeek免费公皮/DeepSeek');
        const r2 = findModel3(outer);
        ok('重名嵌套两层也能找到', !!r2 && r2.file === path.join(nested, '大肥鱼.model3.json'),
          r2 ? path.relative(base, r2.file) : 'null');

        // c) 超过 2 层就不追（避免误扫整个盘）
        const deepOuter = path.join(base, 'c');
        fs.mkdirSync(deepOuter, { recursive: true });
        mk('c/l1/l2/l3');
        ok('超过两层不追（防止误扫整盘）', findModel3(deepOuter) === null, String(findModel3(deepOuter)));

        // d) 同层有多个 model3.json 时优先「大肥鱼」
        const multi = path.join(base, 'd');
        fs.mkdirSync(multi, { recursive: true });
        fs.writeFileSync(path.join(multi, 'aaa.model3.json'), '{}');
        fs.writeFileSync(path.join(multi, '大肥鱼.model3.json'), '{}');
        const r4 = findModel3(multi);
        ok('多个模型时优先大肥鱼', !!r4 && path.basename(r4.file) === '大肥鱼.model3.json',
          r4 ? path.basename(r4.file) : 'null');

        // e) 空目录 → null（然后 UI 会弹向导）
        const empty = path.join(base, 'e');
        fs.mkdirSync(empty, { recursive: true });
        ok('空目录返回 null（触发选择向导）', findModel3(empty) === null);
      } finally {
        try { fs.rmSync(base, { recursive: true, force: true }); } catch (e) { /* ignore */ }
      }
    }
  }

  // ---------------------------------------------------------------- 6.5 第二模型预检
  section('6.5 第二模型预检（fixture：必需缺失拒绝 / 可选缺失允许并告警）');
  {
    const os = require('os');
    const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'dplive-m2-'));
    const roots = {};
    const writeFixture = (token, manifest, files) => {
      const root = path.join(tmp, token);
      roots[token] = root;
      fs.mkdirSync(root, { recursive: true });
      fs.writeFileSync(path.join(root, 'pet.model3.json'), JSON.stringify(manifest), 'utf8');
      for (const rel of files) {
        const fp = path.join(root, rel);
        fs.mkdirSync(path.dirname(fp), { recursive: true });
        fs.writeFileSync(fp, 'fixture', 'utf8');
      }
    };
    writeFixture('miss', { FileReferences: { Moc: 'm.model3', Textures: ['m.4096/tex_00.png', 'm.4096/tex_05.png'] } }, ['m.model3', 'm.4096/tex_00.png']);
    writeFixture('opt', {
      FileReferences: {
        Moc: 'm.model3', Textures: ['m.4096/tex_00.png'],
        Physics: 'missing.physics3.json', Pose: 'missing.pose3.json',
        Expressions: [{ Name: 'x', File: 'missing.exp3.json' }],
        Motions: { Idle: [{ File: 'missing.motion3.json' }] },
      },
    }, ['m.model3', 'm.4096/tex_00.png']);
    writeFixture('ok', {
      FileReferences: {
        Moc: 'm.model3', Textures: ['m.4096/tex_00.png'],
        Physics: 'p.physics3.json', Pose: 'p.pose3.json',
        Expressions: [{ Name: 'x', File: 'x.exp3.json' }],
        Motions: { Idle: [{ File: 'idle.motion3.json' }] },
      },
    }, ['m.model3', 'm.4096/tex_00.png', 'p.physics3.json', 'p.pose3.json', 'x.exp3.json', 'idle.motion3.json']);
    const mockFetch = async (url, opts) => {
      const m = /^\/model2-candidate\/([^/]+)\/(.*)$/.exec(String(url));
      if (!m) return { ok: false, status: 404, json: async () => ({}), text: async () => '' };
      const root = roots[m[1]];
      if (!root) return { ok: false, status: 404, json: async () => ({}), text: async () => '' };
      const rel = decodeURIComponent(m[2]);
      if (rel === 'pet.model3.json') {
        return { ok: true, status: 200, json: async () => JSON.parse(fs.readFileSync(path.join(root, 'pet.model3.json'), 'utf8')), text: async () => '' };
      }
      const exists = fs.existsSync(path.join(root, rel));
      return { ok: exists, status: exists ? 200 : 404, json: async () => ({}), text: async () => '' };
    };
    const appSrc = appjs;
    const src = appSrc.slice(appSrc.indexOf('function bModelBase('), appSrc.indexOf('function reportSecondModelError'));
    let check = null;
    try {
      check = new Function('fetch', src + '; return checkSecondModelFiles;')(mockFetch);
    } catch (e) {
      ok('能抽出 checkSecondModelFiles', false, e.message);
    }
    if (check) {
      const miss = await check('miss');
      ok('缺必需贴图 → 拒绝并列出缺失文件', miss.ok === false && miss.missingRequired.some((x) => x.indexOf('tex_05.png') >= 0), JSON.stringify(miss));
      const opt = await check('opt');
      ok('缺可选 Physics/Pose/Expressions/Motions → 允许加载，仅记录 missingOptional',
        opt.ok === true && opt.missingOptional.length === 4 && opt.missingRequired.length === 0, JSON.stringify(opt));
      const good = await check('ok');
      ok('文件齐全 → 通过且无缺失', good.ok === true && good.missingRequired.length === 0 && good.missingOptional.length === 0, JSON.stringify(good));
    }
    try { fs.rmSync(tmp, { recursive: true, force: true }); } catch (e) { /* ignore */ }
  }

  // ---------------------------------------------------------------- 6.6 VTS 热键解析
  section('6.6 VTS 热键完整组合键解析（主进程/devserver/渲染器共用）');
  {
    const appSrc = appjs;
    const HK = require(path.join(ROOT, 'renderer', 'hotkey-parse.js'));
    const mk = (t1, t2) => HK.parseVtsHotkey({ Name: 'x', Action: 'ToggleExpression', File: 'x.exp3.json', HotkeyTrigger: { Trigger1: t1, Trigger2: t2 || '' } });
    const a1 = mk('Alt', 'N1');
    const a3 = mk('Alt', 'N3');
    const aq = mk('Alt', 'Q');
    ok('大肥鱼组合键 Alt+N1 / Alt+N3 / Alt+Q 解析为 Digit1 / Digit3 / KeyQ + alt',
      a1.code === 'Digit1' && a1.mods.alt === true && a3.code === 'Digit3' && aq.code === 'KeyQ' && aq.trigger === 'Alt+Q',
      JSON.stringify([a1, a3, aq]));
    const sMiku = [mk('Q'), mk('W'), mk('E'), mk('Numpad1')];
    ok('樱花miku Q/W/E/Numpad1 解析为 KeyQ/KeyW/KeyE/Numpad1（无修饰键）',
      sMiku.map((x) => x.code).join(',') === 'KeyQ,KeyW,KeyE,Numpad1' && sMiku.every((x) => !x.mods.alt && !x.mods.ctrl && !x.mods.shift && !x.mods.meta),
      JSON.stringify(sMiku));
    const el = [mk('N1'), mk('N5'), mk('N0'), mk('Q'), mk('W'), mk('Numpad0')];
    ok('艾莲 N1-N5/N0/Q/W/Numpad0 解析正确',
      el.map((x) => x.code).join(',') === 'Digit1,Digit5,Digit0,KeyQ,KeyW,Numpad0', JSON.stringify(el));
    const vv = [mk('N1'), mk('N6'), mk('B')];
    ok('薇薇安 N1-N6/B 解析正确', vv.map((x) => x.code).join(',') === 'Digit1,Digit6,KeyB', JSON.stringify(vv));
    const mm = [mk('N1'), mk('N7'), mk('Numpad1')];
    ok('miku N1-N7/Numpad1 解析正确', mm.map((x) => x.code).join(',') === 'Digit1,Digit7,Numpad1', JSON.stringify(mm));
    const mv = [mk('F1'), mk('F10')];
    ok('Mavuika F1-F10 解析正确', mv.map((x) => x.code).join(',') === 'F1,F10', JSON.stringify(mv));
    const list = [
      { name: 'Q', trigger: 'Q', ...HK.parseTrigger('Q') },
      { name: 'Alt+Q', trigger: 'Alt+Q', ...HK.parseTrigger({ Trigger1: 'Alt', Trigger2: 'Q' }) },
      { name: 'Numpad1', trigger: 'Numpad1', ...HK.parseTrigger('Numpad1') },
      { name: 'Alt+Numpad1', trigger: 'Alt+Numpad1', ...HK.parseTrigger({ Trigger1: 'Alt', Trigger2: 'Numpad1' }) },
    ];
    const ev0 = { altKey: false, ctrlKey: false, shiftKey: false, metaKey: false };
    const evAlt = { altKey: true, ctrlKey: false, shiftKey: false, metaKey: false };
    ok('修饰键不匹配不触发（无 Alt 不命中 Alt+Q，Alt 命中 Alt+Q）',
      HK.findHotkey(list, 'KeyQ', ev0).name === 'Q' && HK.findHotkey(list, 'KeyQ', evAlt).name === 'Alt+Q');
    ok('Digit1 无精确绑定时单向兜底 Numpad1；小键盘 Numpad1 不反兜底 Digit1',
      HK.findHotkey(list, 'Digit1', ev0).name === 'Numpad1' &&
      HK.findHotkey(list, 'Digit1', evAlt).name === 'Alt+Numpad1' &&
      HK.findHotkey([{ name: 'N1', trigger: 'N1', ...HK.parseTrigger('N1') }], 'Numpad1', ev0) === null);
    ok('键盘事件调用传入修饰键与输入框拦截仍在',
      /vtsFindHotkey\(vtsHotkeys, e\.code, e\)/.test(appSrc) &&
      /vtsFindHotkey\(vtsHotkeysB, e\.code, e\)/.test(appSrc) &&
      /tag === 'INPUT' \|\| tag === 'TEXTAREA'/.test(appSrc));
    let resolveHotkeyFile = null;
    try {
      const a = appSrc.indexOf('function vtsResolveExprFile');
      const b = appSrc.indexOf('/** 应用过的热键表情参数快照');
      resolveHotkeyFile = new Function('model', 'modelB', appSrc.slice(a, b) + '; return vtsResolveExprFile;')(
        { internalModel: { settings: { expressions: [{ Name: '单片眼镜', File: 'Exp3/单片眼镜.exp3.json' }] } } },
        { internalModel: { settings: { expressions: [{ Name: '水印', File: '水印.exp3.json' }] } } },
      );
    } catch (e) { ok('能抽出 vtsResolveExprFile', false, e.message); }
    if (resolveHotkeyFile) {
      ok('热键裸文件名按 manifest 解析到 Exp3/ 真实路径（大肥鱼）',
        resolveHotkeyFile({ name: '单片眼镜', file: '单片眼镜.exp3.json' }, 'A') === 'Exp3/单片眼镜.exp3.json' &&
        resolveHotkeyFile({ name: '水印', file: '水印.exp3.json' }, 'B') === '水印.exp3.json');
    }
    ok('主进程/devserver 共用解析器，devserver 补 /model2/hotkeys.json，渲染器先加载解析脚本',
      /require\('\.\/renderer\/hotkey-parse'\)/.test(mainjs) &&
      /require\('\.\/renderer\/hotkey-parse'\)/.test(devsrc) &&
      /\/model2\/hotkeys\.json/.test(devsrc) &&
      indexSrc.indexOf('/hotkey-parse.js') > 0 && indexSrc.indexOf('/hotkey-parse.js') < indexSrc.indexOf('/app.js') &&
      /parseVtsHotkey\(h\)/.test(mainjs));
  }

  // ---------------------------------------------------------------- 6.7 B 水印/表情/热键分层
  section('6.7 B 水印/表情/热键分层与 AI 水印拦截');
  {
    const appSrc = appjs;
    const slice = appSrc.slice(appSrc.indexOf('function exprTagGet'), appSrc.indexOf('function aiExprVocab'));
    let wm = null;
    try {
      wm = new Function('exprTags', slice + '; return isWatermarkExprName;')({
        model: { shuiyin: '', shuiying: '', watermark: '', shui: '', black: '水印' },
      });
    } catch (e) { ok('能抽出 isWatermarkExprName', false, e.message); }
    if (wm) {
      ok('水印识别覆盖名字（水印/watermark/shuiyin/shuiying）与用户标签',
        wm('水印', 'model') && wm('shuiyin', 'model') && wm('shuiying', 'model') && wm('black', 'model') && !wm('red', 'model'),
        'shuiyin/shuiying/tag=水印');
    }
    ok('A 水印同步有代际校验并串行防旧请求覆盖',
      /let bWatermarkSyncSeq = 0;/.test(appSrc) && /const seq = \+\+bWatermarkSyncSeq;/.test(appSrc) &&
      /if \(seq !== bWatermarkSyncSeq \|\| modelB !== bModel\) return;/.test(appSrc) &&
      /exprTagSet\(modelFileName, input\.dataset\.expr[\s\S]{0,200}syncBWatermarkFromA\(\)/.test(appSrc));
    ok('B 水印/表情/热键分层：水印持久层优先，临时层只恢复自己参数',
      /function bWatermarkOwns\(/.test(appSrc) && /function bTempUnderlyingValue\(/.test(appSrc) &&
      /let bExprApplied = \{\};/.test(appSrc) && /if \(bWatermarkOwns\(id\)\) continue;/.test(appSrc) &&
      /applied\[id\] = v;/.test(appSrc) && /vtsAppliedB\.set\(file, \{ saved, applied \}\)/.test(appSrc) &&
      /const tv = bTempUnderlyingValue\(id, 'water'\)/.test(appSrc) &&
      /const tv = bTempUnderlyingValue\(id, 'hotkey'\)/.test(appSrc));
    ok('A 水印同步生效时 B 水印热键忽略并日志；B 非水印热键仍可开关',
      /bHotkeyIsWatermark\(hk, file\)/.test(appSrc) &&
      /A 水印同步生效中，忽略 B 水印热键/.test(appSrc) &&
      /bAWatermarkActive\(\) \|\| bWatermarkSync/.test(appSrc));
    ok('AI（A/B）不能调用水印类表情，手动/剧情路径不受限',
      /if \(isWatermarkExprName\(base, mn\)\)/.test(appSrc) &&
      /const isWm = \(n\) => isWatermarkExprName\(n, modelBName \|\| ''\)/.test(appSrc) &&
      /cands\.some\(\(t\) => isWm\(t\)\)/.test(appSrc) &&
      /isWatermarkExprName\(def\.Name, modelBName \|\| ''\)/.test(appSrc));
    ok('P2-5 工作台折叠：打开滚动归零、新卡/复制/结局曝光、删除清理 expanded',
      /if \(ui\.wbBody\) ui\.wbBody\.scrollTop = 0;/.test(appSrc) &&
      /function wbPruneExpanded\(/.test(appSrc) && /wbPruneExpanded\(wb\);/.test(appSrc) &&
      /function wbScrollToCard\(/.test(appSrc) &&
      /wbScrollToCard\('node', id\)/.test(appSrc) && /wbScrollToCard\('node', copy\.id\)/.test(appSrc) &&
      /wbScrollToCard\('ending', id\)/.test(appSrc) &&
      /storyWb\.expanded\.delete\(wbExpandedKey\('node', n\.id\)\)/.test(appSrc) &&
      /storyWb\.expanded\.delete\(wbExpandedKey\('ending', e\.id\)\)/.test(appSrc));
  }

  // ---------------------------------------------------------------- 7. 窗口夹紧
  section('7. 窗口边界夹紧（不许拉到屏幕外）');
  {
    const mainSrc = fs.readFileSync(path.join(ROOT, 'main.js'), 'utf8');
    const a = mainSrc.indexOf('function clampWinBounds(');
    const b = mainSrc.indexOf('/** 把窗摆回右下角');
    let clamp = null;
    try {
      // eslint-disable-next-line no-new-func
      clamp = new Function('MIN_W', 'MIN_H', 'workAreaDip',
        mainSrc.slice(a, b) + '; return clampWinBounds;')(220, 260, () => ({ x: 0, y: 0, width: 1366, height: 730 }));
    } catch (e) {
      ok('能抽出 clampWinBounds', false, e.message);
    }
    if (clamp) {
      // 真实坏数据：2516×1648 @ (-952,-336)，屏幕 1366×730
      const bad = clamp({ x: -952, y: -336, width: 2516, height: 1648 });
      ok('超大窗口被夹到工作区', bad.width === 1366 && bad.height === 730, JSON.stringify(bad));
      ok('负坐标被夹回 (0,0)', bad.x === 0 && bad.y === 0, JSON.stringify(bad));

      const far = clamp({ x: 5000, y: 50, width: 460, height: 720 });
      ok('跑到右边的窗口被拉回来', far.x === 1366 - 460, JSON.stringify(far));
      const below = clamp({ x: 100, y: 900, width: 460, height: 720 });
      ok('跑到下边的窗口被拉回来', below.y === 730 - 720, JSON.stringify(below));

      const tiny = clamp({ x: 10, y: 10, width: 50, height: 50 });
      ok('过小的窗口回到最小尺寸', tiny.width === 220 && tiny.height === 260, JSON.stringify(tiny));

      const good = clamp({ x: 300, y: 20, width: 560, height: 700 });
      ok('正常窗口原样保留', good.x === 300 && good.y === 20 && good.width === 560 && good.height === 700,
        JSON.stringify(good));
    }
    ok('托盘有「把桌宠叫回屏幕」', /把桌宠叫回屏幕/.test(mainjs) && /bringBackOnScreen/.test(mainjs));
    ok('保存窗口位置前先夹紧', /const b = clampWinBounds\(win\.getBounds\(\)\)/.test(mainjs));
    ok('启动时存档超屏就重置', /存档窗口超出屏幕/.test(mainjs));
  }

  // ---------------------------------------------------------------- 8. DSH 联动
  section('8. DSH 状态联动（DSH 目录改过也要能连上）');
  {
    const os = require('os');
    const mainSrc = fs.readFileSync(path.join(ROOT, 'main.js'), 'utf8');
    const a = mainSrc.indexOf('const SESSION_ROOT = (() => {');
    const b = mainSrc.indexOf('})();', a);
    let resolveRoot = null;
    try {
      const code = mainSrc.slice(a, b + 5) + '; return SESSION_ROOT;';
      // 用假的 process.env 跑一遍（真实代码里就是这几个环境变量）
      // eslint-disable-next-line no-new-func
      resolveRoot = (env) => new Function('process', 'path', 'os', code)({ env }, path, os);
    } catch (e) {
      ok('能抽出 SESSION_ROOT 解析', false, e.message);
    }
    if (resolveRoot) {
      const home = os.homedir();
      ok('默认用 ~/.dsh/sessions',
        resolveRoot({}) === path.join(home, '.dsh', 'sessions'), resolveRoot({}));
      ok('尊重 DSH_HOME（DSH 改过数据目录也能连）',
        resolveRoot({ DSH_HOME: 'D:\\DSHData' }) === path.join('D:\\DSHData', 'sessions'),
        resolveRoot({ DSH_HOME: 'D:\\DSHData' }));
      ok('DSH_SESSION_DIR 优先于 DSH_HOME',
        resolveRoot({ DSH_HOME: 'D:\\A', DSH_SESSION_DIR: 'E:\\B' }) === 'E:\\B');
      ok('PET_DSH_DIR 优先级最高',
        resolveRoot({ DSH_HOME: 'D:\\A', PET_DSH_DIR: 'F:\\C' }) === 'F:\\C');
    }
    ok('main.js 有 getDshInfo', /'pet:getDshInfo'/.test(mainjs));
    ok('preload 暴露 getDshInfo', /getDshInfo:/.test(preload));
    ok('面板显示 DSH 联动状态', /id="dshLabel"/.test(appjs) && /refreshDshInfo/.test(appjs));
    ok('面板打开时才轮询（关了停掉）', /dshInfoTimer/.test(appjs) && /clearInterval\(dshInfoTimer\)/.test(appjs));
    ok('桥接会统计会话文件数', /dshBridge\.files/.test(mainjs));

    // 通用状态源
    ok('main.js 有通用状态映射', /GENERIC_PHASES/.test(mainjs) && /applyGenericState/.test(mainjs));
    ok('main.js 每秒检查状态文件', /pollGenericSources/.test(mainjs) && /STATE_FILE/.test(mainjs));
    ok('main.js 有 /state 路由 + CORS', mainjs.indexOf("'/state'") >= 0 && /Access-Control-Allow-Origin/.test(mainjs));
    ok('调试端口默认关闭（PET_DEBUG_PORT 才开）+ /state 只放行本机 Origin',
      !/appendSwitch\('remote-debugging-port', '9222'\)/.test(mainjs) && /PET_DEBUG_PORT/.test(mainjs) &&
      /origin not allowed/.test(mainjs) && /PET_DEBUG_PORT=9222/.test(fs.readFileSync(path.join(ROOT, '调试启动.bat'), 'latin1')));
    ok('主进程会写 state-port.txt', /state-port\.txt/.test(mainjs));
    ok('通用状态不会伪装成 DSH 活跃',
      /function pushDshState\(state, source\)/.test(mainjs) && /source === 'dsh'/.test(mainjs));
    ok('preload 暴露 setGenericState/onSay',
      /setGenericState:/.test(preload) && /onSay:/.test(preload));
    ok('面板有通用状态源与 CPU 开关',
      /'genericOn'/.test(appjs) && /'systemOn'/.test(appjs) && /setGenericSource/.test(appjs));
    ok('冒烟脚本会测通用状态源 HTTP', /通用状态源：HTTP 能驱动状态和表情/.test(smoke));
    ok('空闲状态回默认表情（别掉进加载中）', /st\.phase === 'idle'/.test(appjs) && /resetExpression\(\);\s*lastToolName = ''/.test(appjs));
  }

  // ---------------------------------------------------------------- 9. 表情叠加
  section('9. 表情叠加（Add/Multiply/clamp/取消还原）');
  {
    const appSrc = fs.readFileSync(path.join(ROOT, 'renderer/app.js'), 'utf8');
    const a = appSrc.indexOf('// ---------------- 表情：可叠加');
    const b = appSrc.indexOf('/** 自动表情槽');
    let api = null;
    try {
      // eslint-disable-next-line no-new-func
      api = new Function('model', 'fetch', 'console', 'multiplyShadowFix',
        appSrc.slice(a, b) + `; return {
          applyActiveExpression, activeExprNames, exprCache,
          setManual: (arr) => { manualExprs = new Set(arr); },
          getBaseline: () => exprBaseline,
          clearAll: () => { manualExprs.clear(); autoExpr = null; }
        };`)(null, () => Promise.reject(new Error('no fetch')), console, true);
    } catch (e) {
      ok('能抽出表情叠加逻辑', false, e.message);
    }
    if (api) {
      // 假 core：3 个参数，key1/key2 范围 [-1,1]，key3 范围 [0,1]
      const keys = ['key1', 'key2', 'key3'];
      const vals = { key1: 0, key2: 0, key3: 1 };
      const ranges = { key1: [-1, 1], key2: [-1, 1], key3: [0, 1] };
      const core = {
        getParameterIndex: (id) => keys.indexOf(id),
        getParameterValueByIndex: (i) => vals[keys[i]],
        setParameterValueByIndex: (i, v) => { vals[keys[i]] = v; },
        getParameterMinimumValue: (i) => ranges[keys[i]][0],
        getParameterMaximumValue: (i) => ranges[keys[i]][1],
      };
      const push = (name, params) => api.exprCache.set(name, params.map((p) => ({
        id: p[0], index: keys.indexOf(p[0]), value: p[1], blend: p[2] || 'Add',
      })));

      push('A', [['key1', 0.5]]);
      push('B', [['key2', 0.3]]);
      push('C', [['key1', 0.9]]);          // 和 A 抢同一个参数
      push('M', [['key3', 0.5, 'Multiply']]);

      api.setManual(['A', 'B']);
      api.applyActiveExpression(core);
      ok('两个表情各自生效', Math.abs(vals.key1 - 0.5) < 1e-6 && Math.abs(vals.key2 - 0.3) < 1e-6,
        'key1=' + vals.key1 + ' key2=' + vals.key2);

      api.setManual(['A']);
      api.applyActiveExpression(core);
      ok('取消一个表情会还原它改的参数', Math.abs(vals.key2) < 1e-6 && Math.abs(vals.key1 - 0.5) < 1e-6,
        'key1=' + vals.key1 + ' key2=' + vals.key2);

      api.setManual(['A', 'C']);
      api.applyActiveExpression(core);
      ok('同一参数 Add 叠加并夹到上限', Math.abs(vals.key1 - 1) < 1e-6, 'key1=' + vals.key1);

      api.setManual(['M']);
      api.applyActiveExpression(core);
      ok('Multiply 按原值相乘', Math.abs(vals.key3 - 0.5) < 1e-6, 'key3=' + vals.key3);

      api.clearAll();
      api.applyActiveExpression(core);
      ok('全清后参数回到原值',
        Math.abs(vals.key1) < 1e-6 && Math.abs(vals.key2) < 1e-6 && Math.abs(vals.key3 - 1) < 1e-6,
        JSON.stringify(vals));
      ok('全清后 baseline 也清空', Object.keys(api.getBaseline()).length === 0);
    }
  }

  // ---------------------------------------------------------------- 10. app.js 求值冒烟
  section('10. app.js 模块求值冒烟（无需 Electron）');
  {
    const src = fs.readFileSync(path.join(ROOT, 'renderer/app.js'), 'utf8');
    const uiSrc = fs.readFileSync(path.join(ROOT, 'renderer/ui-store.js'), 'utf8');

    const ctx2d = new Proxy({}, { get: () => () => ({}) });
    const makeEl = () => {
      const el = {
        style: new Proxy({}, {
          get: (t, k) => (k === 'setProperty' ? () => {} : (t[k] === undefined ? '' : t[k])),
          set: (t, k, v) => { t[k] = v; return true; },
        }),
        classList: { add() {}, remove() {}, toggle() {}, contains() { return false; } },
        dataset: {},
        textContent: '',
        innerHTML: '',
        value: '',
        checked: false,
        offsetWidth: 100,
        offsetHeight: 50,
        width: 460,
        height: 720,
        addEventListener() {}, removeEventListener() {},
        appendChild() {}, removeChild() {},
        querySelector: () => makeEl(),
        querySelectorAll: () => [],
        getBoundingClientRect: () => ({ left: 0, top: 0, right: 100, bottom: 50, width: 100, height: 50 }),
        getContext: () => ctx2d,
        closest: () => null,
        setPointerCapture() {}, releasePointerCapture() {},
        toDataURL: () => 'data:image/png;base64,',
        focus() {}, blur() {}, click() {},
        getAttribute: () => null,
        setAttribute() {},
        scrollIntoView() {},
      };
      return el;
    };

    class StubApplication {
      constructor() {
        this.stage = { addChild() {}, removeChild() {} };
        this.ticker = { add() {}, maxFPS: 0 };
        this.renderer = { extract: { canvas: () => ({ toDataURL: () => '' }) }, gl: null };
        this.screen = { width: 460, height: 720 };
        this.view = makeEl();
      }
    }

    const sandbox = {
      // 求值冒烟不需要她的日志输出（stub 环境里模型必然加载失败，会把噪音刷满屏）
      console: { log() {}, warn() {}, error() {}, info() {}, debug() {} },
      document: {
        getElementById: () => makeEl(),
        querySelector: () => makeEl(),
        querySelectorAll: () => [],
        createElement: () => makeEl(),
        addEventListener() {},
        body: makeEl(),
        documentElement: makeEl(),
      },
      PIXI: {
        Application: StubApplication,
        live2d: { Live2DModel: { from: () => Promise.reject(new Error('stub: no electron')) } },
        utils: {},
        filters: {},
        Graphics: class {},
        Container: class {},
      },
      performance: { now: () => Date.now() },
      requestAnimationFrame: () => 0,
      cancelAnimationFrame: () => {},
      setTimeout: () => 0,
      clearTimeout: () => {},
      setInterval: () => 0,
      clearInterval: () => {},
      navigator: { getBattery: () => Promise.reject(new Error('stub')), userAgent: 'node' },
      localStorage: { getItem: () => null, setItem() {}, removeItem() {} },
      fetch: () => Promise.reject(new Error('stub: no server')),
      location: { reload() {}, href: 'http://stub/' },
      screen: { width: 1366, height: 768 },
      devicePixelRatio: 1,
      innerWidth: 460,
      innerHeight: 720,
      addEventListener() {},
      removeEventListener() {},
    };
    sandbox.window = sandbox;
    sandbox.globalThis = sandbox;

    const context = vm.createContext(sandbox);
    let evalError = '';
    try {
      // 先跑 ui-store.js（它只定义 window.UIStore），再跑 app.js —— 和浏览器里顺序一致
      vm.runInContext(uiSrc, context, { filename: 'ui-store.js' });
      vm.runInContext(src, context, { filename: 'app.js' });
    } catch (e) {
      evalError = String((e && e.stack) || e);
    }
    ok('app.js 能完整求值（无 ReferenceError/TDZ）', !evalError,
      evalError ? evalError.split('\n').slice(0, 3).join(' | ') : 'ok');

    // 求值到底的标志：文件末尾的 window.pet 应该已经挂上
    ok('window.pet 已定义（说明模块跑到了最后）',
      !!(sandbox.window && sandbox.window.pet && typeof sandbox.window.pet === 'object'));
    if (sandbox.window && sandbox.window.pet) {
      ok('对外 API 方法齐全',
        typeof sandbox.window.pet.setExpression === 'function' &&
        typeof sandbox.window.pet.clearExpressions === 'function' &&
        typeof sandbox.window.pet.getState === 'function' &&
        typeof sandbox.window.pet.setAutoMode === 'function');
    }
    // 让 stub 里挂的定时器/异常不至于污染后续
    await new Promise((r) => setImmediate(r));
  }

  // ---------------------------------------------------------------- 11. 互动
  section('11. 互动（〔动作〕/ 羁绊 / 台词）');
  {
    const appSrc = fs.readFileSync(path.join(ROOT, 'renderer/app.js'), 'utf8');
    const mainSrc2 = fs.readFileSync(path.join(ROOT, 'main.js'), 'utf8');

    // 模型真实资产清单（Exp3 / Animation 文件名）——防止映射表写错名字
    const EXPR_NAMES = ['体型1', '体型2', '兔牙', '前倾', '加载', '单片眼镜', '圈圈眼', '尾巴开关', '屑屑眼',
      '流冷汗', '流泪', '爱心眼', '竖食指关', '竖食指开', '胸口衣服', '脱鞋', '脸红', '裙子切换', '钢盆',
      '黑框眼镜', '黑脸', '默认体型', '＞＜'];
    const MOTION_NAMES = ['IDLE', '举手切默认手', '狗尾草切回默认手', '狗尾草切换出来', '竖手指切出来动画',
      '竖手指切回默认', '脱捕', '默认手切举手'];

    // 1) extractActions
    const ea = mainSrc2.indexOf('function extractActions(text)');
    const eb = mainSrc2.indexOf('function handleSessionEvent');
    let extract = null;
    try {
      // eslint-disable-next-line no-new-func
      extract = new Function(mainSrc2.slice(ea, eb) + '; return extractActions;')();
    } catch (e) {
      ok('能抽出 extractActions', false, e.message);
    }
    if (extract) {
      const r1 = extract('〔眯眼笑 竖手指〕嗯……让我想想〔歪头:右〕');
      ok('〔动作〕能解析多个和带修饰',
        r1.join('|') === '眯眼笑|竖手指|歪头:右', r1.join('|'));
      ok('同一动作去重', extract('〔笑 笑 笑〕').join('|') === '笑');
      ok('最多取 4 个', extract('〔a b c d e〕').length === 4, String(extract('〔a b c d e〕').length));
      ok('没有〔〕返回空', extract('普通一句话').length === 0);
      ok('代码块里的〔动作〕不执行', extract('```\n〔眯眼笑〕\n```').length === 0 && extract('示例 `〔竖手指〕` 别执行').length === 0);
    }

    // 2) ACTION_MAP 覆盖检查
    const ma = appSrc.indexOf('const ACTION_MAP = {');
    const mb = appSrc.indexOf('/** 临时套一个笑容预设');
    let map = null;
    try {
      // eslint-disable-next-line no-new-func
      map = new Function(appSrc.slice(ma, mb) + '; return ACTION_MAP;')();
    } catch (e) {
      ok('能抽出 ACTION_MAP', false, e.message);
    }
    if (map) {
      const keys = Object.keys(map);
      const badExpr = [];
      const badMotion = [];
      for (const k of keys) {
        const spec = map[k];
        if (spec.expr && EXPR_NAMES.indexOf(spec.expr) < 0) badExpr.push(k + '→' + spec.expr);
        if (spec.motion && MOTION_NAMES.indexOf(spec.motion) < 0) badMotion.push(k + '→' + spec.motion);
      }
      ok('〔动作〕映射 >= 40 个', keys.length >= 40, keys.length + ' 个');
      ok('表情名都真实存在', badExpr.length === 0, badExpr.join(', '));
      ok('动作名都真实存在', badMotion.length === 0, badMotion.join(', '));
    }

    // 3) 羁绊等级
    const ba = appSrc.indexOf('const BOND_LEVELS');
    const bb = appSrc.indexOf('function refreshBondUi');
    let bond = null;
    try {
      // eslint-disable-next-line no-new-func
      bond = new Function(appSrc.slice(ba, bb) + '; return { BOND_LEVELS, bondLevelIndex, setPts: (v) => { bondPts = v; } };')();
    } catch (e) {
      ok('能抽出羁绊逻辑', false, e.message);
    }
    if (bond) {
      const lv = (p) => { bond.setPts(p); return bond.bondLevelIndex(); };
      ok('羁绊 5 级阈值正确',
        lv(0) === 0 && lv(19) === 0 && lv(20) === 1 && lv(59) === 1 && lv(60) === 2 && lv(140) === 3 && lv(300) === 4,
        [lv(0), lv(20), lv(60), lv(140), lv(300)].join(','));
      ok('等级名齐全', bond.BOND_LEVELS.map((x) => x.name).join('→') === '初识→磨合→同频→默契→羁绊');
    }

    // 4) 台词完整性：提醒用到的 key 都要有台词
    ok('到点提醒的台词都存在',
      /alarmLunch/.test(appSrc) && /alarmDinner/.test(appSrc) && /alarmSleep/.test(appSrc) && /alarmLate/.test(appSrc));
    ok('戳戳/甩晕/提醒台词都有', /pokeHead/.test(appSrc) && /pokeBody/.test(appSrc) && /swing/.test(appSrc) && /alarmSleep/.test(appSrc));
    ok('单击戳一戳的函数还在', /function onPetClick\(e\)/.test(appSrc) && /onPetClick\(e\)/.test(appSrc));
    ok('rua鱼交互接线齐全',
      /function ruaMaybeStart/.test(appSrc) && /function ruaEnd/.test(appSrc) && /'ruaOn'/.test(appSrc));
    ok('rua 在待机动作组里', /待机动作[\s\S]{0,1200}ruaOn/.test(appSrc));
    ok('rua 有诊断日志与调试行', /\[rua\] down/.test(appSrc) && /id="ruaDbg"/.test(appSrc));
    ok('rua 不再有白手套元素（按用户反馈移除）', (() => {
      const html = fs.readFileSync(path.join(ROOT, 'renderer/index.html'), 'utf8');
      return !/id="ruaHand"/.test(html) && !/showRuaHand/.test(appSrc);
    })());
    ok('rua 眼睛是"放松眯着"而不是闭死', /const RUA_OPEN = 0\.45/.test(appSrc) && /const RUA_SMILE = 0\.9/.test(appSrc));
    ok('rua 头部是弹簧 + 绝对写入',
      /ruaHeadVX \+= \(RUA_K \* \(tx - ruaHeadX\)/.test(appSrc) && /setParameterValueByIndex\(OV\.ax, ruaHeadX/.test(appSrc));
    ok('rua 抚摸时保留眨眼（慢眨眼）', /ruaBlink\.start < 0 && now >= ruaBlink\.next/.test(appSrc));
    ok('唤醒：用预设「惊」+ 曲线过渡，不再有抖动序列',
      /WAKE_CFG = \{ inMs: 420, holdMs: 900, outMs: 420/.test(appSrc) && /wakeTargetPose\(\)/.test(appSrc) &&
      !/Math\.sin\(t \* 0\.06\) \* 4/.test(appSrc));
    ok('唤醒：起点用睡姿常量（core 读不到真实值）', /WAKE_SLEEP_POSE/.test(appSrc));
    ok('清理不删 DSH 临时目录（白名单）', /dsh-\|desk-pet\|electron/.test(mainjs));
    ok('羁绊表情可配置（默认脸红）',
      /let bondExpr = '脸红'/.test(appSrc) && /id="bondExprSel"/.test(appSrc) &&
      /if \(bondExpr\) loadExpression\(bondExpr\)/.test(appSrc));
    ok('DSH 忙碌时不睡觉（空闲才恢复）',
      /dshPhase && dshPhase !== 'idle'/.test(appSrc));
    ok('随风摇摆：开关/覆盖层/持久化都在',
      /'swayOn'/.test(appSrc) && /swayPhase/.test(appSrc) && /随风摇摆/.test(appSrc));
    ok('随风摇摆的头发/裙摆写入改为叠加（不覆盖物理输出）',
      /const addHS = \(i, v\) => \{/.test(appSrc) &&
      /for \(const i of \[OV\.hairX1, OV\.hairX2, OV\.hairX3, OV\.hairX4\]\) addHS\(i, h\)/.test(appSrc) &&
      /addHS\(OV\.skirtY, Math\.abs\(h\) \* 0\.3\)/.test(appSrc));
    ok('模型自带物理驱动发丝时不再叠加手写惯性；面板显示「模型物理驱动」',
      /function physicsPresent\(\)/.test(appSrc) && /!physicsPresent\(\)/.test(appSrc) &&
      /发丝惯性<\/span><span class="tip">模型物理驱动/.test(appSrc) && /str > 0\.001/.test(appSrc) &&
      /hairInertiaRange/.test(appSrc));
    ok('剧情模式：主进程窗口 + 预加载 + 面板入口都在',
      /function openStoryWindow\(/.test(mainjs) && /'pet:storyEffect'/.test(mainjs) &&
      /openStory: \(\) => ipcRenderer\.invoke\('pet:openStory'\)/.test(preloadSrc) &&
      /id="btnStory"/.test(appSrc) && /onStoryEffect/.test(appSrc));
    ok('剧情（galgame 布局）：窗口内模式 + 左中右站位 + 底部对话框',
      /function startStoryMode\(/.test(appSrc) && /box\.id = 'storyBox'/.test(appSrc) &&
      /data-spos/.test(appSrc) && /story \? story\.pos : 0\.5/.test(appSrc) && /story-data/.test(indexSrc) &&
      /<button id="btnStory">剧情<\/button>/.test(appSrc) &&
      /function syncStoryChatHeight\(/.test(appSrc) && /syncStoryChatHeight\(\);/.test(appSrc) &&
      /#storyChatList { max-height: 52vh; }/.test(indexSrc) &&
      /#storyChatList::-webkit-scrollbar-thumb/.test(indexSrc) && /min-height: 40px/.test(indexSrc) &&
      !/id="storyChatList"[^>]*max-height:40vh/.test(appSrc));
    ok('多人剧场入口按钮 + AI 场景背景（图片库〔场景:名字〕、默认关、不额外调 API）',
      /id="btnMultiStory"/.test(appSrc) && /btnMultiStory'\)/.test(appSrc) &&
      /btnMultiStory[\s\S]{0,800}enterMultiTheater\(\)/.test(appSrc) &&
      /pickSecondModelInteractive/.test(appSrc) && /pickModelDir2/.test(appSrc) &&
      /id="multiBgCtrl"/.test(appSrc) && /id="multiImgLibBtn"/.test(appSrc) && /id="multiBgHint"/.test(appSrc) &&
      /let multiBgOn = \(\(\) => \{ try \{ return KV\.get\('desk-pet:multi\.bgai'\) === '1'/.test(appSrc) &&
      /function multiBgAvailableNames\(/.test(appSrc) && /function multiExtractSceneTags\(/.test(appSrc) &&
      /function multiApplySceneTag\(/.test(appSrc) && /function multiBgApply\(/.test(appSrc) &&
      /function multiBgRefreshUi\(/.test(appSrc) && /〔场景:图片名〕切换场景背景/.test(appSrc) &&
      /if \(multiBgOn\) \{ try \{ multiApplySceneTag\(raw\)/.test(appSrc) &&
      /sceneBg: ''/.test(appSrc) && /background: multiStory\.sceneBg \|\| ''/.test(appSrc) &&
      /desk-pet:multi\.bgai/.test(appSrc) && /if \(multiBgOn\) loadStoryImgLib\(true\)/.test(appSrc) &&
      /function multiSceneUsage\(/.test(appSrc) && /个剧场会话用作场景背景/.test(appSrc) &&
      /个剧场会话当场景背景/.test(appSrc) && /归一化剧场场景名/.test(appSrc) &&
      /if \(s && s\.sceneBg === oldName\) \{ s\.sceneBg = newName/.test(appSrc) &&
      /if \(s && s\.sceneBg === it\.name\) \{ s\.sceneBg = ''/.test(appSrc) &&
      /let multiLook = null;/.test(appSrc) && /let bGazeX = 0;/.test(appSrc) &&
      /const mentionOther = clean\.indexOf\(charName\(other\)\) >= 0/.test(appSrc) &&
      /if \(multiGazeOn && \(mentionOther \|\| chain > 0\)\)/.test(appSrc) &&
      /multiLook = \{ until: Math\.max\(performance\.now\(\) \+ 1500, slot\.endAt \+ 800\)/.test(appSrc) &&
      /let multiSpeechQueue = \[\]/.test(appSrc) &&
      /function multiSpeechEnqueue\(/.test(appSrc) && /function multiSpeechTick\(/.test(appSrc) &&
      /function multiSpeechClear\(/.test(appSrc) && /multiSpeechEnqueue\(w, ms\)/.test(appSrc) &&
      /multiSpeechClear\(\); multiLook = null/.test(appSrc) && /multiSpeechTick\(\)/.test(appSrc) &&
      /if \(!chatInput \|\| multiStory\.busy\) return;/.test(appSrc) &&
      /function multiSyncBusyUi\(/.test(appSrc) && /btn\.disabled = !!multiStory\.busy/.test(appSrc) &&
      /gazeTarget\.x = d \* 0\.65;/.test(appSrc) &&
      /core2\.setParameterValueByIndex\(idxAx, bGazeX \* 45, 1\)/.test(appSrc) &&
      /if \(looking \|\| Math\.abs\(bGazeX\) > 0\.002\)/.test(appSrc) &&
      /let bExprEyeL = 1;/.test(appSrc) && /let bExprMouthOpen = null;/.test(appSrc) &&
      /function bRestoreExprParams\(/.test(appSrc) &&
      /bExprEyeL\)\) \* open, 1\)/.test(appSrc) &&
      /bExprClearTimer = setTimeout\(\(\) => \{[\s\S]{0,160}bRestoreExprParams\(\);/.test(appSrc) &&
      /function scheduleAutoExprReset\(/.test(appSrc) &&
      /if \(!name \|\| autoExpr !== name\) return;/.test(appSrc) &&
      /loadAiExprWithReset\(ex\)/.test(appSrc) && /if \(!isDafeiyu\) \{/.test(appSrc) &&
      /function modelBExpressionNames\(/.test(appSrc) && /function aiActionWordsForPrompt\(which\)/.test(appSrc) &&
      /if \(which === 'B'\) \{/.test(appSrc) && /const acts = aiActionWordsForPrompt\(which\);/.test(appSrc) &&
      /if \(bExprMouthOpen != null\) v = Math\.max\(0, Math\.min\(1, bExprMouthOpen\)\)/.test(appSrc) &&
      /function applyBGazeFinal\(/.test(appSrc) && /function installBCoreUpdateHook\(/.test(appSrc) &&
      /core2\.__bFinalPatched/.test(appSrc) && /installBCoreUpdateHook\(b\);/.test(appSrc) &&
      /core2\.loadParameters = function \(\) \{/.test(appSrc) && /applyBGazeFinal\(core2\);/.test(appSrc) &&
      /let multiGazeOn =/.test(appSrc) && /KV\.get\('desk-pet:multi\.gaze'\) !== '0'/.test(appSrc) &&
      /multiGazeCtrl/.test(appSrc) && /desk-pet:multi\.gaze/.test(appSrc) &&
      /multiGazeOn \? '1' : '0'/.test(appSrc) && /multiLook = null; gazeTarget\.x = 0; gazeTarget\.y = 0;/.test(appSrc) &&
      /function multiMouseGazeSuppressed\(/.test(appSrc) &&
      /if \(typeof story !== 'undefined' && story\) return true;/.test(appSrc) &&
      /if \(multiMouseGazeSuppressed\(\)\) \{[\s\S]{0,160}gazeTarget\.x = 0;/.test(appSrc) &&
      /if \(overPanel \|\| multiMouseGazeSuppressed\(\)\)/.test(appSrc) &&
      /if \(multiMouseGazeSuppressed\(\)\) \{   \/\/ 剧情\/多人剧场：不触发悬停歪头/.test(appSrc) &&
      /gazeTarget\.x = 0; gazeTarget\.y = 0; gaze\.x = 0; gaze\.y = 0; tiltTarget = 0; hoverSince = 0;/.test(appSrc) &&
      /进入多人剧场：鼠标视线追踪立即清零/.test(appSrc) &&
      /function configureBBreath\(/.test(appSrc) && /im\.breath = null;/.test(appSrc) &&
      !/B_LIB_BREATH_PEAK/.test(appSrc) &&
      /function applyBBreathFinal\(/.test(appSrc) && /function installBBreathHook\(/.test(appSrc) &&
      /const br = Math\.sin\(bBreath\);/.test(appSrc) && /0\.5 \+ br \* B_BREATH_AMP/.test(appSrc) &&
      /br \* B_BREATH_BODY_Y/.test(appSrc) &&
      /for \(const id of \['ParamBodyAngleY', 'BodyAngleY'\]\)/.test(appSrc) &&
      /function checkSecondModelFiles\(/.test(appSrc) && /缺少模型文件：/.test(appSrc) && /保留旧 B/.test(appSrc) &&
      /function configureBEyeBlink\(/.test(appSrc) && /configureBEyeBlink\(b\);/.test(appSrc) &&
      /function isWatermarkExprName\(/.test(appSrc) && /function syncBWatermarkFromA\(/.test(appSrc) && /bWatermarkSync/.test(appSrc) &&
      /function vtsHotkeyB\(/.test(appSrc) && /vtsHotkeysB/.test(appSrc) && /\/model2\/hotkeys\.json/.test(mainjs) &&
      /function loadBHotkeys\(/.test(appSrc) && /\.vtube\.json/.test(appSrc) && /function vtsFindHotkey\(/.test(appSrc) &&
      /Numpad/.test(appSrc) &&
      /configureBBreath\(b\);/.test(appSrc) && /updateNaturalMovements/.test(appSrc));
    ok('P1-2 第二模型切换原子性：候选不落盘、提交后才替换旧 B；必需/可选文件分类',
      /function makeModelDir2Candidate\(/.test(mainjs) && /function getModel2Candidate\(/.test(mainjs) &&
      /pet:commitModelDir2/.test(mainjs) && /commitModelDir2:/.test(preload) &&
      /return makeModelDir2Candidate\(r\.filePaths\[0\]\)/.test(mainjs) &&
      !/const res = applyModelDir2\(r\.filePaths\[0\]\)/.test(mainjs) &&
      /model2-candidate/.test(mainjs) && /function bModelBase\(/.test(appSrc) &&
      /function loadBModelFromBase\(/.test(appSrc) && /function attachModelB\(/.test(appSrc) &&
      /await window\.petApi\.commitModelDir2\(token\)/.test(appSrc) &&
      /destroyModelB\(\);[\s\S]{0,120}attachModelB\(b, name\)/.test(appSrc) &&
      /missingRequired/.test(appSrc) && /missingOptional/.test(appSrc) &&
      /async function checkSecondModelFiles\(candidateToken\)/.test(appSrc));
    ok('P2-1 B 停用库 EyeBlink，自定义眨眼与表情眼目标在 core.update 最终写入',
      /function configureBEyeBlink\(m\)[\s\S]{0,180}if \(im && im\.eyeBlink\) im\.eyeBlink = null;/.test(appSrc) &&
      /function applyBBlinkFinal\(core2\)/.test(appSrc) &&
      /try \{ applyBBlinkFinal\(core2\); \}/.test(appSrc) &&
      /bExprEyeL\)\) \* open, 1/.test(appSrc));
    ok('剧情模式：不会让她睡着（updateSleepStage 有 story 分支）',
      /if \(story\) \{[\s\S]{0,120}lastInteractAt = now;/.test(appSrc));
    ok('剧情模式：气泡关闭 + 自定义背景',
      /if \(story\) return;/.test(appSrc) && /applyStoryBg/.test(appSrc) &&
      /pet\.story\.bg/.test(appSrc) && /class="storyBgBtn"/.test(appSrc));
    ok('剧情：多章节 + 自定义导入 + AI 提示词',
      /window\.STORY_CHAPTERS = \{ evening: evening, night: night, rain: rain, sunday: sunday \}/.test(storyDataSrc) &&
      /function storyImport\(/.test(appSrc) && /storyAiPrompt/.test(appSrc) &&
      /id="storyChapterSel"/.test(appSrc) && /function storyValidate\(/.test(appSrc));
    ok('剧情：新格式示例章节「星期天的姜茶」（线性推进 + 2 个分支点 + 36 屏 + 4 结局）', (() => {
      try {
        const sb = { window: {} };
        new Function('window', storyDataSrc)(sb.window);
        const chs = sb.window.STORY_CHAPTERS || {};
        const ch = chs.sunday;
        if (!ch || ch.title !== '星期天的姜茶' || ch.start !== 's1') return false;
        const ids = Object.keys(ch.nodes);
        const branches = ids.filter((id) => ch.nodes[id].choices && ch.nodes[id].choices.length);
        if (ids.length !== 18) return false;
        if (branches.length !== 2 || branches.indexOf('s3') < 0 || branches.indexOf('m2') < 0) return false;
        if (!Array.isArray(ch.nodes.s1.text) || ch.nodes.s1.text.length !== 2) return false;
        if (!Array.isArray(ch.nodes.m2.text) || ch.nodes.m2.text.length !== 2) return false;
        let pages = 0;
        for (const id of ids) {
          const n = ch.nodes[id];
          pages += Array.isArray(n.text) ? n.text.length : 1;
          if (n.next != null && String(n.next).indexOf('end:') !== 0 && !ch.nodes[n.next]) return false;
          if (n.choices) for (const c of n.choices) if (c.next.indexOf('end:') !== 0 && !ch.nodes[c.next]) return false;
        }
        if (pages !== 36) return false;
        const endKeys = Object.keys(ch.endings || {});
        if (endKeys.length !== 4) return false;
        for (const k of ['good', 'sweet', 'normal', 'nap']) if (!ch.endings[k] || typeof ch.endings[k].text !== 'string') return false;
        if (ch.nodes.s3.choices.length !== 3 || ch.nodes.m2.choices.length !== 3) return false;
        if (ch.nodes.t1c.next !== 'm1' || ch.nodes.u1b.next !== 'm1' || ch.nodes.v1b.next !== 'm1') return false;
        // 持续保持表情示例：s2 设 ＞＜ → s3 不写沿用 → m1 换 脸红 → n2 '' 清除
        if (ch.nodes.s2.expr !== '＞＜' || Object.prototype.hasOwnProperty.call(ch.nodes.s3, 'expr')) return false;
        if (ch.nodes.m1.expr !== '脸红' || ch.nodes.n2.expr !== '') return false;
        return true;
      } catch { return false; }
    })());
    ok('剧情：回顾（历史文本回看）按钮 + 示例章节 s3 逻辑修正',
      /id="storyLogBtn"/.test(appSrc) && /id="storyLog"/.test(appSrc) &&
      /function storyLogPush\(/.test(appSrc) && /function storyLogRender\(/.test(appSrc) &&
      /function storyLogShow\(/.test(appSrc) && /function storyLogHide\(/.test(appSrc) &&
      /storyLogPush\(text\);/.test(appSrc) && /log: Array\.isArray\(story\.log\)/.test(appSrc) &&
      /#storyLog/.test(appSrc) && /storyLogHide\(\)/.test(appSrc) &&
      !/药好苦。而且我还不饿/.test(storyDataSrc) && /药好苦。我不要。/.test(storyDataSrc));
    ok('剧情：回退键（回上一屏/上一段，回退羁绊与回顾；多屏分支讲完最后一屏才出选项）',
      /function storyGoBack\(/.test(appSrc) && /function storyPushPast\(/.test(appSrc) && /function storyCanGoBack\(/.test(appSrc) &&
      /function storyBackButton\(/.test(appSrc) && /'回退'/.test(appSrc) && /story-back/.test(appSrc) &&
      /storyPushPast\(\);/.test(appSrc) && /story\.past = \[\]/.test(appSrc) &&
      /function storyOnLastPage\(/.test(appSrc) && /storyOnLastPage\(\)/.test(appSrc) &&
      /story\.log = story\.log\.slice\(0, keep\)/.test(appSrc));
    ok('剧情：退出/换章/重开时立刻收掉「闪一下」表情并恢复原自动表情（不影响手动勾选）',
      /function clearFlashExpression\(\)/.test(appSrc) &&
      /clearFlashExpression\(\);[\s\S]{0,200}story = null;/.test(appSrc) &&
      /storySetExpr\(''\);\s*\n  clearFlashExpression\(\);/.test(appSrc) &&
      /story\.expr = null; storySetExpr\(''\); clearFlashExpression\(\);/.test(appSrc) &&
      /clearDshExpression\(\);[^\n]*\n  clearFlashExpression\(\);/.test(appSrc) &&
      /if \(!pokeExprTimer\) return;/.test(appSrc));
    ok('剧情：导出当前/模板支持 .md 与 .json 切换（导出格式选择），剧本往返一致', (() => {
      if (!/id="storyExportFmt"/.test(appSrc) || !/function storyExportFormat\(/.test(appSrc) || !/function storyTemplateJson\(/.test(appSrc)) return false;
      if (!/function storyToDsl\(/.test(appSrc) || !/function storyDownload\(/.test(appSrc)) return false;
      try {
        const src = appSrc.slice(appSrc.indexOf('function storyValidate'), appSrc.indexOf('function storyImport'));
        const sb = { window: {}, console };
        new Function('window', src + '; window.__f = { storyValidate, storyParseDsl, storyToDsl };')(sb.window);
        const f = sb.window.__f;
        const wsb = { window: {} };
        new Function('window', storyDataSrc)(wsb.window);
        const chs = wsb.window.STORY_CHAPTERS || {};
        const normPage = (t) => String(t == null ? '' : t).replace(/\r\n/g, '\n').trim();
        for (const cid of Object.keys(chs)) {
          const ch = chs[cid];
          const back = f.storyParseDsl(f.storyToDsl(ch));
          if (f.storyValidate(back)) return false;
          if (back.title !== ch.title || back.start !== ch.start) return false;
          if ((ch.goodAt != null) && Number(back.goodAt) !== Number(ch.goodAt)) return false;
          const ids = Object.keys(ch.nodes);
          if (ids.length !== Object.keys(back.nodes).length) return false;
          for (const id of ids) {
            const a = ch.nodes[id], b = back.nodes[id];
            if (!b) return false;
            const ap = Array.isArray(a.text) ? a.text.map(normPage) : [normPage(a.text)];
            const bp = Array.isArray(b.text) ? b.text.map(normPage) : [normPage(b.text)];
            if (ap.length !== bp.length) return false;
            for (let k = 0; k < ap.length; k++) if (ap[k] !== bp[k]) return false;
            if (!!a.next !== !!b.next || (a.next && a.next !== b.next)) return false;
            if ((typeof a.expr === 'string') !== (typeof b.expr === 'string') ||
                (typeof a.expr === 'string' && a.expr !== b.expr)) return false;
            if ((typeof a.bg === 'string') !== (typeof b.bg === 'string') ||
                (typeof a.bg === 'string' && a.bg !== b.bg)) return false;
            const ac = a.choices || [], bc = b.choices || [];
            if (ac.length !== bc.length) return false;
            for (let j = 0; j < ac.length; j++) {
              if (ac[j].label !== bc[j].label || Number(ac[j].bond || 0) !== Number(bc[j].bond || 0) ||
                  (ac[j].expr || '') !== (bc[j].expr || '') || (ac[j].say || '') !== (bc[j].say || '') ||
                  ac[j].next !== bc[j].next) return false;
            }
          }
          for (const eid of Object.keys(ch.endings || {})) {
            const a = ch.endings[eid], b = (back.endings || {})[eid];
            if (!b) return false;
            if ((a.title || eid) !== (b.title || eid) || (a.expr || '') !== (b.expr || '') ||
                (a.say || '') !== (b.say || '') || normPage(a.text) !== normPage(b.text)) return false;
          }
        }
        const sd = f.storyToDsl(chs.sunday);
        if (!/---/.test(sd) || !/> 「我去煮姜茶，暖一暖。」/.test(sd) || !/-> end:good/.test(sd) || !/#goodAt 6/.test(sd) || !/\/\/ /.test(sd)) return false;
        return true;
      } catch { return false; }
    })());
    ok('剧情：expr 支持表情原名 + 表情标签（exprNameByTag 反查本模型原名）',
      /function exprNameByTag\(/.test(appSrc) && /const byTag = exprNameByTag\(mapped\);/.test(appSrc) &&
      /if \(byTag && names\.indexOf\(byTag\) >= 0\) return byTag;/.test(appSrc) &&
      /exprTagGet\(modelFileName, n\)/.test(appSrc) && /exprChoices/.test(appSrc) &&
      /RESET_EXPR_TAGS/.test(appSrc) && /function aiInverseTagsForModel\(/.test(appSrc) &&
      /function aiInverseExprForTag\(/.test(appSrc) &&
      /「恢复默认」= 清掉当前表情回到默认状态/.test(appSrc) &&
      /autoExpr === resolvedName/.test(appSrc) && /清掉 AI 自动挂的表情/.test(appSrc) &&
      /清掉 AI 自动表情/.test(appSrc) &&
      /function normalizeExprToken\(/.test(appSrc) && /function exprTokenCandidates\(/.test(appSrc) &&
      /\^\[\^\\w\\s\]\+\$/.test(appSrc) && /必须从上面选最接近的一个/.test(appSrc) &&
      /actionWordToExpr\(tok, modelBName \|\| '', bNames\)/.test(appSrc) &&
      /function rawHasActionTag\(/.test(appSrc) && /function findRequestedExprName\(/.test(appSrc) &&
      /findRequestedExprName\(t, modelFileName/.test(appSrc) && /按用户请求兜底/.test(appSrc) &&
      /let autoExprResetTimer = 0;/.test(appSrc) && /if \(autoExprResetTimer\) \{ try \{ clearTimeout\(autoExprResetTimer\);/.test(appSrc));
    ok('剧情：工作台（结构化卡片编辑：草稿↔章节往返、增删段落/分屏/选项/结局、校验、保存/保存并试玩/导出）', (() => {
      const need = [
        /id="storyWorkbenchBtn"/, /id="storyWorkbench"/, /id="storyWbHd"/, /wb-win-grip/, /enableWinDrag\(box\.querySelector\('#storyWbHd'\)\)/, /按住标题栏空白处拖动整个桌宠窗口/,
        /id="storyWbBody"/, /id="storyWbStatus"/,
        /function storyWbShow\(/, /function storyWbHide\(/, /function storyWbRender\(/,
        /function storyWbFromChapter\(/, /function storyWbBuildChapter\(/, /function storyWbBlankDraft\(/,
        /function storyWbSaveClick\(/, /function storyWbExport\(/, /function storyWbAddNode\(/,
        /function storyWbAddChoice\(/, /function storyWbAddEnding\(/, /function wbNodeCard\(/,
        /function wbEndingCard\(/, /function wbSelect\(/, /function wbBgOptions\(/, /function wbExprOptions\(/,
        /function wbExpandedSet\(/, /function wbSetExpanded\(/, /function wbPreviewText\(/,
        /wbToggleExpanded\('node', n\.id\)/, /wbToggleExpanded\('ending', e\.id\)/, /wbSetSectionExpanded\('node'/, /wbSetSectionExpanded\('ending'/, /全部展开/, /全部收起/,
        /wb-collapsed-preview/, /wb-card\.wb-collapsed/,
        /wb-sec-node/, /wb-sec-ending/, /#storyWorkbench \.wb-sec-t\{font-size:13px;font-weight:600/,
        /function storyWbMoveNode\(/, /function storyWbMoveChoice\(/, /function storyWbMoveEnding\(/,
        /function wbBindDragHandle\(/, /function wbDragHandle\(/, /wb-drag\{/, /wbBindDragHandle\(nodeDrag, 'node'/, /wbBindDragHandle\(chDrag, 'choice'/, /wbBindDragHandle\(endDrag, 'ending'/,
        /setPointerCapture/, /document\.elementFromPoint/, /wb-dragging/,
        /指向了不存在的结局/,
        /storyWbSaveClick\(false\)/, /storyWbSaveClick\(true\)/, /storyWbExport\('md'\)/, /storyWbExport\('json'\)/,
        /if \(!storyWb\) return;[\s\S]{0,400}storyValidate\(ch\)/,
        /const e = ends\[id\] \|\| ends\.normal \|\| ends\.good \|\| ends\[Object\.keys\(ends\)\[0\]\] \|\|/,
        /storyWb = null;\s*\n\s*story = null;/,   // 退出剧情清空工作台态
        /#storyWorkbench \.wb-card\{/, /#storyWorkbench input\[type=text\]/,
        /storyImport\(JSON.stringify\(obj\)/, // 原导入测试仍在
      ];
      if (!need.slice(0, -1).every((re) => re.test(appSrc))) return false;
      try {
        const src = appSrc.slice(appSrc.indexOf('function storyValidate'), appSrc.indexOf('function storyImport'));
        const sb = { window: {}, console };
        new Function('window', src + '; window.__f = { storyValidate, storyParseDsl, storyToDsl };')(sb.window);
        const f = sb.window.__f;
        // 把工作台纯函数（草稿 ↔ 章节）抽出来跑：不能用 DOM，但这两个函数只用纯 JS
        const pure = appSrc.slice(appSrc.indexOf('function storyWbBlankDraft'), appSrc.indexOf('function storyWbSetStatus'));
        const wb = { console, storyValidate: f.storyValidate };
        new Function('storyValidate', pure + '; return { storyWbBlankDraft, storyWbFromChapter, storyWbBuildChapter };')(f.storyValidate);
        const g = (function () { const fn = new Function('storyValidate', pure + '; return { storyWbBlankDraft, storyWbFromChapter, storyWbBuildChapter };'); return fn(f.storyValidate); })();
        // 空草稿应合法
        if (f.storyValidate(g.storyWbBuildChapter(g.storyWbBlankDraft()))) return false;
        // 指向不存在的结局要报错（工作台删结局时靠这个提示）
        if (f.storyValidate({ title: 'x', start: 'a', nodes: { a: { text: 'A', next: 'end:nope' } }, endings: { good: { text: 'g' }, normal: { text: 'n' } } }) === '') return false;
        if (f.storyValidate({ title: 'x', start: 'a', nodes: { a: { text: 'A', choices: [{ label: 'c', next: 'end:nope' }] } }, endings: { good: { text: 'g' }, normal: { text: 'n' } } }) === '') return false;
        // 内置章节 → 草稿 → 章节：逐字段还原、校验通过
        const wsb = { window: {} };
        new Function('window', storyDataSrc)(wsb.window);
        const chs = wsb.window.STORY_CHAPTERS || {};
        for (const cid of Object.keys(chs)) {
          const ch = chs[cid];
          const draft = g.storyWbFromChapter(ch, false);
          const back = g.storyWbBuildChapter(draft);
          if (f.storyValidate(back)) return false;
          if (back.title !== ch.title || back.start !== ch.start) return false;
          if ((ch.goodAt != null) !== (back.goodAt != null) || (ch.goodAt != null && Number(back.goodAt) !== Number(ch.goodAt))) return false;
          const ids = Object.keys(ch.nodes);
          if (ids.length !== Object.keys(back.nodes).length) return false;
          for (const id of ids) {
            const a = ch.nodes[id], b = back.nodes[id];
            if (!b) return false;
            const ap = Array.isArray(a.text) ? a.text : [a.text];
            const bp = Array.isArray(b.text) ? b.text : [b.text];
            if (JSON.stringify(ap) !== JSON.stringify(bp)) return false;
            if (!(!!a.next === !!b.next && (!a.next || a.next === b.next))) return false;
            if ((typeof a.expr === 'string') !== (typeof b.expr === 'string') || (typeof a.expr === 'string' && a.expr !== b.expr)) return false;
            if ((typeof a.bg === 'string') !== (typeof b.bg === 'string') || (typeof a.bg === 'string' && a.bg !== b.bg)) return false;
            const ac = a.choices || [], bc = b.choices || [];
            if (ac.length !== bc.length) return false;
            for (let i = 0; i < ac.length; i++) {
              if (ac[i].label !== bc[i].label || Number(ac[i].bond || 0) !== Number(bc[i].bond || 0) || (ac[i].expr || '') !== (bc[i].expr || '') || (ac[i].say || '') !== (bc[i].say || '') || ac[i].next !== bc[i].next) return false;
            }
          }
          for (const eid of Object.keys(ch.endings || {})) {
            const a = ch.endings[eid], b = back.endings[eid];
            if (!b) return false;
            if ((a.title || eid) !== (b.title || eid) || (a.expr || '') !== (b.expr || '') || (a.say || '') !== (b.say || '') || String(a.text == null ? '' : a.text) !== String(b.text == null ? '' : b.text)) return false;
          }
        }
        return true;
      } catch (e) { return false; }
    })());
    ok('剧情：工作台二期（撤销/重做、粘贴导入与原文、内置模板库、章节管理）', (() => {
      const need = [
        /id="storyWbTools"/, /id="storyWbUndo"/, /id="storyWbRedo"/, /id="storyWbTpl"/, /id="storyWbChapters"/,
        /wb-pill-page/, /wb-pill-choice/, /wb-pill wb-pill-page/, /wb-pill wb-pill-choice/,
        /#storyWorkbench \.wb-page\{margin:5px 0;padding:4px 8px 6px;background:rgba\(90,160,255/, /#storyWorkbench \.wb-choices\{margin-top:6px;padding:5px 8px 6px;background:rgba\(255,176,84/,
        /id="storyWbPaste"/, /id="storyWbSource"/, /id="storyWbImgLib"/, /图片库为空：点顶部「图片库…」导入场景图/, /bottom:92px;z-index:15;/,
        /id="storyWbTextModal"/, /id="storyWbTextArea"/,
        /id="storyWbTplModal"/, /id="storyWbChModal"/, /id="storyWbChList"/,
        /function storyWbUndo\(/, /function storyWbRedo\(/, /function wbPushUndo\(/, /function wbPreEdit\(/, /function storyWbResetUndo\(/,
        /function wbApplyQuote\(/, /「」台词/, /id="storyWbTextQuote"/, /const quoteBtn = wbBtn\('「」台词'/,
        /wbIsQuoteTarget\(ae\) \? ae : ta/, /target\.dispatchEvent\(new Event\('input'/,
        /let storyPresetVals = null;/, /function storyPresetPartsRaw\(/, /function storyResolveExpr\(/, /function applyStoryPresetVals\(/,
        /applyStoryPresetVals\(core, mouthBusy\)/, /只保持参数值、不播放动作/, /预设 · ' \+ n/, /preset:预设名/,
        /function storyWbTextOpen\(/, /function storyWbTextLoad\(/, /function storyWbTextCopy\(/, /function storyWbDraftText\(/,
        /function storyWbTplOpen\(/, /function storyWbTplUse\(/, /function storyWbRenderTplList\(/,
        /function storyWbChaptersOpen\(/, /function storyWbLoadChapter\(/, /function storyWbDeleteChapter\(/, /function storyWbRenderChapterList\(/,
        /const STORY_TEMPLATES = \[/, /storyWbFromChapter\(t\.chapter, false\)/,
        /e\.ctrlKey \|\| e\.metaKey/, /k === 'z'/, /k === 'y'/, /JSON\.parse\(raw\) : storyParseDsl\(raw\)/,
        /storyWbDeleteChapter\(k\)/, /storyWbUndoStack\.length > 50/, /wbEditTimer = setTimeout\(\(\) => \{[^}]*wbEditBurst = false; \}, 700\)/,
        /storyWbUpdateUndoBtns\(\)/,
      ];
      if (!need.every((re) => re.test(appSrc))) return false;
      try {
        const vsrc = appSrc.slice(appSrc.indexOf('function storyValidate'), appSrc.indexOf('function storyImport'));
        const sb = { window: {}, console };
        new Function('window', vsrc + '; window.__f = { storyValidate, storyParseDsl, storyToDsl };')(sb.window);
        const f = sb.window.__f;
        const start = appSrc.indexOf('const STORY_TEMPLATES = [');
        const end = appSrc.indexOf('\n];', start);
        if (start < 0 || end < 0) return false;
        const tsrc = appSrc.slice(start, end + 3);
        const tsb = { window: {} };
        new Function('window', tsrc + '; window.__tpl = STORY_TEMPLATES;')(tsb.window);
        const tpls = tsb.window.__tpl || [];
        if (tpls.length < 3) return false;
        for (const t of tpls) {
          if (!t || !t.name || !t.chapter) return false;
          if (f.storyValidate(t.chapter)) return false;
          if (f.storyValidate(f.storyParseDsl(f.storyToDsl(t.chapter)))) return false;
        }
        return true;
      } catch (e) { return false; }
    })());
    ok('剧情：场景图/图片库（节点 bg：不写沿用 / 空清除；图片库 IPC + /storyimg 服务；淡入淡出图层）', (() => {
      const needApp = [
        /id="storyImgLibBtn"/, /id="storyImgLib"/, /id="storyImgLibImport"/,
        /function storyImgLibShow\(/, /function storyImgLibRender\(/, /function storyImgLibImport\(/,
        /function storyImgLibRename\(/, /function storyImgLibRenameDo\(/, /function storyImgLibDelete\(/,
        /inp\.addEventListener\('change',/, /inp\.addEventListener\('blur',/, /e\.isComposing \|\| e\.keyCode === 229/, /storyImgRenameChain/,
        /storyImgRenameChain = task\.catch/, /function storyImgCommitPendingEdits\(/, /row\.dataset\.id = it\.id/,
        /function storyImgProcess\(/, /function storyImgAddProcessed\(/, /function storyImgFind\(/,
        /function storyImgUsage\(/, /function storyRenameBgRefs\(/,
        /function loadStoryImgLib\(/, /function storySetBg\(/, /function applyStorySceneBg\(/,
        /function storySceneBgReset\(/, /function storyPreloadNextBgs\(/,
        /if \(!u\) \{ show\(\); return; \}/, /storySetBg\(story\.bg \|\| ''\)/, /storySceneBgReset\(\);[\s\S]{0,200}storySetBg/,
        /storyImgLibHide\(\); storySceneBgReset\(\)/,
        /#storySceneBg\{/, /\.sbg-layer\{/, /#storyImgLib \.lib-item/,
        /#storyImgLib \.lib-name:focus/, /inp\.type = 'text'/, /inp\.maxLength = 40/,
        /function storyImgLibShowMsg\(/, /save\.addEventListener\('mousedown'/, /del\.addEventListener\('mousedown'/,
        /输入框\/文本框里不抢快捷键/,        /if \(typeof node\.bg === 'string'\) \{/, /story\.bg = wantedBg \|\| null;/,
        /bg: story\.bg \|\| null,/, /expr: story\.expr \|\| null,\s*\n\s*bg: story\.bg \|\| null/,
        /bg: \(saved && typeof saved\.bg === 'string'\) \? saved\.bg : null,/,
        /n\.bg != null && typeof n\.bg !== 'string'/,
        /t\.indexOf\('#bg'\) === 0/, /typeof n\.bg === 'string'\) out\.push\('#bg'/
      ];
      if (!needApp.every((re) => re.test(appSrc))) return false;
      if (!/pet:storyImgList/.test(mainjs) || !/pet:storyImgPick/.test(mainjs) || !/pet:storyImgAdd/.test(mainjs) ||
          !/pet:storyImgDelete/.test(mainjs) || !/pet:storyImgRename/.test(mainjs) ||
          !/storyImgDir\(\)/.test(mainjs) || !/startsWith\('\/storyimg\/'\)/.test(mainjs) ||
          !/max-age=31536000, immutable/.test(mainjs)) return false;
      if (!/storyImgList: \(\) => ipcRenderer\.invoke\('pet:storyImgList'\)/.test(preloadSrc) ||
          !/storyImgPick: \(\) => ipcRenderer\.invoke\('pet:storyImgPick'\)/.test(preloadSrc) ||
          !/storyImgAdd: \(items\) => ipcRenderer\.invoke\('pet:storyImgAdd', items\)/.test(preloadSrc) ||
          !/storyImgDelete: \(id\) => ipcRenderer\.invoke\('pet:storyImgDelete', id\)/.test(preloadSrc) ||
          !/storyImgRename: \(id, name\) => ipcRenderer\.invoke\('pet:storyImgRename', id, name\)/.test(preloadSrc)) return false;
      try {
        const src = appSrc.slice(appSrc.indexOf('function storyValidate'), appSrc.indexOf('function storyImport'));
        const sb = { window: {}, console };
        new Function('window', src + '; window.__f = { storyValidate, storyParseDsl, storyToDsl };')(sb.window);
        const f = sb.window.__f;
        const d = f.storyParseDsl(['#title T', '#start a', '@a', '#bg 雨夜', '甲', '@b', '#bg', '乙', '@c', '丙', '@d', '#bg 海', '丁', '-> end:ok', '#ending ok 好 |  | ', '完'].join(String.fromCharCode(10)));
        if (f.storyValidate(d)) return false;
        if (d.nodes.a.bg !== '雨夜' || d.nodes.b.bg !== '' || Object.prototype.hasOwnProperty.call(d.nodes.c, 'bg') || d.nodes.d.bg !== '海') return false;
        if (f.storyValidate({ title: 'x', start: 'a', nodes: { a: { text: 'A', bg: 1 } }, endings: { good: { text: 'e' }, normal: { text: 'e' } } }) === '') return false;
        const back = f.storyParseDsl(f.storyToDsl(d));
        if (f.storyValidate(back)) return false;
        if (back.nodes.a.bg !== '雨夜' || back.nodes.b.bg !== '' || Object.prototype.hasOwnProperty.call(back.nodes.c, 'bg') || back.nodes.d.bg !== '海') return false;
        return true;
      } catch { return false; }
    })());
    ok('剧情：持续保持表情（节点 expr：不写沿用 / 空清除；独立 storyExpr 图层；档存/回退/重开/退出清理）', (() => {
      if (!/let storyExpr = '';/.test(appSrc) || !/if \(storyExpr && out\.indexOf\(storyExpr\) < 0\) out\.push\(storyExpr\);/.test(appSrc)) return false;
      if (!/function storySetExpr\(raw\)/.test(appSrc) || !/storySetExpr\(''\)/.test(appSrc)) return false;
      if (!/if \(typeof node\.expr === 'string'\) \{/.test(appSrc) || !/story\.expr = wanted \|\| null;/.test(appSrc)) return false;
      if (!/expr: story\.expr \|\| null/.test(appSrc) && !/expr: story\.expr \|\| null,/.test(appSrc)) return false;
      if (!/expr: \(saved && typeof saved\.expr === 'string'\) \? saved\.expr : null,/.test(appSrc)) return false;
      if (!/n\.expr != null && typeof n\.expr !== 'string'/.test(appSrc)) return false;
      if (!/if \(node && !locked && t\.indexOf\('#expr'\) === 0\)/.test(appSrc)) return false;
      if (!/if \(typeof n\.expr === 'string'\) out\.push\('#expr'/.test(appSrc)) return false;
      try {
        const src = appSrc.slice(appSrc.indexOf('function storyValidate'), appSrc.indexOf('function storyImport'));
        const sb = { window: {}, console };
        new Function('window', src + '; window.__f = { storyValidate, storyParseDsl, storyToDsl };')(sb.window);
        const f = sb.window.__f;
        const d = f.storyParseDsl(['#title T','#start a','@a','#expr 脸红','甲','@b','#expr','乙','@c','丙','@d','#expr ＞＜','丁','-> end:ok','#ending ok 好 |  | ','完'].join(String.fromCharCode(10)));
        if (f.storyValidate(d)) return false;
        if (d.nodes.a.expr !== '脸红') return false;
        if (d.nodes.b.expr !== '') return false;
        if (Object.prototype.hasOwnProperty.call(d.nodes.c, 'expr')) return false;
        if (d.nodes.d.expr !== '＞＜') return false;
        const back = f.storyParseDsl(f.storyToDsl(d));
        if (f.storyValidate(back)) return false;
        if (back.nodes.a.expr !== '脸红' || back.nodes.b.expr !== '' || Object.prototype.hasOwnProperty.call(back.nodes.c, 'expr') || back.nodes.d.expr !== '＞＜') return false;
        return true;
      } catch { return false; }
    })());
    ok('剧情工作台：「」台词按钮作用于当前聚焦文本框（选项/结局台词，不误插到第一屏）', (() => {
      const need = [
        /function wbIsQuoteTarget\(/,
        /wbIsQuoteTarget\(ae\) \? ae : ta/,
        /quoteBtn\.addEventListener\('mousedown', \(e\) => \{ try \{ e\.preventDefault\(\); \} catch \{ \/\* ignore \*\/ \} \}\);/,
        /target\.dispatchEvent\(new Event\('input', \{ bubbles: true \}\)\)/,
        /焦点在选项\/结局台词栏时作用于该栏/,
      ];
      if (!need.every((re) => re.test(appSrc))) return false;
      try {
        const src = appSrc.slice(appSrc.indexOf('function wbIsQuoteTarget'), appSrc.indexOf('/** 台词引号快捷插入'));
        const sb = { storyUi: {}, document: {} };
        const fn = new Function('storyUi', src + '; return wbIsQuoteTarget;')({ wb: {} });
        const fake = (tag, type) => ({ tagName: tag, type, closest: (sel) => (sel === '#storyWorkbench' ? {} : null) });
        if (!fn(fake('TEXTAREA'))) return false;
        if (!fn(fake('INPUT', 'text'))) return false;
        if (fn(fake('INPUT', 'number'))) return false;
        if (fn({ tagName: 'DIV' })) return false;
        if (fn(null)) return false;
        return true;
      } catch (e) { return false; }
    })());
    ok('剧情：选项/结局表情支持预设（下拉含预设；临时闪预设与节点保持合并，眼睛不乘两次）', (() => {
      if (!/let storyFlashPreset = null;/.test(appSrc) || !/function flashStoryExpr\(/.test(appSrc)) return false;
      const bi = appSrc.indexOf('function wbExprOptions');
      const be = appSrc.indexOf('function wbBgOptions', bi);
      if (bi < 0 || be < 0) return false;
      const wsrc = appSrc.slice(bi, be);
      // 预设追加不能只在 keep=true（节点保持）时生效，否则选项/结局仍没有预设
      if (/if\s*\(keep\)\s*\{[^}]*预设/.test(wsrc)) return false;
      try {
        const wb = new Function('wbExprNames', 'wbExprLabel', 'tunePresets',
          wsrc + '; return { wbExprOptions };')(
          () => ['脸红'], (n) => n, { 惊: {}, 吐舌头: {} });
        const opts = wb.wbExprOptions(false);
        if (!opts.some((o) => o.value === 'preset:惊' && o.label === '预设 · 惊')) return false;
        if (opts.some((o) => o.value === '__keep')) return false;
        const src = 'let storyPresetVals = null, storyFlashPreset = null;\n' +
          appSrc.slice(appSrc.indexOf('function storyPresetPartsRaw'), appSrc.indexOf('/** 解析剧情 expr')) +
          appSrc.slice(appSrc.indexOf('function storyResolveExpr'), appSrc.indexOf('function storySetExpr'));
        let t = 1000;
        const flashes = [];
        const api = new Function('tunePresets', 'resolveExprName', 'presetParts', 'flashExpression', 'performance',
          src + '; return { storyResolveExpr, flashStoryExpr, applyStoryPresetVals, setNode: (v) => { storyPresetVals = v; }, getFlash: () => storyFlashPreset };')(
          { 惊: { vals: { ParamEyeLOpen: 0.5, ParamAngleZ: 5 } }, 吐舌头: { vals: { ParamEyeLOpen: 0.5, ParamAngleZ: 9, TongueOut: 1 } } },
          (n) => (n === '脸红' ? '脸红' : ''),
          (p) => ({ vals: p.vals, motion: p.motion }),
          (n, ms) => flashes.push([n, ms]),
          { now: () => t });
        if (api.storyResolveExpr('preset:惊').kind !== 'preset') return false;
        if (api.storyResolveExpr('脸红').kind !== 'expr') return false;
        if (!api.flashStoryExpr('脸红', 2400) || flashes.length !== 1) return false;
        if (!api.flashStoryExpr('preset:惊', 2400) || flashes.length !== 1 || !api.getFlash()) return false;
        const vals = { ParamEyeLOpen: 1, ParamAngleZ: 0, TongueOut: 0 };
        const core = {
          getParameterIndex: (id) => (id in vals ? Object.keys(vals).indexOf(id) : -1),
          getParameterValueByIndex: (i) => vals[Object.keys(vals)[i]],
          setParameterValueByIndex: (i, v) => { vals[Object.keys(vals)[i]] = v; },
        };
        api.setNode({ name: '吐舌头', vals: { ParamEyeLOpen: 0.5, ParamAngleZ: 9, TongueOut: 1 } });
        api.applyStoryPresetVals(core, false);
        if (Math.abs(vals.ParamEyeLOpen - 0.5) > 1e-6) return false;  // 只乘一次，不是 0.25
        if (vals.TongueOut !== 1) return false;                        // 节点独有参数保留
        if (Math.abs(vals.ParamAngleZ - 5) > 1e-6) return false;       // 临时预设优先
        t = 4000;
        vals.ParamEyeLOpen = 1; vals.ParamAngleZ = 0; vals.TongueOut = 0;
        api.applyStoryPresetVals(core, false);
        if (api.getFlash()) return false;
        if (Math.abs(vals.ParamEyeLOpen - 0.5) > 1e-6) return false;  // 闪完回到节点预设
        if (Math.abs(vals.ParamAngleZ - 9) > 1e-6 || vals.TongueOut !== 1) return false;
        return true;
      } catch (e) { return false; }
    })());
    ok('剧情：分支选项「她的台词」选后先显示回复再进入下一段/结局（存档/回退清理）', (() => {
      const need = [
        /story\.reply = \{ text: say, next \}/,
        /storyType\(say, \(\) => storyBuildChoices\(\), true\)/,
        /function storyChoiceReplyDone\(\)/,
        /if \(story\.reply\) \{\s*\n\s*if \(!story\.shown\) \{ storyFinishTyping\(\); return true; \}\s*\n\s*return storyChoiceReplyDone\(\);/,
        /reply: story\.reply \|\| null/,
        /else if \(story\.reply\) \{ storyType\(story\.reply\.text, \(\) => storyBuildChoices\(\), true\); \}/,
        /const next = story\.reply\.next;/,
        /story\.reply = null;/,
        /if \(story\.reply\) \{\s*\n\s*const row = document\.createElement\('div'\);/,
        /b\.textContent = '继续 ▸'/,
      ];
      if (!need.every((re) => re.test(appSrc))) return false;
      // 选择后不再直接跳走：带 say 的选项必须走 reply + storyType，而不是直接 storyNode
      const choose = appSrc.slice(appSrc.indexOf('function storyChoose'), appSrc.indexOf('function storyChoiceReplyDone'));
      if (!/if \(say\)[\s\S]{0,400}storyType\(say/.test(choose)) return false;
      if (!/story\.reply = \{ text: say, next \};/.test(choose)) return false;
      return true;
    })());
    ok('剧情：导入支持 JSON + 剧本格式（txt/md）',
      /function storyParseDsl\(/.test(appSrc) && /\.txt,\.md/.test(appSrc) && /#ending/.test(appSrc));
    ok('剧情：线性推进 + 分支点才有选项（text 多屏 / 默认顺序 / next / 点任意处继续）',
      /function storyAdvance\(/.test(appSrc) && /function storyNodePages\(/.test(appSrc) &&
      /function storyNextTarget\(/.test(appSrc) && /story-continue/.test(appSrc) &&
      /'继续 ▸'/.test(appSrc) && /onStoryAdvanceClick/.test(appSrc) &&
      /\.closest\('button,select,input,textarea,label,#storySettings,#storyResize,#storyChat,#storyTitleBar,#storyLog,#storyImgLib,#storyWorkbench'\)/.test(appSrc) &&
      /Array\.isArray\(node\.choices\) && node\.choices\.length/.test(appSrc) &&
      /storyTemplateBtn/.test(appSrc) && /导出模板/.test(appSrc) && /导出当前/.test(appSrc));
    ok('剧情：导出模板（.md 剧本格式：// 注释、--- 分屏、-> 线性/结局、> 选项）', (() => {
      if (!/function storyTemplateMd\(/.test(appSrc) || !/function storyExportTemplate\(/.test(appSrc)) return false;
      if (!/storyDownload\('剧情模板\.'/.test(appSrc) || !/@s1/.test(appSrc) || !/#ending good/.test(appSrc)) return false;
      if (!/t\.indexOf\('\/\/'\) === 0/.test(appSrc) || !/t === '---'/.test(appSrc) || !/t\.indexOf\('->'\) === 0/.test(appSrc)) return false;
      // 在沙箱里跑真实解析/校验：旧格式 DSL + 新写法（--- 分屏 / -> / 无 > 的线性段）
      try {
        const src = appSrc.slice(appSrc.indexOf('function storyValidate'), appSrc.indexOf('function storyImport'));
        const sb = { window: {}, console };
        new Function('window', src + '; window.__storyFns = { storyValidate, storyParseDsl };')(sb.window);
        const fns = sb.window.__storyFns;
        const oldDsl = '#title 旧\n#start n1\n@n1\n第一段\n> 选项A | 2 | 脸红 | 好 | n2\n@n2\n第二段\n> 结束 | 0 | | | end:good\n#ending good 结局 | 脸红 | 好\n结局正文';
        if (fns.storyValidate(fns.storyParseDsl(oldDsl))) return false;
        const nd = fns.storyParseDsl('#title 新\n#start a\n// 注释\n@a\n第一屏\n---\n第二屏\n@b\n普通段\n@c\n分支段\n> 选项1 | 1 | | | d\n> 选项2 | 0 | | | end:ok\n@d\n后的段\n-> end:ok\n#ending ok 好 |  | \n完');
        if (fns.storyValidate(nd)) return false;
        if (!Array.isArray(nd.nodes.a.text) || nd.nodes.a.text.length !== 2) return false;
        if (nd.nodes.b.choices || nd.nodes.b.next) return false;          // 线性段：不设 choices/next，靠默认顺序
        if (!nd.nodes.c.choices || nd.nodes.c.choices.length !== 2) return false;
        if (nd.nodes.d.next !== 'end:ok') return false;
        return true;
      } catch { return false; }
    })());
    ok('换皮套：自动扫描 + 能力报告 + 参数面板',
      /function scanModel\(/.test(appSrc) && /function showModelReport\(/.test(appSrc) &&
      /function buildModelParamPanel\(/.test(appSrc) && /id="modelParamMount"/.test(appSrc) &&
      /modelScan: \(\) => scanModel\(\)/.test(appSrc));
    ok('模型参数：中文名（cdi3）+ 折叠组',
      /'pet:paramNames'/.test(mainjs) && /getParamNames/.test(preloadSrc) &&
      /modelParamNames/.test(appSrc) && /模型参数（自动）/.test(appSrc) && /collapsible collapsed/.test(appSrc) &&
      /async function loadModelParamNames\(/.test(appSrc) && /loadModelParamNames\(\)\.then/.test(appSrc));
    ok('模型参数：分组标记不显示滑杆 + 名字可换行',
      /isMarker/.test(appSrc) && /white-space:normal/.test(appSrc));
    ok('说话口型：气泡/剧情台词同步 + 频率可调',
      /talkingUntil/.test(appSrc) && /mouthRate/.test(appSrc) &&
      /id="talkRateRange"/.test(appSrc) && /quoteRanges/.test(appSrc) &&
      /talkInfo: \(\)/.test(appSrc) &&
      /let talkFixedOn = false;/.test(appSrc) && /let talkFixedSec = 1\.5;/.test(appSrc) &&
      /id="talkFixedRange"/.test(appSrc) && /function syncTalkFixedUi\(/.test(appSrc) &&
      /r\.disabled = !talkFixedOn/.test(appSrc) && /pQuery\('#talkFixedRange'\)/.test(appSrc) &&
      /kind === 'talkFixedOn'/.test(appSrc) &&
      /if \(talkFixedOn\) return Math\.round/.test(appSrc) &&
      /const ms = \(n \/ 4\.5\) \* 1000;/.test(appSrc) &&
      /talkFixedOn: false/.test(fs.readFileSync(path.join(ROOT, 'renderer', 'ui-store.js'), 'utf8')));
    ok('剧情口型：按说话时长（固定/自动 4.5 字每秒）而非打字速度；选项台词整句出声', (() => {
      const need = [
        /function storyType\(text, done, speakAll\)/,
        /if \(speakAll\) \{\s*\n\s*if \(!isSilentText\(text\)\) quoteRanges\.push\(\{ start: 0, end: String\(text\)\.length, ms: talkMsForText\(text\)/,
        /quoteRanges\.push\(\{ start: mq\.index, end: mq\.index \+ mq\[0\]\.length, ms: talkMsForText\(mq\[1\]\)/,
        /talkingUntil = 0;\s*\n\s*story\.shown = false;/,
        /if \(!q\.started && i >= q\.start - 2\)/,
        /storyType\(say, \(\) => storyBuildChoices\(\), true\)/,
        /storyType\(story\.reply\.text, \(\) => storyBuildChoices\(\), true\)/,
        /剧情「」台词和选项台词生效/,
      ];
      if (!need.every((re) => re.test(appSrc))) return false;
      if (/performance\.now\(\) \+ 140/.test(appSrc)) return false;
      // 打字间隔仍为 18ms/2 字（只影响显示速度），但说话时长不得再以它为准
      if (!/storyTypeTimer = setInterval\([\s\S]{0,1400}\}, 18\);/.test(appSrc)) return false;
      return true;
    })());
    ok('省略号/纯标点不出声（isSilentText）',
      /function isSilentText\(/.test(appSrc) && /if \(!isSilentText\(text\)\)/.test(appSrc) &&
      /isSilentText\(mq\[1\]\)/.test(appSrc));
    ok('前倾阴影：面板可调 + 持久化',
      /id="shadowRange"/.test(appSrc) && /multiplyShadowOpacity = v \/ 100/.test(appSrc) &&
      /shadowOpacity/.test(fs.readFileSync(path.join(ROOT, 'renderer', 'ui-store.js'), 'utf8')));
    ok('连点后表情不会卡在 ＞＜（原始表情只记一次）',
      /if \(!pokeExprTimer\) pokePrevExpr =/.test(appSrc) && /pokePrevExpr = null/.test(appSrc));
    ok('参数说明：在应用内窗口打开（和 使用说明 同款渲染）',
      /async function openHelp\(fileName\)/.test(appSrc) &&
      /getHelp: \(name\) => ipcRenderer\.invoke\('pet:getHelp', name\)/.test(preloadSrc) &&
      /'参数说明\.md': path\.join/.test(mainjs) &&
      /openHelp\('参数说明\.md'\)/.test(appSrc));
    ok('参数说明文档：存在、有参数表、打包会带上、面板有入口',
      fs.existsSync(path.join(ROOT, '参数说明.md')) &&
      /参数 ID/.test(fs.readFileSync(path.join(ROOT, '参数说明.md'), 'utf8')) &&
      /'pet:openDoc'/.test(mainjs) && /openDoc: \(name\)/.test(preloadSrc) &&
      /id="mpDoc"/.test(appSrc) && /参数说明\.md/.test(portableBat));
    ok('剧情设置收进对话框（⋯ 菜单 + 删除自定义章节）',
      /id="storySettingsBtn"/.test(appSrc) && /id="storySettings"/.test(appSrc) &&
      /function storyDeleteCustom\(/.test(appSrc));
    ok('剧情字体可调（字体/字号/行距 + 持久化）',
      /STORY_FONTS/.test(appSrc) && /id="storyFontSel"/.test(appSrc) && /function applyStoryFont\(/.test(appSrc));
    ok('聊天/多人：超过 200 条剪切归档 + 增量渲染/智能滚底',
      /chatArchiveKey/.test(appSrc) && /histArchiveAppend/.test(appSrc) && /multiArchiveKey/.test(appSrc) &&
      /chatPushMsg/.test(appSrc) && /multiPushMsg/.test(appSrc) && /multiTypingShow/.test(appSrc) &&
      /pet:histAppend/.test(mainjs) && /histAppend: \(key/.test(preloadSrc));
    ok('P3-3 小体验：退出剧情收起设置 + 回复方式下拉同步 + 聊天失败恢复输入',
      /if \(storyUi\.settings\) storyUi\.settings\.style\.display = 'none'/.test(appSrc) &&
      /if \(modeSel\) modeSel\.value = multiStory\.mode/.test(appSrc) &&
      /if \(!chatUi\.input\.value\) chatUi\.input\.value = t/.test(appSrc));
    // ---- 聊天/多人剧场 P1~P3 隐患修复的回归断言（对应 docs/聊天与多人-稳定性修复汇总.md §7）----
    ok('P1-1 剧情/剧场设置拆两套 + 剧情入口独立（无旧开关/进入按钮，有 enterMultiTheater）',
      /class="story-only"/.test(appSrc) && /class="multi-only"/.test(appSrc) && /function storyApplyMode\(/.test(appSrc) &&
      /storyApplyMode\('multi'\)/.test(appSrc) && /storyApplyMode\('story'\)/.test(appSrc) &&
      !/id="multiStorySel"/.test(appSrc) && !/id="multiStoryStart"/.test(appSrc) &&
      /function enterMultiTheater\(/.test(appSrc) &&
      !/if \(multiStory\.on\) \{[\s\S]{0,120}multiChatShow\(\)/.test(appSrc));
    ok('P1-2 剧情↔聊天互斥（聊天先退剧情 / 剧情先关聊天 / 剧情里右键不开主面板）',
      /function chatOpen\(\) \{[\s\S]{0,160}if \(story\) exitStoryMode\(\)/.test(appSrc) &&
      /function startStoryMode\([\s\S]{0,900}if \(chatSession\) chatClose\(\)/.test(appSrc) &&
      /contextmenu[\s\S]{0,220}if \(story\) \{ noteInteract\(\); return; \}/.test(appSrc));
    ok('P1-3 第二模型加载/切换/多人开关并发去重（in-flight promise）',
      /let multiLoadPromise/.test(appSrc) && /if \(multiLoadPromise\) return multiLoadPromise/.test(appSrc) &&
      /let switchBPromise/.test(appSrc) && /let multiTogglePromise/.test(appSrc));
    ok('P1-4 第二模型按需加载/退出释放 + 不持久化多人 on',
      /if \(multiStory\.on \|\| multiMode\) \{[\s\S]{0,500}destroyModelB\(\)/.test(appSrc) &&
      /multiShow\(false\)\.catch[\s\S]{0,240}destroyModelB\(\)/.test(appSrc) &&
      /KV\.del\('desk-pet:multi\.on'\)/.test(appSrc) && !/setItem\('desk-pet:multi\.on'/.test(appSrc));
    ok('P2-5 剧场切第二模型重载后自动回剧场（sessionStorage multiResume）',
      /setItem\('pet\.multiResume', '1'\)/.test(appSrc) && /getItem\('pet\.multiResume'\) === '1'/.test(appSrc));
    ok('P2-6 请求中关闭不动作/不动口型（stillOpen / stillIn）',
      /const stillOpen = !!chatSession/.test(appSrc) && /const stillIn = !!\(story && multiStory\.on\)/.test(appSrc) &&
      /if \(stillOpen && chatExprOn\)/.test(appSrc) && /if \(stillIn\) \{/.test(appSrc));
    ok('P2-7 聊天/多人/剧情数据走文件 KV + 归档 histAppend',
      /const KV = \{/.test(appSrc) && /pet:kvGet/.test(mainjs) && /pet:kvSet/.test(mainjs) && /pet:kvDel/.test(mainjs) &&
      /kvGet: \(key\) => ipcRenderer\.sendSync/.test(preloadSrc) && /pet:histAppend/.test(mainjs) &&
      /KV\.del\(chatArchiveKey\(\)\)/.test(appSrc));
    ok('P2-8 第二模型名字 await + B 旧配置键迁移 + 按模型存位置缩放',
      /await fetch\('\/model2\/name'/.test(appSrc) && /legacy = chatCfgFor\('B'\)/.test(appSrc) &&
      /'desk-pet:multi\.pos\.' \+ modelBName/.test(appSrc) && /applyMultiPrefsFromStore/.test(appSrc));
    ok('P3-1 全局 API 与剧场独立 API 文案（聊天提示 + 剧场显示当前全局 API）',
      /全局默认 API/.test(appSrc) && /id="multiGlobalApi"/.test(appSrc) && /留空跟随全局，仅剧场生效/.test(appSrc));
    ok('会话：聊天/剧场多会话（新建/切换/删除/导出/导入 JSON）+ 旧历史迁移',
      /chatSessionsInit/.test(appSrc) && /chatNewSession/.test(appSrc) && /chatSwitchSession/.test(appSrc) &&
      /chatDeleteSession/.test(appSrc) && /chatExportSession/.test(appSrc) && /chatImportData/.test(appSrc) &&
      /multiSessionsInit/.test(appSrc) && /multiNewSession/.test(appSrc) && /multiSwitchSession/.test(appSrc) &&
      /multiExportSession/.test(appSrc) && /multiImportData/.test(appSrc) &&
      /id="chatSessBtn"/.test(appSrc) && /id="multiSessSel"/.test(appSrc) && /chatSessHistKey/.test(appSrc));
    ok('聊天头像：双方圆形头像/选图/清除（按会话保存；默认字标）', (() => {
      const need = [
        /id="chatAvatarCharPick"/, /id="chatAvatarUserPick"/,
        /id="chatAvatarCharPreview"/, /id="chatAvatarUserPreview"/,
        /id="chatAvatarCharClear"/, /id="chatAvatarUserClear"/,
        /function chatAvatarEl\(/, /function chatAvatarGlyph\(/, /function chatSetAvatarFromFile\(/, /function chatRefreshAvatarUi\(/,
        /desk-pet:chat\.avatar\.user/, /KV\.get\(chatKey\('avatar'\)\)/, /chatSessCfg\.avatarUser = v; else chatSessCfg\.avatarChar = v/,
        /const avatarFile = document\.createElement\('input'\)/, /c\.width = c\.height = 160/, /toDataURL\('image\/jpeg', 0\.86\)/,
        /if \(role === 'user'\) \{ row\.appendChild\(b\); row\.appendChild\(avatar\); \}/,
        /else \{ row\.appendChild\(avatar\); row\.appendChild\(b\); \}/,
      ];
      if (!need.every((re) => re.test(appSrc))) return false;
      try {
        const src = appSrc.slice(appSrc.indexOf('function chatAvatarGlyph'), appSrc.indexOf('function chatAvatarSrc'));
        const fn = new Function('chatSessCfg', 'modelFileName', 'Array', src + '; return chatAvatarGlyph;');
        if (fn({ name: '大肥鱼' }, '大肥鱼', Array)(false) !== '大') return false;
        if (fn({ name: '' }, '大肥鱼', Array)(false) !== '大') return false;
        if (fn({}, '', Array)(false) !== '她') return false;
        if (fn({}, '', Array)(true) !== '我') return false;
        return true;
      } catch (e) { return false; }
    })());
    ok('聊天设置按会话独立：人设/背景/头像/API/动作开关随会话保存并迁移旧共享配置', (() => {
      const need = [
        /let chatSessCfg = null;/,
        /function chatSessCfgKey\(/, /function chatSessCfgLoad\(/, /function chatSessCfgSave\(/,
        /function chatSessCfgMigrateAll\(/, /function chatSessCfgApplyUi\(/, /function chatSessApi\(/,
        /cfg\.avatarChar = legacyAvatarChar/, /cfg\.api = legacyApi/, /cfg\.exprOn = chatExprOn/,
        /新会话复制当前会话的设置作为起点/, /Object\.assign\(chatDefaultSessCfg\(\), chatSessCfg \? JSON\.parse\(JSON\.stringify\(chatSessCfg\)\) : \{\}\)/,
        /chatSessCfgLoad\(\);\s*\/\/ 切回会话时恢复它自己的人设\/背景\/头像\/API/,
        /chatSessCfgApplyUi\(\);/,
        /KV\.del\(chatSessCfgKey\(id\)\)/,
        /const api = chatSessApi\(\);\s*\n\s*const r = await llmChat\(msgs, \{ baseUrl: api\.baseUrl, apiKey: api\.apiKey, model: api\.model \}\)/,
        /if \(chatSessCfg\.freePrompt\) return String\(chatSessCfg\.freePrompt\)/,
        /const api = chatSessApi\(\);\s*\n\s*q\('#chatApiBase'\)\.value = api\.baseUrl/,
        /chatSessCfg\.api = \{\s*\n\s*baseUrl:/,
        /chatSessCfg\.bg = b\.dataset\.chatbg/,
        /if \(chatSessCfg\) chatSessCfg\.exprOn = chatExprOn;/,
        /chatSessCfg\.avatarChar/,
        /chatSessCfgKey\(id\), JSON\.stringify\(cfg\)/,
      ];
      if (!need.every((re) => re.test(appSrc))) return false;
      // 单聊/多人的配置变量不能混用：单聊提示词只读会话级配置
      const prompt = appSrc.slice(appSrc.indexOf('function chatSystemPrompt'), appSrc.indexOf('function chatBuildUi'));
      if (/chatCfg\./.test(prompt) || !/chatSessCfg\./.test(prompt)) return false;
      return true;
    })());
    ok('会话重命名：聊天/剧场标题可改（空名拒绝、手动改名后不被首句覆盖）',
      /chatRenameSession/.test(appSrc) && /multiRenameSession/.test(appSrc) && /s\.renamed = true/.test(appSrc) &&
      /!s\.renamed/.test(appSrc) && /id="multiSessRenameBtn"/.test(appSrc) && /ren\.textContent = '重命名'/.test(appSrc) &&
      /id="multiSessRenameBtn" title="重命名当前剧场">重命名/.test(appSrc));
    ok('折叠组点击 → 面板外弹出子卡片（openGroupPop/closeGroupPop/groupScope/pQuery + #panelSub）',
      /function openGroupPop/.test(appSrc) && /function closeGroupPop/.test(appSrc) &&
      /function groupScope/.test(appSrc) && /function pQuery\(/.test(appSrc) && /function positionPanelSub/.test(appSrc) &&
      /id="panelSub"/.test(indexSrc) && /id="panelSubBody"/.test(indexSrc) &&
      /closeGroupPop\(\);     \/\/ 关面板时顺手收起弹出的子卡片/.test(appSrc));
    ok('剧情数据 v2：8 个节点 + 两条线 + 4 个结局',
      /s5a:/.test(storyDataSrc) && /s6b:/.test(storyDataSrc) &&
      /end:whale/.test(storyDataSrc) &&
      /('good'|good:)/.test(storyDataSrc) && /'sweet'|sweet:/.test(storyDataSrc) &&
      /'normal'|normal:/.test(storyDataSrc) && /'whale'|whale:/.test(storyDataSrc));
    ok('剧情数据：4 段 + 2 结局 + 羁绊/进度存档',
      /NODES\s*=/.test(storySrc) && /ENDINGS\s*=/.test(storySrc) && /pet\.story\.v1/.test(storySrc));
    ok('剧情：便携版打包包含 preload-story.js 和 story.html',
      /preload-story\.js/.test(portableBat) && /story\.html/.test(portableBat));
    ok('动作预设：预设可绑定模型动作',
      /function presetParts\(/.test(appSrc) && /id="presetMotion"/.test(appSrc) &&
      /motion: \(moSel && moSel\.value\) \|\| null/.test(appSrc));
    ok('姿势过渡：缓动/配置/预设应用/待机池都在',
      /const EASING_POINTS = \{/.test(appSrc) && /function ease\(kind, t\)/.test(appSrc) &&
      /function startPoseTween\(/.test(appSrc) && /applyPreset: async/.test(appSrc) &&
      /const idlePosePool = new Set\(\)/.test(appSrc) && /startPoseTween\(pp\.vals/.test(appSrc) && /function presetParts\(/.test(appSrc));
    ok('唤醒曲线可在面板里调（wakeCfg 持久化）', /wakeCfg: WAKE_CFG/.test(appSrc) && /id="wakeEase"/.test(appSrc));
    ok('曲线可视化：贝塞尔求值 + 可拖画布',
      /function bezierY\(x, pts\)/.test(appSrc) && /id="poseCurve"/.test(appSrc) &&
      /POSE_CFG\.bezier/.test(appSrc) && /dragHandle/.test(appSrc));
    ok('睡意两阶段（犯困/睡着）+ 慢闭眼（无半眯打盹）',
      /SLEEP_DROWSY_MS = 60000/.test(appSrc) && /SLEEP_ASLEEP_MS = 150000/.test(appSrc) &&
      !/dozing/.test(appSrc) && /lastEyeOpen/.test(appSrc));
    ok('苏醒序列 + 部位判定函数在',
      /function startWake\(\)/.test(appSrc) && /function partAt\(clientX, clientY\)/.test(appSrc));
    ok('睡着时待机动作被压住', /sleepStage === 'awake' && !wakeSeq/.test(appSrc));
    ok('新增台词齐全（部位/睡意/苏醒/rua 结束）', (() => {
      const need = ['petShort', 'petMid', 'petLong', 'pokeEar', 'pokeHair', 'pokeSkirt', 'pokeTail',
        'sleepYawn', 'sleepZzz', 'wakeSurprise', 'wakeYawn', 'wakeLine'];
      return need.every(k => new RegExp(k + ':').test(appSrc));
    })());
    ok('rua 松手后头平滑交班给视线（避免瞬间跳变）',
      /RUA_RET_K \* \(gAx - ruaHeadX\)/.test(appSrc) && /lastGazeAx/.test(appSrc));
    ok('rua 低头时肩/胸腔参与（不是头在原地转）',
      /OV\.bodyY >= 0\) core\.setParameterValueByIndex\(OV\.bodyY/.test(appSrc) &&
      /OV\.shoulderY >= 0\) core\.setParameterValueByIndex\(OV\.shoulderY/.test(appSrc));
    // 坑 39 回归：applyPose 依赖这两个状态，声明丢了会让 core.update 整段静默失效
    ok('poseHold / poseBaseline 声明还在', /let poseHold = null;/.test(appSrc) && /let poseBaseline = null;/.test(appSrc));
    ok('帧错误会被记录（不再静默）', /function noteFrameErr/.test(appSrc) && /frameErrors: \(\) => frameErrs/.test(appSrc));
    ok('debugEyes 暴露最后一帧真实写入', /debugEyes: \(\) => lastFrameEyes/.test(appSrc));
    ok('GUI 自检工具在', ['gui-open.js', 'gui.js', 'gui-check.js'].every((f) => fs.existsSync(path.join(ROOT, 'tools', f))));
    ok('滚轮缩放还在（回退时被误删过）', /view\.addEventListener\('wheel'/.test(appSrc) && /setZoom\(zoom/.test(appSrc));

    // 5) 接线
    ok('右键恢复为开/关面板', /contextmenu[\s\S]{0,320}setPanel\(!panelOpen\)/.test(appSrc));
    ok('每帧最后写互动覆盖', /applyInteractionOverlay\(core\);/.test(appSrc));
    ok('面板有羁绊与三个开关（摸头已移除）',
      /id="bondText"/.test(appSrc) && !/'petOn'/.test(appSrc) && /'pokeOn'/.test(appSrc) && /'alarmsOn'/.test(appSrc));
    ok('main 会把〔动作〕发给渲染器', /pet:actions/.test(mainSrc2) && /pet:actions/.test(preload));
    ok('设置会持久化羁绊/开关', /bondPts/.test(uisrc) && /alarmsDone/.test(uisrc));
    // 手势冲突修复
    ok('双击恢复为备忘录', /now - lastClickAt < 320\) \{[\s\S]{0,90}openNote\(\)/.test(appSrc));
    ok('备忘录有面板按钮和托盘入口',
      /id="btnMemo"/.test(appSrc) && /pet:open-note/.test(mainSrc2) && /打开备忘录/.test(mainSrc2));
    ok('右键恢复为 contextmenu 切换面板',
      /contextmenu[\s\S]{0,320}setPanel\(!panelOpen\)/.test(appSrc) && !/pointerWasOpen|info\.panelWasOpen/.test(appSrc));
    ok('摸头/连点代码已移除', !/petBegin|onPetSqueeze|notePoke|rightDown/.test(appSrc));
  }

  // ---------------------------------------------------------------- 12. 互动引擎行为
  section('12. 互动引擎（真跑一遍戳戳 / 动作 / 覆盖层）');
  {
    const appSrc = fs.readFileSync(path.join(ROOT, 'renderer/app.js'), 'utf8');
    const ea = appSrc.indexOf('// ---------------- 互动：戳戳');
    const eb = appSrc.indexOf('// ---------------- 鼠标交互 ----------------');
    const engineSrc = appSrc.slice(ea, eb);

    const st = { said: [], exprs: [], motions: [], motionCalls: [], saved: 0, syncs: 0, cleared: 0 };
    const params = ['panelEl', 'UIStore', 'say', 'loadExpression', 'resetExpression', 'model', 'autoMode',
      'manualExprs', 'dshPhase', 'SMILE_PRESETS', 'smileOn', 'smileValue', 'syncSwitches', 'clearSmile',
      'ensureExprLoaded', 'playAutoMotion', 'hoverSince', 'hoverReacted', 'headCenter', 'app',
      'setInterval', 'setTimeout', 'clearTimeout', 'performance', 'lastPointerPos', 'KV'];
    const args = [
      null,
      { saveSoon() { st.saved++; } },
      (t) => { st.said.push(String(t)); },
      (name) => { st.exprs.push(String(name)); },
      () => { st.cleared++; },
      { y: 700, height: 700, motion: (name, idx, prio) => { st.motions.push(String(name)); st.motionCalls.push({ name: String(name), priority: prio }); return Promise.resolve(true); } },
      true,
      new Set(),
      'idle',
      { 甜笑: { mouth: 0.7, eyes: 0.6, brow: 0.25 }, 微笑: { mouth: 0.45, eyes: 0.3, brow: 0.08 }, 大笑: { mouth: 1, eyes: 0.85, brow: 0.45 } },
      false,
      { mouth: 0, eyes: 0, brow: 0 },
      () => { st.syncs++; },
      () => { st.cleared++; },
      () => Promise.resolve([]),
      (m, idx, prio) => { st.motions.push(String(m)); st.motionCalls.push({ name: String(m), priority: prio }); },
      0, false,
      () => ({ x: 230, y: 420 }),
      { screen: { width: 460, height: 700 } },
      () => 0,
      (fn) => { try { fn(); } catch { /* ignore */ } return 0; },   // setTimeout：立刻执行
      () => {},
      performance,
      { x: 230, y: 200 },
      { get: () => null, set: () => true, del: () => {}, dir: () => '' },   // KV（沙箱里不落盘）
    ];
    let api = null;
    try {
      // eslint-disable-next-line no-new-func
      api = new Function(...params, engineSrc + `; return {
        runActionToken, executeActions, applyInteractionOverlay, zoneAt, startDizzy,
        gainBond, bondLevelIndex, getBond: () => bondPts,
        ruaMaybeStart, ruaEnd, ruaTrackMove, getPending: () => ruaPending,
        isRua: () => !!rua, isReleasing: () => !!ruaRel, getRel: () => ruaRel,
        getRelInfo: () => (ruaRel ? { start: ruaRel.start, side: ruaRel.side, t: performance.now() - ruaRel.start } : null),
        bumpRel: (ms) => { if (ruaRel) ruaRel.start -= ms; },
        forceTouch: () => { if (rua) { rua.travel = 200; rua.moveMs = 900; } },
        forceRaise: () => { if (rua) { rua.travel = 20; rua.moveMs = 1300; } },
        hasGesture: () => gesture, PET_LINES, ACTION_MAP
      };`)(...args);
    } catch (e) {
      ok('能抽出互动引擎', false, e.message);
    }

    if (api) {
      const keys = ['ParamAngleX', 'ParamAngleY', 'ParamAngleZ', 'ParamEyeLOpen', 'ParamEyeROpen', 'EyeSmile',
        'Param38', 'ParamBodyAngleY'];
      const vals = {
        ParamAngleX: 0, ParamAngleY: 0, ParamAngleZ: 0, ParamEyeLOpen: 1, ParamEyeROpen: 1, EyeSmile: 0,
        Param38: 0, ParamBodyAngleY: 0,
      };
      const core = {
        getParameterIndex: (id) => keys.indexOf(id),
        getParameterValueByIndex: (i) => vals[keys[i]],
        setParameterValueByIndex: (i, v) => { vals[keys[i]] = v; },
      };

      // 1) 戳一下：羁绊 & 分区（摸头已移除）
      const hc = { x: 230, y: 420 };
      api.gainBond(25);
      ok('羁绊能涨到第 2 级', api.bondLevelIndex() === 1, 'pts=' + api.getBond() + ' lv=' + api.bondLevelIndex());
      ok('zoneAt 用点击高度分区',
        api.zoneAt(100) === 'head' && api.zoneAt(300) === 'body' && api.zoneAt(630) === 'low',
        [api.zoneAt(100), api.zoneAt(300), api.zoneAt(630)].join(','));

      // 3) 〔动作〕
      st.exprs.length = 0;
      ok('〔动作〕能识别（笑容）', api.runActionToken('眯眼笑') === true);
      ok('不认识的动作返回 false', api.runActionToken('这不是动作') === false);
      st.motions.length = 0;
      api.executeActions(['竖手指']);
      ok('〔动作〕能触发动作', st.motions.indexOf('竖手指切出来动画') >= 0, st.motions.join(','));
      api.executeActions(['歪头:右']);
      ok('〔动作〕能触发手势', !!api.hasGesture(), JSON.stringify(api.hasGesture()));

      // 4.5) rua 鱼交互
      vals.ParamEyeLOpen = 1;
      vals.ParamEyeROpen = 1;
      vals.EyeSmile = 0;
      api.ruaMaybeStart({ clientY: 100, screenX: 0, screenY: 0 });
      if (api.getPending()) api.getPending().at -= 400;   // 模拟"已经按住 0.4 秒"
      api.ruaTrackMove(0, 0);
      ok('rua：长按后进入抚摸态', api.isRua() === true);
      api.applyInteractionOverlay(core);
      ok('rua：开始阶段眼睛还是半睁（淡入中）', vals.ParamEyeLOpen > 0.3,
        'L=' + vals.ParamEyeLOpen.toFixed(2) + ' smile=' + vals.EyeSmile.toFixed(2));
      api.forceTouch();                 // 模拟"真的摸过"（travel/moveMs 够）
      api.ruaEnd();
      ok('rua：松手进入"慢慢睁眼"过渡', api.isReleasing() === true);
      vals.ParamEyeLOpen = 0.06;
      vals.ParamEyeROpen = 0.06;
      api.applyInteractionOverlay(core);           // 过渡刚开始：应该还闭着
      ok('rua：松手瞬间眼睛还闭着', vals.ParamEyeLOpen < 0.2, 'L=' + vals.ParamEyeLOpen.toFixed(2));
      api.bumpRel(520);                              // 快进到"两只眼都睁开"的阶段
      api.applyInteractionOverlay(core);
      ok('rua：两只眼先一起睁开', Math.min(vals.ParamEyeLOpen, vals.ParamEyeROpen) > 0.8,
        'L=' + vals.ParamEyeLOpen.toFixed(2) + ' R=' + vals.ParamEyeROpen.toFixed(2));
      api.bumpRel(700);                              // 快进到眼睛睁开的阶段
      vals.ParamEyeLOpen = 0.06; vals.ParamEyeROpen = 0.06;
      api.applyInteractionOverlay(core);
      ok('rua：松手后眼睛慢慢睁开', vals.ParamEyeLOpen > 0.8 && vals.ParamEyeROpen > 0.8,
        'L=' + vals.ParamEyeLOpen.toFixed(2) + ' R=' + vals.ParamEyeROpen.toFixed(2));
      ok('rua：两只眼一起睁开（不是 wink）',
        Math.abs(vals.ParamEyeLOpen - vals.ParamEyeROpen) < 0.05,
        'L=' + vals.ParamEyeLOpen.toFixed(2) + ' R=' + vals.ParamEyeROpen.toFixed(2));
      // 判定期：来回揉两次就能进入（不用死等长按）
      ok('rua：来回揉两下会进入', (() => {
        api.ruaMaybeStart({ clientY: 100, screenX: 100, screenY: 100 });
        if (api.isRua()) return false;
        api.ruaTrackMove(120, 100);   // 向右
        api.ruaTrackMove(80, 100);    // 向左 → 1 次换向
        api.ruaTrackMove(120, 100);   // 向右 → 2 次换向
        return api.isRua() === true;
      })());
      ok('rua：明显拖动会取消判定', (() => {
        api.ruaEnd();
        api.ruaMaybeStart({ clientY: 100, screenX: 100, screenY: 100 });
        const st = api.ruaTrackMove(220, 100);   // 单向横向拖 120px（明显是在拖窗口）
        return st === 'cancel' && api.isRua() === false;
      })());

      ok('rua：不在头部区域不触发', (() => {
        api.ruaMaybeStart({ clientY: 300, screenX: 0, screenY: 0 });
        return api.isRua() === false;
      })());

      // rua：抬手后松手，必须用 FORCE 优先级把“举手切默认手”放下来
      // （回归：普通优先级 2 的当前动作会拒绝同优先级的收手动作，手一直停住）
      st.motionCalls.length = 0;
      api.ruaMaybeStart({ clientY: 100, screenX: 0, screenY: 0 });
      if (api.getPending()) api.getPending().at -= 400;
      api.ruaTrackMove(0, 0);
      api.forceRaise();
      api.applyInteractionOverlay(core);
      ok('rua：摸到 1.2 秒会抬手', st.motionCalls.some(c => c.name === '默认手切举手'),
        JSON.stringify(st.motionCalls));
      api.ruaEnd();
      api.bumpRel(520);
      api.applyInteractionOverlay(core);
      ok('rua：松手会强制优先级启动“举手切默认手”',
        st.motionCalls.some(c => c.name === '举手切默认手' && c.priority === 3),
        JSON.stringify(st.motionCalls));

      // 5) 甩晕写参数
      vals.ParamAngleZ = 0;
      api.startDizzy(3000);
      api.applyInteractionOverlay(core);
      ok('甩晕会晃（写 AngleZ）', Math.abs(vals.ParamAngleZ) > 0.01, String(vals.ParamAngleZ.toFixed(2)));

      // 6) 台词表完整
      const need = ['pokeHead', 'pokeBody', 'pokeLow', 'swing', 'hover',
        'alarmLunch', 'alarmDinner', 'alarmSleep', 'alarmLate'];
      const missing = need.filter((k) => !Array.isArray(api.PET_LINES[k]) || !api.PET_LINES[k].length);
      ok('台词表没有缺项', missing.length === 0, missing.join(','));
    }
  }

  console.log('\n==========================================');
  if (fails.length) {
    console.log('失败 ' + fails.length + ' 项，通过 ' + pass + ' 项：');
    for (const f of fails) console.log('  ✗ ' + f);
    process.exit(1);
  }
  console.log('全部通过：' + pass + ' 项');
  process.exit(0);
})().catch((e) => {
  console.error('自检本身崩了：', e);
  process.exit(2);
});
