@echo off
chcp 936 >nul
setlocal enabledelayedexpansion
cd /d "%~dp0"
set "ELECTRON_RUN_AS_NODE="
set "EXE=%~dp0node_modules\electron\dist\electron.exe"
set "REPORT=%~dp0启动诊断.txt"
set "APP=%~dp0"
if "%APP:~-1%"=="\" set "APP=%APP:~0,-1%"
set "MLOG=%APP%\logs\main.log"
set "CLOG=%APP%\logs\chromium.log"

echo ==========================================
echo   Dplive 桌面版 - 启动诊断
echo   依次试 3 种启动方式，结果写进「启动诊断.txt」
echo   窗口出现前请勿关闭本窗口（每种等 7 秒）
echo ==========================================
echo.

if not exist "logs" mkdir "logs"
if not exist ".userdata" mkdir ".userdata"

> "%REPORT%" echo === Dplive 桌面版 启动诊断 ===
>>"%REPORT%" echo 时间: %DATE% %TIME%
>>"%REPORT%" echo 目录: %CD%
>>"%REPORT%" echo 程序: %EXE%
if exist "%EXE%" (
  for /f "delims=" %%v in ('"%EXE%" --version 2^>^&1') do >>"%REPORT%" echo 版本: %%v
) else (
  >>"%REPORT%" echo [X] electron.exe 不存在
)
>>"%REPORT%" echo.
>>"%REPORT%" echo --- 完整性标签（出现 Low Mandatory Level = 被 DSH 打了低完整性）---
icacls "%EXE%" >>"%REPORT%" 2>&1
>>"%REPORT%" echo.
>>"%REPORT%" echo --- profile 目录是否可写 ---
echo test> ".userdata\_wtest.txt" 2>nul
if exist ".userdata\_wtest.txt" (
  >>"%REPORT%" echo 可写
  del ".userdata\_wtest.txt" >nul 2>&1
) else (
  >>"%REPORT%" echo 不可写 ← 这个就是启动失败的原因
)
>>"%REPORT%" echo.

set "BT=1"
call :attempt "尝试1/3：no-sandbox + profile 放应用目录" ". --no-sandbox"
if "%BT%"=="0" goto :done
call :attempt "尝试2/3：软件渲染（不建 GPU 进程）" ". --no-sandbox --disable-gpu"
if "%BT%"=="0" goto :done
call :attempt "尝试3/3：纯软件渲染 + 关掉合成器" ". --no-sandbox --disable-gpu --disable-gpu-compositing --disable-software-rasterizer"
if "%BT%"=="0" goto :done

rem Chromium 子进程会用 --enable-logging 在当前目录留下「纯数字（PID）」日志文件，顺手删掉
for /f "delims=" %%f in ('dir /b /a-d 2^>nul ^| findstr /r "^[0-9][0-9]*$"') do del /q "%%f" >nul 2>&1

>>"%REPORT%" echo === 三种方式全部失败 ===
>>"%REPORT%" echo --- logs\main.log 末尾 40 行 ---
>>"%REPORT%" echo --- logs\main.log 末尾 40 行 ---
powershell -NoProfile -Command "if (Test-Path $env:MLOG) { Get-Content $env:MLOG -Tail 40 -Encoding UTF8 }" >>"%REPORT%" 2>&1
>>"%REPORT%" echo --- logs\chromium.log 末尾 40 行 ---
powershell -NoProfile -Command "if (Test-Path $env:CLOG) { Get-Content $env:CLOG -Tail 40 -Encoding UTF8 }" >>"%REPORT%" 2>&1
echo.
echo [X] 三种方式都没起来。诊断已写入「启动诊断.txt」
echo     把那个文件发给我，就能继续查。
pause
exit /b 1

:attempt
echo.
echo [%~1]
>>"%REPORT%" echo [尝试] %~1
set "UD=%APP%\.userdata"
set "ARGS=%~2 --user-data-dir=""%UD%"" --enable-logging --log-file=""%APP%\logs\chromium.log"""
start "" "%EXE%" %ARGS%
ping -n 8 127.0.0.1 >nul
tasklist /fi "imagename eq electron.exe" 2>nul | find /i "electron.exe" >nul
if errorlevel 1 (
  echo    失败：进程 7 秒内就退出了
  >>"%REPORT%" echo   -^> 失败（进程已退出），Chromium 日志末尾：
  powershell -NoProfile -Command "if (Test-Path $env:CLOG) { Get-Content $env:CLOG -Tail 12 -Encoding UTF8 }" >>"%REPORT%" 2>&1
  set "BT=1"
) else (
  echo    成功：进程还在跑，桌宠应该已经出现在屏幕右下角
  >>"%REPORT%" echo   -^> 成功
  set "BT=0"
)
exit /b 0

:done
>>"%REPORT%" echo.
>>"%REPORT%" echo === 结论：已经启动成功 ===
>>"%REPORT%" echo 如果以后又闪退，先跑这个脚本，把「启动诊断.txt」发出来。
echo.
echo [OK] 启动成功。诊断文件：%REPORT%
echo      以后直接双击「启动桌宠.bat」就行。
pause
exit /b 0
