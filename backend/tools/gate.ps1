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
      8) GenCompileSmoke    代码生成物真编译（-IncludeGenSmoke，默认关闭）

.PARAMETER SkipIntegration
    跳过离线集成子集（仅排障时使用，交付前不得跳过）。

.PARAMETER IncludeGenSmoke
    额外执行代码生成物真编译冒烟（tools/GenCompileSmoke）。

.EXAMPLE
    ./tools/gate.ps1
    ./tools/gate.ps1 -IncludeGenSmoke
#>
param(
    [switch]$SkipIntegration,
    [switch]$IncludeGenSmoke
)

$ErrorActionPreference = 'Stop'
$backendRoot = Split-Path -Parent $PSScriptRoot
$failed = [System.Collections.Generic.List[string]]::new()

Push-Location $backendRoot
try {
    Write-Host '== build ==' -ForegroundColor Cyan
    dotnet build MudAdmin.slnx --nologo -v q
    if ($LASTEXITCODE -ne 0) { $failed.Add('build') }

    $suites = @(
        'tests/MudAdmin.ArchTests',
        'tests/MudAdmin.ContractTests',
        'tests/MudAdmin.UnitTests',
        'tests/MudAdmin.Modules.Demo.Tests',
        'tests/MudAdmin.Modules.AiKnowledge.Tests',
        'tests/MudAdmin.Modules.Workflow.Tests'
    )
    foreach ($suite in $suites) {
        Write-Host "== $suite ==" -ForegroundColor Cyan
        dotnet test $suite --nologo --no-build
        if ($LASTEXITCODE -ne 0) { $failed.Add($suite) }
    }

    if ($IncludeGenSmoke) {
        Write-Host '== GenCompileSmoke ==' -ForegroundColor Cyan
        dotnet run --project tools/GenCompileSmoke --nologo
        if ($LASTEXITCODE -ne 0) { $failed.Add('GenCompileSmoke') }
    }

    if (-not $SkipIntegration) {
        # 离线子集：只选不依赖 Docker/MySQL/RabbitMQ 的用例；S3/Redis 用例按环境变量自动跳过
        $offlineFilter = @(
            'ApiCryptoMiddlewareTests', 'DiSmokeTests', 'TranslationWalkerTests', 'TranslationSqliteTests',
            'JsonPipelineTests', 'PermissionFilterTests', 'PushSseTests', 'SseClientLifecycleTests',
            'SseSessionConcurrencyTests', 'AuthenticationExtensionsTests',
            'CurrentUserScopeMiddlewareTests', 'SensitivePipelineTests', 'RepeatSubmitMiddlewareTests',
            'OperLogMiddlewareTests', 'WebPipelineTests', 'ObservabilityTests', 'OssS3EndpointTests',
            'ForwardedHeadersTests', 'ClientIdCheckMiddlewareTests', 'AiToolCatalogTests'
        ) | ForEach-Object { "FullyQualifiedName~$_" }
        Write-Host '== IntegrationTests(offline) ==' -ForegroundColor Cyan
        dotnet test 'tests/MudAdmin.IntegrationTests' --nologo --no-build `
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
