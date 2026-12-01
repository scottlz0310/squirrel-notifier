# Pester v5 tests for Uninstall-SquirrelNotifier.ps1 / Get-UninstallScriptContent
# アンインストールのスクリプトが、拇印が一致する証明書だけを解除すること、昇格を必要な場合に限ること、
# 削除できない場合に信頼登録を残すこと、公開する内容が定義元の値になることを固定する（#608）。

BeforeAll {
    . (Join-Path $PSScriptRoot 'Uninstall-SquirrelNotifier.ps1')
    . (Join-Path $PSScriptRoot 'Get-ReleaseScriptContent.ps1')
    $script:Thumbprint = 'A' * 40

    function New-Setting {
        @{ CertificateThumbprint = $script:Thumbprint; PackageName = 'test.package'; PackagePublisher = 'CN=test' }
    }

    # 実際の証明書ストア、昇格、パッケージの操作を差し替え、呼び出しを記録する
    function New-Harness([bool]$Trusted = $true, [bool]$Installed = $true, [bool]$RemovalSucceeds = $true, [string]$Elevation = 'succeeds') {
        $state = @{ Trusted = $Trusted; Installed = $Installed; Steps = @(); Removed = @(); Elevations = @() }
        $thumbprint = $script:Thumbprint
        @{
            State     = $state
            Arguments = @{
                Setting              = New-Setting
                GetPackage           = {
                    param($Name, $Publisher)
                    if ($state.Installed) { [pscustomobject]@{ Version = '1.2.3.0'; PackageFullName = "${Name}_1.2.3.0" } }
                }.GetNewClosure()
                RemovePackage        = {
                    param($FullName)
                    $state.Steps += 'remove'
                    $state.Removed += $FullName
                    if ($RemovalSucceeds) { $state.Installed = $false }
                }.GetNewClosure()
                GetTrustedThumbprint = { 'B' * 40; if ($state.Trusted) { $thumbprint } }.GetNewClosure()
                Elevate              = {
                    param($Arguments)
                    $state.Steps += 'elevate'
                    $state.Elevations += , $Arguments
                    if ($Elevation -eq 'cancelled') { throw 'この操作はユーザーによって取り消されました。' }
                    if ($Elevation -eq 'succeeds') { $state.Trusted = $false }
                }.GetNewClosure()
            }
        }
    }
}

Describe 'Uninstall-SquirrelNotifier' {
    It '導入と登録の状態に応じて、必要な操作だけを行う: installed=<Installed> trusted=<Trusted>' -ForEach @(
        @{ Installed = $true; Trusted = $true; Steps = 'remove,elevate' }
        @{ Installed = $true; Trusted = $false; Steps = 'remove' }
        @{ Installed = $false; Trusted = $true; Steps = 'elevate' }
        @{ Installed = $false; Trusted = $false; Steps = '' }
    ) {
        $harness = New-Harness -Installed $Installed -Trusted $Trusted
        $arguments = $harness.Arguments

        Uninstall-SquirrelNotifier @arguments 6> $null

        $harness.State.Steps -join ',' | Should -Be $Steps
        $harness.State.Installed | Should -BeFalse
        $harness.State.Trusted | Should -BeFalse
    }

    It '現在の利用者のパッケージを、完全な名前で削除する' {
        $harness = New-Harness
        $arguments = $harness.Arguments

        Uninstall-SquirrelNotifier @arguments 6> $null

        $harness.State.Removed | Should -Be @('test.package_1.2.3.0')
    }

    It '削除を確認できない場合は、信頼登録を残して中止する' {
        $harness = New-Harness -RemovalSucceeds $false
        $arguments = $harness.Arguments

        { Uninstall-SquirrelNotifier @arguments 6> $null } | Should -Throw '*登録は残したまま中止します*'

        $harness.State.Elevations | Should -HaveCount 0
        $harness.State.Trusted | Should -BeTrue
    }

    It '解除できなければ、実行し直し方を示して失敗する: <Elevation>' -ForEach @(
        @{ Elevation = 'cancelled'; Message = '*実行し直してください。（この操作はユーザーによって取り消されました。）' }
        @{ Elevation = 'no-effect'; Message = '*実行し直してください。' }
    ) {
        $harness = New-Harness -Elevation $Elevation
        $arguments = $harness.Arguments

        { Uninstall-SquirrelNotifier @arguments 6> $null } | Should -Throw $Message

        $harness.State.Installed | Should -BeFalse
        $harness.State.Trusted | Should -BeTrue
    }

    It '雛形のままでは何もしない' {
        $harness = New-Harness
        $arguments = $harness.Arguments
        $arguments.Setting = Get-SquirrelNotifierUninstallSetting

        { Uninstall-SquirrelNotifier @arguments 6> $null } | Should -Throw '*雛形です*'

        $harness.State.Steps | Should -HaveCount 0
    }

    It '昇格には、エンコードした解除のコマンドを渡す' {
        $harness = New-Harness
        $arguments = $harness.Arguments

        Uninstall-SquirrelNotifier @arguments 6> $null

        $elevation = $harness.State.Elevations[0]
        $elevation[2] | Should -Be '-EncodedCommand'
        $decoded = [Text.Encoding]::Unicode.GetString([Convert]::FromBase64String($elevation[3]))
        $decoded | Should -Be (Get-SquirrelNotifierUntrustCommand -Thumbprint $script:Thumbprint)
    }
}

