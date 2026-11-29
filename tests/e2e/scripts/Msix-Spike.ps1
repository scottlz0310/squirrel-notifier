# 一時的な調査: CI の実行環境で MSIX の署名、導入、起動、削除ができるかを確かめる（マージ前に削除する）。
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path
$run = Join-Path $env:RUNNER_TEMP 'msix-spike'
$publish = Join-Path $run 'publish'
$release = Join-Path $run 'www\download\v0.26.1'
New-Item -ItemType Directory -Force $publish, $release | Out-Null
function Step([string]$name, [scriptblock]$body) {
    Write-Host "===== $name"
    try { & $body | Out-Host; Write-Host "OK $name" } catch { Write-Host "NG $name : $($_.Exception.Message)" }
}

$principal = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
Write-Host "os=$([Environment]::OSVersion.Version) pwsh=$($PSVersionTable.PSVersion) admin=$($principal.IsInRole('Administrators')) session=$((Get-Process -Id $PID).SessionId) interactive=$([Environment]::UserInteractive)"
$version = & "$repo\scripts\Get-ProjectVersion.ps1" -ProjectPath "$repo\winui3\SquirrelNotifier.WinUI3\SquirrelNotifier.WinUI3.csproj"

dotnet publish "$repo\winui3\SquirrelNotifier.WinUI3\SquirrelNotifier.WinUI3.csproj" -c Release -r win-x64 --self-contained true -o $publish /p:Platform=x64 "/p:Version=$version" /p:IncludeWindowsSdkBuildTools=false
if ($LASTEXITCODE -ne 0) { throw 'publish failed' }
& "$repo\scripts\Build-MsixPackage.ps1" -PayloadDirectory $publish -OutputDirectory $release -Version $version
Set-Content (Join-Path $release "SquirrelNotifier-Setup-$version-x64.msi") 'dummy'

$certificate = New-SelfSignedCertificate -Type Custom -Subject 'CN=scottlz0310' -KeyUsage DigitalSignature -KeyAlgorithm RSA -KeyLength 3072 `
    -HashAlgorithm SHA256 -NotAfter (Get-Date).AddDays(1) -CertStoreLocation Cert:\CurrentUser\My -KeyExportPolicy Exportable `
    -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
$cer = Join-Path $run 'spike.cer'
Export-Certificate -Cert $certificate -FilePath $cer | Out-Null
$env:MSIX_SIGNING_PFX = [Convert]::ToBase64String($certificate.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Pfx))
Remove-Item "Cert:\CurrentUser\My\$($certificate.Thumbprint)" -DeleteKey

$port = 8099
$base = "http://localhost:$port"
Step 'complete-release-package' { & "$repo\scripts\Complete-ReleasePackage.ps1" -Directory $release -Version $version -Repository 'owner/repo' -CertificatePath $cer -ReleaseBaseUri $base }
$env:MSIX_SIGNING_PFX = ''
Step 'assert-release-msix' {
    . "$repo\scripts\Assert-ReleaseMsix.ps1"
    $productVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo("$publish\SquirrelNotifier.WinUI3.exe").ProductVersion
    Assert-ReleaseMsix -Directory $release -Version $version -ProductVersion $productVersion -ReleaseBaseUri $base -ExtractDirectory "$run\extract" -CertificatePath $cer
}
New-Item -ItemType Directory -Force "$run\www\latest\download" | Out-Null
Copy-Item "$release\SquirrelNotifier.appinstaller" "$run\www\latest\download\"
Step 'trust' { Import-Certificate -FilePath $cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople }
$server = Start-Process pwsh -PassThru -ArgumentList '-NoProfile', '-File', "`"$PSScriptRoot\Start-LocalPackageServer.ps1`"", '-Root', "`"$run\www`"", '-Port', $port, '-LogPath', "`"$run\server.log`""
Start-Sleep -Seconds 3
Step 'appx-module' { Get-Command Add-AppxPackage | Select-Object Name, Source, CommandType; (Get-Command Add-AppxPackage).Parameters.Keys -contains 'AppInstallerFile' }
Step 'add-appinstaller' { Add-AppxPackage -AppInstallerFile "$base/latest/download/SquirrelNotifier.appinstaller" }
Step 'installed' { Get-AppxPackage scottlz0310.SquirrelNotifier | Select-Object Version, PackageFamilyName, InstallLocation, Status | Format-List }
Step 'appinstaller-info' {
    $package = Get-AppxPackage scottlz0310.SquirrelNotifier
    [void][Windows.Management.Deployment.PackageManager, Windows.Management.Deployment, ContentType = WindowsRuntime]
}
Step 'appinstaller-info-winps' {
    powershell.exe -NoProfile -Command "[void][Windows.Management.Deployment.PackageManager, Windows.Management.Deployment, ContentType = WindowsRuntime]; `$p = Get-AppxPackage scottlz0310.SquirrelNotifier; (New-Object Windows.Management.Deployment.PackageManager).FindPackageForUser('', `$p.PackageFullName).GetAppInstallerInfo().Uri.AbsoluteUri"
}

