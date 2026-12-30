@echo off
rem Thin launcher for backend-run-api.ps1 (double-click friendly; bypasses the
rem execution policy for this local script only). The ps1 holds all logic.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0backend-run-api.ps1"
set "EC=%ERRORLEVEL%"
pause
exit /b %EC%
