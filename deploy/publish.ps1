#Requires -Version 5.1
<#
.SYNOPSIS
    发布 WinDesign 服务端与两个 WPF 客户端，生成可直接分发的目录与 zip。

.DESCRIPTION
    输出结构：
        dist/api/                    WinDesign.Api + appsettings.Production.json
        dist/WinDesign.AdminClient/  管理客户端
        dist/WinDesign.DesignClient/ 设计客户端
        dist/*.zip                   对应压缩包

    默认自包含发布（目标机无需安装 .NET）。加 -FrameworkDependent 可改为框架依赖，
    体积小，但每台机器需安装 .NET 10 Desktop Runtime / ASP.NET Core Runtime。

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File deploy/publish.ps1

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File deploy/publish.ps1 -Runtime win-arm64 -SkipZip
#>
[CmdletBinding()]
param(
    [ValidateSet('win-x64', 'win-arm64')]
    [string]$Runtime = 'win-x64',

    [string]$Configuration = 'Release',

    [string]$OutputRoot = 'dist',

    [switch]$FrameworkDependent,

    [switch]$SkipZip
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$outputRoot = if ([System.IO.Path]::IsPathRooted($OutputRoot)) {
    $OutputRoot
} else {
    Join-Path $repoRoot $OutputRoot
}

$selfContained = if ($FrameworkDependent) { 'false' } else { 'true' }

$targets = @(
    @{ Name = 'api';                    Project = 'src/WinDesign.Api/WinDesign.Api.csproj' },
    @{ Name = 'WinDesign.AdminClient';  Project = 'src/WinDesign.AdminClient/WinDesign.AdminClient.csproj' },
    @{ Name = 'WinDesign.DesignClient'; Project = 'src/WinDesign.DesignClient/WinDesign.DesignClient.csproj' }
)

Write-Host "仓库：$repoRoot"
Write-Host "输出：$outputRoot（$Runtime，自包含：$selfContained）"
Write-Host ''

New-Item -ItemType Directory -Path $outputRoot -Force | Out-Null

# 必须顺序发布：两个 WPF 客户端共用 WinDesign.Client.Shared，
# 并发 publish 会争用同一个 obj 目录下的 BAML 中间产物（BG1002）。
foreach ($target in $targets) {
    $out = Join-Path $outputRoot $target.Name
    if (Test-Path $out) {
        Remove-Item $out -Recurse -Force
    }

    Write-Host "==> 发布 $($target.Name)"
    $publishArgs = @(
        'publish', (Join-Path $repoRoot $target.Project),
        '-c', $Configuration,
        '-r', $Runtime,
        '--self-contained', $selfContained,
        '-o', $out,
        '-p:DebugType=None',
        '-p:DebugSymbols=false'
    )
    & dotnet @publishArgs
    if ($LASTEXITCODE -ne 0) {
        throw "发布失败：$($target.Project)（退出码 $LASTEXITCODE）"
    }
}

# 生产配置模板：每次覆盖为仓库中的占位版本，避免把开发机上的真实密码带进发布包。
$template = Join-Path $PSScriptRoot 'appsettings.Production.json'
if (Test-Path $template) {
    $targetConfig = Join-Path $outputRoot 'api/appsettings.Production.json'
    Copy-Item $template $targetConfig -Force
    Write-Host ''
    Write-Warning "请编辑 $targetConfig：填写 PostgreSQL 连接串、替换 Jwt:Key；不要提交真实密钥。"
}

if (-not $SkipZip) {
    foreach ($target in $targets) {
        $out = Join-Path $outputRoot $target.Name
        $zip = "$out.zip"
        if (Test-Path $zip) {
            Remove-Item $zip -Force
        }
        Write-Host "==> 压缩 $($target.Name).zip"
        Compress-Archive -Path (Join-Path $out '*') -DestinationPath $zip -CompressionLevel Optimal
    }
}

Write-Host ''
Write-Host '发布完成：'
Get-ChildItem $outputRoot -Directory | ForEach-Object {
    $sizeMb = [math]::Round((Get-ChildItem $_.FullName -Recurse -File | Measure-Object Length -Sum).Sum / 1MB, 1)
    Write-Host ("  {0,-24} {1} MB" -f $_.Name, $sizeMb)
}
Write-Host ''
Write-Host '下一步见 deploy/README.md：'
Write-Host '  1. 初始化 PostgreSQL 并修改 dist/api/appsettings.Production.json'
Write-Host '  2. 以管理员身份运行 deploy/install-service.ps1'
Write-Host '  3. 放行防火墙端口并把两个客户端目录分发给使用者'
