@echo off
setlocal EnableExtensions EnableDelayedExpansion

rem 先把控制台切到 GBK（936，与文件编码一致）再读取下方中文，脚本结束前恢复原代码页
for /f "tokens=2 delims=:" %%C in ('chcp') do set "OLD_CODEPAGE=%%C"
set "OLD_CODEPAGE=%OLD_CODEPAGE: =%"
chcp 936 >nul

rem ============================================================================
rem  MudAdmin 项目发布脚本（Windows / cmd）
rem
rem  【编码要求】本文件必须以 GBK（代码页 936 / 记事本中的 ANSI）保存，不要转成 UTF-8：
rem  cmd 解析批处理时按字节流做 DBCS 双字节配对，UTF-8 汉字（3 字节，多落在
rem  0x81-0xFE 前导字节区间）会把行尾的 CR 吞进配对里，导致行边界错乱，
rem  echo 的中段被拆出来当成命令执行；GBK 与该配对逻辑天然匹配，无此问题。
rem
rem  用法：
rem    publish.bat                              发布 Release（框架依赖），一次发布 net10.0 与 net11.0 两个目标框架
rem    publish.bat Debug                        发布 Debug 配置
rem    publish.bat Release win-x64              指定运行时标识发布（仍为框架依赖）
rem    publish.bat Release win-x64 /self-contained  自包含发布（目标机无需装 .NET）
rem    publish.bat Release /clean               先清空输出目录再发布
rem    publish.bat Release /frontend            同时构建后台前端到 publish\<配置>\<目标框架>\web
rem    publish.bat /help                        查看帮助
rem
rem  输出目录按 配置\目标框架[\运行时标识] 分层（如 publish\Release\net10.0\win-x64），
rem  不同目标框架与运行时平台的产物互不覆盖。
rem  只需发布单个目标框架时：set PUBLISH_TFM=net10.0 或 net11.0 后再执行。
rem
rem  发布内容：api（MudAdmin.Api）、jobworker（MudAdmin.JobWorker）、aiworker（MudAdmin.AiWorker）、
rem  mergedworker（MudAdmin.Worker，合并执行端）
rem  执行端二选一部署：mergedworker 与 jobworker + aiworker 是同一套调度语义的两种形态，
rem  同时运行会重复触发任务，部署时只能选其中一种。
rem  不发布 hosts\MudAdmin.AppHost：它是 Aspire 本地编排宿主，仅供开发/联调使用。
rem
rem  输出目录按增量覆盖写入，默认不删除旧文件，避免误删运维放置的
rem  appsettings.Production.json、appsettings.Install.json、logs、upload 等；
rem  仅在显式传入 /clean 时才会移除对应宿主的整个输出目录。
rem ============================================================================

set "SCRIPT_DIR=%~dp0"
set "CONFIG="
set "RID="
set "DO_CLEAN="
set "SELF_CONTAINED="
set "WITH_FRONTEND="

if /I "%~1"=="/help" goto :usage
if /I "%~1"=="-h" goto :usage
if /I "%~1"=="/?" goto :usage

rem —— 参数解析：前两个非斜杠参数为 配置 与 运行时标识，其余为开关 ——
if not "%~1"=="" for %%A in (%*) do (
    if /I "%%~A"=="/clean" (
        set "DO_CLEAN=1"
    ) else if /I "%%~A"=="/self-contained" (
        set "SELF_CONTAINED=1"
    ) else if /I "%%~A"=="/frontend" (
        set "WITH_FRONTEND=1"
    ) else if /I "%%~A"=="/help" (
        goto :usage
    ) else if "!CONFIG!"=="" (
        set "CONFIG=%%~A"
    ) else if "!RID!"=="" (
        set "RID=%%~A"
    ) else (
        echo [警告] 忽略无法识别的参数：%%~A
    )
)

if "%CONFIG%"=="" set "CONFIG=Debug"
if defined SELF_CONTAINED if "%RID%"=="" (
    echo [错误] /self-contained 必须同时指定运行时标识，例如：publish.bat Release win-x64 /self-contained
    goto :failed
)

