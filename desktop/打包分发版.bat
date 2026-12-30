@echo off
chcp 936 >nul
setlocal enabledelayedexpansion
cd /d "%~dp0"
set "ELECTRON_RUN_AS_NODE="

rem 从已经装好的 %LOCALAPPDATA%\Dplive 复制一份「干净的分发版」：
rem 去掉你的 profile(.userdata)、日志、你自己的 settings.json、以及本地生成的 2K 贴图。
rem 生成后把这个文件夹压缩发给别人即可。
rem
rem 用法：双击（默认输出到桌面 Dplive-桌面版）
rem       也可以带输出目录：打包分发版.bat "D:\分享\Dplive 桌面版"
set "SRC=%LOCALAPPDATA%\Dplive"
rem 可选第 2 个参数：从别的目录打包（自测 / 从备份恢复后重新出包）
if not "%~2"=="" set "SRC=%~2"
rem 桌面可能被 OneDrive 重定向，用系统 API 取真实桌面路径
set "DESKTOP="
for /f "usebackq delims=" %%d in (`powershell -NoProfile -Command "[Environment]::GetFolderPath('Desktop')"`) do set "DESKTOP=%%d"
if not defined DESKTOP set "DESKTOP=%USERPROFILE%\Desktop"
set "OUT=%DESKTOP%\Dplive-桌面版"
if not "%~1"=="" set "OUT=%~1"

echo ==========================================
echo   Dplive 桌面版 - 准备分发包
echo   来源: %SRC%
echo   输出: %OUT%
echo ==========================================
echo.

if not exist "%SRC%\Dplive.exe" (
  echo [X] 没找到已安装的桌宠：%SRC%\Dplive.exe
  echo     先双击「打包便携版.bat」装一次，再运行本脚本。
  pause
  exit /b 1
)

if exist "%OUT%" (
  echo 清空旧的输出目录…
  rd /s /q "%OUT%" 2>nul
)
mkdir "%OUT%" 2>nul

echo [1/4] 复制（排除 .userdata / logs / settings.json / assets\tex）…
robocopy "%SRC%" "%OUT%" /E /XD "%SRC%\.userdata" "%SRC%\resources\app\logs" "%SRC%\resources\app\assets\tex" /XF "%SRC%\resources\app\settings.json" "%SRC%\resources\app\state-port.txt" "%SRC%\resources\app\pet-state.txt" /NFL /NDL /NJH /NJS /NP >nul
if errorlevel 8 (
  echo [X] 复制失败（robocopy errorlevel=%errorlevel%）
  pause
  exit /b 1
)

echo [2/4] 补充分发资料（使用前必读 / 第三方声明 / 版本信息）…
set "DEV=%~dp0"
if "%DEV:~-1%"=="\" set "DEV=%DEV:~0,-1%"
set "INSTAPP=%SRC%\resources\app"

rem 收件人最需要看的说明，放根目录
if exist "%DEV%\tools\dist-readme.txt" (
  copy /y "%DEV%\tools\dist-readme.txt" "%OUT%\使用前必读.txt" >nul
) else (
  echo    注意：没找到 tools\dist-readme.txt，跳过「使用前必读」
)
rem 第三方许可（Live2D Core 的再发行要求）
if exist "%INSTAPP%\THIRD_PARTY_NOTICES.md" (
  copy /y "%INSTAPP%\THIRD_PARTY_NOTICES.md" "%OUT%\第三方声明与许可.txt" >nul
) else (
  echo [X] 安装版里没有 THIRD_PARTY_NOTICES.md —— 说明这个安装版是旧版本。
  echo     Live2D Cubism Core 的许可要求必须随应用提供第三方声明，所以不能生成。
  echo     请先退出桌宠、重跑「打包便携版.bat」，再回来生成分发版。
  pause
  exit /b 1
)
rem 本项目自身许可（PolyForm Noncommercial 1.0.0）
if exist "%DEV%\LICENSE" (
  copy /y "%DEV%\LICENSE" "%OUT%\LICENSE.txt" >nul
) else (
  echo [X] 源码根目录没有 LICENSE —— 不能生成缺少自身许可的分发包。
  pause
  exit /b 1
)


rem 版本信息 + 检查安装版是不是比源码旧（旧了就别发）
set "STAMP="
for /f "usebackq delims=" %%r in (`powershell -NoProfile -ExecutionPolicy Bypass -File "%DEV%\tools\dist-stamp.ps1" -DevRoot "%DEV%" -InstallApp "%INSTAPP%" -OutDir "%OUT%"`) do set "STAMP=%%r"

if defined STAMP (
  if "%STAMP:~0,5%"=="STALE" (
    echo.
    echo [!] 安装版比源码旧了（%STAMP%）—— 现在这个包不是你最新的代码。
    echo     建议先退出桌宠、重跑「打包便携版.bat」，再回来重新生成分发版。
    echo.
    set /p GO="仍然用旧代码生成？(Y/N) "
    if /i not "%GO%"=="Y" (
      echo 已取消。请先重跑「打包便携版.bat」。
      pause
      exit /b 1
    )
  ) else (
    echo    安装版是最新的
  )
)

echo [3/4] 合规校验…
rem 不该有的：模型文件 / 本地生成的贴图 / 个人配置
set "BADF="
if exist "%OUT%\resources\app\assets\tex" set "BADF=1"
if exist "%OUT%\resources\app\settings.json" set "BADF=1"
if exist "%OUT%\.userdata" set "BADF=1"
for /f "delims=" %%f in ('dir /b /s "%OUT%\*.moc3" 2^>nul') do set "BADF=1"
for /f "delims=" %%f in ('dir /b /s "%OUT%\*.model3.json" 2^>nul') do set "BADF=1"
rem 该有的：说明 / 许可 / 版本信息
set "BADM="
if not exist "%OUT%\使用前必读.txt" set "BADM=1"
if not exist "%OUT%\第三方声明与许可.txt" set "BADM=1"
if not exist "%OUT%\LICENSE.txt" set "BADM=1"
if not exist "%OUT%\版本信息.txt" set "BADM=1"
if defined BADF (
  echo [X] 分发版里混进了不该有的东西（模型 / 贴图 / 个人配置），已中止。
  pause
  exit /b 1
)
if defined BADM (
  echo [X] 分发版缺文件（使用前必读 / 第三方声明 / 版本信息），已中止。
  pause
  exit /b 1
)
echo    干净：无模型、无贴图、无个人配置；说明/许可/版本信息齐全

echo [4/4] 统计体积…
set "OUTENV=%OUT%"
for /f "usebackq" %%s in (`powershell -NoProfile -Command "'{0:N0}' -f ((Get-ChildItem -LiteralPath $env:OUTENV -Recurse -File | Measure-Object Length -Sum).Sum/1MB)"`) do set "SIZE=%%s"

echo.
echo ==========================================
echo  [OK] 分发包准备好了：%OUT%
echo       大小约 %SIZE% MB
echo       内含：使用前必读.txt / 第三方声明与许可.txt / 版本信息.txt
echo.
echo  下一步：
echo    1. 把「Dplive-桌面版」整个文件夹压缩成 zip/7z
echo    2. 发给别人；对方解压后双击 Dplive.exe
echo    3. 对方第一次启动会弹「选择皮套文件夹」，
echo       让他自己去模型作者的发布页下载模型、解压后再选
echo    4. 千万别把模型文件夹一起打包（授权禁止重新分发模型文件）
echo ==========================================
echo.
set /p OPEN="现在打开输出目录看看？(Y/N) "
if /i "%OPEN%"=="Y" start "" "%OUT%"
pause
