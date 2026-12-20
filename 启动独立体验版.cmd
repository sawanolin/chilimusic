@echo off
setlocal
if exist "%~dp0.local\dotnet\dotnet.exe" set "DOTNET_ROOT=%~dp0.local\dotnet"
set "CHILIMUSIC_DATA=%~dp0.local\player-preview"
set "PREVIEW=%~dp0release\local-preview\app"
if not exist "%PREVIEW%\chilimusic.exe" (
    pwsh.exe -NoProfile -File "%~dp0tools\build.ps1" -OutputDirectory "%PREVIEW%"
    if errorlevel 1 exit /b 1
)
start "" /D "%PREVIEW%" "%PREVIEW%\chilimusic.exe" --qa-preview
