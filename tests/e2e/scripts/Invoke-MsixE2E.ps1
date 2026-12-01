<#
.SYNOPSIS
    使い捨ての鍵で MSIX に署名し、install.ps1 での信頼登録と導入、起動、uninstall.ps1 での削除と解除を検証します（#569、#601、#608）。

.DESCRIPTION
    公開の工程と同じ Complete-ReleasePackage.ps1 と Assert-ReleaseMsix.ps1 を、使い捨ての証明書と
    loopback の配信先で実行します。署名の鍵（Environment msix-signing の secret）は使いません。
    実行環境の証明書ストアとパッケージを変更するため、管理者権限が要り、Squirrel Notifier の
    パッケージとデータがある環境では開始しません。署名のタイムスタンプの取得にネットワークを使います。
    後始末は、この試験が作成、導入、起動したものだけを対象にします。開始の確認の後にほかで作られた
    データ、パッケージ、プロセスは残します。
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PublishDirectory,
    [Parameter(Mandatory)][string]$MsiPath,
    [Parameter(Mandatory)][string]$RunRoot,
    [Parameter(Mandatory)][string]$ArtifactsDirectory
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..'))
. (Join-Path $repoRoot 'scripts\Assert-InstalledPayload.ps1')
. (Join-Path $repoRoot 'scripts\Read-ReviewStatus.ps1')
. (Join-Path $repoRoot 'scripts\Assert-ReleasePackageFiles.ps1')
. (Join-Path $repoRoot 'scripts\Assert-ReleaseMsix.ps1')
. (Join-Path $repoRoot 'scripts\Remove-CertificateWithKey.ps1')

$payload = (Resolve-Path -LiteralPath $PublishDirectory).Path
$msi = (Resolve-Path -LiteralPath $MsiPath).Path
$run = Join-Path ([IO.Path]::GetFullPath($RunRoot)) ('msix-' + [guid]::NewGuid().ToString('N'))
$www = Join-Path $run 'www'
$certificatePath = Join-Path $run 'e2e-signing.cer'
$serverLog = Join-Path $run 'server.log'
$dataRoot = Join-Path $env:LOCALAPPDATA 'SquirrelNotifier'
$processName = 'SquirrelNotifier.WinUI3'
$manifestPath = Join-Path $repoRoot 'winui3\SquirrelNotifier.Msix\AppxManifest.xml'
[xml]$manifest = Get-Content -LiteralPath $manifestPath -Raw -Encoding utf8
$packageName = $manifest.Package.Identity.Name
$applicationId = $manifest.Package.Applications.Application.Id
$observations = [Collections.Generic.List[object]]::new()
$cleanupErrors = [Collections.Generic.List[string]]::new()
$failure = $null
# 後始末の対象。この試験が作成・導入・起動できた時点で記録する。
$createdData = $false
$installedPackage = $null
$process = $null
$server = $null
$publicCertificate = $null
$trusted = $false
$savedPfx = $env:MSIX_SIGNING_PFX

function Wait-Until([scriptblock]$Probe, [int]$Seconds, [string]$Failure) {
    $deadline = [DateTimeOffset]::UtcNow.AddSeconds($Seconds)
    while (-not (& $Probe)) {
        if ([DateTimeOffset]::UtcNow -ge $deadline) { throw "$Failure（$Seconds 秒以内に確認できません）" }
        Start-Sleep -Milliseconds 500
    }
}

# 成果物の検査（Test-E2EArtifacts.ps1）は GUID の形を拒否するため、置き換えてから保存する。
function Hide-Id([string]$Text) {
    return $Text -replace '(?i)\b[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\b', '<redacted-id>'
}

