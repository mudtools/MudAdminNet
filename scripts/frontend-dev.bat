@echo off
chcp 65001 >nul
setlocal
set "PS_SCRIPT=%~dp0frontend-dev.ps1"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%PS_SCRIPT%" %*
set "DEV_RC=%ERRORLEVEL%"
endlocal & exit /b %DEV_RC%
