@echo off
chcp 936 >nul
cd /d "%~dp0"

rem DSH 会话环境里会带这个变量，会让 electron.exe 退化成纯 Node（见开发记录坑 2）
set "ELECTRON_RUN_AS_NODE="

rem 带调试端口 9222（Chromium CDP，只监听 127.0.0.1）启动：排障 / 自动化用。
rem 正常启动（启动桌宠.bat）默认不开这个端口（见开发记录 §132、§133）。
set "PET_DEBUG_PORT=9222"

if not exist "%~dp0tools\launch.ps1" (
  echo [X] 缺少 tools\launch.ps1，请重新拷贝完整目录
  pause
  exit /b 1
)

start "" /b powershell -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File "%~dp0tools\launch.ps1" -AppRoot "%~dp0"
exit /b 0
