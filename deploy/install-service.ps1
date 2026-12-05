#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
    把已发布的 WinDesign.Api 注册为 Windows 服务（自动启动、崩溃自动重启）。

.NOTES
    运行前请先执行 deploy/publish.ps1，并编辑 dist/api/appsettings.Production.json：
      - ConnectionStrings:Postgres 填真实数据库连接串
      - Jwt:Key 换成至少 32 字节的随机串
      - Urls 默认 http://0.0.0.0:5080；放在反向代理后面时改为 http://127.0.0.1:5080

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File deploy/install-service.ps1
#>
[CmdletBinding()]
param(
    [string]$ServiceName = 'WinDesignApi',
    [string]$DisplayName = 'WinDesign API',

    # 默认使用仓库下的 dist/api；也可传发布目录的绝对路径。
    [string]$ApiDir
)

$ErrorActionPreference = 'Stop'

if (-not $ApiDir) {
    $ApiDir = Join-Path (Split-Path -Parent $PSScriptRoot) 'dist/api'
}
$ApiDir = (Resolve-Path $ApiDir).Path
$exe = Join-Path $ApiDir 'WinDesign.Api.exe'

if (-not (Test-Path $exe)) {
    throw "找不到 $exe。请先运行 deploy/publish.ps1。"
}

$productionConfig = Join-Path $ApiDir 'appsettings.Production.json'
if (-not (Test-Path $productionConfig)) {
    throw "缺少 $productionConfig：服务端以 Production 环境启动，必须有该配置文件。"
}

if (Get-Service -Name $ServiceName -ErrorAction SilentlyContinue) {
    throw "服务 $ServiceName 已存在。升级请运行 deploy/upgrade-api.ps1，或先运行 deploy/uninstall-service.ps1。"
}

Write-Host "注册服务 $ServiceName -> $exe"
New-Service -Name $ServiceName `
    -BinaryPathName "`"$exe`"" `
    -DisplayName $DisplayName `
    -StartupType Automatic | Out-Null

# Description 用 sc.exe 设置，兼容 Windows PowerShell 5.1（New-Service 的 -Description 在旧版本不可用）。
sc.exe description $ServiceName '工厂二维设计平台 API（WinDesign，Plant 2D Design Platform）' | Out-Null

# 失败自动重启：5s / 10s / 30s，24 小时后重置计数。
sc.exe failure $ServiceName reset= 86400 actions= restart/5000/restart/10000/restart/30000 | Out-Null

Write-Host "启动服务 $ServiceName"
Start-Service -Name $ServiceName

Start-Sleep -Seconds 2
$service = Get-Service -Name $ServiceName
Write-Host "服务状态：$($service.Status)"
Write-Host ''
Write-Host "验证：http://localhost:5080/health 应返回 provider=Postgres"
Write-Host "日志：服务方式运行时输出到 Windows 事件日志（来源：$ServiceName）"
