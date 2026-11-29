BeforeAll {
    . (Join-Path $PSScriptRoot 'Assert-ReleasePackageFiles.ps1')
    function New-TestPackage([string]$Directory) {
        New-Item -ItemType Directory -Path $Directory -Force | Out-Null
        Set-Content (Join-Path $Directory 'SquirrelNotifier-Setup-1.2.3-x64.msi') 'MSI fixture'
        $name = 'SquirrelNotifier-Setup-1.2.3-x64.msi'
        "$((Get-FileHash -LiteralPath (Join-Path $Directory $name)).Hash)  $name" |
            Set-Content (Join-Path $Directory 'checksums-x64.txt')
    }
}

Describe '添付する配布物の整合性' {
    BeforeEach {
        $script:Directory = Join-Path $TestDrive ('package with spaces ' + [guid]::NewGuid())
        New-TestPackage $script:Directory
    }
    It 'MSI の checksum を確認する' {
        { Assert-ReleasePackageFiles -Directory $script:Directory -Version '1.2.3' } | Should -Not -Throw
    }
    It '配布物の改ざんを拒否する' {
        Add-Content (Join-Path $script:Directory 'SquirrelNotifier-Setup-1.2.3-x64.msi') 'changed'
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
            missing { Set-Content $path '' -NoNewline }
        }
        { Assert-ReleasePackageFiles -Directory $script:Directory -Version '1.2.3' } | Should -Throw '*checksum*'
    }
}
