#Requires -Version 5.1
<#
.SYNOPSIS
    Squirrel Notifier の MSIX 版を削除し、署名証明書の信頼登録を解除します（#608）。

.DESCRIPTION
    現在の利用者のパッケージを削除した後、公開証明書が「ローカル コンピューター」の「信頼されたユーザー」に
    登録されている場合だけ、解除の処理を管理者権限で実行します。解除するのは、拇印が一致する証明書だけです。
    設定とログは削除しません。MSI 版は変更しません。

    Release に添付する uninstall.ps1 は、公開の工程がこのファイルから生成します。管理者ではない
    PowerShell で、irm の結果を iex で実行することを前提にするため、exit を呼ばず、
    自分自身のパスを使いません。

.EXAMPLE
    iex ([Text.Encoding]::UTF8.GetString((iwr -UseBasicParsing https://github.com/scottlz0310/squirrel-notifier/releases/latest/download/uninstall.ps1).Content).TrimStart([char]0xFEFF))

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\uninstall.ps1
#>

# 値は公開の工程（scripts/Get-ReleaseScriptContent.ps1）が、定義元から置き換える
function Get-SquirrelNotifierUninstallSetting {
    @{
        CertificateThumbprint = '__CERTIFICATE_THUMBPRINT__'
        PackageName           = '__PACKAGE_NAME__'
        PackagePublisher      = '__PACKAGE_PUBLISHER__'
    }
}

function Get-SquirrelNotifierTrustedThumbprint {
    $store = New-Object System.Security.Cryptography.X509Certificates.X509Store('TrustedPeople', 'LocalMachine')
    try {
        $store.Open('ReadOnly')
        $store.Certificates | ForEach-Object { $_.Thumbprint }
    }
    finally {
        $store.Close()
    }
}

# 昇格したプロセスで実行するコマンド。件名が同じ別の証明書を残すため、拇印が一致するものだけを削除する
function Get-SquirrelNotifierUntrustCommand {
    param(
        [Parameter(Mandatory)][string]$Thumbprint
    )

    $expected = [System.Management.Automation.Language.CodeGeneration]::EscapeSingleQuotedStringContent($Thumbprint)
    @"
`$ErrorActionPreference = 'Stop'
`$store = New-Object System.Security.Cryptography.X509Certificates.X509Store('TrustedPeople', 'LocalMachine')
try {
    `$store.Open('ReadWrite')
    foreach (`$certificate in @(`$store.Certificates.Find('FindByThumbprint', '$expected', `$false))) {
        `$store.Remove(`$certificate)
    }
}
finally {
    `$store.Close()
}
"@
}

function Uninstall-SquirrelNotifier {
    param(
        [System.Collections.IDictionary]$Setting = (Get-SquirrelNotifierUninstallSetting),
        [scriptblock]$GetPackage = { param($Name, $Publisher) Get-AppxPackage -Name $Name -Publisher $Publisher },
        [scriptblock]$RemovePackage = { param($FullName) Remove-AppxPackage -Package $FullName },
        [scriptblock]$GetTrustedThumbprint = { Get-SquirrelNotifierTrustedThumbprint },
        [scriptblock]$Elevate = {
            param($Arguments)
            # 昇格するプロセスは、PATH の検索に頼らず、Windows PowerShell の場所を指定する
            $shell = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
            Start-Process -FilePath $shell -ArgumentList $Arguments -Verb RunAs -WindowStyle Hidden -Wait
        }
    )

    $ErrorActionPreference = 'Stop'
    if ($Setting.CertificateThumbprint -like '__*') {
        throw 'このスクリプトは雛形です。Release に添付されている uninstall.ps1 を使ってください。'
    }

    # 信頼登録を先に解除すると、削除に失敗した場合に、アプリが残ったまま更新できなくなるため、削除を先にする
    $packages = @(& $GetPackage $Setting.PackageName $Setting.PackagePublisher)
    if ($packages.Count -eq 0) {
        Write-Host 'この利用者には、MSIX 版は導入されていません。'
    }
    else {
        foreach ($package in $packages) {
            Write-Host "アンインストールしています（版 $($package.Version)）。起動中のアプリは終了します..."
            & $RemovePackage $package.PackageFullName
        }
        if (@(& $GetPackage $Setting.PackageName $Setting.PackagePublisher).Count -ne 0) {
            throw 'アンインストールの完了を確認できないため、公開証明書の登録は残したまま中止します。'
        }
        Write-Host 'アンインストールしました。'
    }

    if (@(& $GetTrustedThumbprint) -notcontains $Setting.CertificateThumbprint) {
        Write-Host '公開証明書は登録されていません。'
    }
    else {
        Write-Host '公開証明書の信頼登録を解除します。管理者の確認が表示されます。'
        $command = Get-SquirrelNotifierUntrustCommand -Thumbprint $Setting.CertificateThumbprint
        $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($command))
        $elevationError = ''
        # 管理者の確認を取り消すと昇格の呼び出し自体が失敗するため、理由を控えて、解除の結果で判定する
        try { & $Elevate @('-NoProfile', '-NonInteractive', '-EncodedCommand', $encoded) }
        catch { $elevationError = "（$($_.Exception.Message)）" }
        if (@(& $GetTrustedThumbprint) -contains $Setting.CertificateThumbprint) {
            throw "公開証明書の信頼登録を解除できませんでした。管理者の確認で「はい」を選んで、実行し直してください。$elevationError"
        }
        Write-Host '公開証明書の信頼登録を解除しました。'
    }

    Write-Host '完了しました。設定とログ（%LocalAppData%\SquirrelNotifier）は残しています。不要な場合は手動で削除してください。'
}

# ドットソース（試験）では実行しない
if ($MyInvocation.InvocationName -ne '.') {
    Uninstall-SquirrelNotifier
}
