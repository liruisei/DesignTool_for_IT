#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
    用新发布的文件覆盖已部署的 API 目录，同时保留生产配置，然后重启服务。

.DESCRIPTION
    流程：停止服务 -> 备份 appsettings.Production.json -> 覆盖文件 -> 还原配置 -> 启动服务。
    数据库由 API 启动时的 EnsureCreated / DatabaseSchemaUpgrader 处理；升级前请先备份数据库。

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File deploy/upgrade-api.ps1 `
        -SourceDir .\dist\api -ApiDir "C:\WinDesign\api"
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$SourceDir,

    [Parameter(Mandatory = $true)]
    [string]$ApiDir,

    [string]$ServiceName = 'WinDesignApi'
)

$ErrorActionPreference = 'Stop'

$SourceDir = (Resolve-Path $SourceDir).Path
$ApiDir = (Resolve-Path $ApiDir).Path

if (-not (Test-Path (Join-Path $SourceDir 'WinDesign.Api.exe'))) {
    throw "$SourceDir 不是有效的 API 发布目录（缺少 WinDesign.Api.exe）。"
}
if (-not (Test-Path (Join-Path $ApiDir 'WinDesign.Api.exe'))) {
    throw "$ApiDir 不是已部署的 API 目录（缺少 WinDesign.Api.exe）。"
}

$service = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
$wasRunning = $service -and $service.Status -ne 'Stopped'
if ($wasRunning) {
    Write-Host "停止服务 $ServiceName"
    Stop-Service -Name $ServiceName -Force
    $service.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(30))
}

$configPath = Join-Path $ApiDir 'appsettings.Production.json'
$configBackup = $null
if (Test-Path $configPath) {
    $configBackup = Join-Path $env:TEMP ("windesign.production." + [guid]::NewGuid().ToString('N') + '.json')
    Copy-Item $configPath $configBackup -Force
}

Write-Host "覆盖文件：$SourceDir -> $ApiDir"
Copy-Item (Join-Path $SourceDir '*') -Destination $ApiDir -Recurse -Force

# 发布目录里的 appsettings.Production.json 是占位模板，还原现场的配置。
if ($configBackup) {
    Copy-Item $configBackup $configPath -Force
    Remove-Item $configBackup -Force
    Write-Host '已保留原 appsettings.Production.json'
}

if ($wasRunning) {
    Write-Host "启动服务 $ServiceName"
    Start-Service -Name $ServiceName
    Start-Sleep -Seconds 2
    Write-Host "服务状态：$((Get-Service -Name $ServiceName).Status)"
}

Write-Host ''
Write-Host '升级完成。请验证 http://localhost:5080/health 与关键业务页面。'
