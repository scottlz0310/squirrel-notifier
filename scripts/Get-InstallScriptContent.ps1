<#
.SYNOPSIS
    Release に添付する install.ps1 の内容を作る（#601）。

.DESCRIPTION
    scripts/Install-SquirrelNotifier.ps1 の値を、定義元（公開証明書、MSIX のマニフェスト、MSI の定義、
    配布物の名前、公開先）から置き換える。生成と公開前の検証が同じ内容を比べるので、改行を固定する。
#>
. (Join-Path $PSScriptRoot 'Get-ReleaseAssetNames.ps1')

function Get-InstallScriptContent {
    param(
        [Parameter(Mandatory)][string]$Version,
        [Parameter(Mandatory)][string]$ReleaseBaseUri,
        [string]$CertificatePath = (Join-Path $PSScriptRoot '..' 'winui3' 'SquirrelNotifier.Msix' 'SquirrelNotifier-signing.cer'),
        [string]$ManifestPath = (Join-Path $PSScriptRoot '..' 'winui3' 'SquirrelNotifier.Msix' 'AppxManifest.xml'),
        [string]$InstallerDefinitionPath = (Join-Path $PSScriptRoot '..' 'winui3' 'SquirrelNotifier.Installer' 'Package.wxs'),
        [string]$TemplatePath = (Join-Path $PSScriptRoot 'Install-SquirrelNotifier.ps1')
    )

    $certificate = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new(
        (Resolve-Path -LiteralPath $CertificatePath).ProviderPath)
    [xml]$manifest = Get-Content -LiteralPath $ManifestPath -Raw -Encoding utf8
    [xml]$installer = Get-Content -LiteralPath $InstallerDefinitionPath -Raw -Encoding utf8
    $upgradeCode = ([guid]$installer.Wix.Package.UpgradeCode).ToString('B').ToUpperInvariant()
    $names = Get-ReleaseAssetNames -Version $Version
    $base = $ReleaseBaseUri.TrimEnd('/')

    $values = [ordered]@{
        __CERTIFICATE_THUMBPRINT__ = $certificate.Thumbprint
        __ASSET_BASE_URI__         = "$base/latest/download"
        __CERTIFICATE_NAME__       = $names.Certificate
        __APP_INSTALLER_NAME__     = $names.AppInstaller
        __PACKAGE_NAME__           = $manifest.Package.Identity.Name
        __PACKAGE_PUBLISHER__      = $manifest.Package.Identity.Publisher
        __MSI_UPGRADE_CODE__       = $upgradeCode
        __DOCUMENT_URI__           = "$($base -replace '/releases$')/blob/main/docs/msix.md#乗り換え"
    }

    $content = [IO.File]::ReadAllText((Resolve-Path -LiteralPath $TemplatePath).ProviderPath)
    foreach ($placeholder in $values.Keys) {
        $quoted = "'$placeholder'"
        if ([regex]::Matches($content, [regex]::Escape($quoted)).Count -ne 1) {
            throw "install.ps1 の雛形の置き換え位置が 1 か所ではありません: $placeholder"
        }
        $escaped = [System.Management.Automation.Language.CodeGeneration]::EscapeSingleQuotedStringContent([string]$values[$placeholder])
        $content = $content.Replace($quoted, "'$escaped'")
    }
    if ($content -cmatch "'__[A-Z_]+__'") {
        throw "install.ps1 の雛形に、置き換えていない値があります: $($Matches[0])"
    }
    return ($content -replace "`r?`n", "`r`n")
}

# Windows PowerShell で -File 実行しても日本語を読めるよう、BOM 付きの UTF-8 にする
function Get-InstallScriptBytes {
    param(
        [Parameter(Mandatory)][string]$Content
    )

    $encoding = [System.Text.UTF8Encoding]::new($true)
    return [byte[]]($encoding.GetPreamble() + $encoding.GetBytes($Content))
}
