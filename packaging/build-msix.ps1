[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [string]$Version = '',
    [string]$IdentityName = 'ReskyGIWidget',
    [string]$Publisher = 'CN=ReskyGIWidget',
    [string]$DisplayName = '原神便笺',
    [string]$PublisherDisplayName = 'ReskyGIWidget',
    [string]$Description = '原神桌面便笺',
    [string]$Executable = 'ReskyGIWidget.exe',
    [string]$StartupTaskId = 'ReskyGIWidgetStartup',
    [switch]$FrameworkDependent,
    [string]$PfxPath = '',
    [string]$PfxPassword = '',
    [switch]$NoSign,
    [switch]$TrustCert,
    [switch]$Install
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

function Find-KitTool([string]$name) {
    $command = Get-Command $name -ErrorAction SilentlyContinue
    if ($command) { return $command.Source }
    $kitRoot = ${env:ProgramFiles(x86)}
    if (-not $kitRoot) { $kitRoot = $env:ProgramFiles }
    $binRoot = Join-Path $kitRoot 'Windows Kits\10\bin'
    if (Test-Path $binRoot) {
        $versions = Get-ChildItem $binRoot -Directory | Where-Object { $_.Name -match '^\d+\.\d+\.\d+\.\d+$' } |
            Sort-Object { [version]$_.Name } -Descending
        foreach ($versionDir in $versions) {
            $candidate = Join-Path $versionDir.FullName "x64\$name"
            if (Test-Path $candidate) { return $candidate }
        }
    }
    throw "未找到 $name，请安装 Windows 10/11 SDK（包含 MakeAppx 与 SignTool）。"
}

if (-not $Version) { $Version = Get-ProjectVersion }
if ($Version -notmatch '^\d+\.\d+\.\d+\.\d+$') {
    $parts = @($Version.Split('.') | ForEach-Object { if ($_ -match '^\d+$') { $_ } else { '0' } })
    while ($parts.Count -lt 4) { $parts += '0' }
    $Version = ($parts[0..3] -join '.')
}

$dotnet = Resolve-Dotnet
$selfContained = -not $FrameworkDependent
$objDir = Join-Path $projectDir 'obj\msix'
$publishDir = Join-Path $objDir 'publish'
$stageDir = Join-Path $objDir 'stage'
if (Test-Path $objDir) { Remove-Item $objDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $publishDir | Out-Null

Write-Host "发布项目 (self-contained=$selfContained)..."
$publishArgs = @(
    'publish', $csproj, '-c', $Configuration, '-r', 'win-x64',
    '--self-contained', $selfContained.ToString().ToLowerInvariant(),
    '-p:NuGetAudit=false', '-p:DebugType=None', '-o', $publishDir, '-v', 'minimal'
)
& $dotnet @publishArgs
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish 失败。' }

New-Item -ItemType Directory -Force -Path $stageDir | Out-Null
Copy-Item -Path (Join-Path $publishDir '*') -Destination $stageDir -Recurse -Force
Get-ChildItem $stageDir -Recurse -Filter '*.pdb' -File -ErrorAction SilentlyContinue | Remove-Item -Force
New-Item -ItemType Directory -Force -Path (Join-Path $stageDir 'Assets') | Out-Null
Copy-Item -Path (Join-Path $scriptDir 'Assets\*') -Destination (Join-Path $stageDir 'Assets') -Recurse -Force

$template = Get-Content (Join-Path $scriptDir 'AppxManifest.template.xml') -Raw -Encoding UTF8
$manifest = $template.
    Replace('{{IDENTITY_NAME}}', $IdentityName).
    Replace('{{PUBLISHER}}', $Publisher).
    Replace('{{VERSION}}', $Version).
    Replace('{{DISPLAY_NAME}}', [System.Security.SecurityElement]::Escape($DisplayName)).
    Replace('{{PUBLISHER_DISPLAY_NAME}}', [System.Security.SecurityElement]::Escape($PublisherDisplayName)).
    Replace('{{DESCRIPTION}}', [System.Security.SecurityElement]::Escape($Description)).
    Replace('{{EXECUTABLE}}', $Executable).
    Replace('{{STARTUP_TASK_ID}}', $StartupTaskId)
$manifestPath = Join-Path $stageDir 'AppxManifest.xml'
[System.IO.File]::WriteAllText($manifestPath, $manifest, [System.Text.UTF8Encoding]::new($false))

$outDir = Join-Path $projectDir 'dist\msix'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$msixPath = Join-Path $outDir ("ReskyGIWidget_{0}_x64.msix" -f $Version)
$makeappx = Find-KitTool 'makeappx.exe'
Write-Host "打包 MSIX..."
& $makeappx pack /d $stageDir /p $msixPath /overwrite
if ($LASTEXITCODE -ne 0) { throw 'makeappx 打包失败。' }

$cerPath = $null
if (-not $NoSign) {
    $signtool = Find-KitTool 'signtool.exe'
    if ($PfxPath) {
        if (-not (Test-Path $PfxPath)) { throw "找不到 PFX 证书: $PfxPath" }
        Write-Host "使用 PFX 签名..."
        & $signtool sign /fd SHA256 /f $PfxPath /p $PfxPassword $msixPath
        if ($LASTEXITCODE -ne 0) { throw 'signtool 签名失败。' }
    } else {
        $cert = Get-ChildItem 'Cert:\CurrentUser\My' |
            Where-Object { $_.Subject -eq $Publisher -and $_.HasPrivateKey } |
            Sort-Object NotAfter -Descending | Select-Object -First 1
        if (-not $cert) {
            Write-Host "创建自签名代码签名证书 ($Publisher)..."
            $cert = New-SelfSignedCertificate -Type CodeSigningCert -Subject $Publisher `
                -FriendlyName 'ReskyGIWidget MSIX' -CertStoreLocation 'Cert:\CurrentUser\My' `
                -NotAfter (Get-Date).AddYears(5)
        }
        Write-Host "使用自签名证书签名 (thumprint=$($cert.Thumbprint))..."
        & $signtool sign /fd SHA256 /sha1 $cert.Thumbprint $msixPath
        if ($LASTEXITCODE -ne 0) { throw 'signtool 签名失败。' }
        $cerPath = Join-Path $outDir 'ReskyGIWidget.cer'
        Export-Certificate -Cert $cert -FilePath $cerPath -Force | Out-Null
    }
}

function Ensure-MachineTrust([string]$cerPath) {
    $cert = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new($cerPath)
    $thumb = $cert.Thumbprint
    $trusted = Get-ChildItem 'Cert:\LocalMachine\TrustedPeople' -ErrorAction SilentlyContinue |
        Where-Object { $_.Thumbprint -eq $thumb }
    if ($trusted) {
        Write-Host "证书已在 LocalMachine\TrustedPeople 受信任。"
        return $true
    }
    $isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).
        IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    if ($isAdmin) {
        Import-Certificate -FilePath $cerPath -CertStoreLocation 'Cert:\LocalMachine\TrustedPeople' | Out-Null
        Write-Host "已信任证书: LocalMachine\TrustedPeople"
        return $true
    }
    Write-Host "安装自签名 MSIX 需要将证书加入 LocalMachine\TrustedPeople，正在请求管理员权限（UAC）..."
    $escaped = $cerPath.Replace("'", "''")
    $command = "Import-Certificate -FilePath '$escaped' -CertStoreLocation 'Cert:\LocalMachine\TrustedPeople' | Out-Null"
    $encoded = [Convert]::ToBase64String([System.Text.Encoding]::Unicode.GetBytes($command))
    try {
        $elevated = Start-Process -FilePath 'powershell.exe' -Verb RunAs -Wait -PassThru `
            -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-EncodedCommand', $encoded) -ErrorAction Stop
        if ($elevated.ExitCode -ne 0) {
            Write-Warning "提权导入证书失败 (exit=$($elevated.ExitCode))。"
            return $false
        }
    } catch {
        Write-Warning "未获得管理员权限（UAC 被取消或不可用）: $($_.Exception.Message)"
        return $false
    }
    $trusted = Get-ChildItem 'Cert:\LocalMachine\TrustedPeople' -ErrorAction SilentlyContinue |
        Where-Object { $_.Thumbprint -eq $thumb }
    return [bool]$trusted
}

if (-not $NoSign) {
    if ($cerPath -and (Test-Path $cerPath) -and ($TrustCert -or $Install)) {
        $trustedOk = Ensure-MachineTrust $cerPath
        if ($Install -and -not $trustedOk) {
            throw "证书未被信任（需要管理员权限把 $cerPath 导入 LocalMachine\TrustedPeople），无法安装 MSIX。"
        }
    }
    if ($Install) {
        Write-Host "安装 MSIX..."
        Add-AppxPackage -Path $msixPath -ForceUpdateFromAnyVersion
        Write-Host "MSIX 安装完成。"
    }
}

Write-Host ''
Write-Host "MSIX: $msixPath"
if ($cerPath) { Write-Host "证书: $cerPath" }
Write-Host "版本: $Version"
