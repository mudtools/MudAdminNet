# MudAdmin 发布脚本（Windows PowerShell 5.1+ / PowerShell 7+）
# 由 backend-publish.bat 转写；backend-publish.bat 保留为单行启动器，参数语义保持一致。
#
# 用法：
#   backend-publish.ps1                                   发布 Debug（默认），一次发布 net10.0 与 net11.0 两个目标框架
#   backend-publish.ps1 Debug                             指定配置
#   backend-publish.ps1 Release win-x64                   指定运行时标识发布（仍为框架依赖）
#   backend-publish.ps1 Release win-x64 -SelfContained    自包含发布（目标机无需装 .NET）
#   backend-publish.ps1 Release -Clean                    先清空输出目录再发布
#   backend-publish.ps1 Release -Frontend                 同时构建后台前端到 publish\<配置>\<目标框架>\web
#   backend-publish.ps1 -Help                             查看帮助
#   兼容旧 bat 开关写法：/clean /self-contained /frontend /help 同样识别
#
# 输出目录按 配置\目标框架[\运行时标识] 分层（如 publish\Release\net10.0\win-x64），
# 不同目标框架与运行时平台的产物互不覆盖。
# 只需发布单个目标框架时：先 $env:PUBLISH_TFM = 'net10.0' 或 'net11.0' 再执行。
#
# 发布内容：api（MudAdmin.Api）、jobworker（MudAdmin.JobWorker）、aiworker（MudAdmin.AIWorker）、
# mergedworker（MudAdmin.Worker，合并执行端）。
# 执行端二选一部署：mergedworker 与 jobworker + aiworker 是同一套调度语义的两种形态，
# 同时运行会重复触发任务，部署时只能选其中一种。
# 不发布 hosts\MudAdmin.AppHost：它是 Aspire 本地编排宿主，仅供开发/联调使用。
#
# 输出目录按增量覆盖写入，默认不删除旧文件，避免误删运维放置的
# appsettings.Production.json、appsettings.Install.json、logs、upload 等；
# 仅在显式传入 -Clean 时才会移除对应宿主的整个输出目录。

$ErrorActionPreference = 'Continue'
$ScriptDir = $PSScriptRoot
$BackendRoot = [IO.Path]::GetFullPath((Join-Path $ScriptDir '..\backend'))
$FrontendRoot = [IO.Path]::GetFullPath((Join-Path $ScriptDir '..\frontend'))

# dotnet / pnpm 的中文输出经管道转发时按 UTF-8 解码与显示，避免在 cmd 控制台变成乱码
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
$OutputEncoding = [Console]::OutputEncoding

# ── 参数解析（兼容 bat 的 /开关 与 PowerShell 的 -开关 两种写法）──
$Clean = $false
$SelfContained = $false
$Frontend = $false
$Help = $false
$positional = @()
foreach ($a in $args) {
    $t = $a.ToLower()
    if ($t -in '/clean', '-clean', '/c', '-c') { $Clean = $true }
    elseif ($t -in '/self-contained', '-self-contained', '/sc', '-sc') { $SelfContained = $true }
    elseif ($t -in '/frontend', '-frontend', '/fe', '-fe') { $Frontend = $true }
    elseif ($t -in '/help', '-help', '/h', '-h', '/?', '-?') { $Help = $true }
    else { $positional += $a }
}

$Config = if ($positional.Count -ge 1) { $positional[0] } else { 'Debug' }
$Rid    = if ($positional.Count -ge 2) { $positional[1] } else { $null }

function Show-Usage {
    Write-Host 'MudAdmin 发布脚本'
    Write-Host ''
    Write-Host '  backend-publish.ps1 [配置] [运行时标识] [开关]'
    Write-Host ''
    Write-Host '  配置           Debug（默认）/ Release'
    Write-Host '  运行时标识     省略为便携版；或 win-x64 / linux-x64 / osx-arm64'
    Write-Host '  目标框架       默认一次发布 net10.0 与 net11.0；只发布一个时先设置 $env:PUBLISH_TFM'
    Write-Host '  输出目录       publish\<配置>\<目标框架>[\<运行时标识>]（不同平台产物互不覆盖）'
    Write-Host '  开关           -Clean            清空各宿主输出目录再发布'
    Write-Host '                 -SelfContained    自包含发布（需同时指定运行时标识）'
    Write-Host '                 -Frontend         同时构建后台前端到 <输出目录>\web'
    Write-Host '                 -Help             显示本帮助'
    Write-Host ''
    Write-Host '  示例：'
    Write-Host '    backend-publish.ps1'
    Write-Host '    backend-publish.ps1 Release win-x64'
    Write-Host '    backend-publish.ps1 Release linux-x64 -SelfContained -Clean'
    Write-Host '    backend-publish.ps1 Release -Frontend'
}

if ($Help) { Show-Usage; exit 0 }

if ($SelfContained -and -not $Rid) {
    Write-Host '[错误] -SelfContained 必须同时指定运行时标识，例如：backend-publish.ps1 Release win-x64 -SelfContained' -ForegroundColor Red
    exit 1
}

