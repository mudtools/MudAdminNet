<#
.SYNOPSIS
    后端注释度量报告（只读，对应 docs/需求说明-01-系统基础设施.md）。

.DESCRIPTION
    扫描 backend/{framework,modules,hosts,tests,tools} 下的 .cs（排除 bin/obj），统计：
      总量与按目录分解、/// 与 // 分解、连续注释块分布、Top 20 文件、docs/ 引用分布、
      禁用标记（工单号/里程碑号/章节号）、装饰线、超长行、入口层 Program.cs 密度。
    软阈值告警：非契约实现类中单文件注释密度超 -DensityWarnPercent 的列入告警清单，
      用于识别「整段逐行注解式」疑似啰嗦（单行注释块占比仅作展示列，不据此判定），
      仅提醒人工复核，不参与任何判定。
    只做度量，不做判定：规则权威在 tests/MudAdmin.ArchTests/SourceHygiene/CommentHygieneArchitectureTests.cs；
    本脚本退出码永不因指标超阈值而非零（0 正常 / 2 参数错误）。

.PARAMETER Format
    输出格式：markdown（默认） / csv。

.PARAMETER Output
    将报告写入指定文件（父目录不存在时自动创建）；不给则只打印到控制台。

    告警只针对「非契约实现类」：排除 Dtos/Contracts/Ports/Options/Domain/EntityMappings/Seeding/Install
      目录与 tests、及总行 < 80 或注释 < 25 的小文件（逐成员 `<summary>` 属 API 文档，不计入啰嗦）。

.PARAMETER DensityWarnPercent
    非契约实现类的注释密度软告警阈值（行首注释 / 总行，百分比）。默认 40。

.EXAMPLE
    pwsh ./tools/comment-audit.ps1
    pwsh ./tools/comment-audit.ps1 -Format csv -Output artifacts/comment-audit.csv
#>
param(
    [ValidateSet('markdown', 'csv')]
    [string]$Format = 'markdown',
    [string]$Output,
    [double]$DensityWarnPercent = 40
)

$ErrorActionPreference = 'Stop'
$backendRoot = Split-Path -Parent $PSScriptRoot

$scanDirectories = @('framework', 'modules', 'hosts', 'tests', 'tools') |
    ForEach-Object { Join-Path $backendRoot $_ } |
    Where-Object { Test-Path $_ }

$files = @($scanDirectories | ForEach-Object {
    Get-ChildItem -Path $_ -Recurse -Filter '*.cs' -File |
        Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' }
})

if ($files.Count -eq 0) {
    Write-Host '未扫描到任何 .cs 文件，请确认在 backend/ 下执行。' -ForegroundColor Red
    exit 2
}

$forbiddenPattern = '(BUG-\d+|PRD-\d+|迭代\s*[A-Z]|M\d-\d+|§\s*\d)'
$decorPattern = '^//+\s*[\u2014\u2013=*]{2,}'

$totalLines = 0
$commentLines = 0
$docLines = 0
$forbiddenLines = 0
$forbiddenFiles = 0
$docsRefLines = 0
$docsRefFiles = 0
$decorLines = 0
$long120 = 0
$long140 = 0
$maxLen = 0
$maxDocBlock = 0
$maxSlashBlock = 0
$docBlockOver15 = 0
$slashBlockOver6 = 0

$perDirectory = [ordered]@{}
$perFile = [System.Collections.Generic.List[object]]::new()
$perFileForbidden = @{}
$perFileDocsRef = @{}

function Add-DirectoryStat([string]$name) {
    if (-not $perDirectory.Contains($name)) {
        $perDirectory[$name] = [pscustomobject]@{ Files = 0; Slash = 0; Doc = 0 }
    }
    return $perDirectory[$name]
}

