#!/usr/bin/env node
// 发布物一致性检查（只读）：
// 源码 / 两套便携版 / staging desktop / build / zip / 根 README / manifest
// 用法：node tools/release-check.js
'use strict';

const fs = require('fs');
const path = require('path');
const os = require('os');
const zlib = require('zlib');
const crypto = require('crypto');

const ROOT = path.resolve(__dirname, '..');
const RELEASE_ROOT = process.env.DPLIVE_RELEASE_DIR || 'D:\\Dplive-release';
const LOCAL = process.env.LOCALAPPDATA || path.join(os.homedir(), 'AppData', 'Local');
const ARTIFACT = path.join(RELEASE_ROOT, 'artifacts', 'Dplive-桌面版-v0.1.2-win64.zip');
const BUILD = path.join(RELEASE_ROOT, 'build', 'Dplive-桌面版');
const STAGING_ROOT = path.join(RELEASE_ROOT, 'repo');
const STAGING_DESKTOP = path.join(STAGING_ROOT, 'desktop');
const MANIFEST = path.join(RELEASE_ROOT, 'desktop-manifest-sha256.txt');
const PORTABLES = [
  path.join(LOCAL, 'Dplive', 'resources', 'app'),
  path.join(LOCAL, 'DSH-DeskPet', 'resources', 'app'),
];
const PHONE = {
  version: '0.3.37', tag: 'release-0.3.37', apk: 'DeskPet-release-0.3.37.apk',
  size: 30655128, sizeStr: '30,655,128',
  sha256: '626785270cea78d81ad08afc1748d72e7b43115c5e69bec5be46a64c57cea88b',
};
const STAGING_SKIP = new Set(['renderer/probe.html', 'renderer/render-face.html', 'renderer/render-test.html']);

