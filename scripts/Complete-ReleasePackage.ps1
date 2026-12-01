<#
.SYNOPSIS
    ビルド済みの配布物に署名し、.appinstaller、公開証明書、install.ps1、uninstall.ps1、checksum をそろえる（#569、#601、#608）。

.DESCRIPTION
    Build-ReleasePackage.ps1 の出力（MSI と未署名の MSIX）を受け取る。署名の鍵は環境変数
    MSIX_SIGNING_PFX（Base64 の PFX）から読み、引数には渡さない。鍵を扱う処理を、ビルドとは別の
    ジョブに分けるためのスクリプト。

.PARAMETER Directory
    MSI と未署名の MSIX がある配布物のディレクトリ。同じ場所へ残りのファイルを書き出す。

.PARAMETER Repository
    Release を公開するリポジトリ（owner/repo）。

.PARAMETER ReleaseBaseUri
    Release の基底 URL。省略すると GitHub の Repository の releases。試験で差し替える。
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Directory,
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][ValidatePattern('^[^/\s]+/[^/\s]+$')][string]$Repository,
    [string]$CertificatePath,
    [string]$SignToolPath,
    [string]$TimestampUrl = 'http://timestamp.digicert.com',
    [string]$ReleaseBaseUri
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Get-ReleaseAssetNames.ps1')
. (Join-Path $PSScriptRoot 'Get-AppInstallerContent.ps1')
. (Join-Path $PSScriptRoot 'Get-ReleaseScriptContent.ps1')
. (Join-Path $PSScriptRoot 'Invoke-MsixSigning.ps1')
& (Join-Path $PSScriptRoot 'Assert-ReleaseVersion.ps1') -Version $Version

$msixRoot = Join-Path $PSScriptRoot '..' 'winui3' 'SquirrelNotifier.Msix'
if (-not $CertificatePath) { $CertificatePath = Join-Path $msixRoot 'SquirrelNotifier-signing.cer' }
if (-not $ReleaseBaseUri) { $ReleaseBaseUri = "https://github.com/$Repository/releases" }
if (-not (Test-Path -LiteralPath $CertificatePath -PathType Leaf)) {
    throw "公開証明書がありません: $CertificatePath（scripts/create-cert.ps1 で作成してコミットしてください）"
}
$pfx = $env:MSIX_SIGNING_PFX
if ([string]::IsNullOrWhiteSpace($pfx)) {
    throw '署名の鍵がありません。環境変数 MSIX_SIGNING_PFX（Environment msix-signing の secret）を確認してください。'
}

$names = Get-ReleaseAssetNames -Version $Version
$msiPath = Join-Path $Directory $names.Msi
$msixPath = Join-Path $Directory $names.Msix
foreach ($path in @($msiPath, $msixPath)) {
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "配布物がありません: $path"
    }
}

if (-not $SignToolPath) {
    # 署名のジョブは NuGet の復元をしないため、実行環境に入っている Windows SDK の signtool を使う。
    $found = @(Get-ChildItem -Path (Join-Path ${env:ProgramFiles(x86)} 'Windows Kits' '10' 'bin' '*' 'x64' 'signtool.exe') -File -ErrorAction SilentlyContinue |
        Sort-Object { [version]$_.Directory.Parent.Name })
    if ($found.Count -eq 0) { throw 'Windows SDK の signtool.exe が見つかりません。' }
    $SignToolPath = $found[-1].FullName
}

[xml]$manifest = Get-Content -LiteralPath (Join-Path $msixRoot 'AppxManifest.xml') -Raw -Encoding utf8
Invoke-MsixSigning -PackagePath $msixPath -PfxBase64 $pfx -CertificatePath $CertificatePath `
    -Publisher $manifest.Package.Identity.Publisher -SignToolPath $SignToolPath -TimestampUrl $TimestampUrl

[System.IO.File]::WriteAllText(
    (Join-Path $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Directory) $names.AppInstaller),
    (Get-AppInstallerContent -Version $Version -ReleaseBaseUri $ReleaseBaseUri),
    [System.Text.UTF8Encoding]::new($false))
Copy-Item -LiteralPath $CertificatePath -Destination (Join-Path $Directory $names.Certificate) -Force
$scripts = [ordered]@{
    $names.InstallScript   = Get-InstallScriptContent -Version $Version -ReleaseBaseUri $ReleaseBaseUri -CertificatePath $CertificatePath
    $names.UninstallScript = Get-UninstallScriptContent -Version $Version -CertificatePath $CertificatePath
}
foreach ($name in $scripts.Keys) {
    [System.IO.File]::WriteAllBytes(
        (Join-Path $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Directory) $name),
        (Get-ReleaseScriptBytes -Content $scripts[$name]))
}

$lines = foreach ($name in @($names.Msi, $names.Msix, $names.AppInstaller, $names.Certificate, $names.InstallScript, $names.UninstallScript)) {
    "$((Get-FileHash -LiteralPath (Join-Path $Directory $name) -Algorithm SHA256).Hash)  $name"
}
$lines | Set-Content -LiteralPath (Join-Path $Directory $names.Checksums) -Encoding ascii

Write-Host "配布物をそろえました: $Directory"
