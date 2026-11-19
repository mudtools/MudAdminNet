<#
.SYNOPSIS
    Strangler cutover / rollback drill (see docs/cutover-runbook.md).

.DESCRIPTION
    Switches module ownership by rewriting gateway strangler.override.json (reloadOnChange, no restart),
    then verifies the gateway snapshot via /gateway/strangler and probes each module through the gateway.
    Probe success means "not 502/504": 401/403/404 also prove traffic reached the target stack.

.PARAMETER Modules
    Module prefixes to switch (e.g. /system,/monitor,/workflow). Omitted = keep current ownership.

.PARAMETER Target
    Target stack: DotNet or Java.

.PARAMETER Rollback
    Emergency rollback: sets KillSwitch=true (all traffic back to Java); overrides Modules.

.PARAMETER DryRun
    Print the override file to be written; do not write and do not probe.

.EXAMPLE
    ./tools/cutover-drill.ps1 -Modules /system,/monitor -Target DotNet -DryRun

.EXAMPLE
    ./tools/cutover-drill.ps1 -Modules /workflow -Target DotNet

.EXAMPLE
    ./tools/cutover-drill.ps1 -Rollback
#>
param(
    [string[]]$Modules = @(),
    [ValidateSet('DotNet', 'Java')]
    [string]$Target = 'DotNet',
    [switch]$Rollback,
    [switch]$DryRun,
    [string]$GatewayUrl = 'http://127.0.0.1:5014',
    [int]$PropagateSeconds = 5
)

$ErrorActionPreference = 'Stop'

# -File 传入时 "a,b" 是单个字符串（不会自动拆数组），统一按逗号展开
$moduleList = @()
foreach ($entry in $Modules) {
    if ([string]::IsNullOrWhiteSpace($entry)) { continue }
    foreach ($part in ($entry -split ',')) {
        $trimmed = $part.Trim()
        if ($trimmed.Length -gt 0) { $moduleList += $trimmed }
    }
}

$overridePath = Join-Path (Split-Path -Parent $PSScriptRoot) 'gateways\RuoYi.Gateway\strangler.override.json'
if (-not (Test-Path -LiteralPath $overridePath)) {
    throw "Override file not found: $overridePath"
}

# UTF-8 without BOM: read explicitly, otherwise Windows PowerShell 5.1 falls back to ANSI and breaks JSON
$json = Get-Content -Raw -Encoding UTF8 -LiteralPath $overridePath | ConvertFrom-Json
if (-not $json.Strangler) {
    throw 'Override file is missing the Strangler node'
}
if (-not $json.Strangler.Modules) {
    $json.Strangler | Add-Member -NotePropertyName Modules -NotePropertyValue ([pscustomobject]@{})
}

$changed = @()
if ($Rollback) {
    $json.Strangler.KillSwitch = $true
    $changed += 'KillSwitch=true (all traffic -> Java)'
}
else {
    $json.Strangler.KillSwitch = $false
    foreach ($module in $moduleList) {
        $key = if ($module.StartsWith('/')) { $module } else { '/' + $module }
        $existing = $json.Strangler.Modules.PSObject.Properties[$key]
        if ($existing) {
            if ($existing.Value -ne $Target) {
                $changed += ('{0}: {1} -> {2}' -f $key, $existing.Value, $Target)
            }
            $existing.Value = $Target
        }
        else {
            $json.Strangler.Modules | Add-Member -NotePropertyName $key -NotePropertyValue $Target
            $changed += ('{0}: (new) -> {1}' -f $key, $Target)
        }
    }
}

$payload = $json | ConvertTo-Json -Depth 8

if ($DryRun) {
    Write-Host '== DryRun: content that would be written to strangler.override.json =='
    Write-Host $payload
    if ($changed.Count -eq 0) {
        Write-Host '(no effective change)'
    }
    return
}

[System.IO.File]::WriteAllText($overridePath, $payload, (New-Object System.Text.UTF8Encoding($false)))
if ($changed.Count -eq 0) {
    Write-Host 'Override written (ownership unchanged).'
}
else {
    Write-Host ('Override written: ' + ($changed -join '; '))
}

# -- wait for hot reload and verify gateway snapshot --
Write-Host ("Waiting {0}s for hot reload..." -f $PropagateSeconds)
Start-Sleep -Seconds $PropagateSeconds

$report = Invoke-RestMethod -Uri ($GatewayUrl + '/gateway/strangler') -TimeoutSec 10
Write-Host ('Gateway snapshot: killSwitch={0} dotNetEnabled={1} dotNet={2} java={3}' -f `
        $report.killSwitch, $report.dotNetEnabled, $report.dotNet, $report.java)

$expected = if ($report.killSwitch) { 'Java' } else { $Target }
$mismatch = @()
foreach ($module in $moduleList) {
    $key = if ($module.StartsWith('/')) { $module } else { '/' + $module }
    $actual = $report.modules.$key
    Write-Host ('  route {0} -> {1}' -f $key, $actual)
    if ($actual -ne $expected) {
        $mismatch += ('{0} expected {1} but got {2}' -f $key, $expected, $actual)
    }
}
if ($mismatch.Count -gt 0) {
    throw ('Gateway snapshot not applied: ' + ($mismatch -join '; '))
}

# -- module connectivity probes (502/504 = target unreachable, abort drill) --
$probes = @{
    '/auth'     = '/auth/code'
    '/system'   = '/system/user/getInfo'
    '/monitor'  = '/monitor/online/list'
    '/resource' = '/resource/oss/list'
    '/workflow' = '/workflow/eventWait/list'
    '/tool'     = '/tool/gen/list'
    '/demo'     = '/demo/testDemo/list'
}

$http = New-Object System.Net.Http.HttpClient
$http.Timeout = [TimeSpan]::FromSeconds(15)
$failed = @()
foreach ($module in $moduleList) {
    $key = if ($module.StartsWith('/')) { $module } else { '/' + $module }
    if (-not $probes.ContainsKey($key)) {
        continue
    }

    $uri = $GatewayUrl + $probes[$key]
    try {
        $response = $http.GetAsync($uri).GetAwaiter().GetResult()
        $code = [int]$response.StatusCode
        Write-Host ('  probe {0} -> HTTP {1}' -f $uri, $code)
        if ($code -eq 502 -or $code -eq 504) {
            $failed += ('{0} (HTTP {1}, target unreachable)' -f $key, $code)
        }
    }
    catch {
        $failed += ('{0} ({1})' -f $key, $_.Exception.Message)
    }
}
$http.Dispose()

if ($failed.Count -gt 0) {
    Write-Host ('Probe failed: ' + ($failed -join '; ')) -ForegroundColor Red
    Write-Host 'Action: run ./tools/cutover-drill.ps1 -Rollback immediately.' -ForegroundColor Red
    exit 1
}

Write-Host 'Cutover drill finished: snapshot and connectivity are as expected.' -ForegroundColor Green
