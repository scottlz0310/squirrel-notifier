<#
.SYNOPSIS
    配布する MSIX、公開証明書、.appinstaller、install.ps1、uninstall.ps1 が、版とリポジトリの定義に一致することを確認する（#569、#601、#608）。

.DESCRIPTION
    署名者とタイムスタンプ、公開証明書の内容、パッケージの識別子と版、中の実行ファイルの
    ProductVersion、.appinstaller、install.ps1、uninstall.ps1 の内容を確認する。
#>
. (Join-Path $PSScriptRoot 'Get-ReleaseAssetNames.ps1')
. (Join-Path $PSScriptRoot 'Get-AppInstallerContent.ps1')
. (Join-Path $PSScriptRoot 'Get-ReleaseScriptContent.ps1')
. (Join-Path $PSScriptRoot 'Assert-MsixSignature.ps1')

function Assert-ReleaseMsix {
    param(
        [Parameter(Mandatory)][string]$Directory,
        [Parameter(Mandatory)][string]$Version,
        [Parameter(Mandatory)][string]$ProductVersion,
        [Parameter(Mandatory)][string]$ReleaseBaseUri,
        [Parameter(Mandatory)][string]$ExtractDirectory,
        [string]$CertificatePath = (Join-Path $PSScriptRoot '..' 'winui3' 'SquirrelNotifier.Msix' 'SquirrelNotifier-signing.cer'),
        [string]$ManifestPath = (Join-Path $PSScriptRoot '..' 'winui3' 'SquirrelNotifier.Msix' 'AppxManifest.xml')
    )

    $names = Get-ReleaseAssetNames -Version $Version
    $msix = Join-Path $Directory $names.Msix

    $published = (Get-FileHash -LiteralPath (Join-Path $Directory $names.Certificate) -Algorithm SHA256).Hash
    if ($published -cne (Get-FileHash -LiteralPath $CertificatePath -Algorithm SHA256).Hash) {
        throw '配布する公開証明書が、コミットされた公開証明書と一致しません。'
    }
    Assert-MsixSignature -PackagePath $msix -CertificatePath $CertificatePath

    [xml]$expected = Get-Content -LiteralPath $ManifestPath -Raw -Encoding utf8
    New-Item -ItemType Directory -Path $ExtractDirectory -Force | Out-Null
    $executable = Join-Path (Resolve-Path -LiteralPath $ExtractDirectory).ProviderPath 'SquirrelNotifier.WinUI3.exe'
    $archive = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $msix).ProviderPath)
    try {
        foreach ($required in @('AppxManifest.xml', 'SquirrelNotifier.WinUI3.exe')) {
            if (@($archive.Entries | Where-Object FullName -CEQ $required).Count -ne 1) {
                throw "MSIX に必要なファイルが一意に存在しません: $required"
            }
        }
        $reader = [IO.StreamReader]::new($archive.GetEntry('AppxManifest.xml').Open())
        try { [xml]$actual = $reader.ReadToEnd() }
        finally { $reader.Dispose() }

        $inputStream = $archive.GetEntry('SquirrelNotifier.WinUI3.exe').Open()
        $outputStream = [IO.File]::Create($executable)
        try { $inputStream.CopyTo($outputStream) }
        finally { $outputStream.Dispose(); $inputStream.Dispose() }
    }
    finally { $archive.Dispose() }

    foreach ($attribute in @('Name', 'Publisher', 'ProcessorArchitecture')) {
        $value = $actual.Package.Identity.GetAttribute($attribute)
        if ($value -cne $expected.Package.Identity.GetAttribute($attribute)) {
            throw "MSIX の Identity の $attribute がマニフェストと一致しません: $value"
        }
    }
    if ($actual.Package.Identity.Version -cne "$Version.0") {
        throw "MSIX の版が一致しません: $($actual.Package.Identity.Version)"
    }
    $actualProductVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo($executable).ProductVersion
    if ($actualProductVersion -cne $ProductVersion) {
        throw "MSIX の中の実行ファイルの ProductVersion が一致しません: $actualProductVersion"
    }

    $appInstaller = [IO.File]::ReadAllText((Resolve-Path -LiteralPath (Join-Path $Directory $names.AppInstaller)).ProviderPath)
    if ($appInstaller -cne (Get-AppInstallerContent -Version $Version -ReleaseBaseUri $ReleaseBaseUri -ManifestPath $ManifestPath)) {
        throw '.appinstaller の内容が、版と公開先に一致しません。'
    }

    $expectedScripts = [ordered]@{
        $names.InstallScript   = Get-InstallScriptContent -Version $Version -ReleaseBaseUri $ReleaseBaseUri -CertificatePath $CertificatePath -ManifestPath $ManifestPath
        $names.UninstallScript = Get-UninstallScriptContent -Version $Version -CertificatePath $CertificatePath -ManifestPath $ManifestPath
    }
    foreach ($name in $expectedScripts.Keys) {
        $actualScript = [IO.File]::ReadAllBytes((Resolve-Path -LiteralPath (Join-Path $Directory $name)).ProviderPath)
        if ([Convert]::ToBase64String($actualScript) -cne [Convert]::ToBase64String((Get-ReleaseScriptBytes -Content $expectedScripts[$name]))) {
            throw "$name の内容が、公開証明書、版の定義、公開先に一致しません。"
        }
    }
}
