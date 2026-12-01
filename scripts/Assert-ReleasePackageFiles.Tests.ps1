BeforeAll {
    . (Join-Path $PSScriptRoot 'Assert-ReleasePackageFiles.ps1')
    function New-TestPackage([string]$Directory) {
        New-Item -ItemType Directory -Path $Directory -Force | Out-Null
        $lines = foreach ($name in @('SquirrelNotifier-Setup-1.2.3-x64.msi', 'SquirrelNotifier-1.2.3-x64.msix', 'SquirrelNotifier.appinstaller', 'SquirrelNotifier-signing.cer', 'install.ps1', 'uninstall.ps1')) {
            Set-Content (Join-Path $Directory $name) "$name fixture"
            "$((Get-FileHash -LiteralPath (Join-Path $Directory $name)).Hash)  $name"
        }
        $lines | Set-Content (Join-Path $Directory 'checksums-x64.txt')
    }
}

Describe '添付する配布物の整合性' {
    BeforeEach {
        $script:Directory = Join-Path $TestDrive ('package with spaces ' + [guid]::NewGuid())
        New-TestPackage $script:Directory
    }
    It '配布物の checksum を確認する' {
        { Assert-ReleasePackageFiles -Directory $script:Directory -Version '1.2.3' } | Should -Not -Throw
    }
    It '配布物の改ざんを拒否する: <Name>' -ForEach @(
        @{ Name = 'SquirrelNotifier-Setup-1.2.3-x64.msi' }
        @{ Name = 'SquirrelNotifier-1.2.3-x64.msix' }
        @{ Name = 'SquirrelNotifier.appinstaller' }
        @{ Name = 'SquirrelNotifier-signing.cer' }
        @{ Name = 'install.ps1' }
        @{ Name = 'uninstall.ps1' }
    ) {
        Add-Content (Join-Path $script:Directory $Name) 'changed'
        { Assert-ReleasePackageFiles -Directory $script:Directory -Version '1.2.3' } | Should -Throw '*checksum が一致しません*'
    }
    It 'checksum の形式と対象と重複と欠落を拒否する: <Case>' -ForEach @(
        @{ Case = 'format' }
        @{ Case = 'unknown' }
        @{ Case = 'duplicate' }
        @{ Case = 'missing' }
    ) {
        $path = Join-Path $script:Directory 'checksums-x64.txt'
        $lines = @(Get-Content $path)
        switch ($Case) {
            format { Set-Content $path 'invalid checksum' }
            unknown { Add-Content $path ((('a' * 64) + '  ../other.msi')) }
            duplicate { Add-Content $path $lines[0] }
            missing { Set-Content $path $lines[0] }
        }
        { Assert-ReleasePackageFiles -Directory $script:Directory -Version '1.2.3' } | Should -Throw '*checksum*'
    }
}
