BeforeAll {
    function Get-AuthenticodeSignature { param($LiteralPath) }
    $script:ScriptPath = Join-Path $PSScriptRoot 'Complete-ReleasePackage.ps1'
    . (Join-Path $PSScriptRoot 'Add-SigningCertificate.ps1')
    . (Join-Path $PSScriptRoot 'Add-TrustedPeopleCertificate.ps1')
    . (Join-Path $PSScriptRoot 'Remove-CertificateWithKey.ps1')
    . (Join-Path $PSScriptRoot 'Assert-ReleasePackageFiles.ps1')
    . (Join-Path $PSScriptRoot 'MsixTestFixtures.ps1')
    $script:SavedPfx = $env:MSIX_SIGNING_PFX
}

AfterAll {
    $env:MSIX_SIGNING_PFX = $script:SavedPfx
    Remove-Variable -Scope Global -Name CompletePackageTest -ErrorAction SilentlyContinue
}

Describe '配布物の署名と仕上げ' {
    BeforeEach {
        $script:Directory = Join-Path $TestDrive ('release output ' + [guid]::NewGuid())
        New-Item -ItemType Directory -Path $script:Directory | Out-Null
        Set-Content -LiteralPath (Join-Path $script:Directory 'SquirrelNotifier-Setup-1.2.3-x64.msi') -Value 'msi'
        $script:Msix = Join-Path $script:Directory 'SquirrelNotifier-1.2.3-x64.msix'
        Set-Content -LiteralPath $script:Msix -Value 'msix'
        $script:Cer = Join-Path $script:Directory 'committed' 'signing.cer'
        $script:Key = New-TestSigningCertificate -CertificatePath $script:Cer
        $env:MSIX_SIGNING_PFX = $script:Key.PfxBase64
        $script:SignTool = Join-Path $script:Directory 'committed' 'signtool.ps1'
        Set-Content -LiteralPath $script:SignTool -Value 'Add-Content -LiteralPath $args[-1] -Value signed; $global:LASTEXITCODE = 0'
        $global:CompletePackageTest = @{ Thumbprint = $script:Key.Thumbprint }
        Mock Add-SigningCertificate { }
        Mock Remove-CertificateWithKey { }
        Mock Add-TrustedPeopleCertificate { $true }
        Mock Remove-TrustedPeopleCertificate { }
        Mock Get-AuthenticodeSignature { New-TestSignature $global:CompletePackageTest.Thumbprint }
        $script:Arguments = @{
            Directory = $script:Directory; Version = '1.2.3'; Repository = 'owner/repo'
            CertificatePath = $script:Cer; SignToolPath = $script:SignTool
        }
    }

    It '署名してから .appinstaller、公開証明書、install.ps1、uninstall.ps1、checksum をそろえる' {
        $arguments = $script:Arguments

        & $script:ScriptPath @arguments 6> $null

        Get-Content -LiteralPath $script:Msix | Should -Contain 'signed'
        [xml]$appInstaller = Get-Content -LiteralPath (Join-Path $script:Directory 'SquirrelNotifier.appinstaller') -Raw
        $appInstaller.DocumentElement.Uri | Should -Be 'https://github.com/owner/repo/releases/latest/download/SquirrelNotifier.appinstaller'
        (Get-FileHash -LiteralPath (Join-Path $script:Directory 'SquirrelNotifier-signing.cer')).Hash |
            Should -Be (Get-FileHash -LiteralPath $script:Cer).Hash
        $installScript = Get-Content -LiteralPath (Join-Path $script:Directory 'install.ps1') -Raw
        $installScript | Should -BeLike "*CertificateThumbprint = '$($script:Key.Thumbprint)'*"
        $installScript | Should -BeLike '*https://github.com/owner/repo/releases/latest/download*'
        Get-Content -LiteralPath (Join-Path $script:Directory 'uninstall.ps1') -Raw |
            Should -BeLike "*CertificateThumbprint = '$($script:Key.Thumbprint)'*"
        # checksum は署名後の内容で、添付するファイルをすべて含む
        { Assert-ReleasePackageFiles -Directory $script:Directory -Version '1.2.3' } | Should -Not -Throw
    }

    It '公開先の基底 URL を差し替えられる' {
        $arguments = $script:Arguments

        & $script:ScriptPath @arguments -ReleaseBaseUri 'http://localhost:8099' 6> $null

        Get-Content -LiteralPath (Join-Path $script:Directory 'SquirrelNotifier.appinstaller') -Raw |
            Should -BeLike '*http://localhost:8099/download/v1.2.3/*'
    }

    It '前提がそろわなければ署名しない: <Case>' -ForEach @(
        @{ Case = 'no-key'; Message = '*署名の鍵がありません*' }
        @{ Case = 'no-certificate'; Message = '*公開証明書がありません*' }
        @{ Case = 'no-msi'; Message = '*配布物がありません*.msi*' }
        @{ Case = 'no-msix'; Message = '*配布物がありません*.msix*' }
        @{ Case = 'other-key'; Message = '*公開証明書と一致しません*' }
    ) {
        switch ($Case) {
            'no-key' { $env:MSIX_SIGNING_PFX = '' }
            'no-certificate' { Remove-Item -LiteralPath $script:Cer }
            'no-msi' { Remove-Item -LiteralPath (Join-Path $script:Directory 'SquirrelNotifier-Setup-1.2.3-x64.msi') }
            'no-msix' { Remove-Item -LiteralPath $script:Msix }
            'other-key' { $env:MSIX_SIGNING_PFX = (New-TestSigningCertificate -CertificatePath (Join-Path $script:Directory 'committed' 'other.cer')).PfxBase64 }
        }
        $arguments = $script:Arguments

        { & $script:ScriptPath @arguments } | Should -Throw $Message
        Test-Path -LiteralPath (Join-Path $script:Directory 'checksums-x64.txt') | Should -BeFalse
        Should -Invoke Add-SigningCertificate -Times 0 -Exactly
    }
}
