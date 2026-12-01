# Pester v5 tests for Install-SquirrelNotifier.ps1 / Get-ReleaseScriptContent.ps1
# 導入のスクリプトが、拇印の違う証明書を登録しないこと、昇格を必要な場合に限ること、MSI 版がある環境を
# 変えないこと、公開する内容が定義元の値になることを固定する（#601）。

BeforeAll {
    . (Join-Path $PSScriptRoot 'Install-SquirrelNotifier.ps1')
    . (Join-Path $PSScriptRoot 'Get-ReleaseScriptContent.ps1')

    $key = [System.Security.Cryptography.RSA]::Create(2048)
    $request = [System.Security.Cryptography.X509Certificates.CertificateRequest]::new(
        'CN=test', $key,
        [System.Security.Cryptography.HashAlgorithmName]::SHA256,
        [System.Security.Cryptography.RSASignaturePadding]::Pkcs1)
    $certificate = $request.CreateSelfSigned([DateTimeOffset]::UtcNow.AddDays(-1), [DateTimeOffset]::UtcNow.AddDays(1))
    $script:CertificateBytes = $certificate.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Cert)
    $script:Thumbprint = $certificate.Thumbprint
    $key.Dispose()

    function New-Setting {
        @{
            CertificateThumbprint = $script:Thumbprint
            AssetBaseUri          = 'https://example.test/releases/latest/download'
            CertificateName       = 'signing.cer'
            AppInstallerName      = 'app.appinstaller'
            PackageName           = 'test.package'
            PackagePublisher      = 'CN=test'
            MsiUpgradeCode        = '{00000000-0000-0000-0000-000000000001}'
            DocumentUri           = 'https://example.test/docs'
        }
    }

    # 実際の証明書ストア、昇格、パッケージの操作を差し替え、呼び出しを記録する
    function New-Harness([bool]$Trusted = $false, [bool]$Installed = $false, [bool]$Msi = $false, [bool]$ElevationSucceeds = $true) {
        $state = @{
            Trusted = $Trusted; Installed = $Installed; Downloads = @(); Elevations = @(); Added = @()
            PackageStatus = 'Ok'; CertificatePath = $null
        }
        $bytes = $script:CertificateBytes
        $thumbprint = $script:Thumbprint
        @{
            State     = $state
            Arguments = @{
                Setting              = New-Setting
                TestMsiInstalled     = { param($UpgradeCode) $Msi }.GetNewClosure()
                Download             = {
                    param($Uri, $Path)
                    $state.Downloads += $Uri
                    $state.CertificatePath = $Path
                    [IO.File]::WriteAllBytes($Path, $bytes)
                }.GetNewClosure()
                GetTrustedThumbprint = { if ($state.Trusted) { $thumbprint } }.GetNewClosure()
                Elevate              = {
                    param($Arguments)
                    $state.Elevations += , $Arguments
                    if ($ElevationSucceeds) {
                        $state.Trusted = $true
                        return 0
                    }
                    2
                }.GetNewClosure()
                GetPackage           = {
                    param($Name, $Publisher)
                    if ($state.Installed) { [pscustomobject]@{ Version = '1.2.3.0'; Status = $state.PackageStatus } }
                }.GetNewClosure()
                AddPackage           = {
                    param($Uri)
                    $state.Added += $Uri
                    $state.Installed = $true
                }.GetNewClosure()
            }
        }
    }
}

