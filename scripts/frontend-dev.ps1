#requires -Version 5.1
<#
.SYNOPSIS
交互选择并启动前端开发服务（admin / biz / app）。
.DESCRIPTION
未传 -App 时显示菜单选择应用，在 frontend 目录执行 pnpm run dev:<应用>。
#>
[CmdletBinding()]
param(
    [ValidateSet('admin', 'biz', 'app')]
    [string]$App = ''
)

$ErrorActionPreference = 'Stop'
$scriptRoot = $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($scriptRoot)) {
    $scriptRoot = Split-Path -Path $MyInvocation.MyCommand.Path -Parent
}
$frontendRoot = [IO.Path]::GetFullPath((Join-Path $scriptRoot '..\frontend'))

if (-not (Test-Path -LiteralPath (Join-Path $frontendRoot 'package.json'))) {
    throw "未找到前端工程根目录：$frontendRoot"
}

$pnpmVersion = & pnpm --version 2>$null
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($pnpmVersion)) {
    throw '未检测到 pnpm，请先安装 Node（>=22.18 或 >=24）与 pnpm（>=11）。'
}

$apps = @(
    @{ Key = '1'; Name = 'admin'; Label = '管理端'     ; Port = 5666 }
    @{ Key = '2'; Name = 'biz'  ; Label = '业务工作台' ; Port = 5667 }
    @{ Key = '3'; Name = 'app'  ; Label = '移动端'     ; Port = 5668 }
)

if ([string]::IsNullOrWhiteSpace($App)) {
    Write-Host ''
    Write-Host '选择要启动的前端开发应用：'
    foreach ($item in $apps) {
        Write-Host ('  [{0}] {1,-5} {2} (http://localhost:{3})' -f $item.Key, $item.Name, $item.Label, $item.Port)
    }
    do {
        $choice = Read-Host '请输入 1 / 2 / 3'
        if ([string]::IsNullOrWhiteSpace($choice)) { exit 0 }
    } until ($apps.Key -contains $choice)
    $App = ($apps | Where-Object { $_.Key -eq $choice }).Name
}

$scriptName = "dev:$App"
Write-Host ''
Write-Host "启动前端开发服务：$App（pnpm run $scriptName）"
Push-Location $frontendRoot
try {
    & pnpm run $scriptName
    $code = $LASTEXITCODE
}
finally {
    Pop-Location
}
exit $code
