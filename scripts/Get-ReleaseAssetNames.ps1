<#
.SYNOPSIS
    Release に添付するファイル名を返す。生成、添付、検証で共有する。

.DESCRIPTION
    .appinstaller の名前は、固定 URL（releases/latest/download/…）の一部になるため版を含めない。
#>
function Get-ReleaseAssetNames {
    param([Parameter(Mandatory)][string]$Version)

    return [ordered]@{
        Msi             = "SquirrelNotifier-Setup-$Version-x64.msi"
        Msix            = "SquirrelNotifier-$Version-x64.msix"
        AppInstaller    = 'SquirrelNotifier.appinstaller'
        Certificate     = 'SquirrelNotifier-signing.cer'
        InstallScript   = 'install.ps1'
        UninstallScript = 'uninstall.ps1'
        Checksums       = 'checksums-x64.txt'
    }
}