Describe 'Install-SquirrelNotifier' {
    It '未登録の場合だけ昇格し、固定の URL を指定して導入する: <Case>' -ForEach @(
        @{ Case = '未登録'; Trusted = $false; Elevations = 1 }
        @{ Case = '登録済み'; Trusted = $true; Elevations = 0 }
    ) {
        $harness = New-Harness -Trusted $Trusted
        $arguments = $harness.Arguments

        Install-SquirrelNotifier @arguments 6> $null

        $harness.State.Elevations | Should -HaveCount $Elevations
        $harness.State.Downloads | Should -Be 'https://example.test/releases/latest/download/signing.cer'
        $harness.State.Added | Should -Be 'https://example.test/releases/latest/download/app.appinstaller'
        Test-Path -LiteralPath (Split-Path $harness.State.CertificatePath) | Should -BeFalse
    }

    It '拇印が一致しない証明書は、登録も導入もしない' {
        $harness = New-Harness
        $arguments = $harness.Arguments
        $arguments.Setting.CertificateThumbprint = '0' * 40

        { Install-SquirrelNotifier @arguments 6> $null } | Should -Throw '*拇印が一致しない*'

        $harness.State.Elevations | Should -HaveCount 0
        $harness.State.Added | Should -HaveCount 0
        Test-Path -LiteralPath (Split-Path $harness.State.CertificatePath) | Should -BeFalse
    }

    It 'MSI 版がある場合は、何も取得せず、変更せずに中止する' {
        $harness = New-Harness -Msi $true
        $arguments = $harness.Arguments

        { Install-SquirrelNotifier @arguments 6> $null } | Should -Throw '*MSI 版がインストールされています*https://example.test/docs*'

        $harness.State.Downloads | Should -HaveCount 0
        $harness.State.Elevations | Should -HaveCount 0
        $harness.State.Added | Should -HaveCount 0
    }

    It '登録できなかった場合は、案内と理由を示して、導入せずに失敗する: <Case>' -ForEach @(
        @{ Case = '管理者の確認の取り消し'; Elevation = { throw 'この操作はユーザーによって取り消されました。' }; Detail = '（この操作はユーザーによって取り消されました。）' }
        @{ Case = '昇格した処理の失敗'; Elevation = { 2 }; Detail = '（昇格した処理の終了コード: 2）' }
    ) {
        $harness = New-Harness
        $arguments = $harness.Arguments
        $arguments.Elevate = $Elevation

        { Install-SquirrelNotifier @arguments 6> $null } | Should -Throw "*登録できませんでした。管理者の確認で「はい」を選んで、実行し直してください。$Detail"

        $harness.State.Added | Should -HaveCount 0
        Test-Path -LiteralPath (Split-Path $harness.State.CertificatePath) | Should -BeFalse
    }

    It '昇格の呼び出しが失敗しても、登録されていれば導入する' {
        $harness = New-Harness
        $arguments = $harness.Arguments
        $state = $harness.State
        $arguments.Elevate = {
            $state.Trusted = $true
            throw '昇格した処理の結果を取得できません。'
        }.GetNewClosure()

        Install-SquirrelNotifier @arguments 6> $null

        $harness.State.Added | Should -HaveCount 1
    }

    It '導入済みの場合は、証明書の登録だけを行う（証明書の更新）' {
        $harness = New-Harness -Installed $true
        $arguments = $harness.Arguments

        Install-SquirrelNotifier @arguments 6> $null

        $harness.State.Elevations | Should -HaveCount 1
        $harness.State.Added | Should -HaveCount 0
    }

    It '導入後の状態を確認できない場合は失敗する' {
        $harness = New-Harness -Trusted $true
        $harness.State.PackageStatus = 'Modified'
        $arguments = $harness.Arguments

        { Install-SquirrelNotifier @arguments 6> $null } | Should -Throw '*完了を確認できません*'
    }

    It '雛形のままでは実行できない' {
        $harness = New-Harness
        $arguments = $harness.Arguments
        $arguments.Setting = Get-SquirrelNotifierInstallSetting

        { Install-SquirrelNotifier @arguments 6> $null } | Should -Throw '*雛形です*'

        $harness.State.Downloads | Should -HaveCount 0
    }
}

Describe 'Get-SquirrelNotifierTrustCommand' {
    It '昇格する側で拇印を確かめてから登録し、パスの引用符を文字列として扱う' {
        $path = "C:\Users\O'Brien\a$([char]0x2019)b\signing.cer"

        $command = Get-SquirrelNotifierTrustCommand -CertificatePath $path -Thumbprint 'ABCDEF'

        $tokens = $null
        $errors = $null
        $ast = [System.Management.Automation.Language.Parser]::ParseInput($command, [ref]$tokens, [ref]$errors)
        $errors | Should -HaveCount 0
        $strings = $ast.FindAll({ param($node) $node -is [System.Management.Automation.Language.StringConstantExpressionAst] }, $true)
        $strings.Value | Should -Contain $path
        $command.IndexOf("-ne 'ABCDEF'") | Should -BeLessThan $command.IndexOf('$store.Add(')
        $command | Should -Match "'TrustedPeople', 'LocalMachine'"
    }

    It '昇格には、エンコードしたコマンドを渡す' {
        $harness = New-Harness
        $arguments = $harness.Arguments

        Install-SquirrelNotifier @arguments 6> $null

        $elevation = $harness.State.Elevations[0]
        $elevation[2] | Should -Be '-EncodedCommand'
        $decoded = [Text.Encoding]::Unicode.GetString([Convert]::FromBase64String($elevation[3]))
        $decoded | Should -Be (Get-SquirrelNotifierTrustCommand -CertificatePath $harness.State.CertificatePath -Thumbprint $script:Thumbprint)
    }
}

