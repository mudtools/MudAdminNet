<#
.SYNOPSIS
    契约门禁（对应 docs/需求说明-01-系统基础设施.md 与 backend/AGENTS.md「交付门槛」）。

.DESCRIPTION
    1) OpenAPI schema diff：基线入库后只允许新增，禁止变更/缺失；
    2) 黄金报文快照：R<T>/PageResult/LoginVo 等代表性返回体逐字段比对；
    3) 架构守护：分层/包引用/ISelect 数据权限门禁。

    更新基线（人工审查 diff 后再提交）：
        ./tools/contract-gate.ps1 -UpdateBaseline

.PARAMETER UpdateBaseline
    重写 tests/MudAdmin.ContractTests/Baselines 下的基线文件。
#>
param(
    [switch]$UpdateBaseline
)

$ErrorActionPreference = 'Stop'
$backendRoot = Split-Path -Parent $PSScriptRoot

if ($UpdateBaseline) {
    $env:MUDADMIN_CONTRACT_UPDATE = '1'
    Write-Host '== 契约基线更新模式：将重写 Baselines/*.json，请审查 diff 后提交 ==' -ForegroundColor Yellow
}

try {
    Write-Host '== 契约门禁：OpenAPI schema diff + 黄金报文快照 ==' -ForegroundColor Cyan
    dotnet test (Join-Path $backendRoot 'tests/MudAdmin.ContractTests/MudAdmin.ContractTests.csproj') --nologo
    if ($LASTEXITCODE -ne 0) {
        Write-Host '契约门禁失败：存在契约回退（允许新增，禁止变更/缺失）' -ForegroundColor Red
        exit $LASTEXITCODE
    }
}
finally {
    if (Test-Path Env:\MUDADMIN_CONTRACT_UPDATE) {
        Remove-Item Env:\MUDADMIN_CONTRACT_UPDATE -ErrorAction SilentlyContinue
    }
}

Write-Host '== 架构守护：分层依赖 / 包引用 / 数据权限查询 ==' -ForegroundColor Cyan
dotnet test (Join-Path $backendRoot 'tests/MudAdmin.ArchTests/MudAdmin.ArchTests.csproj') --nologo
exit $LASTEXITCODE
