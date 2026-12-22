<#
.SYNOPSIS
    覆盖率合并与阈值校验（对应 docs/需求说明-01-系统基础设施.md 第 4.4 节、T0-03）。

.DESCRIPTION
    1) 扫描 artifacts/coverage/raw 下所有 coverage.cobertura.xml，按「程序集 + 文件 + 行号」合并去重，
       得到跨测试套件的行/分支覆盖（同一行被多个套件覆盖只计一次，命中即覆盖）；
    2) 输出文本摘要（artifacts/coverage/TextSummary.txt）与机器可读摘要（summary.json）；
    3) 按 tools/coverage-thresholds.json 校验阈值（棘轮：只允许上调，不允许回退）；
    4) 若本机已安装 reportgenerator，额外产出 HTML 明细报告（可选，不作为门禁依据）。

.PARAMETER RawDir
    覆盖率原始结果目录，默认 backend/artifacts/coverage/raw。

.PARAMETER ThresholdFile
    阈值文件，默认 backend/tools/coverage-thresholds.json；文件不存在则只报告不校验。

.PARAMETER NoFail
    只出报告不阻断（用于观察基线时使用）。

.EXAMPLE
    ./tools/coverage-report.ps1
    ./tools/coverage-report.ps1 -NoFail
#>
param(
    [string]$RawDir,
    [string]$ThresholdFile,
    [switch]$NoFail
)

$ErrorActionPreference = 'Stop'
$backendRoot = Split-Path -Parent $PSScriptRoot
if (-not $RawDir) { $RawDir = Join-Path $backendRoot 'artifacts/coverage/raw' }
if (-not $ThresholdFile) { $ThresholdFile = Join-Path $PSScriptRoot 'coverage-thresholds.json' }
$reportDir = Join-Path $backendRoot 'artifacts/coverage'
New-Item -ItemType Directory -Force -Path $reportDir | Out-Null

