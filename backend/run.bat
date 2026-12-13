@echo off
setlocal

rem Publish output is layered by TFM (publish\<Config>\<TFM>\api), so net10.0 is required.
set "API_DIR=%~dp0publish\Debug\net10.0\api"

rem Dev-only field-encryption key (UTF-8 32 bytes), same value as
rem appsettings.Shared.Development.json. Published output never ships dev config,
rem so local runs must inject it via env var or startup self-check aborts
rem (Encryption:Enabled=true but Encryption:Password is empty).
set "Encryption__Password=mudadmin-encrypt-key-0123456789a"

rem Dev-only JWT signing key (>=32 bytes), same value as appsettings.Shared.Development.json.
rem The JWT bearer handler is built on first request; without a valid key every request
rem (including [AllowAnonymous] /install/* used by the install wizard) fails HTTP 500.
set "Jwt__IssuerSigningKey=dev-only-jwt-signing-key-do-not-use-in-production-0123456789"

if not exist "%API_DIR%\MudAdmin.Api.exe" (
    echo [ERROR] Publish output not found: %API_DIR%\MudAdmin.Api.exe
    echo Please run publish.bat first.
    pause
    exit /b 1
)

rem Run from the api directory so the host content root resolves there
rem (appsettings.json, Oss:RootPath, appsettings.Install.json all live there).
cd /d "%API_DIR%"
.\MudAdmin.Api.exe --environment Local
pause
