#requires -Version 5.1
<#
.SYNOPSIS
构建 admin / biz / app 三端前端并打包为 demo 部署 zip。
.DESCRIPTION
zip 仅包含 admin/、biz/、m/ 三个应用目录，不含引导页 index.html；
各应用自身的 index.html 必须保留，nginx 的 SPA 回退依赖该文件。
#>
[CmdletBinding()]
param(
    [string]$OutputZip = '',
    [string]$NativeApiBaseUrl = 'https://demo.mudtools.cn/prod-api',
    [switch]$UseViteDirect,
    [switch]$SkipBuild
)

# -UseViteDirect 保留为兼容参数：脚本始终直接调用 vite CLI，不依赖 pnpm 生成的 .bin 软链

$ErrorActionPreference = 'Stop'
$scriptRoot = $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($scriptRoot)) {
    $scriptRoot = Split-Path -Path $MyInvocation.MyCommand.Path -Parent
}
$frontendRoot = [IO.Path]::GetFullPath((Join-Path $scriptRoot '..\frontend'))
if ([string]::IsNullOrWhiteSpace($OutputZip)) {
    $OutputZip = Join-Path $frontendRoot 'site-archive.zip'
}
$viteCli = @(
    (Join-Path $frontendRoot 'node_modules/vite/bin/vite.js')
    (Join-Path $frontendRoot 'admin/node_modules/vite/bin/vite.js')
    (Join-Path $frontendRoot 'home/node_modules/vite/bin/vite.js')
    (Join-Path $frontendRoot 'app/node_modules/vite/bin/vite.js')
) | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (-not $viteCli) {
    throw '未找到 vite 入口，请先执行 pnpm install'
}

function Ensure-SecureKey {
    param([Parameter(Mandatory)][string]$Name)

    $current = [Environment]::GetEnvironmentVariable($Name, 'Process')
    if ([string]::IsNullOrWhiteSpace($current)) {
        $bytes = New-Object byte[] 32
        $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
        try {
            $rng.GetBytes($bytes)
        }
        finally {
            $rng.Dispose()
        }
        $hex = -join ($bytes | ForEach-Object { $_.ToString('x2') })
        [Environment]::SetEnvironmentVariable($Name, $hex, 'Process')
        Write-Host "已生成 $Name（仅本次构建有效）"
    }
}

function Invoke-FrontendBuild {
    param(
        [Parameter(Mandatory)][string]$AppDir,
        [Parameter(Mandatory)][string]$Mode,
        [Parameter(Mandatory)][string]$ScriptName
    )

    Push-Location (Join-Path $frontendRoot $AppDir)
    try {
        & node $viteCli build --mode $Mode
    }
    finally {
        Pop-Location
    }

    if ($LASTEXITCODE -ne 0) {
        throw "$AppDir ($Mode) 构建失败，退出码 $LASTEXITCODE"
    }
}

if (-not $SkipBuild) {
    Ensure-SecureKey 'VITE_APP_STORE_SECURE_KEY'
    Ensure-SecureKey 'VITE_BIZ_STORE_SECURE_KEY'

    Write-Host '校验离线图标...'
    & node (Join-Path $frontendRoot 'scripts/generate-offline-icons.js') --check
    if ($LASTEXITCODE -ne 0) {
        throw "离线图标校验失败，退出码 $LASTEXITCODE"
    }

    Write-Host '构建管理端（/admin/）...'
    Invoke-FrontendBuild -AppDir 'admin' -Mode 'production' -ScriptName 'build:admin'

    Write-Host '构建业务端（/biz/）...'
    Invoke-FrontendBuild -AppDir 'home' -Mode 'production' -ScriptName 'build:biz'

    Write-Host '构建移动 H5（/m/）...'
    Invoke-FrontendBuild -AppDir 'app' -Mode 'production' -ScriptName 'build:app:h5'

    $previousApiBase = [Environment]::GetEnvironmentVariable('VITE_API_BASE_URL', 'Process')
    try {
        [Environment]::SetEnvironmentVariable('VITE_API_BASE_URL', $NativeApiBaseUrl, 'Process')
        Write-Host '构建移动端 native 产物（app/dist/app）...'
        Invoke-FrontendBuild -AppDir 'app' -Mode 'native' -ScriptName 'build:app:native'
    }
    finally {
        [Environment]::SetEnvironmentVariable('VITE_API_BASE_URL', $previousApiBase, 'Process')
    }
}

if (-not ('System.IO.Compression.ZipFile' -as [type])) {
    [void][System.Reflection.Assembly]::LoadWithPartialName('System.IO.Compression')
    [void][System.Reflection.Assembly]::LoadWithPartialName('System.IO.Compression.FileSystem')
}

$outputFull = [IO.Path]::GetFullPath($OutputZip)
$outputDir = Split-Path -Path $outputFull -Parent
if (-not (Test-Path -LiteralPath $outputDir)) {
    New-Item -ItemType Directory -Path $outputDir -Force | Out-Null
}

$mappings = @(
    @{ Prefix = 'admin'; Dir = Join-Path $frontendRoot 'admin/dist' }
    @{ Prefix = 'biz';   Dir = Join-Path $frontendRoot 'home/dist' }
    @{ Prefix = 'm';     Dir = Join-Path $frontendRoot 'app/dist' }
)
foreach ($mapping in $mappings) {
    if (-not (Test-Path -LiteralPath $mapping.Dir)) {
        throw "构建产物不存在：$($mapping.Dir)"
    }
}

if (Test-Path -LiteralPath $outputFull) {
    Remove-Item -LiteralPath $outputFull -Force
}

$total = 0
$zip = [System.IO.Compression.ZipFile]::Open($outputFull, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($mapping in $mappings) {
        $dir = $mapping.Dir
        Get-ChildItem -LiteralPath $dir -Recurse -File | ForEach-Object {
            $relative = $_.FullName.Substring($dir.Length + 1).Replace('\', '/')
            [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                $zip, $_.FullName, "$($mapping.Prefix)/$relative", [System.IO.Compression.CompressionLevel]::Optimal)
            $total++
        }
    }
}
finally {
    $zip.Dispose()
}

Write-Host "打包完成：$outputFull（$total 个文件，不含引导页 index.html）"
