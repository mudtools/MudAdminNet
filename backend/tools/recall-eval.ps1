<#
.SYNOPSIS
    知识库召回评测回归门禁：执行离线评测并输出与基线的 diff 报告。

.DESCRIPTION
    面向 FR-KB-09 的固化流程，替代「口头承诺指标没退步」：
      1) 设置 MUDADMIN_RECALL_EVAL=1（-Perf 时同时设置 MUDADMIN_PERF_EVAL=1）；
      2) 运行 RecallEvaluationTests（默认加权求和融合 + RRF 回退两条路径，含基线断言），
         加 -Perf 时同时运行内置向量库扫描 P95 用例；
      3) 读取测试落盘的 backend/artifacts/recall/current*.json 与 Fixtures 中的 baseline；
      4) 生成 backend/artifacts/recall/latest-diff.md（指标对照表 + 判定 + 签核要求），控制台同步打印；
      5) 任一指标劣化或性能超出 25% 环境噪声容差即以非零退出。

    注意：基线只允许上调（棘轮）。确认收益后必须由人工更新 Fixtures 中对应 baseline 并随代码提交，
    禁止在脚本里自动改写基线。

.PARAMETER Perf
    同时执行性能基线用例（内置向量库全量扫描 P95，播种 10 万分段，耗时约数分钟）。

.PARAMETER Framework
    目标框架，默认 net10.0。

.EXAMPLE
    ./tools/recall-eval.ps1
    ./tools/recall-eval.ps1 -Perf
#>
param(
    [switch]$Perf,
    [string]$Framework = 'net10.0'
)

$ErrorActionPreference = 'Stop'
$backendRoot = Split-Path -Parent $PSScriptRoot
$fixtures = Join-Path $backendRoot 'tests/MudAdmin.Modules.AiKnowledge.Tests/Retrieval/Fixtures'
$artifacts = Join-Path $backendRoot 'artifacts/recall'
$testProject = 'tests/MudAdmin.Modules.AiKnowledge.Tests/MudAdmin.Modules.AiKnowledge.Tests.csproj'
$perfTolerance = 1.25

$env:MUDADMIN_RECALL_EVAL = '1'
if ($Perf) { $env:MUDADMIN_PERF_EVAL = '1' }

$script:regression = $false
$script:lines = [System.Collections.Generic.List[string]]::new()