$data = Join-Path $env:LOCALAPPDATA 'SquirrelNotifier'
$status = Join-Path $data 'review-status.json'
$family = (Get-AppxPackage scottlz0310.SquirrelNotifier).PackageFamilyName
function Reset-Data {
    Get-Process SquirrelNotifier.WinUI3 -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Seconds 2
    if (Test-Path $data) { Remove-Item $data -Recurse -Force }
    New-Item -ItemType Directory -Force $data | Out-Null
    @{ SubscriberCommandPath = "$run\absent-subscriber.exe"; GatewayUrl = 'http://127.0.0.1:1/mcp'; AutoReviewStartEnabled = $false; SessionResumeEnabled = $false } |
        ConvertTo-Json | Set-Content "$data\settings.json" -Encoding utf8NoBOM
}
function Wait-Launch {
    $deadline = (Get-Date).AddSeconds(60)
    while (-not (Test-Path $status) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 500 }
    Get-Process SquirrelNotifier.WinUI3 -ErrorAction SilentlyContinue | Select-Object Id, SessionId, Path | Format-List
    Write-Host "status=$(Test-Path $status)"
    if (Test-Path "$data\logs\winui3.log") { Get-Content "$data\logs\winui3.log" -TotalCount 25 }
    if (-not (Test-Path $status)) { throw '公開状態が作られない' }
}
Step 'launch-activation-manager' {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class MsixActivation {
    [ComImport, Guid("2e941141-7f97-4756-ba1d-9decde894a3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IApplicationActivationManager {
        [PreserveSig] int ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string appUserModelId, [MarshalAs(UnmanagedType.LPWStr)] string arguments, uint options, out uint processId);
    }
    [ComImport, Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")] private class ApplicationActivationManager { }
    public static uint Activate(string appUserModelId, string arguments) {
        var manager = (IApplicationActivationManager)new ApplicationActivationManager();
        uint processId;
        int result = manager.ActivateApplication(appUserModelId, arguments, 0, out processId);
        Marshal.ThrowExceptionForHR(result);
        return processId;
    }
}
'@
    Reset-Data
    Write-Host "pid=$([MsixActivation]::Activate("$family!App", ''))"
    Wait-Launch
}
Step 'launch-shell' { Reset-Data; Start-Process "shell:AppsFolder\$family!App"; Wait-Launch }
Step 'remove' {
    Get-AppxPackage scottlz0310.SquirrelNotifier | Remove-AppxPackage
    Write-Host "package=$(@(Get-AppxPackage scottlz0310.SquirrelNotifier).Count) process=$(@(Get-Process SquirrelNotifier.WinUI3 -ErrorAction SilentlyContinue).Count)"
    Start-Sleep -Seconds 10
    Write-Host "packageFolder=$(Test-Path (Join-Path $env:LOCALAPPDATA "Packages\$family")) data=$(Test-Path $data)"
}
Stop-Process -Id $server.Id -Force
Get-Content "$run\server.log" -TotalCount 8
Write-Host "server requests=$(@(Get-Content "$run\server.log").Count)"
