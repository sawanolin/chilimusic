@echo off
setlocal
chcp 65001 >nul
if not exist "%~dp0chilimusic.exe" exit /b 1
tasklist /FI "IMAGENAME eq chilimusic.exe" /NH | findstr /I /C:"chilimusic.exe" >nul
if not errorlevel 1 (
  echo 请先从系统托盘菜单完全退出正在运行的 chilimusic，再启动新版。
  pause
  exit /b 1
)
set "WH=%USERPROFILE%\Documents\Codex\Windhawk-Bloom\windhawk.exe"
if exist "%WH%" (
  tasklist /FI "IMAGENAME eq windhawk.exe" /NH | findstr /I /C:"windhawk.exe" >nul
  if errorlevel 1 (
    start "" "%WH%" -tray-only
    timeout /t 3 /nobreak >nul
  )
)
start "" "%~dp0chilimusic.exe"

