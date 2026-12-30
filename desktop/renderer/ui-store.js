// 界面设置持久化（滑杆 / 开关 / 手动表情动作 / 面板折叠 / 面板缩放）
//
// 之所以单独一个文件：这块逻辑要能被 app.js 和以后的调试页共用。
// · 桌面版：settings.json 的 ui 段（走主进程 pet:getUi / pet:setUi）
// · 浏览器调试（没有 petApi）：localStorage，刷新也能保持
//
// 注意脚本顺序：本文件必须在 app.js 之前加载。它只在「被调用时」读取
// app.js 里的全局变量（都是 let/const 顶层声明，跨脚本可见），
// 所以加载顺序不影响变量可用性，但 UIStore.load() 必须由 app.js 调用。

(function () {
  const DEFAULTS = {
    autoMode: true,
    manualExpressions: [],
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
    fps: 45,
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
    idleMotions: ['狗尾草切换出来', '竖手指切出来动画', '脱捕'],
    idleExpressions: [],
    collapsed: {},
    panelZoom: 1,
  };

  const LS_KEY = 'desk-pet:ui';
  const LS_MODEL_PREFIX = 'desk-pet:ui.model.';
  // P3-2 按模型隔离：这些字段跟着模型走（切模型不串预设）；其余全局（跨模型共享）
  const MODEL_FIELDS = ['manualExpressions', 'manualMotion', 'manualMotions', 'idleMotions', 'idleExpressions', 'idleSmiles',
    'bondExpr', 'bondPts', 'bondLevelSeen', 'smileOn', 'smile', 'shadowOpacity'];
  let modelKey = '';
  let legacyBlob = null;   // 全局 load 读到的原始存档（供按模型迁移播种）
  let saveTimer = null;
  let pendingPatch = null;   // 还没落盘的补丁（flush 时也要带上）
  let collapsed = {};
  let info = null;
  let loaded = false;

  function hasApi() {
    return !!(typeof window !== 'undefined' && window.petApi && window.petApi.setUi);
  }

  /** 面板折叠状态：读 DOM 上的 .group[data-gid] */
  function panelCollapsedMap() {
    const out = {};
    const el = typeof panelEl !== 'undefined' ? panelEl : null;
    if (!el) return out;
    el.querySelectorAll('.group[data-gid]').forEach((g) => {
      if (g.classList.contains('collapsible')) out[g.dataset.gid] = g.classList.contains('collapsed');
    });
    return out;
  }

  /** 当前全部可持久化状态 */
  function collect() {
    return {
      autoMode,
      manualExpressions: Array.from(manualExprs),
      bondPts,
      bondLevelSeen,
      ruaEnabled,
      pokeEnabled,
      swingEnabled,
      swayEnabled,
      bondExpr,
      storyFont: { family: storyFont.family, size: storyFont.size, line: storyFont.line },
      mouthRate: Math.round(mouthRate * 10) / 10,
      talkFixedOn: !!talkFixedOn,
      talkFixedSec: Math.round(talkFixedSec * 10) / 10,
      hairInertia: Math.round(hairInertia * 100) / 100,
      shadowOpacity: (typeof multiplyShadowOpacity === 'number') ? Math.round(multiplyShadowOpacity * 100) / 100 : 0,
      alarmsEnabled,
      alarmsDone,
      manualMotion,
      framing,
      bustCrop: Math.round(bustCrop * 100) / 100,
      zoom: Math.round(zoom * 100) / 100,
      fps: targetFps,
      gazeGain,
      headGain,
      edgeSoftness,
      wanderAmp,
      wanderDelay,
      hoverDelay,
      tiltAmp,
      tiltEnabled,
      bubbleEnabled,
      bubblePeriod,
      showStatus,
      dshLinkOn,
      toolGesture,
      idleMotions: Array.from(idleMotionPool),
      idleExpressions: Array.from(idleExprPool),
      collapsed: panelCollapsedMap(),
      panelZoom,
      smileOn,
      smile: { mouth: smileValue.mouth, eyes: smileValue.eyes, brow: smileValue.brow },
      idleSmiles: Array.from(idleSmilePool),
    };
  }

  /** 拆成 全局部分 + 模型部分（P3-2） */
  function splitBlob(d) {
    const global = {}; const model = {};
    for (const k of Object.keys(d || {})) {
      if (MODEL_FIELDS.indexOf(k) >= 0) model[k] = d[k];
      else global[k] = d[k];
    }
    return { global, model };
  }

  function writeOut(data) {
    try {
      const parts = splitBlob(data);
      if (hasApi()) {
        window.petApi.setUi(parts.global);
        if (modelKey && window.petApi.setUiModel) window.petApi.setUiModel(modelKey, parts.model);
      } else if (typeof localStorage !== 'undefined') {
        localStorage.setItem(LS_KEY, JSON.stringify(parts.global));
        if (modelKey) localStorage.setItem(LS_MODEL_PREFIX + modelKey, JSON.stringify(parts.model));
      }
    } catch (e) { /* 存不了不能影响交互 */ }
  }

  /** 防抖保存：拖滑杆时每帧都会调用，不能每帧写盘 */
  function saveSoon(patch) {
    if (patch) pendingPatch = Object.assign(pendingPatch || {}, patch);
    clearTimeout(saveTimer);
    saveTimer = setTimeout(() => {
      saveTimer = null;
      let data;
      try { data = Object.assign(collect(), pendingPatch || {}); } catch (e) { return; }
      pendingPatch = null;
      writeOut(data);
    }, 400);
  }

  function numOr(v, def, min, max) {
    const n = Number(v);
    if (!Number.isFinite(n)) return def;
    return Math.max(min, Math.min(max, n));
  }

  /** 把读到的设置写回全局状态；必须在 buildPanel 之前跑，面板才按新值渲染。
   *  mode：'all'（默认，兼容旧调用）/ 'global'（只全局字段）/ 'model'（只模型字段） */
  function apply(d, mode) {
    if (!d || typeof d !== 'object') return;
    if (mode === 'global' || mode === 'model') {
      const src = {};
      for (const k of Object.keys(d)) {
        const isModel = MODEL_FIELDS.indexOf(k) >= 0;
        if (mode === 'model' ? isModel : !isModel) src[k] = d[k];
      }
      d = src;
    }
    autoMode = typeof d.autoMode === 'boolean' ? d.autoMode : autoMode;
    // 旧存档是单个字符串（manualExpression），新存档是数组（manualExpressions）
    if (Array.isArray(d.manualExpressions)) {
      manualExprs = new Set(d.manualExpressions.map(String));
    } else if (typeof d.manualExpression === 'string' && d.manualExpression) {
      manualExprs = new Set([d.manualExpression]);
    } else {
      manualExprs = new Set();
    }
    // 动作是单选（manualMotion 字符串）；兼容读一下"多选试验版"留下的 manualMotions 数组（取最后一个）
    manualMotion = (typeof d.manualMotion === 'string' && d.manualMotion)
      ? d.manualMotion
      : (Array.isArray(d.manualMotions) && d.manualMotions.length ? String(d.manualMotions[d.manualMotions.length - 1]) : null);
    framing = d.framing === 'bust' ? 'bust' : 'full';
    bustCrop = numOr(d.bustCrop, 0.32, 0.05, 0.78);
    zoom = numOr(d.zoom, zoom, 0.45, 2.6);
    targetFps = [0, 30, 45, 60].indexOf(Number(d.fps)) >= 0 ? Number(d.fps) : targetFps;
    gazeGain = numOr(d.gazeGain, gazeGain, 0, 1);
    headGain = numOr(d.headGain, headGain, 0, 1.5);
    edgeSoftness = numOr(d.edgeSoftness, edgeSoftness, 0, 1.2);
    wanderAmp = numOr(d.wanderAmp, wanderAmp, 0, 1);
    wanderDelay = numOr(d.wanderDelay, wanderDelay, 2000, 20000);
    hoverDelay = numOr(d.hoverDelay, hoverDelay, 1000, 8000);
    tiltAmp = numOr(d.tiltAmp, tiltAmp, 0, 40);
    tiltEnabled = typeof d.tiltEnabled === 'boolean' ? d.tiltEnabled : tiltEnabled;
    bubbleEnabled = typeof d.bubbleEnabled === 'boolean' ? d.bubbleEnabled : bubbleEnabled;
    bubblePeriod = numOr(d.bubblePeriod, bubblePeriod, 60, 600);
    showStatus = typeof d.showStatus === 'boolean' ? d.showStatus : showStatus;
    if (typeof dshLinkOn !== 'undefined') dshLinkOn = d.dshLinkOn !== false;
    toolGesture = typeof d.toolGesture === 'boolean' ? d.toolGesture : toolGesture;
    // 互动 / 羁绊
    bondPts = numOr(d.bondPts, 0, 0, 9999);
    bondLevelSeen = numOr(d.bondLevelSeen, 0, 0, 4);
    ruaEnabled = d.ruaEnabled !== false;
    pokeEnabled = d.pokeEnabled !== false;
    swingEnabled = d.swingEnabled !== false;
    swayEnabled = d.swayEnabled === true;
    bondExpr = typeof d.bondExpr === 'string' ? d.bondExpr : bondExpr;
    mouthRate = numOr(d.mouthRate, mouthRate, 1.5, 8);
    talkFixedOn = typeof d.talkFixedOn === 'boolean' ? d.talkFixedOn : talkFixedOn;
    talkFixedSec = numOr(d.talkFixedSec, talkFixedSec, 0.5, 5);
    if (typeof hairInertia !== 'undefined') hairInertia = numOr(d.hairInertia, hairInertia, 0, 2);
    if (typeof multiplyShadowOpacity !== 'undefined') {
      multiplyShadowOpacity = numOr(d.shadowOpacity, multiplyShadowOpacity, 0, 1);
      multiplyShadowMode = multiplyShadowOpacity > 0 ? 'all' : 'off';
    }
    if (d.storyFont && typeof d.storyFont === 'object') {
      storyFont.family = typeof d.storyFont.family === 'string' ? d.storyFont.family : storyFont.family;
      storyFont.size = numOr(d.storyFont.size, storyFont.size, 11, 24);
      storyFont.line = numOr(d.storyFont.line, storyFont.line, 1.2, 2.6);
    }
    alarmsEnabled = d.alarmsEnabled === true;
    alarmsDone = d.alarmsDone && typeof d.alarmsDone === 'object' ? d.alarmsDone : {};
    smileOn = !!d.smileOn;
    if (d.smile && typeof d.smile === 'object') {
      smileValue = {
        mouth: numOr(d.smile.mouth, 0, -1, 1),
        eyes: numOr(d.smile.eyes, 0, -1, 1),
        brow: numOr(d.smile.brow, 0, -1, 1),
      };
    }
    panelZoom = numOr(d.panelZoom, 1, 0.65, 1.9);
    if (Array.isArray(d.idleMotions)) {
      idleMotionPool.clear();
      d.idleMotions.forEach((n) => idleMotionPool.add(String(n)));
    }
    if (Array.isArray(d.idleExpressions)) {
      idleExprPool.clear();
      d.idleExpressions.forEach((n) => idleExprPool.add(String(n)));
    }
    if (Array.isArray(d.idleSmiles)) {
      idleSmilePool.clear();
      d.idleSmiles.forEach((n) => idleSmilePool.add(String(n)));
    }
    collapsed = d.collapsed && typeof d.collapsed === 'object' ? d.collapsed : {};
    try { app.ticker.maxFPS = targetFps; } catch (e) { /* ignore */ }
    try { renderStatus(); } catch (e) { /* 还没建好 */ }
  }

  /** buildPanel 之后调用：恢复折叠状态和面板缩放 */
  function applyPanelState() {
    if (typeof panelEl === 'undefined' || !panelEl) return;
    panelEl.querySelectorAll('.group[data-gid]').forEach((g) => {
      if (!g.classList.contains('collapsible')) return;
      // 没有存档记录过这一组 → 保持 HTML 里的默认折叠状态。
      // （以前一律写成 false，第一次启动会把所有组都展开，面板变得老长）
      if (!Object.prototype.hasOwnProperty.call(collapsed, g.dataset.gid)) return;
      g.classList.toggle('collapsed', !!collapsed[g.dataset.gid]);
    });
    if (panelZoom && Math.abs(panelZoom - 1) > 0.01) panelEl.style.zoom = String(panelZoom);
  }

  async function load() {
    let data = null;
    try {
      if (typeof window !== 'undefined' && window.petApi && window.petApi.getUi) {
        const r = await window.petApi.getUi();
        data = (r && r.ui) || null;
        if (r && r.info) info = r.info;
      } else if (typeof localStorage !== 'undefined') {
        const raw = localStorage.getItem(LS_KEY);
        data = raw ? JSON.parse(raw) : null;
        info = { root: '浏览器调试', electron: '-', modelDir: '-' };
      }
    } catch (e) {
      console.warn('读取界面设置失败', e);
    }
    // 让出一拍（微任务）再 apply：浏览器路径上面没有 await 间隙，而这个 load() 是在
    // app.js 顶层求值期间被调用的——bondPts/ruaEnabled 等变量那时还在 TDZ，apply 会直接
    // ReferenceError（被调用方的 catch 吞掉 → 设置静默丢失，浏览器调试模式一直如此）。
    // 桌面路径的 getUi await 天然有间隙；这一行让两条路径都安全（微任务在 app.js 求值完成后才跑）。
    await Promise.resolve();
    legacyBlob = data;
    if (data) apply(data, 'global');   // 模型字段不在这里应用（P3-2：loadModelProfile 之后才应用）
    loaded = true;
    console.log('[ui] 设置已恢复：' + (data ? Object.keys(data).length + ' 项' : '无存档'));
    if (info) console.log('[ui] 运行环境 ' + JSON.stringify(info));
    return data;
  }

  /** 关窗口前同步落盘：防抖还没到点就退出时用它，避免最后一次改动丢失 */
  function flush() {
    if (!saveTimer && !pendingPatch) return;
    clearTimeout(saveTimer);
    saveTimer = null;
    let data;
    try { data = Object.assign(collect(), pendingPatch || {}); } catch (e) { return; }
    pendingPatch = null;
    try {
      const parts = splitBlob(data);
      // 退出路径用 send（invoke 是异步的，进程退了就丢）
      if (window.petApi && window.petApi.setUiNow) {
        window.petApi.setUiNow(parts.global);
        if (modelKey && window.petApi.setUiModelSync) window.petApi.setUiModelSync(modelKey, parts.model);
      } else writeOut(data);
    } catch (e) { /* ignore */ }
  }

  /** 恢复默认：桌面版清 settings.json 的 ui 段 + uiModels 段，浏览器清 localStorage（全局 + 按模型） */
  async function reset() {
    try {
      if (hasApi() && window.petApi.resetUi) await window.petApi.resetUi();
      if (typeof localStorage !== 'undefined') {
        localStorage.removeItem(LS_KEY);
        const rm = [];
        for (let i = 0; i < localStorage.length; i++) {
          const k = localStorage.key(i);
          if (k && k.indexOf(LS_MODEL_PREFIX) === 0) rm.push(k);
        }
        rm.forEach((k) => localStorage.removeItem(k));
      }
    } catch (e) { /* ignore */ }
  }

  /** P3-2：加载按模型设置（modelKey 确定后调用）；无按模型存档且有旧全局存档 → 迁移播种 */
  async function loadModelProfile(key) {
    modelKey = String(key || '');
    let data = null;
    try {
      if (hasApi() && window.petApi.getUiModel) {
        const r = await window.petApi.getUiModel(modelKey);
        data = (r && r.ui) || null;
      } else if (modelKey && typeof localStorage !== 'undefined') {
        const raw = localStorage.getItem(LS_MODEL_PREFIX + modelKey);
        data = raw ? JSON.parse(raw) : null;
      }
    } catch (e) { console.warn('读取模型专属设置失败', e); }
    if (!data && legacyBlob) {
      // 一次性迁移：旧全局存档（全局+模型混装）→ 播种本模型档案并立即落盘
      const model = {};
      for (const k of MODEL_FIELDS) if (Object.prototype.hasOwnProperty.call(legacyBlob, k)) model[k] = legacyBlob[k];
      if (Object.keys(model).length) {
        data = model;
        writeOut(legacyBlob);   // 拆分落盘（全局段同时被清干净）
      }
    }
    if (data) apply(data, 'model');
    console.log('[ui] 模型专属设置：' + (data ? Object.keys(data).length + ' 项' + (modelKey ? '（' + modelKey + '）' : '') : '无（用默认值）'));
    return data;
  }

  window.UIStore = {
    DEFAULTS,
    collect,
    saveSoon,
    flush,
    apply,
    applyPanelState,
    load,
    loadModelProfile,
    setModelKey: (k) => { modelKey = String(k || ''); },
    splitBlob,
    reset,
    isLoaded: () => loaded,
    info: () => info,
    COLLAPSED: () => collapsed,
  };
})();
