<#
.SYNOPSIS
    本地交付门禁（对应 docs/需求说明-01-系统基础设施.md 第四章 Gate v2 与 backend/AGENTS.md「交付门槛」）。

.DESCRIPTION
    一次执行「构建 + 全部测试工程 + 覆盖率校验（+ 可选回归工具）」，任一环节失败即以非零退出码结束。
    Gate v2 相对 v1 的变化：
      1) 测试工程自动发现：扫描 tests/**/*.csproj（排除 TestKit），新增测试工程必然被执行（不再手维护清单）；
      2) 单 TFM：默认只跑 -Framework（默认 net10.0），避免同一用例跑两遍；双 TFM 用 -AllFrameworks；
      3) 覆盖率：每个套件带 coverlet 采集到本次运行独立目录，末尾按 tools/coverage-thresholds.json 校验阈值（棘轮）；
         采集有明显开销（本机 UnitTests 单套约多花 4 分钟），因此 Fast 默认关闭，用 -Coverage 打开；
         Full/Nightly 默认开启——覆盖率是发布门槛，不是每次改代码的等待成本；
      4) 分层执行：集成用例按 xUnit Trait 分组，Fast 只跑 Category=Component（离线），
         Full 追加 Category=E2E（缺 Redis/Docker 的用例以 Skip 计入报告，不再假绿）；
      5) 报告：各套件耗时、通过/失败/跳过统计统一汇总。

.PARAMETER Profile
    Fast（默认，交付前必过）/ Full（含 E2E 与代码生成冒烟）/ Nightly（全量 + 性能用例）。

.PARAMETER Framework
    测试执行的目标框架，默认 net10.0。

.PARAMETER AllFrameworks
    测试不传 -f，按 Directory.Build.props 的双 TFM 全跑（Nightly/发布用）。

.PARAMETER SkipIntegration
    跳过集成测试子集（仅排障使用，交付前不得跳过）。

.PARAMETER IncludeGenSmoke
    执行代码生成物真编译冒烟（tools/GenCompileSmoke）；Full/Nightly 默认开启。

.PARAMETER SkipGenSmoke
    Full/Nightly 下强制跳过代码生成冒烟。

.PARAMETER IncludeSeedSmoke
    执行种子幂等冒烟（tools/SeedSmoke，需要一次性测试库，供 Full/Nightly 使用）。

.PARAMETER Coverage
    Fast 档位下强制开启覆盖率采集与阈值校验（默认只在 Full/Nightly 开启）。

.PARAMETER NoCoverage
    关闭覆盖率采集与阈值校验（仅排障使用）。

.EXAMPLE
    ./tools/gate.ps1                       # Fast：构建 + 全部套件 + 离线 Component 集成，不采集覆盖率
    ./tools/gate.ps1 -Coverage             # Fast + 覆盖率阈值校验
    ./tools/gate.ps1 -Profile Full         # 发布前：含 E2E + 覆盖率 + 代码生成冒烟
    ./tools/gate.ps1 -Profile Full -IncludeSeedSmoke
    ./tools/gate.ps1 -NoCoverage -SkipIntegration   # 排障
#>
param(
    [ValidateSet('Fast', 'Full', 'Nightly')]
    [string]$Profile = 'Fast',
    [string]$Framework = 'net10.0',
    [switch]$AllFrameworks,
    [switch]$SkipIntegration,
    [switch]$IncludeGenSmoke,
    [switch]$SkipGenSmoke,
    [switch]$IncludeSeedSmoke,
    [switch]$Coverage,
    [switch]$NoCoverage
)

$ErrorActionPreference = 'Stop'
$backendRoot = Split-Path -Parent $PSScriptRoot
$failed = [System.Collections.Generic.List[string]]::new()
$timings = [System.Collections.Generic.List[object]]::new()
$settingsFile = Join-Path $PSScriptRoot 'coverage.runsettings'
$runId = Get-Date -Format 'yyyyMMdd-HHmmss'
$coverageRaw = Join-Path $backendRoot "artifacts/coverage/raw/$runId"

$runGenSmoke = ($IncludeGenSmoke -or $Profile -in @('Full', 'Nightly')) -and -not $SkipGenSmoke
$frameworkArgs = if ($AllFrameworks) { @() } else { @('-f', $Framework) }
$integrationProject = 'tests/MudAdmin.IntegrationTests/MudAdmin.IntegrationTests.csproj'
# 覆盖率策略：Fast 默认不采集（采集开销会顶穿 8 分钟交付门），Full/Nightly 默认采集；-Coverage/-NoCoverage 可覆盖。
$useCoverage = -not $NoCoverage -and ($Coverage -or $Profile -in @('Full', 'Nightly'))
$coverageArgs = if ($useCoverage) {
    @('--settings', $settingsFile, '--results-directory', $coverageRaw)
}
else {
    @()
}

function Invoke-Step {
    param(
        [string]$Name,
        [scriptblock]$Action
    )
    Write-Host "== $Name ==" -ForegroundColor Cyan
    $watch = [System.Diagnostics.Stopwatch]::StartNew()
    & $Action | Out-Host
    $exitCode = $LASTEXITCODE
    $watch.Stop()
    $script:timings.Add([pscustomobject]@{ Step = $Name; Seconds = [math]::Round($watch.Elapsed.TotalSeconds, 1) })
    return ($exitCode -eq 0)
}