function Add-MetricRow {
    param(
        [string]$Name,
        [double]$Baseline,
        [double]$Current,
        [bool]$HigherIsBetter
    )
    $delta = $Current - $Baseline
    $verdict = '持平'
    if ([math]::Abs($delta) -gt 0.00005) {
        $improved = if ($HigherIsBetter) { $delta -gt 0 } else { $delta -lt 0 }
        $verdict = if ($improved) { '提升' } else { '劣化' }
        if (-not $improved) { $script:regression = $true }
    }
    $script:lines.Add(('| {0} | {1:0.####} | {2:0.####} | {3:+0.####;-0.####;0} | {4} |' -f `
        $Name, $Baseline, $Current, $delta, $verdict))
}

function Add-RecallSection {
    param([string]$Title, [string]$BaselineFile, [string]$CurrentFile)
    $baselinePath = Join-Path $fixtures $BaselineFile
    $currentPath = Join-Path $artifacts $CurrentFile
    if (-not (Test-Path $baselinePath)) {
        $script:lines.Add("## $Title`n`n基线缺失：$baselinePath")
        $script:regression = $true
        return
    }
    if (-not (Test-Path $currentPath)) {
        $script:lines.Add("## $Title`n`n本轮报告缺失：$currentPath（评测用例可能未运行）")
        $script:regression = $true
        return
    }
    $baseline = Get-Content $baselinePath -Raw | ConvertFrom-Json
    $current = Get-Content $currentPath -Raw | ConvertFrom-Json
    $script:lines.Add("## $Title")
    $script:lines.Add('')
    $script:lines.Add('| 指标 | 基线 | 当前 | 变化 | 判定 |')
    $script:lines.Add('|---|---:|---:|---:|---|')
    Add-MetricRow -Name 'Recall@1' -Baseline ([double]$baseline.RecallAt1) -Current ([double]$current.RecallAt1) -HigherIsBetter $true
    Add-MetricRow -Name 'Recall@3' -Baseline ([double]$baseline.RecallAt3) -Current ([double]$current.RecallAt3) -HigherIsBetter $true
    Add-MetricRow -Name 'Recall@5' -Baseline ([double]$baseline.RecallAt5) -Current ([double]$current.RecallAt5) -HigherIsBetter $true
    Add-MetricRow -Name 'MRR' -Baseline ([double]$baseline.Mrr) -Current ([double]$current.Mrr) -HigherIsBetter $true
    Add-MetricRow -Name '引用准确率' -Baseline ([double]$baseline.CitationAccuracy) -Current ([double]$current.CitationAccuracy) -HigherIsBetter $true
    Add-MetricRow -Name '误挂率' -Baseline ([double]$baseline.FalseAttachmentRate) -Current ([double]$current.FalseAttachmentRate) -HigherIsBetter $false
    $script:lines.Add('')
    $script:lines.Add(("样本 {0} 条（可答 {1}、无命中 {2}）→ 当前样本 {3} 条（可答 {4}、无命中 {5}）" -f `
        $baseline.Queries, $baseline.Answerable, $baseline.ExcludedNoHit, `
        $current.Queries, $current.Answerable, $current.ExcludedNoHit))
    $script:lines.Add('')
}

function Add-MultiHopSection {
    $path = Join-Path $artifacts 'current-multihop.json'
    if (-not (Test-Path $path)) { return }
    $mh = Get-Content $path -Raw | ConvertFrom-Json
    $script:lines.Add('## 多跳样本（收益闸门输入，未开启图谱/Agentic 的当前对照）')
    $script:lines.Add('')
    $script:lines.Add('| 指标 | 数值 |')
    $script:lines.Add('|---|---:|')
    $script:lines.Add(('| 可答样本 | {0} |' -f $mh.Answerable))
    $script:lines.Add(('| Recall@1 | {0:0.####} |' -f ([double]$mh.RecallAt1)))
    $script:lines.Add(('| Recall@3 | {0:0.####} |' -f ([double]$mh.RecallAt3)))
    $script:lines.Add(('| Recall@5 | {0:0.####} |' -f ([double]$mh.RecallAt5)))
    $script:lines.Add(('| MRR | {0:0.####} |' -f ([double]$mh.Mrr)))
    $script:lines.Add(('| 引用准确率 | {0:0.####} |' -f ([double]$mh.CitationAccuracy)))
    $script:lines.Add(('| 误挂率 | {0:0.####} |' -f ([double]$mh.FalseAttachmentRate)))
    $script:lines.Add('')
}

function Add-PerformanceSection {
    $baselinePath = Join-Path $fixtures 'perf-baseline.json'
    $currentPath = Join-Path $artifacts 'current-perf.json'
    if (-not (Test-Path $currentPath)) {
        $script:lines.Add('## 性能（内置向量库扫描 P95）`n`n本轮报告缺失：' + $currentPath)
        return
    }
    $baseline = Get-Content $baselinePath -Raw | ConvertFrom-Json
    $current = Get-Content $currentPath -Raw | ConvertFrom-Json
    $script:lines.Add('## 性能（内置向量库扫描 P95）')
    $script:lines.Add('')
    $script:lines.Add('| 口径 | 基线(ms) | 当前(ms) | 阈值(ms) | 判定 |')
    $script:lines.Add('|---|---:|---:|---:|---|')
    foreach ($pair in @(@('TopK=5 扫描', 'ScanP95Ms'), @('粗排池 CoarseTopK 扫描', 'CoarseP95Ms'))) {
        $limit = [double]$baseline.$($pair[1]) * $perfTolerance
        $value = [double]$current.$($pair[1])
        $verdict = if ($value -le $limit) { '通过' } else { '劣化' }
        if ($verdict -eq '劣化') { $script:regression = $true }
        $script:lines.Add(('| {0} | {1:0.###} | {2:0.###} | {3:0.###} | {4} |' -f `
            $pair[0], [double]$baseline.$($pair[1]), $value, $limit, $verdict))
    }
    $script:lines.Add('')
    $script:lines.Add(("分段规模 {0}，迭代 {1} 次取 P95；允许 {2} 倍环境噪声容差。" -f `
        $current.Chunks, $current.Iterations, $perfTolerance))
    $script:lines.Add('')
}

Push-Location $backendRoot
try {
    $filter = 'FullyQualifiedName~RecallEvaluationTests'
    if ($Perf) { $filter += '|FullyQualifiedName~BuiltInVectorStoreScanPerformanceTests' }
    Write-Host '== 召回评测（含基线断言）==' -ForegroundColor Cyan
    dotnet test $testProject --nologo -f $Framework --filter $filter -- xUnit.ParallelizeTestCollections=false | Out-Host
    $testExit = $LASTEXITCODE

    $script:lines.Add('# 知识库召回评测回归 diff')
    $script:lines.Add('')
    $script:lines.Add(('生成时间：{0}' -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss')))
    $script:lines.Add('')
    Add-RecallSection -Title '默认融合（加权求和）' -BaselineFile 'recall-baseline.json' -CurrentFile 'current.json'
    Add-RecallSection -Title 'RRF 回退路径' -BaselineFile 'recall-baseline-rrf.json' -CurrentFile 'current-rrf.json'
    Add-MultiHopSection
    if ($Perf) { Add-PerformanceSection }

    $script:lines.Add('## 签核要求')
    $script:lines.Add('')
    $script:lines.Add('- 基线只允许上调（棘轮）：任一指标劣化即不可合入，需先定位原因。')
    $script:lines.Add('- 若确属收益，须更新 Fixtures 中对应 baseline 文件并随代码提交，提交说明记录「指标名 + 旧值→新值 + 样本/语料变更」。')
    $script:lines.Add('- 性能 P95 允许 25% 环境噪声容差；超阈值视为真实劣化，需人工复核或重新采集基线。')
    $script:lines.Add('')

    if (-not (Test-Path $artifacts)) { New-Item -ItemType Directory -Path $artifacts -Force | Out-Null }
    $reportPath = Join-Path $artifacts 'latest-diff.md'
    Set-Content -Path $reportPath -Value $script:lines -Encoding UTF8
    Write-Host ''
    Get-Content $reportPath | Write-Host

    if ($testExit -ne 0) {
        Write-Host '评测用例失败（指标低于基线或运行异常），详见上方报告。' -ForegroundColor Red
        exit 1
    }
    if ($script:regression) {
        Write-Host 'diff 报告显示存在劣化项，需人工复核后再决定是否更新基线。' -ForegroundColor Yellow
        exit 1
    }

    Write-Host ('评测回归门禁通过，报告：{0}' -f $reportPath) -ForegroundColor Green
    exit 0
}
finally {
    Pop-Location
    Remove-Item Env:MUDADMIN_RECALL_EVAL -ErrorAction SilentlyContinue
    Remove-Item Env:MUDADMIN_PERF_EVAL -ErrorAction SilentlyContinue
}
