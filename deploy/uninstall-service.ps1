#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
    停止并删除 WinDesign API Windows 服务（不会删除数据库和发布文件）。

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File deploy/uninstall-service.ps1
#>
[CmdletBinding()]
param(
    [string]$ServiceName = 'WinDesignApi',
    [switch]$KeepFiles
)

$ErrorActionPreference = 'Stop'

$service = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if (-not $service) {
    Write-Host "服务 $ServiceName 不存在，无需删除。"
    return
}

if ($service.Status -ne 'Stopped') {
    Write-Host "停止服务 $ServiceName"
    Stop-Service -Name $ServiceName -Force
    $service.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(30))
}

Write-Host "删除服务 $ServiceName"
sc.exe delete $ServiceName | Out-Null

if ($KeepFiles) {
    Write-Host '已保留发布文件与数据库。'
} else {
    Write-Host '已删除服务；发布文件与数据库未删除（如需清理请手动删除 dist/api）。'
}
