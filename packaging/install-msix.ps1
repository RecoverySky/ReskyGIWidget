[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$MsixPath,
    [string]$CerPath = '',
    [switch]$Run,
    [switch]$DoNotTrustCert
)

$ErrorActionPreference = 'Stop'

$msix = (Resolve-Path $MsixPath).Path
if (-not $CerPath) {
    $candidate = Join-Path (Split-Path -Parent $msix) 'ReskyGIWidget.cer'
    if (Test-Path $candidate) { $CerPath = $candidate }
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

if (-not $DoNotTrustCert -and $CerPath) {
    $cer = (Resolve-Path $CerPath).Path
    $trustedOk = Ensure-MachineTrust $cer
    if (-not $trustedOk) {
        Write-Warning "证书未被信任，安装可能失败。请以管理员身份运行，或手动把 $cer 安装到“本地计算机\受信任的人”。"
    }
}

Write-Host "安装 MSIX: $msix"
Add-AppxPackage -Path $msix -ForceUpdateFromAnyVersion

$package = Get-AppxPackage -Name 'ReskyGIWidget' | Sort-Object Version -Descending | Select-Object -First 1
if (-not $package) { throw '安装后未找到 ReskyGIWidget 包。' }
Write-Host "已安装: $($package.PackageFullName)"
Write-Host "包族名: $($package.PackageFamilyName)"

if ($Run) {
    Start-Process -FilePath 'explorer.exe' -ArgumentList ("shell:AppsFolder\{0}!App" -f $package.PackageFamilyName)
}
