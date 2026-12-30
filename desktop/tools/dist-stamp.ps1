param(
  [string]$DevRoot = '',
  [string]$InstallApp = '',
  [string]$OutDir = ''
)
$ErrorActionPreference = 'SilentlyContinue'

$files = @('main.js', 'preload.js', 'renderer\app.js', 'renderer\ui-store.js', 'renderer\index.html')
$stale = 0
$rows = @()
foreach ($f in $files) {
  $a = Join-Path $DevRoot $f
  $b = Join-Path $InstallApp $f
  if ((Test-Path -LiteralPath $a) -and (Test-Path -LiteralPath $b)) {
    $ta = (Get-Item -LiteralPath $a).LastWriteTime
    $tb = (Get-Item -LiteralPath $b).LastWriteTime
    if ($ta -gt $tb.AddSeconds(2)) { $stale++ }
    $rows += ('  {0,-22} 源码 {1:yyyy-MM-dd HH:mm}   安装 {2:yyyy-MM-dd HH:mm}' -f $f, $ta, $tb)
  } else {
    $rows += ('  {0,-22} 缺失' -f $f)
    $stale++
  }
}

$lines = @()
$lines += 'Dplive 桌面版 · 分发版'
$lines += ('构建时间: ' + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'))
$lines += ('安装来源: ' + ($InstallApp -replace '(?i)^.*\\AppData\\Local\\', '%LOCALAPPDATA%\'))
$lines += ''
$lines += '程序文件时间对比（源码 vs 安装版）:'
$lines += $rows
$lines += ''
$lines += '本分发包不含皮套（模型）。模型请自行前往作者原始发布页下载，'
$lines += '完整解压后在程序里点「选择皮套文件夹」。'
$lines += ''
$lines += '署名: 模型 DeepSeek-chan（大肥鱼）· 原画及拆分 神宫凉子 · Live2D 建模 霓虹猫_NeonNeko'
if ($OutDir) {
  $out = Join-Path $OutDir '版本信息.txt'
  [IO.File]::WriteAllLines($out, $lines, (New-Object Text.UTF8Encoding($true)))
}

if ($stale -gt 0) { Write-Output ('STALE:' + $stale) } else { Write-Output 'OK' }