# ── SDK 检查（主版本需与安装的 SDK 匹配；简要版）──
$sdkVersion = & dotnet --version 2>$null
if (-not $sdkVersion) {
    Write-Host '[错误] 未检测到 .NET SDK，请先安装 .NET 10 SDK 并确认 dotnet 在 PATH 中。' -ForegroundColor Red
    exit 1
}
$sdkMajor = [int]($sdkVersion.Split('.')[0])

# ── 目标框架：默认双目标（net10.0 / net11.0）──
#    同时用 -f 与 -p:TargetFrameworks 钉住单一 TFM，防止按全部 TFM 跑一轮，
#    缺对应 SDK 时报 NETSDK1045。默认一次发布两个目标框架，产物分层到输出目录。
if ($env:PUBLISH_TFM) {
    if ($env:PUBLISH_TFM -notin @('net10.0', 'net11.0')) {
        Write-Host "[错误] PUBLISH_TFM=$($env:PUBLISH_TFM) 不受支持，允许取值 net10.0、net11.0。" -ForegroundColor Red
        exit 1
    }
    $tfmList = @($env:PUBLISH_TFM)
}
else {
    $tfmList = @('net10.0', 'net11.0')
}

# ── 输出目录：publish\配置\目标框架[\运行时标识] 分层 ──
$outBase = Join-Path $BackendRoot "publish\$Config"
if ($Rid) { $outBase = Join-Path $outBase $Rid }

Write-Host '============================================================'
Write-Host " MudAdmin 发布"
Write-Host "   配置      : $Config"
Write-Host "   目标框架  : $($tfmList -join ' ')"
if ($Rid) {
    Write-Host "   运行时    : $Rid"
    if ($SelfContained) { Write-Host '   发布方式  : 自包含（目标机无需安装 .NET 运行时）' }
    else { Write-Host '   发布方式  : 框架依赖（目标机需安装对应版本 .NET 运行时）' }
}
else {
    Write-Host '   运行时    : 便携版（目标机需安装对应版本 .NET 运行时）'
}
Write-Host "   输出目录  : $outBase\<目标框架>"
if ($Clean) { Write-Host '   清理输出  : 是（将删除各宿主输出目录）' }
if ($Frontend) { Write-Host '   前端构建  : 是' }
Write-Host '============================================================'

function Publish-Host {
    # 发布单个宿主工程。成功返回 $true；失败返回 $false。
    param([string]$Name, [string]$Project, [string]$Tfm, [string]$OutRoot)
    $out = Join-Path $OutRoot $Name

    Write-Host ''
    Write-Host '------------------------------------------------------------'
    Write-Host " [$Name] $Project"
    Write-Host '------------------------------------------------------------'

    if (-not (Test-Path $Project)) {
        Write-Host "[错误] 未找到项目文件：$Project" -ForegroundColor Red
        return $false
    }

    if ($Clean -and (Test-Path $out)) {
        Write-Host '   [清理] 删除整个输出目录（其中的自定义配置、日志一并删除）'
        Remove-Item $out -Recurse -Force
    }

    $pubArgs = @('publish', $Project, '-c', $Config, '-f', $Tfm, "-p:TargetFrameworks=$Tfm")
    if ($Rid) {
        $pubArgs += @('-r', $Rid, '--self-contained', $(if ($SelfContained) { 'true' } else { 'false' }))
    }
    else {
        $pubArgs += @('--self-contained', 'false')
    }
    $pubArgs += @('-o', $out, '--nologo')

    & dotnet @pubArgs | Out-Host
    if ($LASTEXITCODE -ne 0) {
        Write-Host ''
        Write-Host "[失败] $Name 发布失败，请检查上方错误输出。" -ForegroundColor Red
        return $false
    }

    $logs = Join-Path $out 'logs'
    if (-not (Test-Path $logs)) { New-Item -ItemType Directory -Path $logs -Force | Out-Null }
    return $true
}

