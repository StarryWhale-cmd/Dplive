# 收工前状态快照（带 BOM 保存，PS 5.1 才不会把中文读坏）
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
Set-Location -LiteralPath $root
$inst = Join-Path $env:LOCALAPPDATA "Dplive\resources\app"
if (-not (Test-Path -LiteralPath $inst)) {
  $legacyInst = Join-Path $env:LOCALAPPDATA "DSH-DeskPet\resources\app"
  if (Test-Path -LiteralPath $legacyInst) { $inst = $legacyInst }
}

Write-Output "=== 源码 vs 安装版 ==="
$tmp = Join-Path $root "_stamp2"
if (Test-Path $tmp) { Remove-Item -Recurse -Force $tmp }
New-Item -ItemType Directory -Force $tmp | Out-Null
$stamp = & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root "tools\dist-stamp.ps1") -DevRoot $root -InstallApp $inst -OutDir $tmp
Write-Output ("STAMP = " + $stamp)
Remove-Item -Recurse -Force $tmp -ErrorAction SilentlyContinue

Write-Output ""
Write-Output "=== 工作区清洁度 ==="
$junk = @(Get-ChildItem -File | Where-Object { $_.Name -notmatch '\.(bat|js|json|md|png|txt)$' -and $_.Name -ne '.gitignore' })
Write-Output ("顶层多余文件: " + $junk.Count)
$tmpDirs = @(Get-ChildItem -Directory -Force | Where-Object { $_.Name -like '_*' })
Write-Output ("临时目录: " + $tmpDirs.Count)
$procs = @(Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -match 'electron|DSH' })
Write-Output ("残留 electron/DSH 进程: " + $procs.Count)

Write-Output ""
Write-Output "=== 自检 / 冒烟 ==="
$out = & node (Join-Path $root "tools\selftest.js") 2>&1
Write-Output ($out | Select-Object -Last 1)
$steps = @(Select-String -Path (Join-Path $root "tools\smoke-in-renderer.js") -Pattern "step\('")
Write-Output ("冒烟步骤数: " + $steps.Count)

Write-Output ""
Write-Output "=== 文档规模 ==="
Get-ChildItem *.md | Select-Object Name, Length | Format-Table -AutoSize
