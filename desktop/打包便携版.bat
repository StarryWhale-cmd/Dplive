@echo off
chcp 936 >nul
setlocal enabledelayedexpansion
cd /d "%~dp0"
set "ELECTRON_RUN_AS_NODE="
set "SRC=%~dp0"
if "%SRC:~-1%"=="\" set "SRC=%SRC:~0,-1%"

rem 把桌宠打包成一个独立目录（便携版），默认装到 %LOCALAPPDATA%\Dplive。
rem 为什么要装到外面：DSH 工作区里的文件带着「低完整性 + 拒绝删除子项」的继承 ACE，
rem 从那里双击 electron.exe，普通权限写不动 Chromium 的 profile → 闪退（必须管理员才行）。
rem
rem 用法：双击（默认 %LOCALAPPDATA%\Dplive）
rem       也可以带目标目录：打包便携版.bat "D:\Tools\Dplive 桌面版"
set "TARGET=%LOCALAPPDATA%\Dplive"
if not "%~1"=="" set "TARGET=%~1"
set "MKSHORTCUT=1"
if /i not "%TARGET%"=="%LOCALAPPDATA%\Dplive" set "MKSHORTCUT="
rem 旧名安装（%LOCALAPPDATA%\DSH-DeskPet）的数据迁移：仅默认新目录、且新目录还没 profile 时执行一次
set "OLD=%LOCALAPPDATA%\DSH-DeskPet"
if /i "%TARGET%"=="%LOCALAPPDATA%\Dplive" if not exist "%TARGET%\.userdata" if exist "%OLD%\.userdata" (
  echo [迁移] 检测到旧版数据，迁移设置/聊天记录/图片库到新目录…
  if not exist "%TARGET%\.userdata" mkdir "%TARGET%\.userdata"
  if exist "%OLD%\.userdata\data" robocopy "%OLD%\.userdata\data" "%TARGET%\.userdata\data" /E /NFL /NDL /NJH /NJS /NP >nul
  if exist "%OLD%\.userdata\story-img" robocopy "%OLD%\.userdata\story-img" "%TARGET%\.userdata\story-img" /E /NFL /NDL /NJH /NJS /NP >nul
  if exist "%OLD%\.userdata\tex2k" robocopy "%OLD%\.userdata\tex2k" "%TARGET%\.userdata\tex2k" /E /NFL /NDL /NJH /NJS /NP >nul
  if not exist "%TARGET%\resources\app" mkdir "%TARGET%\resources\app"
  if exist "%OLD%\resources\app\settings.json" if not exist "%TARGET%\resources\app\settings.json" copy /y "%OLD%\resources\app\settings.json" "%TARGET%\resources\app\settings.json" >nul
  if exist "%OLD%\resources\app\备忘录.md" if not exist "%TARGET%\resources\app\备忘录.md" copy /y "%OLD%\resources\app\备忘录.md" "%TARGET%\resources\app\备忘录.md" >nul
)
set "DIST=%SRC%\node_modules\electron\dist"

echo ==========================================
echo   Dplive 桌面版 - 打包便携版
echo   源目录:   %SRC%
echo   目标目录: %TARGET%
echo ==========================================
echo.

if not exist "%DIST%\electron.exe" (
  echo [X] 找不到 %DIST%\electron.exe，请先 npm install
  pause
  exit /b 1
)

echo [1/5] 复制 Electron 运行时（约 250MB，第一次要等十几秒）…
robocopy "%DIST%" "%TARGET%" /E /NFL /NDL /NJH /NJS /NP >nul
if errorlevel 8 (
  echo [X] 复制运行时失败（robocopy errorlevel=%errorlevel%）
  pause
  exit /b 1
)

echo [2/5] 复制应用文件…
set "APPDIR=%TARGET%\resources\app"
rem 重装时先把用户数据捞出来（否则 settings.json / 备忘录.md 会被一起删掉）
set "KEEP=%TEMP%\dplive-desktop-keep"
if exist "%KEEP%" rd /s /q "%KEEP%"
mkdir "%KEEP%" 2>nul
if exist "%APPDIR%\settings.json" copy /y "%APPDIR%\settings.json" "%KEEP%\settings.json" >nul
if exist "%APPDIR%\备忘录.md" copy /y "%APPDIR%\备忘录.md" "%KEEP%\备忘录.md" >nul
if exist "%APPDIR%" rd /s /q "%APPDIR%"
mkdir "%APPDIR%" 2>nul
copy /y "%SRC%\main.js" "%APPDIR%\main.js" >nul
copy /y "%SRC%\preload.js" "%APPDIR%\preload.js" >nul
copy /y "%SRC%\preload-story.js" "%APPDIR%\preload-story.js" >nul
copy /y "%SRC%\package.json" "%APPDIR%\package.json" >nul
robocopy "%SRC%\renderer" "%APPDIR%\renderer" /E /NFL /NDL /NJH /NJS /NP >nul
rem assets\tex 是从模型降采样出来的贴图，属于模型资源，授权不允许随程序分发 → 排除
robocopy "%SRC%\assets" "%APPDIR%\assets" /E /XD "%SRC%\assets\tex" /NFL /NDL /NJH /NJS /NP >nul
robocopy "%SRC%\tools" "%APPDIR%\tools" /E /NFL /NDL /NJH /NJS /NP >nul
if exist "%SRC%\使用说明.md" copy /y "%SRC%\使用说明.md" "%APPDIR%\使用说明.md" >nul
if exist "%SRC%\参数说明.md" copy /y "%SRC%\参数说明.md" "%APPDIR%\参数说明.md" >nul
rem 第三方许可（Live2D Cubism Core 作为"可再发行代码"必须随应用提供）
if exist "%SRC%\THIRD_PARTY_NOTICES.md" copy /y "%SRC%\THIRD_PARTY_NOTICES.md" "%APPDIR%\THIRD_PARTY_NOTICES.md" >nul
if exist "%SRC%\LICENSE" copy /y "%SRC%\LICENSE" "%APPDIR%\LICENSE" >nul
rem 把用户数据放回去
if exist "%KEEP%\settings.json" copy /y "%KEEP%\settings.json" "%APPDIR%\settings.json" >nul
if exist "%KEEP%\备忘录.md" copy /y "%KEEP%\备忘录.md" "%APPDIR%\备忘录.md" >nul
if exist "%KEEP%" rd /s /q "%KEEP%"

