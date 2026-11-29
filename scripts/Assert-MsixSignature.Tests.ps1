BeforeAll {
    # Windows だけにあるコマンドは、試験で差し替える。
    function Get-AuthenticodeSignature { param($LiteralPath) }
    . (Join-Path $PSScriptRoot 'Assert-MsixSignature.ps1')
    . (Join-Path $PSScriptRoot 'MsixTestFixtures.ps1')
}

AfterAll {
    Remove-Variable -Scope Global -Name MsixSignatureTest -ErrorAction SilentlyContinue
}

Describe 'MSIX の署名の検証' {
    BeforeEach {
        $script:Cer = Join-Path $TestDrive ([guid]::NewGuid()) 'signing.cer'
        $script:Key = New-TestSigningCertificate -CertificatePath $script:Cer
        $global:MsixSignatureTest = @{
            Thumbprint = $script:Key.Thumbprint; Status = 'Valid'; AlreadyTrusted = $false; Trusted = $false
            Removed = [System.Collections.Generic.List[string]]::new()
        }
        Mock Add-TrustedPeopleCertificate {
            $global:MsixSignatureTest.Trusted = $true
            -not $global:MsixSignatureTest.AlreadyTrusted
        }
        Mock Remove-TrustedPeopleCertificate {
            $global:MsixSignatureTest.Trusted = $false
            $global:MsixSignatureTest.Removed.Add($Certificate.Thumbprint)
        }
        # 自己署名の署名は、証明書を信頼している間だけ Valid になる。
        Mock Get-AuthenticodeSignature {
            $state = $global:MsixSignatureTest
            New-TestSignature $state.Thumbprint $(if ($state.Trusted) { $state.Status } else { 'UnknownError' })
        }
    }

    It '公開証明書を検証の間だけ信頼して、正しい署名を受け付ける' {
        { Assert-MsixSignature -PackagePath 'app.msix' -CertificatePath $script:Cer } | Should -Not -Throw

        $global:MsixSignatureTest.Removed | Should -Be @($script:Key.Thumbprint)
        Should -Invoke Add-TrustedPeopleCertificate -Times 1 -Exactly -ParameterFilter {
            $Certificate.Thumbprint -ceq $script:Key.Thumbprint -and -not $Certificate.HasPrivateKey
        }
    }

    It '登録済みの信頼は解除しない' {
        $global:MsixSignatureTest.AlreadyTrusted = $true

        Assert-MsixSignature -PackagePath 'app.msix' -CertificatePath $script:Cer

        Should -Invoke Remove-TrustedPeopleCertificate -Times 0 -Exactly
    }

    It '信頼しても Valid でない署名は、署名者とタイムスタンプがあっても拒否する: <Status>' -ForEach @(
        @{ Status = 'UnknownError' }
        @{ Status = 'NotTrusted' }
        @{ Status = 'HashMismatch' }
    ) {
        $global:MsixSignatureTest.Status = $Status

        { Assert-MsixSignature -PackagePath 'app.msix' -CertificatePath $script:Cer } |
            Should -Throw "*署名が不正です: $Status*$Status message*"
        $global:MsixSignatureTest.Removed | Should -Be @($script:Key.Thumbprint)
    }

    It '署名の読み取りに失敗しても信頼を解除する' {
        Mock Get-AuthenticodeSignature { throw '読み取れません' }

        { Assert-MsixSignature -PackagePath 'app.msix' -CertificatePath $script:Cer } | Should -Throw '*読み取れません*'
        $global:MsixSignatureTest.Removed | Should -Be @($script:Key.Thumbprint)
    }

    It '信頼を登録できなければ失敗する' {
        Mock Add-TrustedPeopleCertificate { throw 'アクセスが拒否されました' }

        { Assert-MsixSignature -PackagePath 'app.msix' -CertificatePath $script:Cer } | Should -Throw '*アクセスが拒否されました*'
        Should -Invoke Get-AuthenticodeSignature -Times 0 -Exactly
    }
}
