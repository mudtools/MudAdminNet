@echo off
rem Thin launcher for run.ps1 (double-click friendly; bypasses the
rem execution policy for this local script only). The ps1 holds all logic.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0run.ps1"
set "EC=%ERRORLEVEL%"
pause
exit /b %EC%
