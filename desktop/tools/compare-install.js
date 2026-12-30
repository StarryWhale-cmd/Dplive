// 对比「源码」与「已安装版」：文件时间 + 关键功能是否在内
'use strict';
const fs = require('fs');
const path = require('path');

const src = __dirname ? path.resolve(__dirname, '..') : process.cwd();
let inst = path.join(process.env.LOCALAPPDATA, 'Dplive', 'resources', 'app');
const legacyInst = path.join(process.env.LOCALAPPDATA, 'DSH-DeskPet', 'resources', 'app');
if (!fs.existsSync(inst) && fs.existsSync(legacyInst)) inst = legacyInst;
const files = ['main.js', 'preload.js', 'renderer/app.js', 'renderer/ui-store.js', 'renderer/index.html',
  '使用说明.md', 'THIRD_PARTY_NOTICES.md'];

console.log('=== 源码 vs 安装版（mtime）===');
for (const f of files) {
  const a = path.join(src, f);
  const b = path.join(inst, f);
  const ta = fs.existsSync(a) ? fs.statSync(a).mtime.toISOString().slice(11, 19) : '缺失';
  const tb = fs.existsSync(b) ? fs.statSync(b).mtime.toISOString().slice(11, 19) : '缺失';
  console.log(f.padEnd(26), '源码', ta, ' 安装', tb);
}

if (!fs.existsSync(path.join(inst, 'main.js'))) {
  console.log('\n（没装便携版，跳过功能检查）');
  process.exit(0);
}
const m = fs.readFileSync(path.join(inst, 'main.js'), 'utf8');
const a = fs.readFileSync(path.join(inst, 'renderer', 'app.js'), 'utf8');
console.log('\n=== 安装版是否含最新功能 ===');
const checks = {
  '通用状态源 GENERIC_PHASES': m.includes('GENERIC_PHASES'),
  'DSH 面板 getDshInfo': m.includes('pet:getDshInfo'),
  '/state 路由': m.includes('/state'),
  'idle 空闲修复': a.includes("st.phase === 'idle'"),
  'error → 流冷汗': a.includes("st.phase === 'error'"),
  '笑容 SMILE_PRESETS': a.includes('SMILE_PRESETS'),
  '窗口夹紧 clampWinBounds': m.includes('clampWinBounds'),
  '模型目录选择 pickModelDir': m.includes('pickModelDir'),
  '清理进度 pet:cleanProgress': m.includes('pet:cleanProgress'),
  'escHTML 转义': a.includes('function escHTML'),
};
for (const [k, v] of Object.entries(checks)) console.log(' ', k.padEnd(26), v ? '✓ 有' : '✗ 没有');