function Build-Frontend {
    # 构建 frontend\admin 并拷贝产物到各已发布目标框架的 web 目录。
    $feDir = Join-Path $FrontendRoot 'admin'

    Write-Host ''
    Write-Host '------------------------------------------------------------'
    Write-Host " [frontend] $feDir"
    Write-Host '------------------------------------------------------------'

    if (-not (Test-Path (Join-Path $feDir 'package.json'))) {
        Write-Host '[警告] 未找到前端工程，跳过前端构建。' -ForegroundColor Yellow
        return $true
    }

    Push-Location $feDir
    try {
        & pnpm --version *> $null
        if ($LASTEXITCODE -ne 0) {
            Write-Host '[错误] 未检测到 pnpm，请先安装 Node（>=22.18 或 >=24）与 pnpm（>=11）。' -ForegroundColor Red
            return $false
        }

        if (-not (Test-Path 'node_modules')) {
            Write-Host '   [前端] 安装前端依赖'
            & pnpm install | Out-Host
            if ($LASTEXITCODE -ne 0) {
                Write-Host '[错误] 前端依赖安装失败。' -ForegroundColor Red
                return $false
            }
        }

        Write-Host '   [前端] pnpm build'
        & pnpm build | Out-Host
        if ($LASTEXITCODE -ne 0) {
            Write-Host '[错误] 前端构建失败。' -ForegroundColor Red
            return $false
        }
    }
    finally {
        Pop-Location
    }

    $dist = Join-Path $feDir 'dist'
    if (-not (Test-Path $dist)) {
        Write-Host "[错误] 未找到前端构建产物：$dist" -ForegroundColor Red
        return $false
    }

    # 前端产物与目标框架无关，构建一次后拷贝到所有已发布框架的输出目录
    foreach ($tfm in $publishedTfms) {
        $feOut = Join-Path $outBase "$tfm\web"
        if (Test-Path $feOut) { Remove-Item $feOut -Recurse -Force }
        robocopy $dist $feOut /E /NFL /NDL /NJH /NJS | Out-Null
        if ($LASTEXITCODE -ge 8) {
            Write-Host "[错误] 拷贝前端产物到 $feOut 失败。" -ForegroundColor Red
            return $false
        }
        $global:LASTEXITCODE = 0
        Write-Host "   [完成] 前端产物已就绪：$feOut"
    }
    return $true
}

# ── 按目标框架发布：api、jobworker、aiworker、mergedworker 四个宿主工程 ──
$publishedTfms = @()
foreach ($tfm in $tfmList) {
    if ($tfm -eq 'net11.0' -and $sdkMajor -lt 11) {
        if ($env:PUBLISH_TFM) {
            Write-Host "[错误] 发布 net11.0 需要 .NET 11 SDK，当前 SDK 主版本为 $sdkMajor。" -ForegroundColor Red
            exit 1
        }
        Write-Host "[跳过] 未检测到 .NET 11 SDK（当前 $sdkMajor），跳过 net11.0。"
        continue
    }

    $outRoot = Join-Path $outBase $tfm
    if (-not (Test-Path $outRoot)) { New-Item -ItemType Directory -Path $outRoot -Force | Out-Null }

    $hostProjects = @(
        @{ Name = 'api';          Project = 'hosts\MudAdmin.Api\MudAdmin.Api.csproj' },
        @{ Name = 'jobworker';    Project = 'hosts\MudAdmin.JobWorker\MudAdmin.JobWorker.csproj' },
        @{ Name = 'aiworker';     Project = 'hosts\MudAdmin.AIWorker\MudAdmin.AIWorker.csproj' },
        @{ Name = 'mergedworker'; Project = 'hosts\MudAdmin.Worker\MudAdmin.Worker.csproj' }
    )
    foreach ($h in $hostProjects) {
        $ok = Publish-Host -Name $h.Name -Project (Join-Path $BackendRoot $h.Project) -Tfm $tfm -OutRoot $outRoot
        if (-not $ok) { exit 1 }
    }
    $publishedTfms += $tfm
}

if ($Frontend) {
    if (-not (Build-Frontend)) { exit 1 }
}

Write-Host ''
Write-Host '============================================================'
Write-Host ' 发布完成'
Write-Host '============================================================'
foreach ($tfm in $publishedTfms) {
    Write-Host " [$tfm]"
    Write-Host "   接口服务 : $outBase\$tfm\api\MudAdmin.Api.dll"
    Write-Host "   任务执行 : $outBase\$tfm\jobworker\MudAdmin.JobWorker.dll"
    Write-Host "   AI  执行 : $outBase\$tfm\aiworker\MudAdmin.AIWorker.dll"
    Write-Host "   合并执行 : $outBase\$tfm\mergedworker\MudAdmin.Worker.dll"
    if ($Frontend) { Write-Host "   后台前端 : $outBase\$tfm\web (部署 Nginx 静态站点等服务)" }
}
Write-Host ''
Write-Host '  执行端二选一：mergedworker（合并执行端）与 jobworker + aiworker（分开部署）两者语义等价，'
Write-Host '                同时运行会重复触发任务，部署时只需选择其中一种形态。'
Write-Host ''
Write-Host '  运行方式：进入相应目录后 Windows 执行 MudAdmin.Api.exe 等可执行文件；'
Write-Host '            其他平台执行 dotnet MudAdmin.Api.dll，且需提前安装对应版本 .NET 运行时。'
Write-Host '  首次部署请进入安装向导（http://localhost:5000/install）；'
Write-Host '            安装问题看 logs\api-*.log 或控制台输出。'
Write-Host '  安装连接：api、jobworker、aiworker、mergedworker 目录必须放有 appsettings.Shared.json（参数自动复制，缺失时安装连接失败）；'
Write-Host '            或只把安装向导的连接（api 目录里的 appsettings.Install.json 同步到执行端目录）。'
Write-Host '  生产配置：在各宿主目录新建 appsettings.Production.json，或使用环境变量：'
Write-Host '            ASPNETCORE_ENVIRONMENT=Production'
Write-Host '            ASPNETCORE_URLS=http://0.0.0.0:5000'
Write-Host '            FreeSql__ConnectionString / Redis__Configuration 等'
exit 0
