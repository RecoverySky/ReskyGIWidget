[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [string]$Version = '',
    [switch]$FrameworkDependent,
    [switch]$NoZip
)

$ErrorActionPreference = 'Stop'

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$projectDir = Split-Path -Parent $scriptDir
$repoRoot = Split-Path -Parent $projectDir
$csproj = Join-Path $projectDir 'ReskyGIWidget.csproj'

function Resolve-Dotnet {
    $local = Join-Path $repoRoot '.dotnet\dotnet.exe'
    if (Test-Path $local) {
        $env:DOTNET_ROOT = Join-Path $repoRoot '.dotnet'
        $cliHome = Join-Path $repoRoot '.dotnethome'
        if (-not (Test-Path $cliHome)) { New-Item -ItemType Directory -Force -Path $cliHome | Out-Null }
        if (-not $env:DOTNET_CLI_HOME) { $env:DOTNET_CLI_HOME = $cliHome }
        $tempDir = Join-Path $repoRoot '.tmp\nugettmp'
        if (-not (Test-Path $tempDir)) { New-Item -ItemType Directory -Force -Path $tempDir | Out-Null }
        $env:TEMP = $tempDir
        $env:TMP = $tempDir
        $env:NUGET_HTTP_CACHE_PATH = Join-Path $tempDir 'http'
        return $local
    }
    return 'dotnet'
}

function Get-ProjectVersion {
    [xml]$project = Get-Content $csproj -Raw
    $value = @($project.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ }) | Select-Object -First 1
    if (-not $value) { $value = '1.0.2' }
    return [string]$value
}

if (-not $Version) { $Version = Get-ProjectVersion }
$dotnet = Resolve-Dotnet
$selfContained = -not $FrameworkDependent

$portableRoot = Join-Path $projectDir 'dist\portable'
$publishDir = Join-Path $portableRoot 'ReskyGIWidget'
if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $publishDir | Out-Null

Write-Host "发布绿色版 (self-contained=$selfContained)..."
$publishArgs = @(
    'publish', $csproj, '-c', $Configuration, '-r', 'win-x64',
    '--self-contained', $selfContained.ToString().ToLowerInvariant(),
    '-p:NuGetAudit=false', '-p:DebugType=None', '-o', $publishDir, '-v', 'minimal'
)
& $dotnet @publishArgs
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish 失败。' }

Get-ChildItem $publishDir -Recurse -Filter '*.pdb' -File -ErrorAction SilentlyContinue | Remove-Item -Force

$readme = @"
ReskyGIWidget 绿色版 $Version

1. 解压后直接运行 ReskyGIWidget.exe，无需安装。
2. 程序数据保存在 %LOCALAPPDATA%\ReskyGIWidget（Cookie 使用 DPAPI 加密）。
3. 开机自启使用当前用户注册表 Run 项；可在设置中关闭。
4. 已登录过 MSIX 版时，两版共用数据目录（MSIX 版使用包 LocalState，首次启动会从本目录迁移）。
"@
[System.IO.File]::WriteAllText((Join-Path $publishDir '使用说明.txt'), $readme, [System.Text.UTF8Encoding]::new($false))

if (-not $NoZip) {
    $zipPath = Join-Path $portableRoot ("ReskyGIWidget-portable-win-x64-{0}.zip" -f $Version)
    if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
    Compress-Archive -Path $publishDir -DestinationPath $zipPath -Force
    Write-Host "绿色版压缩包: $zipPath"
}
Write-Host "绿色版目录: $publishDir"
