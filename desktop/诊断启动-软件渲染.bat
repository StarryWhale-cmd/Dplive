@echo off
chcp 936 >nul
cd /d "%~dp0"
set "ELECTRON_RUN_AS_NODE="
set "PET_SOFTWARE_GL=1"
if not exist "logs" mkdir "logs"

echo ==========================================
echo   Dplive ×ÀÃæ°æ - Õï¶ÏÆô¶¯£¨Èí¼þäÖÈ¾ + --no-sandbox£©
echo ==========================================
echo.

if not exist ".\node_modules\electron\dist\electron.exe" (
  echo [X] ÕÒ²»µ½ electron.exe£¬ÇëÏÈ npm install
  pause
  exit /b 1
)

".\node_modules\electron\dist\electron.exe" . --no-sandbox > "logs\launch-swgl.log" 2>&1
set RC=%ERRORLEVEL%

echo === ÍË³öÂë = %RC% ===
type "logs\launch-swgl.log" 2>nul
echo --- main.log ---
type "logs\main.log" 2>nul
echo.
pause
