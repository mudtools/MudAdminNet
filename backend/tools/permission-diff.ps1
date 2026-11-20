<#
.SYNOPSIS
    197 权限点静态比对（里程碑 M2 WP2.5 / 方案 §6.5「197 权限点自动扫描比对」）。

.DESCRIPTION
    从 Java 源端（RuoYi-Vue-Plus）主源码的 @SaCheckPermission 注解提取权限码集合，
    与 .NET 端契约基线 Baselines/permissions.baseline.json（由 ContractTests 自动生成）逐码比对：
      - Java 有、.NET 缺 → 可能是漏迁（-Strict 时按 -IgnoreJavaOnly 过滤后仍有剩余即失败）；
      - .NET 有、Java 无 → 新增权限点（允许新增，但切流前须补菜单/按钮种子，否则角色无权限）。

    源端测试代码（src/test）不参与比对；默认剔除 ruoyi-demo 模块（M4 WP4.6 验收样本裁剪），
    被剔除模块的注解/权限码单独统计，保证与源端 197 处总数可对账。

.PARAMETER JavaRoot
    Java 源端仓库根目录，默认与 RuoYi.Net 同级：..\..\..\RuoYi-Vue-Plus。

.PARAMETER BaselinePath
    .NET 权限目录基线，默认 tests/RuoYi.ContractTests/Baselines/permissions.baseline.json。

.PARAMETER ExcludeModules
    按模块目录名剔除（默认 ruoyi-demo，对应验收样本裁剪）。

.PARAMETER IgnoreJavaOnly
    额外豁免的 Java-only 权限码正则（默认空）。

.PARAMETER Strict
    存在未豁免的 Java-only 权限码时以退出码 1 结束（用于 CI）。

.EXAMPLE
    ./tools/permission-diff.ps1
    ./tools/permission-diff.ps1 -Strict
#>
param(
    [string]$JavaRoot = (Join-Path $PSScriptRoot '..\..\..\RuoYi-Vue-Plus'),
    [string]$BaselinePath = (Join-Path $PSScriptRoot '..\tests\RuoYi.ContractTests\Baselines\permissions.baseline.json'),
    [string[]]$ExcludeModules = @('ruoyi-demo'),
    [string[]]$IgnoreJavaOnly = @(),
    [switch]$Strict
)

$ErrorActionPreference = 'Stop'

if (-not (Test-Path $JavaRoot)) {
    Write-Host "未找到 Java 源端：$JavaRoot（可用 -JavaRoot 指定）" -ForegroundColor Red
    exit 2
}
if (-not (Test-Path $BaselinePath)) {
    Write-Host "未找到 .NET 权限基线：$BaselinePath（先跑 tests/RuoYi.ContractTests 生成）" -ForegroundColor Red
    exit 2
}

function Get-PermissionAnnotations([System.IO.FileInfo[]]$files) {
    $texts = foreach ($file in $files) {
        $text = Get-Content $file.FullName -Raw -Encoding UTF8
        foreach ($match in [regex]::Matches($text, '@SaCheckPermission\s*\((?<args>[^)]*)\)', 'Singleline')) {
            $match.Groups['args'].Value
        }
    }
    $codes = @($texts |
        ForEach-Object { [regex]::Matches($_, '"([^"]+)"') } |
        ForEach-Object { $_.Groups[1].Value } |
        Sort-Object -Unique)
    [pscustomobject]@{ Count = @($texts).Count; Codes = $codes }
}

$javaFiles = @(Get-ChildItem $JavaRoot -Recurse -Filter *.java |
    Where-Object { $_.FullName -notmatch '\\src\\test\\' })
$modulePattern = ($ExcludeModules | Where-Object { $_ } | ForEach-Object { '\\' + [regex]::Escape($_) + '\\' }) -join '|'
$excludedFiles = if ($modulePattern) {
    @($javaFiles | Where-Object { $_.FullName -match $modulePattern })
} else { @() }
$scannedFiles = if ($modulePattern) {
    @($javaFiles | Where-Object { $_.FullName -notmatch $modulePattern })
} else { $javaFiles }

$all = Get-PermissionAnnotations $javaFiles
$excluded = Get-PermissionAnnotations $excludedFiles
$scanned = Get-PermissionAnnotations $scannedFiles
$javaCodes = $scanned.Codes

# —— .NET：契约基线（动作 → 权限码；标记项不计入权限码集合）——
$baseline = Get-Content $BaselinePath -Raw -Encoding UTF8 | ConvertFrom-Json
$netCodes = @($baseline.codes | Sort-Object -Unique)
$netActions = @($baseline.actions.PSObject.Properties | Where-Object {
    $_.Value -notcontains '<anonymous>' -and $_.Value -notcontains '<authenticated>'
})

$diff = Compare-Object $javaCodes $netCodes
$javaOnly = @($diff | Where-Object SideIndicator -eq '<=' | Select-Object -ExpandProperty InputObject)
$netOnly = @($diff | Where-Object SideIndicator -eq '=>' | Select-Object -ExpandProperty InputObject | Sort-Object)
$blocking = @($javaOnly | Where-Object {
    $code = $_
    -not ($IgnoreJavaOnly | Where-Object { $code -match $_ })
})
$covered = $javaCodes.Count - $javaOnly.Count
$coverage = if ($javaCodes.Count -gt 0) {
    [math]::Round($covered * 100.0 / $javaCodes.Count, 1)
} else { 0 }

Write-Host '== 权限点静态比对（Java @SaCheckPermission vs .NET 契约基线） ==' -ForegroundColor Cyan
Write-Host ("Java 主源码：{0} 处注解 / {1} 个唯一权限码" -f $all.Count, $all.Codes.Count)
Write-Host ("  剔除模块（{0}）：{1} 处 / {2} 个码" -f ($ExcludeModules -join ','), $excluded.Count, $excluded.Codes.Count)
Write-Host ("  参与比对：{0} 处 / {1} 个码" -f $scanned.Count, $javaCodes.Count)
Write-Host ("NET ：{0} 个受保护动作 / {1} 个唯一权限码" -f $netActions.Count, $netCodes.Count)
Write-Host ("覆盖：{0}/{1}（{2}%）" -f $covered, $javaCodes.Count, $coverage)

Write-Host "`nJava 有、.NET 缺（$($javaOnly.Count)）：" -ForegroundColor Yellow
if ($javaOnly.Count -eq 0) {
    Write-Host '  （无）'
} else {
    $javaOnly | ForEach-Object { Write-Host "  - $_" }
}

Write-Host "`n.NET 有、Java 无（新增，允许但切流前需补菜单种子）（$($netOnly.Count)）：" -ForegroundColor Yellow
if ($netOnly.Count -eq 0) {
    Write-Host '  （无）'
} else {
    $netOnly | ForEach-Object { Write-Host "  + $_" }
}

if ($blocking.Count -gt 0) {
    Write-Host "`n未豁免的漏迁权限码（$($blocking.Count)）：" -ForegroundColor Red
    $blocking | ForEach-Object { Write-Host "  ! $_" }
} else {
    Write-Host "`n未豁免的漏迁权限码：无（参与比对的模块 100% 覆盖）" -ForegroundColor Green
}

if ($Strict -and $blocking.Count -gt 0) {
    exit 1
}
exit 0
