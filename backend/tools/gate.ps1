<#
.SYNOPSIS
    本地交付门禁（对应 docs/dotnet10-migration-plan.md §10 与 backend/AGENTS.md「交付门槛」）。

.DESCRIPTION
    一次执行构建 + 五套门禁，任一失败即以非零退出码结束；CI 流水线可直接调用同一脚本，
    避免"本地跑 A 套、CI 跑 B 套"的口径漂移：
      1) dotnet build（0 error 为通过）
      2) ArchTests          架构/分层/依赖门禁
      3) ContractTests      OpenAPI 结构 diff + 黄金报文 + 权限点目录 + OpenAPI 分组
      4) UnitTests          领域/应用单测
      5) Modules.Demo.Tests 模块范式样板
      6) Modules.Workflow.Tests 工作流引擎
      7) IntegrationTests   离线子集（不需要 Docker/MySQL/RabbitMQ；S3/Redis 用例缺环境变量时自动跳过）

.PARAMETER UseMafNuGet
    无本地 agent-framework 源码时切到 NuGet 版 MAF（1.25.0）。

.PARAMETER SkipIntegration
    跳过离线集成子集（仅排障时使用，交付前不得跳过）。

.EXAMPLE
    ./tools/gate.ps1 -UseMafNuGet
#>
param(
    [switch]$UseMafNuGet,
    [switch]$SkipIntegration
)

$ErrorActionPreference = 'Stop'
$backendRoot = Split-Path -Parent $PSScriptRoot
$msbuildArgs = @()
if ($UseMafNuGet) {
    $msbuildArgs += '-p:UseMafNuGet=true'
}
$failed = [System.Collections.Generic.List[string]]::new()

Push-Location $backendRoot
try {
    Write-Host '== build ==' -ForegroundColor Cyan
    dotnet build RuoYi.Net.slnx @msbuildArgs --nologo -v q
    if ($LASTEXITCODE -ne 0) { $failed.Add('build') }

    $suites = @(
        'tests/RuoYi.ArchTests',
        'tests/RuoYi.ContractTests',
        'tests/RuoYi.UnitTests',
        'tests/RuoYi.Modules.Demo.Tests',
        'tests/RuoYi.Modules.Workflow.Tests'
    )
    foreach ($suite in $suites) {
        Write-Host "== $suite ==" -ForegroundColor Cyan
        dotnet test $suite @msbuildArgs --nologo --no-build
        if ($LASTEXITCODE -ne 0) { $failed.Add($suite) }
    }

    if (-not $SkipIntegration) {
        # 离线子集：只选不依赖 Docker/MySQL/RabbitMQ 的用例；S3/Redis 用例按环境变量自动跳过
        $offlineFilter = @(
            'ApiCryptoMiddlewareTests', 'DiSmokeTests', 'TranslationWalkerTests', 'TranslationSqliteTests',
            'JsonPipelineTests', 'PermissionFilterTests', 'PushSseTests', 'AuthenticationExtensionsTests',
            'CurrentUserScopeMiddlewareTests', 'SensitivePipelineTests', 'RepeatSubmitMiddlewareTests',
            'OperLogMiddlewareTests', 'WebPipelineTests', 'ObservabilityTests', 'OssS3EndpointTests'
        ) | ForEach-Object { "FullyQualifiedName~$_" }
        Write-Host '== IntegrationTests(offline) ==' -ForegroundColor Cyan
        dotnet test 'tests/RuoYi.IntegrationTests' @msbuildArgs --nologo --no-build `
            --filter ($offlineFilter -join '|')
        if ($LASTEXITCODE -ne 0) { $failed.Add('IntegrationTests(offline)') }
    }
}
finally {
    Pop-Location
}

if ($failed.Count -gt 0) {
    Write-Host "门禁失败：$($failed -join ' / ')" -ForegroundColor Red
    exit 1
}

Write-Host '全部门禁通过。' -ForegroundColor Green
exit 0