rem —— SDK 检查（须先于摘要输出，目标框架要与已装 SDK 匹配）——
set "SDK_MAJOR="
for /f "tokens=1 delims=." %%V in ('dotnet --version 2^>nul') do set "SDK_MAJOR=%%V"
if not defined SDK_MAJOR (
    echo [错误] 未检测到 .NET SDK，请先安装 .NET 10 SDK 并确保 dotnet 命令在 PATH 中。
    goto :failed
)
if !SDK_MAJOR! LSS 10 (
    echo [错误] 当前 .NET SDK 主版本为 !SDK_MAJOR!，低于工程目标框架 net10.0，无法发布。
    goto :failed
)

rem —— 目标框架：工程为多目标（net10.0 / net11.0），发布必须显式 -f，
rem    并用 -p:TargetFrameworks 把整条工程图钉到同一 TFM；否则还原会把全部 TFM 都评估一遍，
rem    缺对应 SDK 时报 NETSDK1045。默认一次发布两个目标框架（各自输出到独立目录）；
rem    只需其中一个时用 set PUBLISH_TFM=net10.0 或 net11.0 指定。
set "TFM_LIST=%PUBLISH_TFM%"
if not defined TFM_LIST set "TFM_LIST=net10.0 net11.0"
if defined PUBLISH_TFM if not "%PUBLISH_TFM%"=="net10.0" if not "%PUBLISH_TFM%"=="net11.0" (
    echo [错误] PUBLISH_TFM=%PUBLISH_TFM% 不受支持，仅可取值 net10.0、net11.0，或留空以同时发布两者。
    goto :failed
)

rem —— 输出目录按 配置\目标框架[\运行时标识] 分层，
rem    避免不同目标框架/运行时平台（net10.0 与 net11.0、win-x64 与 linux-x64 等）
rem    的发布产物写入同一目录互相覆盖 ——
set "OUT_BASE=%SCRIPT_DIR%publish\%CONFIG%"
if defined RID set "OUT_BASE=%OUT_BASE%\%RID%"

echo ============================================================
echo  MudAdmin 发布
echo   配置      : %CONFIG%
echo   目标框架  : %TFM_LIST%
if defined RID (
    echo   运行时    : %RID%
    if defined SELF_CONTAINED (
        echo   部署方式  : 自包含（目标机无需安装 .NET 运行时）
    ) else (
        echo   部署方式  : 框架依赖（目标机需安装对应版本 .NET 运行时）
    )
) else (
    echo   运行时    : 便携版（框架依赖，目标机需安装对应版本 .NET 运行时）
)
echo   输出目录  : %OUT_BASE%\^<目标框架^>
if defined DO_CLEAN echo   清理旧输出 : 是（会删除各宿主输出目录）
if defined WITH_FRONTEND echo   前端构建  : 是
echo ============================================================

rem —— 逐个目标框架发布（各含 api、jobworker、aiworker、mergedworker 四个宿主）——
set "PUBLISHED_TFMS="
for %%T in (%TFM_LIST%) do (
    call :publish_tfm %%T || goto :failed
)

if defined WITH_FRONTEND (
    call :build_frontend
    if errorlevel 1 goto :failed
)

