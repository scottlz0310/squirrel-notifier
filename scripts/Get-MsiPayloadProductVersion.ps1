<#
.SYNOPSIS
    MSI の中のアプリ本体の ProductVersion を、製品を導入せずに読む。

.DESCRIPTION
    管理インストール（msiexec /a）で MSI の内容を展開する。ファイルを書き出すだけで、製品の登録、
    ショートカット、自動起動タスクは作らない。展開先には、存在しないか空のディレクトリを指定する。
#>
function Get-MsiPayloadProductVersion {
    param(
        [Parameter(Mandatory)][string]$MsiPath,
        [Parameter(Mandatory)][string]$ExtractDirectory,
        [int]$TimeoutSeconds = 600
    )

    $msi = (Resolve-Path -LiteralPath $MsiPath).Path
    New-Item -ItemType Directory -Path $ExtractDirectory -Force | Out-Null
    $target = (Resolve-Path -LiteralPath $ExtractDirectory).Path
    if (@(Get-ChildItem -LiteralPath $target -Force).Count -ne 0) {
        throw "MSI の展開先が空ではありません: $target"
    }

    $process = Start-Process -FilePath 'msiexec.exe' -PassThru `
        -ArgumentList @('/a', "`"$msi`"", '/qn', "TARGETDIR=`"$target`"")
    if (-not $process.WaitForExit($TimeoutSeconds * 1000)) {
        throw "MSI の展開が $TimeoutSeconds 秒以内に終了しませんでした: $msi"
    }
    if ($process.ExitCode -ne 0) {
        throw "MSI の展開に失敗しました: 終了コード $($process.ExitCode) $msi"
    }

    $executables = @(Get-ChildItem -LiteralPath $target -Filter 'SquirrelNotifier.WinUI3.exe' -File -Recurse)
    if ($executables.Count -ne 1) {
        throw "MSI の展開先にアプリの実行ファイルが一意に存在しません: $($executables.Count) 件"
    }

    return [Diagnostics.FileVersionInfo]::GetVersionInfo($executables[0].FullName).ProductVersion
}
