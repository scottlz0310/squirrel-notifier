BeforeAll {
    function Get-AuthenticodeSignature { param($LiteralPath) }
    . (Join-Path $PSScriptRoot 'Assert-ReleaseMsix.ps1')
    . (Join-Path $PSScriptRoot 'MsixTestFixtures.ps1')
    # バージョン情報を持つ実ファイル。Windows 以外でも読めるマネージドアセンブリを使う。
    $script:VersionedFile = [System.Management.Automation.PSObject].Assembly.Location
    $script:ProductVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo($script:VersionedFile).ProductVersion

    function New-TestMsix([string]$Path, [string]$Manifest, [string[]]$Skip = @()) {
        $archive = [IO.Compression.ZipFile]::Open($Path, [IO.Compression.ZipArchiveMode]::Create)
        try {
            if ('AppxManifest.xml' -notin $Skip) {
                $writer = [IO.StreamWriter]::new($archive.CreateEntry('AppxManifest.xml').Open())
                $writer.Write($Manifest)
                $writer.Dispose()
            }
            if ('SquirrelNotifier.WinUI3.exe' -notin $Skip) {
                $stream = $archive.CreateEntry('SquirrelNotifier.WinUI3.exe').Open()
                $bytes = [IO.File]::ReadAllBytes($script:VersionedFile)
                $stream.Write($bytes, 0, $bytes.Length)
                $stream.Dispose()
            }
        }
        finally { $archive.Dispose() }
    }
    function Get-TestManifest([string]$Name = 'scottlz0310.SquirrelNotifier', [string]$Publisher = 'CN=scottlz0310', [string]$Version = '1.2.3.0', [string]$Architecture = 'x64') {
        "<Package><Identity Name=`"$Name`" Publisher=`"$Publisher`" Version=`"$Version`" ProcessorArchitecture=`"$Architecture`" /></Package>"
    }
}

AfterAll {
    Remove-Variable -Scope Global -Name ReleaseMsixTestThumbprint -ErrorAction SilentlyContinue
}

Describe '配布する MSIX の検証' {
    BeforeEach {
        $script:Directory = Join-Path $TestDrive ('release msix ' + [guid]::NewGuid())
        $script:Committed = Join-Path $script:Directory 'committed' 'signing.cer'
        $script:Key = New-TestSigningCertificate -CertificatePath $script:Committed
        $script:Msix = Join-Path $script:Directory 'SquirrelNotifier-1.2.3-x64.msix'
        New-TestMsix $script:Msix (Get-TestManifest)
        Copy-Item -LiteralPath $script:Committed -Destination (Join-Path $script:Directory 'SquirrelNotifier-signing.cer')
        $script:AppInstaller = Join-Path $script:Directory 'SquirrelNotifier.appinstaller'
        [IO.File]::WriteAllText($script:AppInstaller, (Get-AppInstallerContent -Version '1.2.3' -ReleaseBaseUri 'https://github.com/owner/repo/releases'))
        $script:InstallScript = Join-Path $script:Directory 'install.ps1'
        $content = Get-InstallScriptContent -Version '1.2.3' -ReleaseBaseUri 'https://github.com/owner/repo/releases' -CertificatePath $script:Committed
        [IO.File]::WriteAllBytes($script:InstallScript, (Get-ReleaseScriptBytes -Content $content))
        $script:UninstallScript = Join-Path $script:Directory 'uninstall.ps1'
        $content = Get-UninstallScriptContent -Version '1.2.3' -CertificatePath $script:Committed
        [IO.File]::WriteAllBytes($script:UninstallScript, (Get-ReleaseScriptBytes -Content $content))
        $global:ReleaseMsixTestThumbprint = $script:Key.Thumbprint
        Mock Add-TrustedPeopleCertificate { $true }
        Mock Remove-TrustedPeopleCertificate { }
        Mock Get-AuthenticodeSignature { New-TestSignature $global:ReleaseMsixTestThumbprint }

        function Invoke-Assert([string]$ProductVersion = $script:ProductVersion) {
            Assert-ReleaseMsix -Directory $script:Directory -Version '1.2.3' -ProductVersion $ProductVersion `
                -ReleaseBaseUri 'https://github.com/owner/repo/releases' -ExtractDirectory (Join-Path $script:Directory 'extracted') `
                -CertificatePath $script:Committed
        }
    }

    It '版と定義に一致する配布物を受け付ける' {
        { Invoke-Assert } | Should -Not -Throw
    }

    It '一致しない配布物を拒否する: <Case>' -ForEach @(
        @{ Case = 'certificate'; Message = '*コミットされた公開証明書と一致しません*' }
        @{ Case = 'signer'; Message = '*署名者が公開証明書と一致しません*' }
        @{ Case = 'name'; Message = '*Identity の Name*' }
        @{ Case = 'publisher'; Message = '*Identity の Publisher*' }
        @{ Case = 'architecture'; Message = '*Identity の ProcessorArchitecture*' }
        @{ Case = 'version'; Message = '*MSIX の版が一致しません*' }
        @{ Case = 'product-version'; Message = '*ProductVersion が一致しません*' }
        @{ Case = 'no-manifest'; Message = '*一意に存在しません: AppxManifest.xml*' }
        @{ Case = 'no-executable'; Message = '*一意に存在しません: SquirrelNotifier.WinUI3.exe*' }
        @{ Case = 'appinstaller'; Message = '*.appinstaller の内容が*' }
        @{ Case = 'install-script'; Message = 'install.ps1 の内容が*' }
        @{ Case = 'uninstall-script'; Message = 'uninstall.ps1 の内容が*' }
    ) {
        $arguments = @{}
        $rebuild = {
            param($manifest, $skip = @())
            Remove-Item -LiteralPath $script:Msix
            New-TestMsix $script:Msix $manifest $skip
        }
        switch ($Case) {
            'certificate' { Add-Content -LiteralPath (Join-Path $script:Directory 'SquirrelNotifier-signing.cer') -Value 'changed' }
            'signer' { $global:ReleaseMsixTestThumbprint = '0' * 40 }
            'name' { & $rebuild (Get-TestManifest -Name 'other') }
            'publisher' { & $rebuild (Get-TestManifest -Publisher 'CN=other') }
            'architecture' { & $rebuild (Get-TestManifest -Architecture 'arm64') }
            'version' { & $rebuild (Get-TestManifest -Version '1.2.4.0') }
            'product-version' { $arguments.ProductVersion = '0.0.0+other' }
            'no-manifest' { & $rebuild (Get-TestManifest) @('AppxManifest.xml') }
            'no-executable' { & $rebuild (Get-TestManifest) @('SquirrelNotifier.WinUI3.exe') }
            'install-script' { Add-Content -LiteralPath $script:InstallScript -Value '# changed' }
            'uninstall-script' { Add-Content -LiteralPath $script:UninstallScript -Value '# changed' }
            'appinstaller' { [IO.File]::WriteAllText($script:AppInstaller, (Get-AppInstallerContent -Version '1.2.3' -ReleaseBaseUri 'https://example.invalid/releases')) }
        }

        { Invoke-Assert @arguments } | Should -Throw $Message
    }
}