if (-not (Test-Path $RawDir)) {
    Write-Host "未找到覆盖率原始目录：$RawDir（先执行 dotnet test --collect:`"XPlat Code Coverage`"）" -ForegroundColor Red
    exit 1
}

$files = Get-ChildItem -Path $RawDir -Recurse -Filter 'coverage.cobertura.xml' -File
if ($files.Count -eq 0) {
    Write-Host "覆盖率原始目录下没有 coverage.cobertura.xml：$RawDir" -ForegroundColor Red
    exit 1
}

# key = 程序集|文件|行号 → 是否命中；分支另记 key#branch|序号 → 是否命中
$lineHits = @{}
$branchHits = @{}
$pathCache = @{}
$backendRootPrefix = $backendRoot.Replace('\', '/').TrimEnd('/') + '/'

# cobertura 的 <class filename> 相对于各测试套件自己的 <sources> 根目录，
# 不同套件会产出 `MudAdmin.Domain/...` 与 `framework/MudAdmin.Domain/...` 两种写法，
# 必须归一化为相对后端根目录的统一路径，否则同一源码行会按两个键重复统计。
function Resolve-CanonicalFile([string]$fileName, [string[]]$sourceDirs, [string]$cacheKey) {
    if ($pathCache.ContainsKey($cacheKey)) { return $pathCache[$cacheKey] }
    $normalized = $fileName.Replace('\', '/')
    $resolved = $normalized
    foreach ($dir in $sourceDirs) {
        $candidate = Join-Path $dir $normalized
        if (Test-Path -LiteralPath $candidate -PathType Leaf) {
            $full = [System.IO.Path]::GetFullPath($candidate).Replace('\', '/')
            if ($full.StartsWith($backendRootPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
                $resolved = $full.Substring($backendRootPrefix.Length)
            }
            else {
                $resolved = $full
            }
            break
        }
    }
    if ($resolved.StartsWith('framework/', [System.StringComparison]::OrdinalIgnoreCase)) {
        $resolved = $resolved.Substring('framework/'.Length)
    }
    $pathCache[$cacheKey] = $resolved
    return $resolved
}

foreach ($file in $files) {
    [xml]$doc = Get-Content -Path $file.FullName -Raw
    $sourceDirs = @($doc.SelectNodes("//*[local-name()='sources']/*[local-name()='source']") |
            ForEach-Object { $_.InnerText.Trim() } |
            Where-Object { $_ })
    foreach ($package in $doc.SelectNodes("//*[local-name()='packages']/*[local-name()='package']")) {
        $assembly = $package.GetAttribute('name')
        if ([string]::IsNullOrWhiteSpace($assembly)) { continue }
        foreach ($class in $package.SelectNodes(".//*[local-name()='class']")) {
            $rawFileName = $class.GetAttribute('filename')
            $fileName = Resolve-CanonicalFile $rawFileName $sourceDirs "$($file.FullName)|$rawFileName"
            foreach ($line in $class.SelectNodes(".//*[local-name()='line']")) {
                $number = $line.GetAttribute('number')
                $key = "$assembly|$fileName|$number"
                $hits = [int]$line.GetAttribute('hits')
                if (-not $lineHits.ContainsKey($key) -or $hits -gt 0) {
                    $lineHits[$key] = $hits -gt 0
                }

                if ($line.GetAttribute('branch') -eq 'true') {
                    $condition = $line.GetAttribute('condition-coverage')   # 形如 "50% (1/2)"
                    if ($condition -match '\((\d+)/(\d+)\)') {
                        $covered = [int]$Matches[1]
                        $total = [int]$Matches[2]
                        for ($i = 0; $i -lt $total; $i++) {
                            $bKey = "$key#b$i"
                            $isHit = $i -lt $covered
                            if (-not $branchHits.ContainsKey($bKey) -or $isHit) {
                                $branchHits[$bKey] = $isHit
                            }
                        }
                    }
                }
            }
        }
    }
}

function Get-ShortAssemblyName([string]$assembly) {
    return $assembly.Split(',')[0].Trim()
}

$stats = @{}
foreach ($key in $lineHits.Keys) {
    $assembly = Get-ShortAssemblyName ($key.Split('|')[0])
    if (-not $stats.ContainsKey($assembly)) {
        $stats[$assembly] = [pscustomobject]@{ Lines = 0; LinesCovered = 0; Branches = 0; BranchesCovered = 0 }
    }
    $stats[$assembly].Lines++
    if ($lineHits[$key]) { $stats[$assembly].LinesCovered++ }
}
foreach ($key in $branchHits.Keys) {
    $assembly = Get-ShortAssemblyName ($key.Split('|')[0])
    if (-not $stats.ContainsKey($assembly)) { continue }
    $stats[$assembly].Branches++
    if ($branchHits[$key]) { $stats[$assembly].BranchesCovered++ }
}

# 排除测试工程自身与测试基座
$targets = $stats.Keys | Where-Object {
    $_ -notmatch '\.Tests' -and $_ -notmatch 'TestKit' -and $_ -match '^MudAdmin'
} | Sort-Object

$thresholds = @{}
$defaultThreshold = $null
if (Test-Path $ThresholdFile) {
    $json = Get-Content -Path $ThresholdFile -Raw | ConvertFrom-Json
    foreach ($prop in $json.PSObject.Properties) {
        if ($prop.Name -eq 'default') { $defaultThreshold = $prop.Value; continue }
        $thresholds[$prop.Name] = $prop.Value
    }
}

$rows = @()
foreach ($assembly in $targets) {
    $s = $stats[$assembly]
    $lineRate = if ($s.Lines -gt 0) { [math]::Round(100.0 * $s.LinesCovered / $s.Lines, 1) } else { 0.0 }
    $branchRate = if ($s.Branches -gt 0) { [math]::Round(100.0 * $s.BranchesCovered / $s.Branches, 1) } else { 0.0 }
    $threshold = if ($thresholds.ContainsKey($assembly)) { $thresholds[$assembly] } else { $defaultThreshold }
    $lineFloor = if ($threshold -and $threshold.line) { [double]$threshold.line } else { $null }
    $status = if ($null -eq $lineFloor) { 'N/A' } elseif ($lineRate -ge $lineFloor) { 'OK' } else { 'BELOW' }
    $rows += [pscustomobject]@{
        Assembly     = $assembly
        Line         = $lineRate
        Branch       = $branchRate
        LineFloor    = $lineFloor
        Status       = $status
        Lines        = $s.Lines
        LinesCovered = $s.LinesCovered
    }
}

$totalLines = ($rows | Measure-Object -Property Lines -Sum).Sum
$totalCovered = ($rows | Measure-Object -Property LinesCovered -Sum).Sum
$overall = if ($totalLines -gt 0) { [math]::Round(100.0 * $totalCovered / $totalLines, 1) } else { 0.0 }

$out = @()
$out += '程序集覆盖面（跨套件合并，行/分支口径）'
$out += ('原始结果：{0} 个 cobertura 文件；程序集：{1} 个；整体行覆盖：{2}%' -f $files.Count, $rows.Count, $overall)
$out += ''
$out += ('{0,-44} {1,10} {2,10} {3,10} {4,6}' -f 'Assembly', 'Line%', 'Branch%', 'Floor', 'State')
foreach ($row in $rows) {
    $floorText = if ($null -eq $row.LineFloor) { '-' } else { [string]$row.LineFloor }
    $out += ('{0,-44} {1,10} {2,10} {3,10} {4,6}' -f $row.Assembly, $row.Line, $row.Branch, $floorText, $row.Status)
}

$summaryPath = Join-Path $reportDir 'TextSummary.txt'
$out | Set-Content -Path $summaryPath -Encoding utf8
$out | ForEach-Object { Write-Host $_ }

[pscustomobject]@{
    GeneratedAt = (Get-Date).ToString('s')
    OverallLine = $overall
    Assemblies  = $rows
} | ConvertTo-Json -Depth 5 | Set-Content -Path (Join-Path $reportDir 'summary.json') -Encoding utf8

# 可选：本机装了 reportgenerator 就额外产出 HTML 明细
$reportGenerator = Get-Command reportgenerator -ErrorAction SilentlyContinue
if ($reportGenerator) {
    Write-Host ''
    Write-Host '== reportgenerator：生成 HTML 明细 ==' -ForegroundColor Cyan
    & $reportGenerator.Source -reports:"$RawDir/**/coverage.cobertura.xml" `
        -targetdir:(Join-Path $reportDir 'report') `
        -reporttypes:"Cobertura;HtmlInline" `
        -assemblyfilters:"+MudAdmin.*;-MudAdmin.*Tests" | Out-Null
}
else {
    Write-Host ''
    Write-Host '（未安装 reportgenerator，跳过 HTML 明细；如需：dotnet tool install -g dotnet-reportgenerator-globaltool）' -ForegroundColor Yellow
}

$below = $rows | Where-Object { $_.Status -eq 'BELOW' }
if ($below.Count -gt 0) {
    Write-Host ''
    Write-Host ('覆盖率低于阈值（棘轮：不得回退）：' + (($below | ForEach-Object { "$($_.Assembly) $($_.Line)% < $($_.LineFloor)%" }) -join ' / ')) -ForegroundColor Red
    if (-not $NoFail) { exit 1 }
}

Write-Host ''
Write-Host "覆盖率摘要：$summaryPath" -ForegroundColor Green
exit 0
