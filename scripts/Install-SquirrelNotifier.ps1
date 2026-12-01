#Requires -Version 5.1
<#
.SYNOPSIS
    Squirrel Notifier の MSIX 版を、署名証明書の信頼登録を含めて導入します（#601）。

.DESCRIPTION
    Release の公開証明書の拇印を確かめ、未登録の場合だけ、登録の処理を管理者権限で実行します。
    MSIX の導入は元の利用者の権限で行うため、UAC で別の管理者アカウントを指定しても、
    アプリはその利用者には導入されません。導入済みの環境で実行した場合は、証明書の登録だけを行います。

    Release に添付する install.ps1 は、公開の工程がこのファイルから生成します。管理者ではない
    PowerShell で、irm の結果を iex で実行することを前提にするため、exit を呼ばず、
    自分自身のパスを使いません。

.EXAMPLE
    iex ([Text.Encoding]::UTF8.GetString((iwr -UseBasicParsing https://github.com/scottlz0310/squirrel-notifier/releases/latest/download/install.ps1).Content).TrimStart([char]0xFEFF))

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\install.ps1
#>

# 値は公開の工程（scripts/Get-ReleaseScriptContent.ps1）が、定義元から置き換える
function Get-SquirrelNotifierInstallSetting {
    @{
        CertificateThumbprint = '__CERTIFICATE_THUMBPRINT__'
        AssetBaseUri          = '__ASSET_BASE_URI__'
        CertificateName       = '__CERTIFICATE_NAME__'
        AppInstallerName      = '__APP_INSTALLER_NAME__'
        PackageName           = '__PACKAGE_NAME__'
        PackagePublisher      = '__PACKAGE_PUBLISHER__'
        MsiUpgradeCode        = '__MSI_UPGRADE_CODE__'
        DocumentUri           = '__DOCUMENT_URI__'
    }
}

function Test-SquirrelNotifierMsiInstalled {
    param(
        [Parameter(Mandatory)][string]$UpgradeCode,
        $Installer = (New-Object -ComObject WindowsInstaller.Installer)
    )

    foreach ($product in @($Installer.RelatedProducts($UpgradeCode))) {
        # 列挙には広告登録だけの製品も含まれるため、現在の利用者に導入済み（5）の製品だけを数える
        if ($product -and $Installer.ProductState($product) -eq 5) { return $true }
    }
    return $false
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

# 昇格したプロセスで実行するコマンド。ダウンロードしたファイルが差し替わっていないことを、昇格した側でも確かめる
function Get-SquirrelNotifierTrustCommand {
    param(
        [Parameter(Mandatory)][string]$CertificatePath,
        [Parameter(Mandatory)][string]$Thumbprint
    )

    $path = [System.Management.Automation.Language.CodeGeneration]::EscapeSingleQuotedStringContent($CertificatePath)
    $expected = [System.Management.Automation.Language.CodeGeneration]::EscapeSingleQuotedStringContent($Thumbprint)
    @"
`$ErrorActionPreference = 'Stop'
`$certificate = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2('$path')
if (`$certificate.Thumbprint -ne '$expected') { exit 2 }
`$store = New-Object System.Security.Cryptography.X509Certificates.X509Store('TrustedPeople', 'LocalMachine')
try {
    `$store.Open('ReadWrite')
    `$store.Add(`$certificate)
}
finally {
    `$store.Close()
}
"@
}

function Install-SquirrelNotifier {
    param(
        [System.Collections.IDictionary]$Setting = (Get-SquirrelNotifierInstallSetting),
        [scriptblock]$TestMsiInstalled = { param($UpgradeCode) Test-SquirrelNotifierMsiInstalled -UpgradeCode $UpgradeCode },
        [scriptblock]$Download = { param($Uri, $Path) Invoke-WebRequest -UseBasicParsing -Uri $Uri -OutFile $Path },
        [scriptblock]$GetTrustedThumbprint = { Get-SquirrelNotifierTrustedThumbprint },
        [scriptblock]$Elevate = {
            param($Arguments)
            # 昇格するプロセスは、PATH の検索に頼らず、Windows PowerShell の場所を指定する
            $shell = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
            (Start-Process -FilePath $shell -ArgumentList $Arguments -Verb RunAs -WindowStyle Hidden -Wait -PassThru).ExitCode
        },
        [scriptblock]$GetPackage = { param($Name, $Publisher) Get-AppxPackage -Name $Name -Publisher $Publisher },
        [scriptblock]$AddPackage = { param($Uri) Add-AppxPackage -Path $Uri -AppInstallerFile }
    )

    $ErrorActionPreference = 'Stop'
    if ($Setting.CertificateThumbprint -like '__*') {
        throw 'このスクリプトは雛形です。Release に添付されている install.ps1 を使ってください。'
    }

    Write-Host 'MSI 版の有無を確認しています...'
    if (& $TestMsiInstalled $Setting.MsiUpgradeCode) {
        throw "MSI 版がインストールされています。MSI 版と MSIX 版は併用できないため、何も変更せずに中止します。乗り換えの手順: $($Setting.DocumentUri)"
    }

    $workDirectory = Join-Path ([IO.Path]::GetTempPath()) ('squirrel-notifier-install-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $workDirectory | Out-Null
    try {
        Write-Host '公開証明書を確認しています...'
        $certificatePath = Join-Path $workDirectory $Setting.CertificateName
        & $Download "$($Setting.AssetBaseUri)/$($Setting.CertificateName)" $certificatePath
        $certificate = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($certificatePath)
        if ($certificate.Thumbprint -ne $Setting.CertificateThumbprint) {
            throw "取得した公開証明書の拇印が一致しないため、登録せずに中止します（取得: $($certificate.Thumbprint)、期待: $($Setting.CertificateThumbprint)）。時間をおいて、最新の install.ps1 で実行し直してください。"
        }

        if (@(& $GetTrustedThumbprint) -contains $Setting.CertificateThumbprint) {
            Write-Host '公開証明書は登録済みです。'
        }
        else {
            Write-Host '公開証明書を「ローカル コンピューター」の「信頼されたユーザー」へ登録します。管理者の確認が表示されます。'
            $command = Get-SquirrelNotifierTrustCommand -CertificatePath $certificatePath -Thumbprint $Setting.CertificateThumbprint
            $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($command))
            $detail = ''
            # 管理者の確認を取り消すと昇格の呼び出し自体が失敗するため、理由を控えて、登録の結果で判定する
            try {
                $exitCode = & $Elevate @('-NoProfile', '-NonInteractive', '-EncodedCommand', $encoded)
                $detail = "（昇格した処理の終了コード: $exitCode）"
            }
            catch { $detail = "（$($_.Exception.Message)）" }
            if (@(& $GetTrustedThumbprint) -notcontains $Setting.CertificateThumbprint) {
                throw "公開証明書を登録できませんでした。管理者の確認で「はい」を選んで、実行し直してください。$detail"
            }
        }
    }
    finally {
        Remove-Item -LiteralPath $workDirectory -Recurse -Force -ErrorAction SilentlyContinue
    }

    $installed = & $GetPackage $Setting.PackageName $Setting.PackagePublisher
    if ($installed) {
        Write-Host "導入済みです（版 $($installed.Version)）。更新は、アプリの「更新して再起動」で適用してください。"
        return
    }

    Write-Host 'インストールしています...'
    # 固定の URL を渡すと、その URL が記録され、アプリ内の更新で使われる
    & $AddPackage "$($Setting.AssetBaseUri)/$($Setting.AppInstallerName)"
    $package = & $GetPackage $Setting.PackageName $Setting.PackagePublisher
    if (-not $package -or "$($package.Status)" -ne 'Ok') {
        throw "インストールの完了を確認できません（状態: $($package.Status)）。"
    }
    Write-Host "インストールが完了しました（版 $($package.Version)）。スタートメニューの「Squirrel Notifier (MSIX)」から起動してください。"
}

# ドットソース（試験）では実行しない
if ($MyInvocation.InvocationName -ne '.') {
    Install-SquirrelNotifier
}
