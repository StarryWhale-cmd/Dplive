#!/usr/bin/env node
/**
 * 代码体检（不依赖任何库）：
 * · 文件规模 / 函数长度排行
 * · 空 catch、魔法数字、TODO
 * · 顶层可变全局（let）
 * · 声明了但只出现一次的标识符（疑似死代码）
 * · 重复代码片段（相邻行窗口去重）
 *
 * 用法: node tools/code-audit.js
 */
'use strict';
const fs = require('fs');
const path = require('path');

const ROOT = path.resolve(__dirname, '..');
const FILES = ['main.js', 'preload.js', 'devserver.js', 'renderer/app.js', 'renderer/ui-store.js',
  'tools/smoke-in-renderer.js', 'tools/selftest.js'];

function read(p) { return fs.readFileSync(path.join(ROOT, p), 'utf8'); }

console.log('==== 1. 文件规模 ====');
console.log('文件'.padEnd(30), '行数', '字节', '函数数', '空catch', '魔法数字');
let totalLines = 0;
const all = {};
for (const f of FILES) {
  const src = read(f);
  all[f] = src;
  const lines = src.split('\n').length;
  totalLines += lines;
  const funcs = (src.match(/\bfunction\s|=>\s*\{/g) || []).length;
  const emptyCatch = (src.match(/catch\s*(\([^)]*\))?\s*\{\s*\/\*/g) || []).length +
    (src.match(/catch\s*\{\s*\}/g) || []).length;
  const magic = (src.match(/[^\w.\-]\d{2,}(\.\d+)?[^\w]/g) || []).length;
  console.log(f.padEnd(30), String(lines).padStart(4), String(src.length).padStart(7),
    String(funcs).padStart(5), String(emptyCatch).padStart(6), String(magic).padStart(6));
}
console.log('合计行数:', totalLines);

console.log('\n==== 2. 最长的函数（Top 12，粗略按大括号配对）====');
const rows = [];
for (const f of ['renderer/app.js', 'main.js', 'tools/smoke-in-renderer.js', 'tools/selftest.js']) {
  const src = all[f];
  const re = /(?:async\s+)?function\s+([A-Za-z0-9_$]+)\s*\(/g;
  let m;
  while ((m = re.exec(src))) {
    const start = m.index;
    let i = src.indexOf('{', start);
    if (i < 0) continue;
    let depth = 0;
    let end = i;
    for (; end < src.length; end++) {
      const ch = src[end];
      if (ch === '{') depth++;
      else if (ch === '}') { depth--; if (depth === 0) break; }
    }
    const body = src.slice(start, end);
    rows.push({ file: f, name: m[1], lines: body.split('\n').length });
  }
}
rows.sort((a, b) => b.lines - a.lines);
for (const r of rows.slice(0, 12)) console.log(String(r.lines).padStart(4), r.file + ' → ' + r.name);

console.log('\n==== 3. 顶层 let（可变全局状态）====');
for (const f of ['renderer/app.js', 'main.js']) {
  const names = [...all[f].matchAll(/^let\s+([A-Za-z0-9_$]+)/gm)].map((m) => m[1]);
  console.log(f + ' (' + names.length + '):', names.join(', '));
}

console.log('\n==== 4. 疑似死代码（声明后只出现一次）====');
const declared = new Map();
for (const f of ['renderer/app.js', 'main.js']) {
  const src = all[f];
  for (const m of src.matchAll(/(?:^|\n)\s*(?:let|const|function)\s+([A-Za-z0-9_$]+)/g)) {
    declared.set(m[1], f);
  }
}
const dead = [];
for (const [name, f] of declared) {
  if (name.length < 4) continue;
  const count = (all[f].match(new RegExp('\\b' + name.replace(/\$/g, '\\$') + '\\b', 'g')) || []).length;
  if (count <= 1) dead.push(name + ' (' + f + ')');
}
console.log(dead.length ? dead.join(', ') : '(无)');

console.log('\n==== 5. 重复代码（6 行窗口出现 ≥2 次，忽略空行）====');
for (const f of ['renderer/app.js', 'main.js']) {
  const lines = all[f].split('\n').map((l) => l.trim()).filter((l) => l.length > 12);
  const seen = new Map();
  for (let i = 0; i + 5 < lines.length; i++) {
    const key = lines.slice(i, i + 6).join('⏎');
    if (!seen.has(key)) seen.set(key, []);
    seen.get(key).push(i);
  }
  const dups = [...seen.entries()].filter(([, v]) => v.length >= 2);
  console.log(f + ': 重复片段 ' + dups.length + ' 组');
  for (const [k, v] of dups.slice(0, 5)) {
    console.log('  ×' + v.length, '│', k.split('⏎')[0].slice(0, 90));
  }
}

console.log('\n==== 6. 可疑模式 ====');
const patterns = [
  ['同步 fs 在 IPC 里阻塞', /ipcMain\.handle\('pet:cleanScan'[\s\S]{0,400}dirSize/],
  ['setInterval 未清理', /setInterval\(/g],
  ['魔法延时(>1000ms 直接写数字)', /\b[2-9]\d{3,}\b/g],
  ['TODO / FIXME / XXX', /TODO|FIXME|XXX/g],
  ['innerHTML 拼接(注入面)', /innerHTML\s*=\s*[^;]*\+/g],
];
for (const [label, re] of patterns) {
  let n = 0;
  for (const f of Object.keys(all)) n += (all[f].match(re) || []).length;
  console.log(label + ': ' + n);
}
