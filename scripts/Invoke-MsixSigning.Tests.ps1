BeforeAll {
    # Windows だけにあるコマンドは、試験で差し替える。
    function Get-AuthenticodeSignature { param($LiteralPath) }
    . (Join-Path $PSScriptRoot 'Invoke-MsixSigning.ps1')
    . (Join-Path $PSScriptRoot 'MsixTestFixtures.ps1')
}

AfterAll {
    Remove-Variable -Scope Global -Name MsixSigningTest -ErrorAction SilentlyContinue
}

Describe 'MSIX の署名' {
    BeforeEach {
        $script:Root = Join-Path $TestDrive ('signing ' + [guid]::NewGuid())
        $script:Cer = Join-Path $script:Root 'signing.cer'
        $script:Key = New-TestSigningCertificate -CertificatePath $script:Cer
        $script:Package = Join-Path $script:Root 'app.msix'
        Set-Content -LiteralPath $script:Package -Value 'package'
        $script:SignTool = Join-Path $script:Root 'signtool.ps1'
        Set-Content -LiteralPath $script:SignTool -Value @'
$global:MsixSigningTest.Arguments = $args
$global:LASTEXITCODE = $global:MsixSigningTest.ExitCode
'signtool output'
'@
        $global:MsixSigningTest = @{
            ExitCode = 0; Arguments = $null; Signature = (New-TestSignature $script:Key.Thumbprint)
            Added = [System.Collections.Generic.List[string]]::new()
            Removed = [System.Collections.Generic.List[string]]::new()
        }
        Mock Add-SigningCertificate { $global:MsixSigningTest.Added.Add($Certificate.Thumbprint) }
        Mock Remove-CertificateWithKey { $global:MsixSigningTest.Removed.Add($Thumbprint) }
        Mock Add-TrustedPeopleCertificate { $true }
        Mock Remove-TrustedPeopleCertificate { }
        Mock Get-AuthenticodeSignature { $global:MsixSigningTest.Signature }

        function Invoke-Sign([string]$Pfx = $script:Key.PfxBase64, [string]$Publisher = 'CN=scottlz0310') {
            Invoke-MsixSigning -PackagePath $script:Package -PfxBase64 $Pfx -CertificatePath $script:Cer `
                -Publisher $Publisher -SignToolPath $script:SignTool -TimestampUrl 'http://timestamp.example'
        }
    }

    It '一致する鍵でタイムスタンプ付きの署名をして、鍵を消す' {
        # secret の値は末尾に改行が付いていてもよい
        Invoke-Sign -Pfx "$($script:Key.PfxBase64)`r`n"

        $state = $global:MsixSigningTest
        $state.Arguments | Should -Be @('sign', '/fd', 'SHA256', '/sha1', $script:Key.Thumbprint, '/tr', 'http://timestamp.example', '/td', 'SHA256', $script:Package)
        $state.Added | Should -Be @($script:Key.Thumbprint)
        $state.Removed | Should -Be @($script:Key.Thumbprint)
    }

    It '署名の前に、合わない鍵を拒否する: <Case>' -ForEach @(
        @{ Case = 'other-key'; Message = '*公開証明書と一致しません*' }
        @{ Case = 'public-only'; Message = '*秘密鍵がありません*' }
        @{ Case = 'subject'; Message = '*Publisher と一致しません*' }
        @{ Case = 'expired'; Message = '*有効期間の外*' }
        @{ Case = 'not-yet'; Message = '*有効期間の外*' }
    ) {
        $arguments = @{}
        switch ($Case) {
            'other-key' { $arguments.Pfx = (New-TestSigningCertificate -CertificatePath (Join-Path $script:Root 'other.cer')).PfxBase64 }
            'public-only' { $arguments.Pfx = $script:Key.PublicOnlyBase64 }
            'subject' { $arguments.Publisher = 'CN=someone else' }
            'expired' { $arguments.Pfx = (New-TestSigningCertificate -CertificatePath $script:Cer -NotBeforeDays -30 -NotAfterDays -1).PfxBase64 }
            'not-yet' { $arguments.Pfx = (New-TestSigningCertificate -CertificatePath $script:Cer -NotBeforeDays 1).PfxBase64 }
        }

        { Invoke-Sign @arguments } | Should -Throw $Message
        $global:MsixSigningTest.Arguments | Should -BeNullOrEmpty
        $global:MsixSigningTest.Added.Count | Should -Be 0
    }

    It 'signtool の失敗を伝え、鍵を消す' {
        $global:MsixSigningTest.ExitCode = 1

        { Invoke-Sign } | Should -Throw '*署名に失敗しました（終了コード 1）*signtool output*'
        $global:MsixSigningTest.Removed | Should -Be @($script:Key.Thumbprint)
    }

    It '署名の結果が合わなければ失敗する: <Case>' -ForEach @(
        @{ Case = 'tampered'; Message = '*署名が不正です: HashMismatch*' }
        @{ Case = 'unverified'; Message = '*署名が不正です: UnknownError*' }
        @{ Case = 'unsigned'; Message = '*署名が不正です: NotSigned*' }
        @{ Case = 'signer'; Message = '*署名者が公開証明書と一致しません*' }
        @{ Case = 'no-signer'; Message = '*署名者が公開証明書と一致しません*' }
        @{ Case = 'timestamp'; Message = '*タイムスタンプがありません*' }
    ) {
        $thumbprint = $script:Key.Thumbprint
        $global:MsixSigningTest.Signature = switch ($Case) {
            'tampered' { New-TestSignature $thumbprint 'HashMismatch' }
            'unverified' { New-TestSignature $thumbprint 'UnknownError' }
            'unsigned' { New-TestSignature '' 'NotSigned' $false }
            'signer' { New-TestSignature ('0' * 40) }
            'no-signer' { New-TestSignature '' }
            'timestamp' { New-TestSignature $thumbprint 'Valid' $false }
        }

        { Invoke-Sign } | Should -Throw $Message
    }
}
