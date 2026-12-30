// VTube Studio / VTS 热键解析（主进程、devserver、渲染器共用同一套规则）
// 支持：修饰键(Alt/Ctrl/Shift/Meta 及左右/别名) + 主键(N0-N9、NumpadN、字母、F1-F12、常见符号键)
// 输出统一为 KeyboardEvent.code + mods，渲染器按 e.code 与 altKey/ctrlKey/shiftKey/metaKey 匹配。
(function (root, factory) {
  const api = factory();
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
  if (root) root.DpliveHotkeys = api;
})(typeof window !== 'undefined' ? window : globalThis, function () {
  'use strict';

  const MOD_ALIASES = {
    alt: 'alt', leftalt: 'alt', rightalt: 'alt', altleft: 'alt', altright: 'alt',
    ctrl: 'ctrl', control: 'ctrl', leftctrl: 'ctrl', rightctrl: 'ctrl', controlleft: 'ctrl', controlright: 'ctrl',
    shift: 'shift', leftshift: 'shift', rightshift: 'shift',
    meta: 'meta', command: 'meta', cmd: 'meta', leftmeta: 'meta', rightmeta: 'meta',
    super: 'meta', win: 'meta', windows: 'meta', metaleft: 'meta', metaright: 'meta',
  };
  const KEY_ALIASES = {
    space: 'Space', tab: 'Tab', enter: 'Enter', return: 'Enter', esc: 'Escape', escape: 'Escape',
    backspace: 'Backspace', delete: 'Delete', del: 'Delete', insert: 'Insert', ins: 'Insert',
    home: 'Home', end: 'End', pageup: 'PageUp', pagedown: 'PageDown',
    up: 'ArrowUp', arrowup: 'ArrowUp', down: 'ArrowDown', arrowdown: 'ArrowDown',
    left: 'ArrowLeft', arrowleft: 'ArrowLeft', right: 'ArrowRight', arrowright: 'ArrowRight',
    minus: 'Minus', '-': 'Minus', equal: 'Equal', '=': 'Equal',
    bracketleft: 'BracketLeft', '[': 'BracketLeft', bracketright: 'BracketRight', ']': 'BracketRight',
    backslash: 'Backslash', '\\': 'Backslash', semicolon: 'Semicolon', ';': 'Semicolon',
    quote: 'Quote', "'": 'Quote', comma: 'Comma', ',': 'Comma', period: 'Period', '.': 'Period',
    slash: 'Slash', '/': 'Slash', backquote: 'Backquote', '`': 'Backquote',
    numpadadd: 'NumpadAdd', numpadsubtract: 'NumpadSubtract', numpadmultiply: 'NumpadMultiply',
    numpaddivide: 'NumpadDivide', numpaddecimal: 'NumpadDecimal', numpadenter: 'NumpadEnter',
  };

  function str(v) { return String(v == null ? '' : v).trim(); }
  function normMods(m) {
    return {
      alt: !!(m && m.alt), ctrl: !!(m && m.ctrl),
      shift: !!(m && m.shift), meta: !!(m && m.meta),
    };
  }
  function parseToken(tok) {
    const s = str(tok);
    if (!s) return null;
    const low = s.toLowerCase();
    if (MOD_ALIASES[low]) return { kind: 'mod', mod: MOD_ALIASES[low] };
    if (/^[Nn]\d$/.test(s)) return { kind: 'key', code: 'Digit' + s.slice(1) };
    if (/^Numpad\d$/i.test(s)) return { kind: 'key', code: 'Numpad' + s.slice(-1) };
    if (/^F([1-9]|1[0-2])$/i.test(s)) return { kind: 'key', code: 'F' + s.slice(1) };
    if (/^[A-Za-z]$/.test(s)) return { kind: 'key', code: 'Key' + s.toUpperCase() };
    if (/^Key[A-Za-z]$/i.test(s)) return { kind: 'key', code: 'Key' + s.slice(3).toUpperCase() };
    if (/^Digit\d$/i.test(s)) return { kind: 'key', code: 'Digit' + s.slice(-1) };
    if (KEY_ALIASES[low]) return { kind: 'key', code: KEY_ALIASES[low] };
    return { kind: 'unknown' };
  }
  /** 解析 Trigger1/Trigger2/Trigger3 或 "Alt+N1" 形式；返回 { code, mods, display } */
  function parseTrigger(trigger) {
    let tokens = [];
    if (trigger && typeof trigger === 'object') {
      for (const k of ['Trigger1', 'Trigger2', 'Trigger3']) {
        const v = str(trigger[k]);
        if (v) tokens.push(v);
      }
    } else if (typeof trigger === 'string') {
      tokens = trigger.split('+').map(str).filter(Boolean);
    }
    const mods = { alt: false, ctrl: false, shift: false, meta: false };
    const displayTokens = [];
    let code = '';
    for (const tok of tokens) {
      const p = parseToken(tok);
      if (!p) continue;
      displayTokens.push(tok);
      if (p.kind === 'mod') mods[p.mod] = true;
      else if (p.kind === 'key') code = p.code;   // 多个主键时取最后一个（实际 VTS 只有一个主键）
    }
    return { code, mods, display: displayTokens.join('+') };
  }
  /** VTube Studio hotkey 对象 → 统一热键对象（主进程 / devserver 输出形状） */
  function parseVtsHotkey(h) {
    h = h || {};
    const trig = h.HotkeyTrigger || h.Triggers || h.Trigger || {};
    const p = parseTrigger(trig);
    return {
      name: str(h.Name),
      action: str(h.Action),
      file: str(h.File),
      trigger: p.display,
      code: p.code,
      mods: p.mods,
    };
  }
  /** 兼容旧主进程仅返回 trigger 字符串、以及新主进程返回 code/mods 的对象 */
  function ensureHotkey(h) {
    if (!h) return null;
    if (h.HotkeyTrigger || h.Triggers || h.Trigger) return parseVtsHotkey(h);
    if (typeof h.code === 'string' || h.mods) {
      return {
        name: str(h.name), action: str(h.action), file: str(h.file),
        trigger: str(h.trigger), code: str(h.code), mods: normMods(h.mods),
      };
    }
    const p = parseTrigger(h.trigger);
    return {
      name: str(h.name), action: str(h.action), file: str(h.file),
      trigger: p.display || str(h.trigger), code: p.code, mods: p.mods,
    };
  }
  function matchHotkey(hk, code, ev) {
    const p = ensureHotkey(hk);
    if (!p || !p.code || p.code !== code) return false;
    const m = p.mods || {};
    const e = ev || {};
    return (!!m.alt === !!e.altKey) && (!!m.ctrl === !!e.ctrlKey) &&
      (!!m.shift === !!e.shiftKey) && (!!m.meta === !!e.metaKey);
  }
  /** 精确匹配优先；仅 DigitN 无精确匹配时单向兜底到 NumpadN */
  function findHotkey(list, code, ev) {
    const arr = Array.isArray(list) ? list : [];
    let hk = arr.find((h) => matchHotkey(h, code, ev));
    if (hk) return hk;
    const m = String(code || '').match(/^Digit(\d)$/);
    if (!m) return null;
    const alt = 'Numpad' + m[1];
    return arr.find((h) => matchHotkey(h, alt, ev)) || null;
  }
  function triggerToCode(trigger) {
    const p = parseTrigger(trigger);
    return p.code || '';
  }

  return { parseTrigger, parseVtsHotkey, ensureHotkey, matchHotkey, findHotkey, triggerToCode };
});
