@echo off
cd /d "%~dp0"
.\publish\Debug\api\MudAdmin.Api.exe --environment Local
pause