Push-Location $backendRoot
try {
    Write-Host '== build ==' -ForegroundColor Cyan
    $buildWatch = [System.Diagnostics.Stopwatch]::StartNew()
    # Fast 档测试只跑单一 TFM（-Framework，默认 net10.0），构建同步只编该 TFM，省掉另一套 TFM 的整轮编译；
    # Full/Nightly 保留双 TFM 构建（发布前需确认两套运行时都能编译）
    $buildArgs = @('build', 'MudAdmin.slnx', '--nologo', '-v', 'q')
    if ($Profile -eq 'Fast' -and -not $AllFrameworks) { $buildArgs += @('-f', $Framework) }
    dotnet @buildArgs | Out-Host
    $buildExit = $LASTEXITCODE
    $buildWatch.Stop()
    $timings.Add([pscustomobject]@{ Step = 'build'; Seconds = [math]::Round($buildWatch.Elapsed.TotalSeconds, 1) })
    if ($buildExit -ne 0) { $failed.Add('build') }

    # ---- 测试工程自动发现：建了测试工程就必须被执行 ----
    # 相对路径用字符串裁剪而非 [System.IO.Path]::GetRelativePath（后者 .NET Core 才有，Windows PowerShell 5.1 不可用）
    $suites = @(Get-ChildItem -Path (Join-Path $backendRoot 'tests') -Recurse -Filter '*.csproj' -File |
            Where-Object { $_.FullName -notmatch '\\TestKit\\' } |
            ForEach-Object {
                $_.FullName.Substring($backendRoot.Length).TrimStart([char]'\', [char]'/').Replace('\', '/')
            } |
            Sort-Object)
    if ($suites.Count -eq 0) {
        Write-Host '未发现任何测试工程（tests/**/*.csproj）' -ForegroundColor Red
        $failed.Add('discover-suites')
    }
    Write-Host ("发现 {0} 个测试工程：{1}" -f $suites.Count, ($suites -join '; '))

    foreach ($suite in $suites) {
        # 集成工程按 Trait 分层单独执行（见下方），避免全量跑两遍
        if ($suite -eq $integrationProject) { continue }
        Write-Host "== $suite ==" -ForegroundColor Cyan
        # xUnit 并行会与 FreeSql/Sqlite 全局映射初始化竞态（backend/AGENTS.md 明确要求串行）
        $testArgs = @('test', $suite, '--nologo', '--no-build') + $frameworkArgs + $coverageArgs +
            @('--', 'xUnit.ParallelizeTestCollections=false')
        $watch = [System.Diagnostics.Stopwatch]::StartNew()
        dotnet @testArgs | Out-Host
        $testExit = $LASTEXITCODE
        $watch.Stop()
        $timings.Add([pscustomobject]@{ Step = $suite; Seconds = [math]::Round($watch.Elapsed.TotalSeconds, 1) })
        if ($testExit -ne 0) { $failed.Add($suite) }
    }

    if (-not $SkipIntegration) {
        if ($suites -notcontains $integrationProject) {
            Write-Host '未发现 IntegrationTests 工程，跳过集成子集' -ForegroundColor Yellow
        }
        else {
            # 分层过滤：Fast 只跑离线 Component；Full 追加 E2E（缺依赖的用例自行 Skip 并计入报告）；Nightly 全量
            $categoryFilter = switch ($Profile) {
                'Fast' { 'Category=Component' }
                'Full' { 'Category=Component|Category=E2E' }
                default { '' }
            }
            $label = if ($categoryFilter) { $categoryFilter } else { '全量（含 Performance）' }
            Write-Host "== IntegrationTests（$Profile / $label）==" -ForegroundColor Cyan
            $testArgs = @('test', $integrationProject, '--nologo', '--no-build') + $frameworkArgs + $coverageArgs
            if ($categoryFilter) { $testArgs += @('--filter', $categoryFilter) }
            $testArgs += @('--', 'xUnit.ParallelizeTestCollections=false')
            $watch = [System.Diagnostics.Stopwatch]::StartNew()
            dotnet @testArgs | Out-Host
            $testExit = $LASTEXITCODE
            $watch.Stop()
            $timings.Add([pscustomobject]@{ Step = "IntegrationTests($Profile)"; Seconds = [math]::Round($watch.Elapsed.TotalSeconds, 1) })
            if ($testExit -ne 0) { $failed.Add("IntegrationTests($Profile)") }
        }
    }

    if ($runGenSmoke) {
        # 多 TFM 工程必须显式指定框架，否则 dotnet run 直接报"请指定 --framework"
        $ok = Invoke-Step -Name 'GenCompileSmoke' -Action { dotnet run --project tools/GenCompileSmoke --nologo -f $Framework }
        if (-not $ok) { $failed.Add('GenCompileSmoke') }
    }

    if ($IncludeSeedSmoke) {
        $ok = Invoke-Step -Name 'SeedSmoke（种子幂等）' -Action { dotnet run --project tools/SeedSmoke --nologo }
        if (-not $ok) { $failed.Add('SeedSmoke') }
    }

    if ($useCoverage) {
        $ok = Invoke-Step -Name '覆盖率合并与阈值校验' -Action {
            & (Join-Path $PSScriptRoot 'coverage-report.ps1') -RawDir $coverageRaw
        }
        if (-not $ok) { $failed.Add('coverage') }
    }
    else {
        Write-Host '== 覆盖率采集：未启用（Fast 档位默认关闭，加 -Coverage 打开）==' -ForegroundColor DarkGray
    }
}
finally {
    Pop-Location
}

Write-Host ''
Write-Host '== 套件耗时 ==' -ForegroundColor Cyan
$timings | ForEach-Object { Write-Host ('{0,-56} {1,8}s' -f $_.Step, $_.Seconds) }
$totalSeconds = ($timings | Measure-Object -Property Seconds -Sum).Sum
Write-Host ('{0,-56} {1,8}s' -f '合计', [math]::Round($totalSeconds, 1))

if ($failed.Count -gt 0) {
    Write-Host "门禁失败：$($failed -join ' / ')" -ForegroundColor Red
    exit 1
}

Write-Host '全部门禁通过。' -ForegroundColor Green
exit 0
