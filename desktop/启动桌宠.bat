@echo off
chcp 936 >nul
cd /d "%~dp0"

rem DSH 会话环境里会带这个变量，会让 electron.exe 退化成纯 Node（见开发记录坑 2）
set "ELECTRON_RUN_AS_NODE="

rem 真正的启动逻辑在 tools\launch.ps1：
rem   · 优先启动 %LOCALAPPDATA%\Dplive 下的便携版
rem   · 否则就近启动本目录的开发版（profile 放 .userdata，避开 %APPDATA% 写不动的问题）
rem   · 启动后等 8 秒确认进程还活着、页面真的加载了，失败会弹窗贴日志
rem 这里用 start /b 把 powershell 甩到后台，双击时不会留下黑窗口。
if not exist "%~dp0tools\launch.ps1" (
  echo [X] 缺少 tools\launch.ps1，请重新拷贝完整目录
  pause
  exit /b 1
)

start "" /b powershell -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File "%~dp0tools\launch.ps1" -AppRoot "%~dp0"
exit /b 0