Describe 'Test-SquirrelNotifierMsiInstalled' {
    It '現在の利用者に導入済みの製品だけを数える: <Case>' -ForEach @(
        @{ Case = '関連製品なし'; States = @(); Expected = $false }
        @{ Case = '広告登録だけ'; States = @(1); Expected = $false }
        @{ Case = '導入済み'; States = @(5); Expected = $true }
        @{ Case = '広告登録と導入済み'; States = @(1, 5); Expected = $true }
    ) {
        $installer = [pscustomobject]@{ States = $States }
        $installer | Add-Member -MemberType ScriptMethod -Name RelatedProducts -Value {
            param($code) for ($i = 0; $i -lt $this.States.Count; $i++) { "$i" }
        }
        $installer | Add-Member -MemberType ScriptMethod -Name ProductState -Value { param($product) $this.States[[int]$product] }

        Test-SquirrelNotifierMsiInstalled -UpgradeCode '{code}' -Installer $installer | Should -Be $Expected
    }
}

Describe 'Get-InstallScriptContent' {
    BeforeAll {
        $script:CertificatePath = Join-Path $TestDrive 'signing.cer'
        [IO.File]::WriteAllBytes($script:CertificatePath, $script:CertificateBytes)
        $script:Content = Get-InstallScriptContent -Version '1.2.3' -ReleaseBaseUri 'https://example.test/owner/repo/releases/' `
            -CertificatePath $script:CertificatePath

        function Get-GeneratedSetting([string]$Content) {
            $ast = [System.Management.Automation.Language.Parser]::ParseInput($Content, [ref]$null, [ref]$null)
            $function = $ast.Find({
                    param($node)
                    $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                    $node.Name -eq 'Get-SquirrelNotifierInstallSetting'
                }, $true)
            & ([scriptblock]::Create($function.Body.EndBlock.Extent.Text))
        }
    }

    It '値を定義元から置き換える' {
        $setting = Get-GeneratedSetting $script:Content
        [xml]$manifest = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..' 'winui3' 'SquirrelNotifier.Msix' 'AppxManifest.xml') -Raw
        $query = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..' 'winui3' 'SquirrelNotifier.WinUI3' 'Services' 'MsiProductQuery.cs') -Raw

        $setting.CertificateThumbprint | Should -Be $script:Thumbprint
        $setting.AssetBaseUri | Should -Be 'https://example.test/owner/repo/releases/latest/download'
        $setting.CertificateName | Should -Be 'SquirrelNotifier-signing.cer'
        $setting.AppInstallerName | Should -Be 'SquirrelNotifier.appinstaller'
        $setting.PackageName | Should -Be $manifest.Package.Identity.Name
        $setting.PackagePublisher | Should -Be $manifest.Package.Identity.Publisher
        # アプリが併用の判定に使う値と同じものを使う
        $query | Should -Match ([regex]::Escape("UpgradeCode = `"$($setting.MsiUpgradeCode)`""))
        $setting.DocumentUri | Should -Be 'https://example.test/owner/repo/blob/main/docs/msix.md#乗り換え'
    }

    It '置き換え先の無い値を残さず、構文として正しく、改行を CRLF にそろえる' {
        $errors = $null
        [System.Management.Automation.Language.Parser]::ParseInput($script:Content, [ref]$null, [ref]$errors) | Out-Null

        $errors | Should -HaveCount 0
        $script:Content | Should -Not -Match "'__[A-Z_]+__'"
        ($script:Content -replace "`r`n") | Should -Not -Match "`n"
    }

    It '雛形の置き換え位置が合わない場合は失敗する: <Case>' -ForEach @(
        @{ Case = '値が無い'; Template = "'__ASSET_BASE_URI__'" }
        @{ Case = '値が重複する'; Template = "'__CERTIFICATE_THUMBPRINT__' '__CERTIFICATE_THUMBPRINT__'" }
    ) {
        $template = Join-Path $TestDrive 'template.ps1'
        Set-Content -LiteralPath $template -Value $Template

        { Get-InstallScriptContent -Version '1.2.3' -ReleaseBaseUri 'https://example.test/releases' `
                -CertificatePath $script:CertificatePath -TemplatePath $template } | Should -Throw '*置き換え位置*'
    }

    It '公開するファイルは BOM 付きの UTF-8 にする' {
        $bytes = Get-ReleaseScriptBytes -Content $script:Content

        $bytes[0..2] | Should -Be @(0xEF, 0xBB, 0xBF)
        [Text.Encoding]::UTF8.GetString($bytes, 3, $bytes.Length - 3) | Should -BeExactly $script:Content
    }

    It 'スクリプトは exit を呼ばない（iex で実行すると、利用者のシェルが終了するため）' {
        $ast = [System.Management.Automation.Language.Parser]::ParseInput($script:Content, [ref]$null, [ref]$null)

        $ast.FindAll({ param($node) $node -is [System.Management.Automation.Language.ExitStatementAst] }, $true) |
            Should -HaveCount 0
    }
}