echo.
echo ============================================================
echo  发布完成
echo ============================================================
for %%T in (%PUBLISHED_TFMS%) do (
    echo   [%%T]
    echo     接口服务 : %OUT_BASE%\%%T\api\MudAdmin.Api.dll
    echo     调度执行 : %OUT_BASE%\%%T\jobworker\MudAdmin.JobWorker.dll
    echo     AI 执行   : %OUT_BASE%\%%T\aiworker\MudAdmin.AiWorker.dll
    echo     合并执行 : %OUT_BASE%\%%T\mergedworker\MudAdmin.Worker.dll
    if defined WITH_FRONTEND echo     后台前端 : %OUT_BASE%\%%T\web ^(交给 Nginx 等静态服务器发布^)
)
echo.
echo   执行端二选一：mergedworker（合并执行端）与 jobworker + aiworker（分开部署）调度语义等价，
echo                 同时运行会重复触发任务，部署时只启用其中一种形态。
echo.
echo   运行方式：进入对应目录，Windows 执行 MudAdmin.Api.exe 等可执行文件，
echo             其他平台执行 dotnet MudAdmin.Api.dll（框架依赖需先安装对应版本 .NET 运行时）。
echo   首次启动：进入安装向导（http://localhost:5000/install），
echo             安装令牌见 logs\api-*.log 或控制台输出。
echo   依赖配置：api、jobworker、aiworker、mergedworker 目录必须各含 appsettings.Shared.json（发布已自动复制，缺失则宿主启动失败）；
echo             若只用安装向导配置连接，请把 api 目录的 appsettings.Install.json 同步到各执行端目录。
echo   生产配置：在各宿主目录放置 appsettings.Production.json，或使用环境变量：
echo     ASPNETCORE_ENVIRONMENT=Production
echo     ASPNETCORE_URLS=http://0.0.0.0:5000
echo     FreeSql__ConnectionString / Redis__Configuration 等
goto :done

rem ============================================================================
rem  子过程：发布单个目标框架（含 api、jobworker、aiworker、mergedworker 四个宿主）
rem  参数：%~1 目标框架（net10.0 / net11.0）
rem  内部依赖：OUT_BASE、CONFIG、RID、SELF_CONTAINED、DO_CLEAN、SDK_MAJOR
rem  副作用：设置 TFM 与 OUT_ROOT 供 :publish_host 使用；成功后登记 PUBLISHED_TFMS
rem ============================================================================
:publish_tfm
set "TFM=%~1"

rem SDK 不满足时：显式指定该框架则报错中止，默认双框架发布则跳过并警告
if "%TFM%"=="net11.0" if !SDK_MAJOR! LSS 11 (
    if defined PUBLISH_TFM (
        echo [错误] 发布 net11.0 需要 .NET 11 SDK，当前 SDK 主版本为 !SDK_MAJOR!。
        exit /b 1
    )
    echo [警告] 未检测到 .NET 11 SDK（当前 !SDK_MAJOR!），跳过 net11.0 发布。
    exit /b 0
)

set "OUT_ROOT=%OUT_BASE%\%TFM%"
if not exist "%OUT_ROOT%" mkdir "%OUT_ROOT%" >nul 2>nul

call :publish_host api "hosts\MudAdmin.Api\MudAdmin.Api.csproj"
if errorlevel 1 exit /b 1

call :publish_host jobworker "hosts\MudAdmin.JobWorker\MudAdmin.JobWorker.csproj"
if errorlevel 1 exit /b 1

call :publish_host aiworker "hosts\MudAdmin.AiWorker\MudAdmin.AiWorker.csproj"
if errorlevel 1 exit /b 1

call :publish_host mergedworker "hosts\MudAdmin.Worker\MudAdmin.Worker.csproj"
if errorlevel 1 exit /b 1

set "PUBLISHED_TFMS=%PUBLISHED_TFMS% %TFM%"
exit /b 0

rem ============================================================================
rem  子过程：发布单个宿主
rem  参数：%~1 宿主名（输出子目录），%~2 相对 backend 目录的项目路径
rem ============================================================================
:publish_host
set "PUB_NAME=%~1"
set "PUB_PROJECT=%SCRIPT_DIR%%~2"
set "PUB_OUT=%OUT_ROOT%\%~1"

echo.
echo ------------------------------------------------------------
echo  [%PUB_NAME%] %PUB_PROJECT%
echo ------------------------------------------------------------

if not exist "%PUB_PROJECT%" (
    echo [错误] 未找到项目文件：%PUB_PROJECT%
    exit /b 1
)

if defined DO_CLEAN if exist "%PUB_OUT%" (
    echo   [清理] 删除旧输出目录（其中的自定义配置与日志会一并删除）
    rd /s /q "%PUB_OUT%"
)