Describe 'Get-SquirrelNotifierUntrustCommand' {
    It '拇印が一致する証明書だけを、マシンの信頼されたユーザーから削除し、引用符を文字列として扱う' {
        $thumbprint = "AB'CD$([char]0x2019)EF"

        $command = Get-SquirrelNotifierUntrustCommand -Thumbprint $thumbprint

        $errors = $null
        $ast = [System.Management.Automation.Language.Parser]::ParseInput($command, [ref]$null, [ref]$errors)
        $errors | Should -HaveCount 0
        $strings = $ast.FindAll({ param($node) $node -is [System.Management.Automation.Language.StringConstantExpressionAst] }, $true)
        $strings.Value | Should -Contain $thumbprint
        $command | Should -Match "'TrustedPeople', 'LocalMachine'"
        $command | Should -Match "Find\('FindByThumbprint'"
    }
}

# 2 つのスクリプトは単独で実行するため、同じ読み取りをそれぞれに持つ
Describe 'install.ps1 と uninstall.ps1 の共通部分' {
    It '登録済みの拇印を同じ方法で調べる' {
        $bodies = foreach ($file in 'Install-SquirrelNotifier.ps1', 'Uninstall-SquirrelNotifier.ps1') {
            $ast = [System.Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot $file), [ref]$null, [ref]$null)
            $function = $ast.Find({
                    param($node)
                    $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                    $node.Name -eq 'Get-SquirrelNotifierTrustedThumbprint'
                }, $true)
            $function.Extent.Text -replace "`r`n", "`n"
        }

        $bodies[0] | Should -Be $bodies[1]
    }
}

Describe 'Get-UninstallScriptContent' {
    BeforeAll {
        $key = [System.Security.Cryptography.RSA]::Create(2048)
        $request = [System.Security.Cryptography.X509Certificates.CertificateRequest]::new(
            'CN=test', $key,
            [System.Security.Cryptography.HashAlgorithmName]::SHA256,
            [System.Security.Cryptography.RSASignaturePadding]::Pkcs1)
        $certificate = $request.CreateSelfSigned([DateTimeOffset]::UtcNow.AddDays(-1), [DateTimeOffset]::UtcNow.AddDays(1))
        $script:CertificatePath = Join-Path $TestDrive 'signing.cer'
        [IO.File]::WriteAllBytes($script:CertificatePath, $certificate.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Cert))
        $script:Expected = $certificate.Thumbprint
        $key.Dispose()
        $script:Content = Get-UninstallScriptContent -Version '1.2.3' -CertificatePath $script:CertificatePath
    }

    It '値を定義元から置き換える' {
        $ast = [System.Management.Automation.Language.Parser]::ParseInput($script:Content, [ref]$null, [ref]$null)
        $function = $ast.Find({
                param($node)
                $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                $node.Name -eq 'Get-SquirrelNotifierUninstallSetting'
            }, $true)
        $setting = & ([scriptblock]::Create($function.Body.EndBlock.Extent.Text))
        [xml]$manifest = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..' 'winui3' 'SquirrelNotifier.Msix' 'AppxManifest.xml') -Raw

        $setting.CertificateThumbprint | Should -Be $script:Expected
        $setting.PackageName | Should -Be $manifest.Package.Identity.Name
        $setting.PackagePublisher | Should -Be $manifest.Package.Identity.Publisher
    }

    It '置き換え先の無い値を残さず、構文として正しく、改行を CRLF にそろえる' {
        $errors = $null
        [System.Management.Automation.Language.Parser]::ParseInput($script:Content, [ref]$null, [ref]$errors) | Out-Null

        $errors | Should -HaveCount 0
        $script:Content | Should -Not -Match "'__[A-Z_]+__'"
        ($script:Content -replace "`r`n") | Should -Not -Match "`n"
    }
}
