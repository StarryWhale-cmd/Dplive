# Dplive 桌面版 · 启动器（跟着 启动桌宠.bat 一起用，隐藏窗口运行）
#
# 为什么要它：双击启动失败时 cmd 窗口一闪就没了，什么线索都没有。
# 这里启动后等 8 秒，检查
#   ① 进程还在不在（不在 = Chromium 连 profile 都没建起来）
#   ② 主进程日志里有没有 did-finish-load（没有 = 渲染进程没起来，窗口会是空的）
# 两种失败都会弹窗，并把日志末尾贴出来。
param(
  [string]$AppRoot = '',
  [int]$WaitSeconds = 8
)
$ErrorActionPreference = 'SilentlyContinue'

function Show-Fail([string]$Title, [string]$Message) {
  try {
    Add-Type -AssemblyName System.Windows.Forms
    [System.Windows.Forms.MessageBox]::Show($Message, $Title, 'OK', 'Warning') | Out-Null
  } catch {
    Write-Host $Title
    Write-Host $Message
  }
}

function Get-LogTail([string]$Path, [int]$Chars = 1500) {
  if (-not (Test-Path -LiteralPath $Path)) { return '(没有日志文件)' }
  try {
    $len = [Math]::Min($Chars, (Get-Item -LiteralPath $Path).Length)
    if ($len -le 0) { return '(日志是空的)' }
    $fs = [IO.File]::Open($Path, 'Open', 'Read', 'ReadWrite')
    $fs.Seek(-$len, 'End') | Out-Null
    $buf = New-Object byte[] $len
    $fs.Read($buf, 0, $len) | Out-Null
    $fs.Close()
    return [Text.Encoding]::UTF8.GetString($buf)
  } catch { return '(读日志失败)' }
}

if (-not $AppRoot) { $AppRoot = Split-Path -Parent $PSScriptRoot }
$AppRoot = (Resolve-Path -LiteralPath $AppRoot).Path

$local = $env:LOCALAPPDATA
$portableRoot = Join-Path $local 'Dplive'
$portableExe = Join-Path $portableRoot 'Dplive.exe'
$portableExe2 = Join-Path $portableRoot 'electron.exe'
# 兼容旧名安装（%LOCALAPPDATA%\DSH-DeskPet\DSH桌宠.exe）：新目录没有时自动回退，避免升级后启动器找不到
$legacyRoot = Join-Path $local 'DSH-DeskPet'
$legacyExe = Join-Path $legacyRoot 'DSH桌宠.exe'
$devExe = Join-Path $AppRoot 'node_modules\electron\dist\electron.exe'

if (Test-Path -LiteralPath $portableExe) {
  $exe = $portableExe
  $root = $portableRoot
  $appArgs = @()
} elseif (Test-Path -LiteralPath $portableExe2) {
  $exe = $portableExe2
  $root = $portableRoot
  $appArgs = @()
} elseif (Test-Path -LiteralPath $legacyExe) {
  $exe = $legacyExe
  $root = $legacyRoot
  $appArgs = @()
} elseif (Test-Path -LiteralPath $devExe) {
  $exe = $devExe
  $root = $AppRoot
  $appArgs = @('.')
} else {
  Show-Fail 'Dplive 桌面版找不到程序' @"
没有找到 electron.exe：
  $devExe
也没有找到便携版：
  $portableExe

开发目录请先执行 npm install；
或者双击「打包便携版.bat」装一个独立版本。
"@
  exit 1
}

$userData = Join-Path $root '.userdata'
New-Item -ItemType Directory -Force -Path $userData | Out-Null
$logDir = if (Test-Path -LiteralPath (Join-Path $root 'resources')) { Join-Path $root 'resources\app\logs' } else { Join-Path $root 'logs' }
New-Item -ItemType Directory -Force -Path $logDir | Out-Null
$mainLog = Join-Path $logDir 'main.log'
$chromiumLog = Join-Path $logDir 'chromium.log'

# 不加 --enable-logging：Chromium 会给子进程在「当前目录」留下以 PID 命名的日志垃圾。
# 需要 Chromium 级日志时，用 诊断启动.bat（它会打开并收集）。
$cliArgs = $appArgs + @(
  '--no-sandbox',
  "--user-data-dir=$userData"
)

$p = Start-Process -FilePath $exe -ArgumentList $cliArgs -WorkingDirectory $root -PassThru
Start-Sleep -Seconds $WaitSeconds

if ($p -and $p.HasExited) {
  $tail = Get-LogTail $mainLog 1200
  Show-Fail 'Dplive 桌面版没能启动' @"
桌宠启动后马上退出了（退出码 $($p.ExitCode)）。

最常见的原因：Chromium 建不了自己的 profile / 缓存目录
（DSH 工作区带的权限标签会让普通双击写不动 %APPDATA%）。

处理办法（按顺序试）：
1) 双击「诊断启动.bat」，它会依次试 3 种启动方式并把原因写进「启动诊断.txt」
2) 双击「打包便携版.bat」，装到 $portableRoot 后再启动（最稳）

--- main.log 末尾 ---
$tail

（要看 Chromium 级日志，双击「诊断启动.bat」，它会收集并写进 启动诊断.txt）
"@
  exit 1
}

# 进程活着，再确认渲染进程有没有把页面加载出来
$tail = Get-LogTail $mainLog 4000
if ($tail -notmatch 'did-finish-load') {
  Show-Fail 'Dplive 桌面版窗口可能是空的' @"
主进程起来了，但没等到页面加载完成（did-finish-load）。
窗口可能出现但没有内容，或者是一个空白框。

通常是 WebGL / 渲染进程被环境限制住了，可以先试
「诊断启动.bat」里的第 2、3 种方式（--disable-gpu 软件渲染）。

--- main.log 末尾 ---
$tail
"@
  exit 1
}

exit 0