function Test-Administrator {
    $principal = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Get-InstalledPackage { Get-AppxPackage -Name $packageName }

function Get-PackageFolders {
    @(Get-ChildItem -LiteralPath (Join-Path $env:LOCALAPPDATA 'Packages') -Directory -Filter "${packageName}_*" -ErrorAction SilentlyContinue)
}

# 導入時の配信先の記録は Windows Runtime の型で読む。PowerShell 7 では読み込めないため Windows PowerShell を使う。
function Get-AppInstallerUri {
    $command = "[void][Windows.Management.Deployment.PackageManager, Windows.Management.Deployment, ContentType = WindowsRuntime]; " +
    "`$package = Get-AppxPackage -Name '$packageName'; " +
    "(New-Object Windows.Management.Deployment.PackageManager).FindPackageForUser('', `$package.PackageFullName).GetAppInstallerInfo().Uri.AbsoluteUri"
    $output = powershell.exe -NoProfile -NonInteractive -Command $command
    if ($LASTEXITCODE -ne 0) { throw "導入した配信先を読み取れません: $($output -join "`n")" }
    return ($output -join '').Trim()
}

function Start-PackagedApplication([string]$AppUserModelId) {
    if (-not ('SquirrelNotifierE2E.PackagedApplication' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
namespace SquirrelNotifierE2E {
    public static class PackagedApplication {
        [ComImport, Guid("2e941141-7f97-4756-ba1d-9decde894a3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IApplicationActivationManager {
            [PreserveSig] int ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string appUserModelId, [MarshalAs(UnmanagedType.LPWStr)] string arguments, uint options, out uint processId);
        }
        [ComImport, Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")] private class ApplicationActivationManager { }
        public static uint Activate(string appUserModelId) {
            var manager = (IApplicationActivationManager)new ApplicationActivationManager();
            uint processId;
            Marshal.ThrowExceptionForHR(manager.ActivateApplication(appUserModelId, string.Empty, 0, out processId));
            return processId;
        }
    }
}
'@
    }
    return [SquirrelNotifierE2E.PackagedApplication]::Activate($AppUserModelId)
}

# MSI と MSIX を配信の配置にそろえ、使い捨ての鍵で署名して、公開の工程と同じ検証をする。
function New-SignedMsixRelease([string]$Version, [string]$ProductVersion, [string]$ReleaseBaseUri, [string]$CertificatePath) {
    $release = Join-Path $www "download\v$Version"
    New-Item -ItemType Directory -Path $release, (Join-Path $www 'latest\download') -Force | Out-Null
    $names = Get-ReleaseAssetNames -Version $Version
    Copy-Item -LiteralPath $msi -Destination (Join-Path $release $names.Msi)
    & (Join-Path $repoRoot 'scripts\Build-MsixPackage.ps1') -PayloadDirectory $payload -OutputDirectory $release -Version $Version | Out-Null

    $certificate = New-SelfSignedCertificate -Type Custom -Subject $manifest.Package.Identity.Publisher -FriendlyName 'Squirrel Notifier E2E' `
        -KeyUsage DigitalSignature -KeyAlgorithm RSA -KeyLength 3072 -HashAlgorithm SHA256 -NotAfter (Get-Date).AddDays(1) `
        -CertStoreLocation 'Cert:\CurrentUser\My' -KeyExportPolicy Exportable `
        -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
    try {
        Export-Certificate -Cert $certificate -FilePath $CertificatePath | Out-Null
        $pfx = [Convert]::ToBase64String($certificate.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Pfx))
    }
    finally {
        # 署名のスクリプトが鍵を登録し直すため、作成時の登録は先に消す。
        Remove-CertificateWithKey -Thumbprint $certificate.Thumbprint
    }

    try {
        $env:MSIX_SIGNING_PFX = $pfx
        & (Join-Path $repoRoot 'scripts\Complete-ReleasePackage.ps1') -Directory $release -Version $Version -Repository 'e2e/squirrel-notifier' `
            -CertificatePath $CertificatePath -ReleaseBaseUri $ReleaseBaseUri
    }
    finally {
        $env:MSIX_SIGNING_PFX = $savedPfx
    }
    Assert-ReleasePackageFiles -Directory $release -Version $Version
    Assert-ReleaseMsix -Directory $release -Version $Version -ProductVersion $ProductVersion -ReleaseBaseUri $ReleaseBaseUri `
        -ExtractDirectory (Join-Path $run 'extract') -CertificatePath $CertificatePath
    foreach ($name in @($names.AppInstaller, $names.Certificate, $names.InstallScript, $names.UninstallScript)) {
        Copy-Item -LiteralPath (Join-Path $release $name) -Destination (Join-Path $www 'latest\download')
    }
}

# 利用者の手順と同じく、取得した内容を iex で実行する。実行環境は管理者のため、昇格の確認は出ない。
# 出力の日本語は実行環境の文字コードで失われうるため、合否は出力ではなく状態で判定する。
function Invoke-ReleaseScriptOneLiner([string]$Shell, [string]$Uri) {
    $command = "iex ([Text.Encoding]::UTF8.GetString((iwr -UseBasicParsing $Uri).Content).TrimStart([char]0xFEFF))"
    $output = (& $Shell -NoProfile -NonInteractive -Command $command *>&1 | Out-String)
    if ($LASTEXITCODE -ne 0) { throw "$(Split-Path -Leaf $Uri) の 1 行での実行に失敗しました（$Shell）: $(Hide-Id $output)" }
}

# 内容を確認してから実行する手順と同じく、ダウンロードしたファイルを実行する。
function Invoke-ReleaseScriptFile([string]$Shell, [string]$Uri, [string]$Path) {
    Invoke-WebRequest -Uri $Uri -OutFile $Path
    $output = (& $Shell -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $Path *>&1 | Out-String)
    if ($LASTEXITCODE -ne 0) { throw "ダウンロードした $(Split-Path -Leaf $Uri) の実行に失敗しました（$Shell）: $(Hide-Id $output)" }
}

function Test-CertificateTrusted([string]$Thumbprint) {
    $store = [System.Security.Cryptography.X509Certificates.X509Store]::new('TrustedPeople', 'LocalMachine')
    try {
        $store.Open([System.Security.Cryptography.X509Certificates.OpenFlags]::ReadOnly)
        return @($store.Certificates | Where-Object Thumbprint -EQ $Thumbprint).Count -ne 0
    }
    finally {
        $store.Dispose()
    }
}

function Get-AppInstallerRequestCount {
    if (-not (Test-Path -LiteralPath $serverLog)) { return 0 }
    return @(Get-Content -LiteralPath $serverLog | Where-Object { $_ -like '*.appinstaller *' }).Count
}

try {
    if (-not (Test-Administrator)) {
        throw 'MSIX の検証は証明書を信頼登録するため、管理者権限が必要です。'
    }
    if (@(Get-InstalledPackage).Count -ne 0 -or @(Get-PackageFolders).Count -ne 0 -or (Test-Path -LiteralPath $dataRoot) -or
        @(Get-Process -Name $processName -ErrorAction SilentlyContinue).Count -ne 0) {
        throw '既存の Squirrel Notifier を変更しないため、MSIX の検証を開始できません（パッケージ、データ、プロセスのいずれかがあります）。'
    }

    $version = & (Join-Path $repoRoot 'scripts\Get-ProjectVersion.ps1') -ProjectPath (Join-Path $repoRoot 'winui3\SquirrelNotifier.WinUI3\SquirrelNotifier.WinUI3.csproj')
    $productVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $payload "$processName.exe")).ProductVersion
    $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
    $listener.Start()
    $port = $listener.LocalEndpoint.Port
    $listener.Stop()
    $releaseBaseUri = "http://localhost:$port"
    $names = Get-ReleaseAssetNames -Version $version
    New-SignedMsixRelease -Version $version -ProductVersion $productVersion -ReleaseBaseUri $releaseBaseUri -CertificatePath $certificatePath
    $observations.Add([ordered]@{ phase = 'sign-and-verify'; version = $version; productVersion = $productVersion })

    $publicCertificate = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new($certificatePath)
    $server = Start-Process -FilePath 'pwsh' -PassThru -WindowStyle Hidden -ArgumentList @(
        '-NoProfile', '-File', "`"$(Join-Path $PSScriptRoot 'Start-LocalPackageServer.ps1')`"",
        '-Root', "`"$www`"", '-Port', $port, '-LogPath', "`"$serverLog`"")
    $appInstallerUri = "$releaseBaseUri/latest/download/$($names.AppInstaller)"
    Wait-Until {
        if ($server.HasExited) { throw "配信サーバーが終了しました: exit=$($server.ExitCode)" }
        try { (Invoke-WebRequest -Uri $appInstallerUri -Method Head -TimeoutSec 2).StatusCode -eq 200 } catch { $false }
    } 30 '配信サーバーの起動'

    # 信頼登録と導入は、公開するスクリプトで行う。使い捨ての証明書のため、後始末で必ず登録を解除する。
    $trusted = $true
    $scriptUri = "$releaseBaseUri/latest/download/$($names.InstallScript)"
    $uninstallUri = "$releaseBaseUri/latest/download/$($names.UninstallScript)"
    $windowsPowerShell = "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe"
    try { Invoke-ReleaseScriptOneLiner -Shell $windowsPowerShell -Uri $scriptUri }
    finally {
        # 開始時に無いことを確かめているため、実行の後にあるパッケージは、失敗した場合もこの試験が導入したもの
        $package = Get-InstalledPackage
        if ($null -ne $package) { $installedPackage = $package.PackageFullName }
    }
    if ($null -eq $package -or $package.Version -ne "$version.0" -or "$($package.Status)" -ne 'Ok') {
        throw "MSIX の導入結果が期待と一致しません: version=$($package.Version) status=$($package.Status)"
    }
    $files = Assert-InstalledPayload -PayloadDirectory $payload -InstallDirectory $package.InstallLocation
    $recorded = Get-AppInstallerUri
    if ($recorded -cne $appInstallerUri) { throw "記録された配信先が固定 URL と一致しません: $recorded" }
    $observations.Add([ordered]@{ phase = 'install'; version = "$($package.Version)"; payloadFiles = $files; hashesMatch = $true; appInstallerUriRecorded = $true })

    # 導入済みの環境での再実行（署名の証明書を更新した場合の手順）は、導入し直さない
    $requests = Get-AppInstallerRequestCount
    Invoke-ReleaseScriptOneLiner -Shell 'pwsh' -Uri $scriptUri
    Invoke-ReleaseScriptFile -Shell $windowsPowerShell -Uri $scriptUri -Path (Join-Path $run $names.InstallScript)
    if ((Get-AppInstallerRequestCount) -ne $requests) { throw '導入済みの環境で、install.ps1 が導入をやり直しました。' }
    if (@(Get-InstalledPackage).PackageFullName -cne $installedPackage) { throw 'install.ps1 の再実行で、導入済みのパッケージが変わりました。' }
    $observations.Add([ordered]@{ phase = 'install-script-rerun'; installSkipped = $true })

    # 実 subscriber・認証・外部接続を起動しない。公開状態が作られるのは WinUI の OnLaunched 後。
    # 開始の確認の後にほかで作られていた場合は、ここで失敗させて中身に触れない（-Force を付けない）。
    New-Item -ItemType Directory -Path $dataRoot | Out-Null
    $createdData = $true
    @{
        SubscriberCommandPath = (Join-Path $run 'absent-subscriber.exe')
        GatewayUrl = 'http://127.0.0.1:1/mcp'
        AutoReviewStartEnabled = $false
        SessionResumeEnabled = $false
    } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $dataRoot 'settings.json') -Encoding utf8NoBOM
    $startedAt = [DateTimeOffset]::UtcNow
    $processId = Start-PackagedApplication "$($package.PackageFamilyName)!$applicationId"
    $process = Get-Process -Id $processId
    $statusFile = Join-Path $dataRoot 'review-status.json'
    Wait-Until {
        if ($process.HasExited) { throw "MSIX 版が起動直後に終了しました: exit=$($process.ExitCode)" }
        Test-Path -LiteralPath $statusFile
    } 60 'MSIX 版の起動後の公開状態'
    $status = Read-ReviewStatus -Path $statusFile -Deadline ([DateTimeOffset]::UtcNow.AddSeconds(10))
    if ($status.schemaVersion -ne 1 -or [DateTimeOffset]$status.updatedAt -lt $startedAt.AddSeconds(-5)) {
        throw 'MSIX 版の起動後の公開状態が不正です。'
    }
    if (-not $process.Path.StartsWith($package.InstallLocation, [StringComparison]::OrdinalIgnoreCase)) {
        throw "起動したプロセスがパッケージの実行ファイルではありません: $($process.Path)"
    }
    # 公開契約のファイルは、仮想化されずに実フォルダへ書かれる。
    $virtualized = Join-Path $env:LOCALAPPDATA "Packages\$($package.PackageFamilyName)\LocalCache\Local\SquirrelNotifier"
    if (Test-Path -LiteralPath $virtualized) { throw "データが仮想化先へ書かれています: $virtualized" }
    if ($process.WaitForExit(2000)) { throw "MSIX 版が起動直後に終了しました: exit=$($process.ExitCode)" }
    $observations.Add([ordered]@{ phase = 'launch'; winUiLaunched = $true; statusSchemaVersion = $status.schemaVersion; virtualized = $false })

    # 起動中の削除は、利用者がアプリを終了せずにアンインストールする場合にあたる。
    Invoke-ReleaseScriptOneLiner -Shell $windowsPowerShell -Uri $uninstallUri
    if (-not $process.WaitForExit(30000)) { throw 'パッケージの削除後も MSIX 版のプロセスが残っています。' }
    Wait-Until { @(Get-InstalledPackage).Count -eq 0 -and @(Get-PackageFolders).Count -eq 0 } 60 'パッケージとパッケージ別フォルダの削除'
    # 削除できた後に同じ版が現れても、この試験が導入したものではないため、後始末で削除しない。
    $installedPackage = $null
    if (Test-CertificateTrusted $publicCertificate.Thumbprint) { throw 'uninstall.ps1 の後も、公開証明書の信頼登録が残っています。' }
    if (-not (Test-Path -LiteralPath (Join-Path $dataRoot 'settings.json'))) { throw 'パッケージの削除で設定が消えました。' }
    $observations.Add([ordered]@{ phase = 'uninstall'; processEnded = $true; packageFolderRemoved = $true; trustRemoved = $true; dataPreserved = $true })

    # 導入も登録も無い状態での再実行は成功し、続けて install.ps1 で導入し直せる
    Invoke-ReleaseScriptOneLiner -Shell 'pwsh' -Uri $uninstallUri
    try { Invoke-ReleaseScriptOneLiner -Shell $windowsPowerShell -Uri $scriptUri }
    finally {
        $package = Get-InstalledPackage
        if ($null -ne $package) { $installedPackage = $package.PackageFullName }
    }
    if ($null -eq $package -or "$($package.Status)" -ne 'Ok') { throw 'uninstall.ps1 の後に、install.ps1 で導入し直せません。' }
    Invoke-ReleaseScriptFile -Shell $windowsPowerShell -Uri $uninstallUri -Path (Join-Path $run $names.UninstallScript)
    Wait-Until { @(Get-InstalledPackage).Count -eq 0 -and @(Get-PackageFolders).Count -eq 0 } 60 '再導入したパッケージの削除'
    $installedPackage = $null
    if (Test-CertificateTrusted $publicCertificate.Thumbprint) { throw 'ダウンロードした uninstall.ps1 の後も、公開証明書の信頼登録が残っています。' }
    $observations.Add([ordered]@{ phase = 'reinstall'; rerunSucceeded = $true; reinstalled = $true; removedAgain = $true })
}
catch {
    $failure = "$($_.Exception.Message)`n$($_.ScriptStackTrace)"
}
finally {
    $env:MSIX_SIGNING_PFX = $savedPfx
    $steps = [ordered]@{
        'パッケージの削除' = {
            if ($null -ne $installedPackage -and @(Get-InstalledPackage | Where-Object PackageFullName -EQ $installedPackage).Count -ne 0) {
                Remove-AppxPackage -Package $installedPackage
            }
        }
        'プロセスの終了' = { if ($null -ne $process -and -not $process.HasExited) { $process.Kill($true); $process.WaitForExit(10000) | Out-Null } }
        '配信サーバーの停止' = { if ($null -ne $server -and -not $server.HasExited) { $server.Kill($true); $server.WaitForExit(10000) | Out-Null } }
        '信頼登録の解除' = { if ($trusted) { Remove-TrustedPeopleCertificate -Certificate $publicCertificate } }
        'ログの保存' = {
            $appLog = Join-Path $dataRoot 'logs\winui3.log'
            if ($createdData -and (Test-Path -LiteralPath $appLog)) { Hide-Id (Get-Content -LiteralPath $appLog -Raw) | Set-Content -LiteralPath (Join-Path $ArtifactsDirectory 'msix-app.log') -Encoding utf8NoBOM }
            if (Test-Path -LiteralPath $serverLog) { Copy-Item -LiteralPath $serverLog -Destination (Join-Path $ArtifactsDirectory 'msix-server.log') -Force }
        }
        'データの削除' = { if ($createdData -and (Test-Path -LiteralPath $dataRoot)) { Remove-Item -LiteralPath $dataRoot -Recurse -Force } }
    }
    New-Item -ItemType Directory -Path $ArtifactsDirectory -Force | Out-Null
    foreach ($step in $steps.GetEnumerator()) {
        try { & $step.Value }
        catch { $cleanupErrors.Add("$($step.Key)に失敗しました: $($_.Exception.Message)") }
    }
    $summary = [ordered]@{
        schemaVersion = 1
        success = ($null -eq $failure -and $cleanupErrors.Count -eq 0)
        observations = @($observations)
        failure = $failure
        cleanupErrors = @($cleanupErrors)
    } | ConvertTo-Json -Depth 6
    Hide-Id $summary | Set-Content -LiteralPath (Join-Path $ArtifactsDirectory 'msix.json') -Encoding utf8NoBOM
}

if ($null -ne $failure -or $cleanupErrors.Count -ne 0) {
    Write-Host (@($failure) + @($cleanupErrors) -join "`n")
    exit 1
}
Write-Host 'MSIX の署名、導入、起動、削除、再導入の検証に成功しました。'
exit 0