rem 主进程运行期只额外需要 fzstd（pixi/live2d 都在 renderer\vendor 里，是静态文件）
if exist "%SRC%\node_modules\fzstd" (
  robocopy "%SRC%\node_modules\fzstd" "%APPDIR%\node_modules\fzstd" /E /NFL /NDL /NJH /NJS /NP >nul
) else (
  echo    注意：没找到 node_modules\fzstd，DSH 状态桥会失效（其余功能正常）
)

echo [3/5] 改可执行文件名 + 建 profile 目录…
if exist "%TARGET%\electron.exe" (
  if exist "%TARGET%\Dplive.exe" del /q "%TARGET%\Dplive.exe" >nul 2>&1
  ren "%TARGET%\electron.exe" "Dplive.exe"
)
if not exist "%TARGET%\.userdata" mkdir "%TARGET%\.userdata"

echo [4/5] 装完自检…
set "BAD="
if not exist "%TARGET%\Dplive.exe" set "BAD=1"
if not exist "%APPDIR%\main.js" set "BAD=1"
if not exist "%APPDIR%\package.json" set "BAD=1"
if not exist "%APPDIR%\renderer\index.html" set "BAD=1"
if not exist "%APPDIR%\renderer\vendor\pixi.min.js" set "BAD=1"
if not exist "%APPDIR%\renderer\ui-store.js" set "BAD=1"
if not exist "%APPDIR%\renderer\story.html" set "BAD=1"
if not exist "%APPDIR%\preload-story.js" set "BAD=1"
if not exist "%APPDIR%\THIRD_PARTY_NOTICES.md" set "BAD=1"
if not exist "%APPDIR%\LICENSE" set "BAD=1"
if defined BAD (
  echo [X] 装出来是空的，缺少关键文件。请把这个窗口的内容发回来。
  pause
  exit /b 1
)
rem 授权检查：安装包里不能有模型文件（.moc3 / .model3.json / 降采样贴图）
set "BADMODEL="
if exist "%APPDIR%\*.moc3" set "BADMODEL=1"
if exist "%APPDIR%\*.model3.json" set "BADMODEL=1"
if exist "%APPDIR%\assets\tex\texture_00.png" set "BADMODEL=1"
if defined BADMODEL (
  echo [X] 安装目录里出现了模型文件/贴图 —— 模型授权不允许随程序分发，请删掉后重试。
  pause
  exit /b 1
)
echo    关键文件齐全，且不含模型资源（合规）

echo [5/5] 建桌面快捷方式…
if defined MKSHORTCUT (
  set "LNK_TARGET=%TARGET%\Dplive.exe"
  set "LNK_WORKDIR=%TARGET%"
  set "LNK_ARGS=--no-sandbox --user-data-dir=%TARGET%\.userdata"
  powershell -NoProfile -ExecutionPolicy Bypass -Command "$ws = New-Object -ComObject WScript.Shell; $d = [Environment]::GetFolderPath('Desktop'); $lnk = $ws.CreateShortcut((Join-Path $d 'Dplive 桌面版.lnk')); $lnk.TargetPath = $env:LNK_TARGET; $lnk.WorkingDirectory = $env:LNK_WORKDIR; $lnk.Arguments = $env:LNK_ARGS; $lnk.IconLocation = $env:LNK_TARGET; $lnk.Description = 'Dplive 桌面版'; $lnk.Save(); Write-Host ('  -> ' + (Join-Path $d 'Dplive 桌面版.lnk'))"
) else (
  echo    跳过桌面快捷方式（目标不是默认安装位置）
)

echo.
echo ==========================================
echo  [OK] 装好了：%TARGET%\Dplive.exe
echo.
echo  【注意】这个安装包「不含皮套（模型）」—— 模型作者的授权明确禁止重新分发模型文件。
echo      发给别人时只发这个文件夹；对方需要自己从作者发布页下载模型，
echo      解压后在程序里点「选择皮套文件夹」。
echo      公开使用内容时请注明：模型 DeepSeek-chan（大肥鱼）· 原画及拆分 神宫凉子 · Live2D 建模 霓虹猫_NeonNeko
if defined MKSHORTCUT echo       桌面快捷方式「Dplive 桌面版」也建好了，以后双击那个（不需要管理员）。
echo       装完这个窗口可以直接关掉。
echo ==========================================
echo.
set /p GO="现在启动试试？(Y/N) "
if /i "%GO%"=="Y" (
  start "" "%TARGET%\Dplive.exe" --no-sandbox --user-data-dir="%TARGET%\.userdata"
)
pause
