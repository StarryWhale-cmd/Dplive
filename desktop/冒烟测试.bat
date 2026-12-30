@echo off
chcp 936 >nul
cd /d "%~dp0"
set "ELECTRON_RUN_AS_NODE="

rem 冒烟测试：自动把面板/使用说明/滑杆/开关/表情/动作/DSH 状态/悬停/持久化全点一遍，
rem 结果写 debug\smoke.json，截图写 debug\01-idle.png … 08-final.png，跑完自动退出。
rem 注意：会弹出一个桌宠窗口，是正常的。
set "PET_SMOKE=1"
set "PET_SMOKE_DELAY=8000"
set "PET_USERDATA=%~dp0.userdata-smoke"
if not exist "logs" mkdir "logs"
if not exist "debug" mkdir "debug"
if exist "debug\smoke.json" del /q "debug\smoke.json"

echo ==========================================
echo   Dplive 桌面版 - 冒烟测试（约 30 秒）
echo   跑完自动退出，结果在 debug\smoke.json
echo ==========================================
echo.

".\node_modules\electron\dist\electron.exe" . --no-sandbox --user-data-dir="%~dp0.userdata-smoke"

echo.
if not exist "debug\smoke.json" (
  echo [X] 没生成 debug\smoke.json —— 看 logs\main.log 和 logs\chromium.log
  echo     如果连窗口都没出现，先跑「诊断启动.bat」
  pause
  exit /b 1
)
echo === 测试结果（ok=true 表示全过）===
powershell -NoProfile -Command "Get-Content 'debug\smoke.json' -Encoding UTF8"
echo.
echo 截图：debug\01-idle.png … debug\08-final.png
echo 结果已经写进文件，这个窗口可以直接关掉（按任意键也行）。
pause
