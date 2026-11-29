<#
.SYNOPSIS
    公開する .appinstaller の内容を作る（#569）。

.DESCRIPTION
    AppInstaller の Uri は、導入したマシンに記録される固定 URL（最新の Release を指す）。
    MainPackage の Uri は、その版の Release の MSIX を指す。パッケージの名前と発行者はマニフェストから読む。
    更新の適用はアプリが利用者の操作で行うため、OS の自動更新の設定は入れない。
    生成と公開前の検証が同じ内容を比べるので、改行と属性の順序を固定する。
#>
. (Join-Path $PSScriptRoot 'Get-ReleaseAssetNames.ps1')

function Get-AppInstallerContent {
    param(
        [Parameter(Mandatory)][string]$Version,
        [Parameter(Mandatory)][string]$ReleaseBaseUri,
        [string]$ManifestPath = (Join-Path $PSScriptRoot '..' 'winui3' 'SquirrelNotifier.Msix' 'AppxManifest.xml')
    )

    [xml]$manifest = Get-Content -LiteralPath $ManifestPath -Raw -Encoding utf8
    $identity = $manifest.Package.Identity
    $names = Get-ReleaseAssetNames -Version $Version
    $base = $ReleaseBaseUri.TrimEnd('/')
    $escape = { param($value) [System.Security.SecurityElement]::Escape([string]$value) }

    $lines = @(
        '<?xml version="1.0" encoding="utf-8"?>'
        "<AppInstaller xmlns=`"http://schemas.microsoft.com/appx/appinstaller/2018`" Version=`"$Version.0`" Uri=`"$(& $escape "$base/latest/download/$($names.AppInstaller)")`">"
        "  <MainPackage Name=`"$(& $escape $identity.Name)`" Publisher=`"$(& $escape $identity.Publisher)`" Version=`"$Version.0`" ProcessorArchitecture=`"$(& $escape $identity.ProcessorArchitecture)`" Uri=`"$(& $escape "$base/download/v$Version/$($names.Msix)")`" />"
        '</AppInstaller>'
    )
    return ($lines -join "`n") + "`n"
}