foreach ($file in $files) {
    $relative = $file.FullName.Substring($backendRoot.Length + 1).Replace('\', '/')
    $top = ($relative -split '/')[0]
    $dirStat = Add-DirectoryStat $top
    $dirStat.Files++

    $lines = [System.IO.File]::ReadAllLines($file.FullName)
    $totalLines += $lines.Count

    $fileComment = 0
    $fileDoc = 0
    $fileBlocks = 0
    $fileSingleBlocks = 0
    $curBlock = 0
    $runDoc = 0
    $runSlash = 0
    $inRawString = $false

    foreach ($line in $lines) {
        # 原始字符串（"""）区间内的整行不是注释，避免把示例文本计入库统计。
        # 分隔符按本行出现次数的奇偶翻转状态：同行「开 + 闭」净变化为零。
        $delimiterCount = ([regex]::Matches($line, '"""')).Count
        if ($inRawString) {
            if ($delimiterCount % 2 -eq 1) { $inRawString = $false }
            continue
        }

        $trimmed = $line.TrimStart()
        if (-not $trimmed.StartsWith('//')) {
            # 非注释行结束当前注释块：按块长度累计块数（长度=1 记为单行注解块）。
            if ($curBlock -gt 0) {
                $fileBlocks++
                if ($curBlock -eq 1) { $fileSingleBlocks++ }
                $curBlock = 0
            }
            $runDoc = 0
            $runSlash = 0
            if ($delimiterCount % 2 -eq 1) { $inRawString = $true }
            continue
        }

        $isDoc = $trimmed.StartsWith('///')
        $commentLines++
        $fileComment++
        $curBlock++
        $dirStat.Slash++
        if ($isDoc) { $docLines++; $fileDoc++; $dirStat.Doc++; $runDoc++; $runSlash = 0 }
        else { $runSlash++; $runDoc = 0 }

        if ($runDoc -gt $maxDocBlock) { $maxDocBlock = $runDoc }
        if ($runSlash -gt $maxSlashBlock) { $maxSlashBlock = $runSlash }
        if ($runDoc -ge 15) { $script:docBlockOver15++ }
        if ($runSlash -ge 7) { $script:slashBlockOver6++ }

        if ($trimmed -cmatch $forbiddenPattern) {
            $forbiddenLines++
            $perFileForbidden[$relative] = 1 + $(if ($perFileForbidden.ContainsKey($relative)) { $perFileForbidden[$relative] } else { 0 })
        }
        if ($trimmed.Contains('docs/')) {
            $docsRefLines++
            $perFileDocsRef[$relative] = 1 + $(if ($perFileDocsRef.ContainsKey($relative)) { $perFileDocsRef[$relative] } else { 0 })
        }
        if ($trimmed -cmatch $decorPattern) { $decorLines++ }
        if ($line.Length -gt 120) { $long120++ }
        if ($line.Length -gt 140) { $long140++ }
        if ($line.Length -gt $maxLen) { $maxLen = $line.Length }
    }

    # 文件末尾仍在注释块内：补结算尾块。
    if ($curBlock -gt 0) {
        $fileBlocks++
        if ($curBlock -eq 1) { $fileSingleBlocks++ }
        $curBlock = 0
    }

    $perFile.Add([pscustomobject]@{
        File = $relative; Total = $lines.Count; Comment = $fileComment; Doc = $fileDoc
        Blocks = $fileBlocks; SingleBlocks = $fileSingleBlocks
    })
}

$forbiddenFiles = $perFileForbidden.Count
$docsRefFiles = $perFileDocsRef.Count
$docsRefOver2 = @($perFileDocsRef.GetEnumerator() | Where-Object { $_.Value -gt 2 }).Count

# 入口层（5 个宿主入口 + AppHost）单独成表
$entryFiles = @($perFile | Where-Object { $_.File -match '^hosts/[^/]+/(Program|Startup)\.cs$' })
$entryTotal = ($entryFiles | Measure-Object -Property Comment -Sum).Sum

$top20 = @($perFile | Sort-Object -Property Comment -Descending | Select-Object -First 20)
$topDocsRef = @($perFileDocsRef.GetEnumerator() | Sort-Object -Property Value -Descending | Select-Object -First 10)

# 软阈值告警：只对「非契约实现类」按注释密度判定（排除逐成员 summary 的契约/领域/选项/端口/映射/种子/安装目录与测试、小文件），
# 仅提醒人工复核，不作阻断依据。单行块占比仅作展示列：逐成员文档天然偏高，不据此告警。
$contractDirPattern = 'Dtos/|\.Contracts/|/Ports/|/Options/|\.Domain/|/EntityMappings/|/Seeding/|/Install/|^tests/'
$warnings = [System.Collections.Generic.List[object]]::new()
foreach ($f in $perFile) {
    if ($f.File -match $contractDirPattern) { continue }
    if ($f.Total -lt 80 -or $f.Comment -lt 25) { continue }
    $density = [math]::Round($f.Comment / $f.Total * 100, 1)
    $single = if ($f.Blocks -gt 0) { [math]::Round($f.SingleBlocks / $f.Blocks * 100, 1) } else { 0 }
    if ($density -gt $DensityWarnPercent) {
        $warnings.Add([pscustomobject]@{
            File = $f.File; Total = $f.Total; Comment = $f.Comment; Density = $density
            Blocks = $f.Blocks; SingleBlocks = $f.SingleBlocks; Single = $single
        })
    }
}

if ($Format -eq 'csv') {
    $rows = [System.Collections.Generic.List[string]]::new()
    $rows.Add('Section,Key,Value')
    $rows.Add("总量,文件数,$($files.Count)")
    $rows.Add("总量,代码总行,$totalLines")
    $rows.Add("总量,行首注释合计,$commentLines")
    $rows.Add("总量,///,$docLines")
    $rows.Add("总量,//,$($commentLines - $docLines)")
    $rows.Add("内容,禁用标记行,$forbiddenLines")
    $rows.Add("内容,禁用标记文件,$forbiddenFiles")
    $rows.Add("内容,docs引用行,$docsRefLines")
    $rows.Add("内容,docs引用文件,$docsRefFiles")
    $rows.Add("内容,docs引用超2文件,$docsRefOver2")
    $rows.Add("内容,装饰线,$decorLines")
    $rows.Add("内容,注释行>120字符,$long120")
    $rows.Add("内容,注释行>140字符,$long140")
    $rows.Add("内容,最长注释行,$maxLen")
    $rows.Add("块,最长///块,$maxDocBlock")
    $rows.Add("块,最长//块,$maxSlashBlock")
    $rows.Add("块,≥15行///块,$docBlockOver15")
    $rows.Add("块,>6行//块,$slashBlockOver6")
    $rows.Add("入口层,//合计,$entryTotal")
    $rows.Add("告警,命中文件数,$($warnings.Count)")
    foreach ($w in ($warnings | Sort-Object -Property Density -Descending)) {
        $rows.Add("告警,$($w.File);密度=$($w.Density)%;单行占比=$($w.Single)%")
    }
    foreach ($kv in $perDirectory.GetEnumerator()) {
        $rows.Add("目录,$($kv.Key)/文件,$($kv.Value.Files)")
        $rows.Add("目录,$($kv.Key)/行首注释,$($kv.Value.Slash)")
        $rows.Add("目录,$($kv.Key)///,$($kv.Value.Doc)")
    }
    $report = $rows -join "`n"
}
else {
    $sb = [System.Collections.Generic.List[string]]::new()
    $sb.Add('# 后端注释度量报告')
    $sb.Add('')
    $sb.Add("> 生成时间：$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')；口径：行首 `//` 计数，排除 `bin`/`obj` 与原始字符串区间。")
    $sb.Add('')
    $sb.Add('## 总量')
    $sb.Add('')
    $sb.Add('| 指标 | 值 |')
    $sb.Add('|---|---|')
    $sb.Add('| .cs 文件 | ' + $files.Count + ' |')
    $sb.Add('| 代码总行 | ' + $totalLines + ' |')
    $sb.Add('| 行首注释合计 | ' + $commentLines + ' |')
    $sb.Add('| 其中 /// | ' + $docLines + ' |')
    $sb.Add('| 其中 // | ' + ($commentLines - $docLines) + ' |')
    $sb.Add('')
    $sb.Add('## 内容性指标')
    $sb.Add('')
    $sb.Add('| 指标 | 值 |')
    $sb.Add('|---|---|')
    $sb.Add("| 禁用标记（行 / 文件） | $forbiddenLines / $forbiddenFiles |")
    $sb.Add('| docs/ 引用（行 / 文件 / 超 2 处文件） | ' + $docsRefLines + ' / ' + $docsRefFiles + ' / ' + $docsRefOver2 + ' |')
    $sb.Add('| 装饰线 | ' + $decorLines + ' |')
    $sb.Add('| 注释行 >120 / >140 字符（最长） | ' + $long120 + ' / ' + $long140 + '（' + $maxLen + '） |')
    $sb.Add('| 最长 /// 块 / 最长 // 块 | ' + $maxDocBlock + ' / ' + $maxSlashBlock + ' |')
    $sb.Add('| ≥15 行 /// 块 / >6 行 // 块 | ' + $docBlockOver15 + ' / ' + $slashBlockOver6 + ' |')
    $sb.Add('| 入口层 // 合计（5 个宿主入口 + AppHost） | ' + $entryTotal + ' |')
    $sb.Add('')
    $sb.Add('## 按目录')
    $sb.Add('')
    $sb.Add('| 目录 | 文件 | 行首注释 | `///` |')
    $sb.Add('|---|---|---|---|')
    foreach ($kv in $perDirectory.GetEnumerator()) {
        $sb.Add('| ' + $kv.Key + '/ | ' + $kv.Value.Files + ' | ' + $kv.Value.Slash + ' | ' + $kv.Value.Doc + ' |')
    }
    $sb.Add('')
    $sb.Add('## Top 20 注释最多文件')
    $sb.Add('')
    $sb.Add('| 文件 | 总行 | 行首注释 | `///` |')
    $sb.Add('|---|---|---|---|')
    foreach ($item in $top20) {
        $sb.Add('| ' + $item.File + ' | ' + $item.Total + ' | ' + $item.Comment + ' | ' + $item.Doc + ' |')
    }
    $sb.Add('')
    $sb.Add('## 软阈值告警（只报告不阻断）')
    $sb.Add('')
    $sb.Add("> 仅统计非契约实现类（排除 Dtos/Contracts/Ports/Options/Domain/EntityMappings/Seeding/Install 及 tests、总行 < 80 或注释 < 25 的小文件），注释密度 > $DensityWarnPercent% 才列入；单行占比列仅供参照。仅提醒人工复核，不影响退出码。")
    $sb.Add('')
    $sb.Add('| 文件 | 总行 | 行首注释 | 密度 | 注释块 | 单行块 | 单行占比 |')
    $sb.Add('|---|---|---|---|---|---|---|')
    foreach ($w in ($warnings | Sort-Object -Property Density -Descending)) {
        $sb.Add('| ' + $w.File + ' | ' + $w.Total + ' | ' + $w.Comment + ' | ' + $w.Density + '% | ' + $w.Blocks + ' | ' + $w.SingleBlocks + ' | ' + $w.Single + '% |')
    }
    $sb.Add('')
    $sb.Add('## `docs/` 引用 Top 10')
    $sb.Add('')
    $sb.Add('| 文件 | 引用行数 |')
    $sb.Add('|---|---|')
    foreach ($kv in $topDocsRef) {
        $sb.Add('| ' + $kv.Key + ' | ' + $kv.Value + ' |')
    }
    $sb.Add('')
    $report = $sb -join "`n"
}

if ($Output) {
    $parent = Split-Path -Parent $Output
    if ($parent -and -not (Test-Path $parent)) {
        New-Item -ItemType Directory -Force -Path $parent | Out-Null
    }
    $report | Out-File -FilePath $Output -Encoding utf8
    Write-Host "报告已写入：$Output" -ForegroundColor Green
}
else {
    Write-Host $report
}

exit 0