if defined RID (
    if defined SELF_CONTAINED (
        dotnet publish "%PUB_PROJECT%" -c %CONFIG% -f %TFM% -p:TargetFrameworks=%TFM% -r %RID% --self-contained true -o "%PUB_OUT%" --nologo
    ) else (
        dotnet publish "%PUB_PROJECT%" -c %CONFIG% -f %TFM% -p:TargetFrameworks=%TFM% -r %RID% --self-contained false -o "%PUB_OUT%" --nologo
    )
) else (
    dotnet publish "%PUB_PROJECT%" -c %CONFIG% -f %TFM% -p:TargetFrameworks=%TFM% --self-contained false -o "%PUB_OUT%" --nologo
)

if errorlevel 1 (
    echo.
    echo [失败] %PUB_NAME% 发布失败，请检查上方编译错误。
    exit /b 1
)

if not exist "%PUB_OUT%\logs" mkdir "%PUB_OUT%\logs" >nul 2>nul
exit /b 0

rem ============================================================================
rem  子过程：构建后台前端（frontend\admin → publish\<配置>\<目标框架>\web，构建一次、复制到各已发布框架）
rem ============================================================================
:build_frontend
set "FE_DIR=%SCRIPT_DIR%..\frontend\admin"

echo.
echo ------------------------------------------------------------
echo  [frontend] %FE_DIR%
echo ------------------------------------------------------------

if not exist "%FE_DIR%\package.json" (
    echo [警告] 未找到前端工程，跳过前端构建。
    exit /b 0
)

pushd "%FE_DIR%"
call pnpm --version >nul 2>nul
if errorlevel 1 (
    popd
    echo [错误] 未检测到 pnpm，请先安装 Node ^(^>=22.18 或 ^>=24^) 与 pnpm ^(^>=11^)。
    exit /b 1
)

if not exist "node_modules" (
    echo   [依赖] 安装前端依赖…
    call pnpm install
    if errorlevel 1 (
        popd
        echo [错误] 前端依赖安装失败。
        exit /b 1
    )
)

echo   [构建] pnpm build
call pnpm build
if errorlevel 1 (
    popd
    echo [错误] 前端构建失败。
    exit /b 1
)
popd

if not exist "%FE_DIR%\dist" (
    echo [错误] 未找到前端构建产物：%FE_DIR%\dist
    exit /b 1
)

rem 前端产物与目标框架无关，构建一次后复制到各已发布框架的输出目录
for %%T in (%PUBLISHED_TFMS%) do (
    set "FE_OUT=%OUT_BASE%\%%T\web"
    if exist "!FE_OUT!" rd /s /q "!FE_OUT!"
    robocopy "%FE_DIR%\dist" "!FE_OUT!" /E /NFL /NDL /NJH /NJS >nul
    if errorlevel 8 (
        echo [错误] 复制前端产物到 !FE_OUT! 失败。
        exit /b 1
    )
    echo   [完成] 前端产物已输出到 !FE_OUT!
)
exit /b 0

:usage
echo MudAdmin 发布脚本
echo.
echo   publish.bat [配置] [运行时标识] [开关]
echo.
echo   配置           Release（默认）/ Debug
echo   运行时标识     省略为便携版；如 win-x64 / linux-x64 / osx-arm64
echo   目标框架       默认一次发布 net10.0 与 net11.0；只需其中一个时先 set PUBLISH_TFM=net10.0 或 net11.0
echo                  （工程为多目标：发布必须显式 -f 并用 -p:TargetFrameworks 钉住整条工程图）
echo   输出目录       publish\^<配置^>\^<目标框架^>[^\<运行时标识^>]，不同平台互不覆盖
echo   开关           /clean            先清空各宿主输出目录再发布
echo                  /self-contained   自包含发布（必须同时指定运行时标识）
echo                  /frontend         同时构建后台前端到 ^<输出目录^>\web
echo                  /help             显示本帮助
echo.
echo   示例：
echo     publish.bat
echo     publish.bat Release win-x64
echo     publish.bat Release linux-x64 /self-contained /clean
echo     publish.bat Release /frontend
pause
goto :done

:failed
if defined OLD_CODEPAGE chcp %OLD_CODEPAGE% >nul 2>nul
endlocal
pause
exit /b 1

:done
if defined OLD_CODEPAGE chcp %OLD_CODEPAGE% >nul 2>nul
endlocal
pause
exit /b 0
