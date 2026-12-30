# MudAdmin worker host launcher (Windows PowerShell 5.1+ / PowerShell 7+)
#
# Usage: backend-run-workers.ps1 - choose one worker deployment shape:
#   [1] Merged:  mergedworker\MudAdmin.Worker.exe (Job + AI combined executor)
#   [2] Split:   jobworker\MudAdmin.JobWorker.exe + aiworker\MudAdmin.AIWorker.exe
# Both shapes share the same scheduling semantics; run only ONE of them,
# running both would trigger every job twice.
#
# Before starting, appsettings.Install.json and install-state.json are copied
# from the api publish output into the target worker run directory
# (jobworker / aiworker publish output does not ship these two files).
#
# Encoding note: keep this file ASCII-only on purpose, so it parses identically
# under UTF-8/ANSI/BOM-or-not in every editor and PowerShell version.

$ErrorActionPreference = 'Stop'

# Publish output is layered by TFM (publish\<Config>\<TFM>\...), net10.0 required.
$PublishRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\backend\publish\Debug\net10.0'))
$ApiDir      = Join-Path $PublishRoot 'api'
$MergedDir   = Join-Path $PublishRoot 'mergedworker'
$JobDir      = Join-Path $PublishRoot 'jobworker'
$AiDir       = Join-Path $PublishRoot 'aiworker'

# Dev-only keys, same values as backend-run-api.bat / appsettings.Shared.Development.json.
# Workers read encrypted columns and validate tokens; startup self-check aborts
# without them.
$env:Encryption__Password  = 'mudadmin-encrypt-key-0123456789a'
$env:Jwt__IssuerSigningKey = 'dev-only-jwt-signing-key-do-not-use-in-production-0123456789'

$targets = @(
    @{ Name = 'mergedworker\MudAdmin.Worker.exe';     Exe = (Join-Path $MergedDir 'MudAdmin.Worker.exe') },
    @{ Name = 'jobworker\MudAdmin.JobWorker.exe';     Exe = (Join-Path $JobDir    'MudAdmin.JobWorker.exe') },
    @{ Name = 'aiworker\MudAdmin.AIWorker.exe';       Exe = (Join-Path $AiDir     'MudAdmin.AIWorker.exe') }
)
$missing = @($targets | Where-Object { -not (Test-Path $_.Exe) })
if ($missing.Count -gt 0) {
    Write-Host '[ERROR] Publish output incomplete, the following executables are missing:' -ForegroundColor Red
    $missing | ForEach-Object { Write-Host ('  ' + $_.Name) }
    Write-Host 'Run backend-publish.bat first to generate the publish output.'
    exit 1
}

Write-Host ''
Write-Host 'Select worker deployment shape:'
Write-Host '  [1] Merged  MudAdmin.Worker.exe            (mergedworker, Job + AI combined)'
Write-Host '  [2] Split   MudAdmin.JobWorker.exe + MudAdmin.AIWorker.exe  (two windows)'
do {
    $shape = Read-Host 'Enter 1 or 2'
} until ($shape -in '1', '2')

function Copy-InstallFiles([string]$TargetDir) {
    # Copy install config from api output into target dir; skip missing files.
    foreach ($file in 'appsettings.Install.json', 'install-state.json') {
        $src = Join-Path $ApiDir $file
        if (Test-Path $src) {
            Copy-Item $src (Join-Path $TargetDir $file) -Force
        }
    }
}

if ($shape -eq '1') {
    Copy-InstallFiles $MergedDir
    Write-Host "Install config copied. Starting merged worker: $MergedDir"
    Set-Location $MergedDir
    & .\MudAdmin.Worker.exe --environment Local
}
else {
    Copy-InstallFiles $JobDir
    Copy-InstallFiles $AiDir
    Write-Host 'Install config copied. Starting JobWorker and AiWorker in separate windows ...'
    Start-Process -FilePath (Join-Path $JobDir 'MudAdmin.JobWorker.exe') `
        -ArgumentList '--environment', 'Local' -WorkingDirectory $JobDir
    Start-Process -FilePath (Join-Path $AiDir 'MudAdmin.AIWorker.exe') `
        -ArgumentList '--environment', 'Local' -WorkingDirectory $AiDir
    Write-Host 'Both workers started in their own windows; closing a window stops that process.'
}