const fails = [];
function fail(msg) { fails.push(msg); }
function ok(cond, msg) { if (!cond) fail(msg); return !!cond; }
function sha256(buf) { return crypto.createHash('sha256').update(buf).digest('hex'); }
function hashFile(p) {
  try { return sha256(fs.readFileSync(p)); } catch { return ''; }
}
function readText(p) { try { return fs.readFileSync(p, 'utf8'); } catch { return ''; } }
function exists(p) { try { return fs.existsSync(p); } catch { return false; } }
function listFiles(dir, base, out) {
  base = base || dir; out = out || [];
  if (!exists(dir)) return out;
  let ents = [];
  try { ents = fs.readdirSync(dir, { withFileTypes: true }); } catch { return out; }
  for (const e of ents) {
    const fp = path.join(dir, e.name);
    if (e.isDirectory()) listFiles(fp, base, out);
    else if (e.isFile()) out.push(path.relative(base, fp).replace(/\\/g, '/'));
  }
  return out;
}
function normText(s) {
  return String(s)
    .replace(/D:\\[^\n`"']*(?:DeepSeek免费公皮|其他Live2D)[^\n`"']*/g, '<本地模型目录>')
    .replace(/C:\\Users\\[^\\\s`"]+/g, '%USERPROFILE%')
    .replace(/D:\\desk-pet-ui/g, '<desktop-repo>')
    .replace(/D:\\desk-pet-mobile/g, '<mobile-repo>');
}
function isTextFile(rel) {
  const ext = path.extname(rel).toLowerCase();
  return ext === '.md' || ext === '.js' || ext === '.json' || ext === '.txt' || ext === '.ps1';
}
function sameContent(rel, src, dst) {
  if (!exists(src) || !exists(dst)) return false;
  if (isTextFile(rel) && rel !== '.gitignore') return normText(readText(src)) === normText(readText(dst));
  return hashFile(src) === hashFile(dst);
}
function checkExactTree(label, target, files) {
  for (const rel of files) {
    const a = path.join(ROOT, rel);
    const b = path.join(target, rel);
    if (!exists(b)) { fail(`${label}: 缺少 ${rel}`); continue; }
    if (hashFile(a) !== hashFile(b)) fail(`${label}: 内容不一致 ${rel}`);
  }
}
function checkStagingFile(rel) {
  const a = path.join(ROOT, rel);
  const b = path.join(STAGING_DESKTOP, rel);
  if (!exists(a)) { fail(`staging: desktop/${rel} 在源码中不存在`); return; }
  if (!sameContent(rel, a, b)) fail(`staging: desktop/${rel} 与源码（去敏后）不一致`);
}

// ---------- zip 读取（stored/deflate，足够读取本发布包） ----------
function readZip(zipPath) {
  const buf = fs.readFileSync(zipPath);
  let eocd = -1;
  for (let i = buf.length - 22; i >= Math.max(0, buf.length - 22 - 65535); i--) {
    if (buf.readUInt32LE(i) === 0x06054b50) { eocd = i; break; }
  }
  if (eocd < 0) throw new Error('找不到 ZIP EOCD');
  const count = buf.readUInt16LE(eocd + 10);
  const cdOff = buf.readUInt32LE(eocd + 16);
  let p = cdOff;
  const entries = [];
  for (let n = 0; n < count; n++) {
    if (buf.readUInt32LE(p) !== 0x02014b50) throw new Error('ZIP 中央目录损坏 @' + p);
    const flags = buf.readUInt16LE(p + 8);
    const method = buf.readUInt16LE(p + 10);
    const csize = buf.readUInt32LE(p + 20);
    const nameLen = buf.readUInt16LE(p + 28);
    const extraLen = buf.readUInt16LE(p + 30);
    const commentLen = buf.readUInt16LE(p + 32);
    const localOff = buf.readUInt32LE(p + 42);
    const name = buf.subarray(p + 46, p + 46 + nameLen).toString((flags & 0x800) ? 'utf8' : 'utf8');
    if (!name.endsWith('/')) {
      if (buf.readUInt32LE(localOff) !== 0x04034b50) throw new Error('ZIP 本地头损坏 ' + name);
      const lNameLen = buf.readUInt16LE(localOff + 26);
      const lExtraLen = buf.readUInt16LE(localOff + 28);
      const start = localOff + 30 + lNameLen + lExtraLen;
      const data = buf.subarray(start, start + csize);
      let content;
      if (method === 0) content = data;
      else if (method === 8) content = zlib.inflateRawSync(data);
      else throw new Error('不支持的 ZIP 压缩方式 ' + method + ' @ ' + name);
      entries.push({ name, size: content.length, sha256: sha256(content) });
    }
    p += 46 + nameLen + extraLen + commentLen;
  }
  return entries;
}

const FORBIDDEN = [
  [/\.moc3$/i, '模型 moc3'],
  [/\.model3\.json$/i, '模型 model3.json'],
  [/\.exp3\.json$/i, '表情 exp3.json'],
  [/\.motion3\.json$/i, '动作 motion3.json'],
  [/\.physics3\.json$/i, '物理 physics3.json'],
  [/(^|\/)assets\/tex(\/|$)/, 'assets/tex 贴图'],
  [/(^|\/)settings(?:\.smoke)?\.json$/, 'settings.json'],
  [/(^|\/)state-port\.txt$/, 'state-port.txt'],
  [/(^|\/)pet-state\.txt$/, 'pet-state.txt'],
  [/(^|\/)\.userdata(\/|$)/, '.userdata'],
  [/(^|\/)logs(\/|$)/, 'logs 目录'],
  [/\.log$/i, '.log 日志'],
  [/\.zip$/i, 'zip 包'],
  [/\.apk$/i, 'apk'],
  [/\.(?:tmp|bak)$/i, '临时文件'],
  [/(^|\/)\.git(\/|$)/, '.git'],
];

function main() {
  const srcRenderer = listFiles(path.join(ROOT, 'renderer')).map((f) => 'renderer/' + f);
  const srcTools = listFiles(path.join(ROOT, 'tools')).map((f) => 'tools/' + f);
  const topRuntime = [
    'main.js', 'preload.js', 'preload-story.js', 'package.json', 'LICENSE',
    'THIRD_PARTY_NOTICES.md', 'assets/icon.png', '使用说明.md', '参数说明.md',
  ];
  const runtimeFiles = topRuntime.concat(srcRenderer, srcTools);

  // 1) 两套便携版 / build 的 runtime 精确一致
  for (const p of PORTABLES) {
    const label = p.indexOf('DSH-DeskPet') >= 0 ? '便携版(DSH-DeskPet)' : '便携版(Dplive)';
    if (!exists(p)) { fail(label + ': 目录不存在 ' + p); continue; }
    checkExactTree(label, p, runtimeFiles);
  }
  if (!exists(BUILD)) fail('build: 目录不存在 ' + BUILD);
  else {
    checkExactTree('build', path.join(BUILD, 'resources', 'app'), runtimeFiles);
    const buildFiles = listFiles(BUILD);
    for (const rel of buildFiles) {
      for (const [re, desc] of FORBIDDEN) if (re.test(rel)) fail('build: 含禁止文件(' + desc + '): ' + rel);
    }
  }

  // 2) staging desktop：所有文件来自源码（去敏后）；runtime/tools 不能漏
  for (const rel of listFiles(STAGING_DESKTOP)) checkStagingFile(rel);
  const requiredStaging = [
    'main.js', 'preload.js', 'preload-story.js', 'package.json', 'devserver.js', 'package-lock.json',
    'LICENSE', 'THIRD_PARTY_NOTICES.md', 'README.md', '使用说明.md', '参数说明.md', '开发记录.md',
    '发布与备份.md', '通用开发经验.md', 'assets/icon.png',
  ].concat(srcRenderer.filter((f) => !STAGING_SKIP.has(f)), srcTools);
  for (const rel of requiredStaging) if (!exists(path.join(STAGING_DESKTOP, rel))) fail('staging: 缺少 desktop/' + rel);

  // 3) manifest 与 staging desktop 全量一致
  const manifestTxt = readText(MANIFEST);
  if (!manifestTxt) fail('manifest: 缺失或为空 ' + MANIFEST);
  else {
    const lines = manifestTxt.split(/\r?\n/).filter(Boolean);
    const seen = new Set();
    for (const line of lines) {
      const m = /^([0-9a-f]{64})\s+\*?(.+)$/.exec(line.trim());
      if (!m) { fail('manifest: 行格式异常 ' + line.slice(0, 80)); continue; }
      const rel = m[2];
      if (!rel.startsWith('desktop/')) { fail('manifest: 非 desktop/ 路径 ' + rel); continue; }
      const p = path.join(STAGING_ROOT, rel);
      seen.add(rel);
      if (!exists(p)) fail('manifest: 文件不存在 ' + rel);
      else if (hashFile(p) !== m[1]) fail('manifest: hash 不一致 ' + rel);
    }
    for (const rel of listFiles(STAGING_DESKTOP)) {
      if (!seen.has('desktop/' + rel)) fail('manifest: 未列出 desktop/' + rel);
    }
  }

  // 3b) mobile/ 干净导出 manifest 校验（若存在）
  {
    const MOBILE = path.join(STAGING_ROOT, 'mobile');
    const mmTxt = readText(path.join(MOBILE, 'manifest.sha256'));
    if (!mmTxt) fail('mobile: 缺少 manifest.sha256');
    else {
      const seenM = new Set();
      for (const line of mmTxt.split(/\r?\n/).filter(Boolean)) {
        const m = /^([0-9a-f]{64})\s+\*?(.+)$/.exec(line.trim());
        if (!m) { fail('mobile manifest: 行格式异常 ' + line.slice(0, 80)); continue; }
        const rel = m[2];
        seenM.add(rel);
        const fp = path.join(MOBILE, rel);
        if (!exists(fp)) fail('mobile manifest: 文件不存在 ' + rel);
        else if (hashFile(fp) !== m[1]) fail('mobile manifest: hash 不一致 ' + rel);
        for (const [re, desc] of FORBIDDEN) if (re.test(rel)) fail('mobile: 含禁止文件(' + desc + '): ' + rel);
      }
      for (const rel of listFiles(MOBILE)) {
        if (rel === 'manifest.sha256') continue;
        if (!seenM.has(rel)) fail('mobile manifest: 未列出 ' + rel);
      }
    }
  }

  // 4) zip：与 build 全量一致、顶层目录正确、无禁止文件
  if (!exists(ARTIFACT)) fail('zip: 不存在 ' + ARTIFACT);
  else if (exists(BUILD)) {
    const zipEntries = readZip(ARTIFACT);
    const zipMap = new Map(zipEntries.map((e) => [e.name, e]));
    const buildFiles = listFiles(BUILD);
    const top = 'Dplive-桌面版/';
    for (const e of zipEntries) {
      if (!e.name.startsWith(top)) fail('zip: 顶层路径不是 ' + top + '：' + e.name);
      const rel = e.name.startsWith(top) ? e.name.slice(top.length) : e.name;
      for (const [re, desc] of FORBIDDEN) if (re.test(rel)) fail('zip: 含禁止文件(' + desc + '): ' + e.name);
    }
    for (const rel of buildFiles) {
      const name = top + rel;
      const ze = zipMap.get(name);
      if (!ze) { fail('zip: 缺少文件 ' + name); continue; }
      if (ze.sha256 !== hashFile(path.join(BUILD, rel))) fail('zip: 与 build 内容不一致 ' + name);
    }
    if (zipEntries.length !== buildFiles.length) fail(`zip: 条目数 ${zipEntries.length} != build 文件数 ${buildFiles.length}`);
    for (const extra of ['Dplive.exe', '使用前必读.txt', '第三方声明与许可.txt', 'LICENSE.txt', '版本信息.txt']) {
      if (!zipMap.has(top + extra)) fail('zip: 缺少 ' + top + extra);
    }
  }

  // 5) 根 README / 协调单 的版本、zip size/SHA256
  const zipBuf = exists(ARTIFACT) ? fs.readFileSync(ARTIFACT) : Buffer.alloc(0);
  const zipSha = zipBuf.length ? sha256(zipBuf) : '';
  const zipSizeStr = zipBuf.length ? Number(zipBuf.length).toLocaleString('en-US') : '';
  const rootReadme = readText(path.join(STAGING_ROOT, 'README.md'));
  if (!rootReadme) fail('README: 缺少 staging 根 README');
  else {
    ok(rootReadme.indexOf('Dplive-桌面版-v0.1.2-win64.zip') >= 0, 'README: 缺桌面 zip 文件名');
    ok(rootReadme.indexOf(zipSha) >= 0, 'README: 桌面 zip SHA256 与产物不一致');
    ok(rootReadme.indexOf(zipSizeStr + ' bytes') >= 0, 'README: 桌面 zip 大小与产物不一致');
    ok(rootReadme.indexOf('v' + PHONE.version) >= 0 && rootReadme.indexOf(PHONE.tag) >= 0, 'README: 手机版本不是 ' + PHONE.version);
    ok(rootReadme.indexOf(PHONE.apk) >= 0 && rootReadme.indexOf(PHONE.sha256) >= 0, 'README: 手机 APK 名/SHA256 不是 ' + PHONE.version);
    ok(rootReadme.indexOf(PHONE.sizeStr + ' bytes') >= 0, 'README: 手机 APK 大小与 ' + PHONE.version + ' 记录不一致');
  }
  const coord = readText(path.join(ROOT, 'docs', '双端公开仓库发布协调-2026-12-28.md'));
  if (coord) {
    ok(coord.indexOf(zipSha) >= 0, '协调单: 未记录本次桌面 zip SHA256');
    ok(coord.indexOf(zipSizeStr + ' bytes') >= 0, '协调单: 未记录本次桌面 zip 大小');
  }

  // 输出
  console.log('Dplive release-check');
  console.log('  source : ' + ROOT);
  console.log('  release: ' + RELEASE_ROOT);
  console.log('  zip    : ' + (zipBuf.length ? zipBuf.length + ' bytes  ' + zipSha : '(missing)'));
  console.log('  phone  : v' + PHONE.version + '  ' + PHONE.apk + '  ' + PHONE.sha256);
  if (fails.length) {
    console.log('\n失败 ' + fails.length + ' 项：');
    for (const f of fails) console.log('  ✗ ' + f);
    process.exit(1);
  }
  console.log('\n全部通过：源码 / 两套便携版 / staging / build / zip / README / manifest 一致。');
  process.exit(0);
}
main();
