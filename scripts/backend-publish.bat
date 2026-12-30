@echo off
rem Thin launcher for backend-publish.ps1 (double-click friendly; bypasses the
rem execution policy for this local script only). The ps1 holds all logic
rem and accepts both the old /switch style and the new -Switch style.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0backend-publish.ps1" %*
set "EC=%ERRORLEVEL%"
pause
exit /b %EC%
