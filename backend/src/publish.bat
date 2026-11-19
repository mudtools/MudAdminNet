@echo off
chcp 65001 >nul
setlocal

rem ============================================================
rem RuoYi.Net 后端发布脚本
rem
rem 用法：publish.bat [目标] [配置] [运行时]
rem   目标：api（默认）| worker | gateway | all
rem   配置：Release（默认）| Debug
rem   运行时：可选 RID，如 win-x64、linux-x64；指定后为框架依赖发布
rem
rem 示例：
rem   publish.bat
rem   publish.bat all
rem   publish.bat api Debug
rem   publish.bat api Release win-x64
rem
rem 输出：backend\publish\api、backend\publish\worker、backend\publish\gateway
rem ============================================================

set "SRC=%~dp0"
set "TARGET=%~1"
if "%TARGET%"=="" set "TARGET=api"
set "CONFIG=%~2"
if "%CONFIG%"=="" set "CONFIG=Release"
set "RID=%~3"
set "EXTRA="
if not "%RID%"=="" set "EXTRA=-r %RID% --self-contained false"

echo.
echo 目标：%TARGET%  配置：%CONFIG%  运行时：%RID%

if /I "%TARGET%"=="api" (
    call :publish api "%SRC%RuoYi.Api\RuoYi.Api.csproj"
    if errorlevel 1 goto :failed
    goto :done
)
if /I "%TARGET%"=="worker" (
    call :publish worker "%SRC%..\workers\RuoYi.JobWorker\RuoYi.JobWorker.csproj"
    if errorlevel 1 goto :failed
    goto :done
)
if /I "%TARGET%"=="gateway" (
    call :publish gateway "%SRC%..\gateways\RuoYi.Gateway\RuoYi.Gateway.csproj"
    if errorlevel 1 goto :failed
    goto :done
)
if /I "%TARGET%"=="all" (
    call :publish api "%SRC%RuoYi.Api\RuoYi.Api.csproj"
    if errorlevel 1 goto :failed
    call :publish worker "%SRC%..\workers\RuoYi.JobWorker\RuoYi.JobWorker.csproj"
    if errorlevel 1 goto :failed
    call :publish gateway "%SRC%..\gateways\RuoYi.Gateway\RuoYi.Gateway.csproj"
    if errorlevel 1 goto :failed
    goto :done
)

echo 未知目标：%TARGET%
echo 可用目标：api / worker / gateway / all
goto :failed

:publish
setlocal
echo.
echo [发布] %~1  ^(%~2^)
dotnet publish "%~2" -c %CONFIG% -o "%SRC%..\publish\%~1" %EXTRA% --nologo
if errorlevel 1 (
    echo [失败] %~1 发布出错
    endlocal & exit /b 1
)
echo [完成] %~1
endlocal & exit /b 0

:done
echo.
echo 发布完成，输出目录：%SRC%..\publish
endlocal & exit /b 0

:failed
echo.
echo 发布失败，请检查上方错误信息。
endlocal & exit /b 1
