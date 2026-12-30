@echo off
chcp 65001 >nul
setlocal
set "PS_SCRIPT=%~dp0frontend-build-package.ps1"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%PS_SCRIPT%" %*
set "BUILD_RC=%ERRORLEVEL%"
endlocal & exit /b %BUILD_RC%
