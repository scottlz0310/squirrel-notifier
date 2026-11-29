BeforeAll {
    # Windows だけにあるコマンドと、管理者の判定は、試験で差し替える。
    function Get-AppxPackage { param($Name) }
    function Add-AppxPackage { param($AppInstallerFile) }
    function Remove-AppxPackage { param($Package) }
    function Test-Administrator { }
    $script:ScriptPath = Join-Path $PSScriptRoot '..' 'tests' 'e2e' 'scripts' 'Invoke-MsixE2E.ps1'
    $script:SavedLocalAppData = $env:LOCALAPPDATA
}

AfterAll {
    $env:LOCALAPPDATA = $script:SavedLocalAppData
    Remove-Variable -Scope Global -Name MsixE2ETest -ErrorAction SilentlyContinue
}

Describe 'MSIX の E2E の後始末' {
    BeforeEach {
        $root = Join-Path $TestDrive ('msix e2e ' + [guid]::NewGuid())
        $env:LOCALAPPDATA = Join-Path $root 'LocalAppData'
        $script:Data = Join-Path $env:LOCALAPPDATA 'SquirrelNotifier'
        $publish = Join-Path $root 'publish'
        New-Item -ItemType Directory -Path (Join-Path $env:LOCALAPPDATA 'Packages'), $publish | Out-Null
        # 実行ファイルの形式ではないため、MSIX の生成で失敗する（導入より前の失敗）。
        Set-Content -LiteralPath (Join-Path $publish 'SquirrelNotifier.WinUI3.exe') -Value 'not a PE file'
        $msi = Join-Path $root 'installer.msi'
        Set-Content -LiteralPath $msi -Value 'msi'
        $script:Artifacts = Join-Path $root 'artifacts'
        $script:Arguments = @{ PublishDirectory = $publish; MsiPath = $msi; RunRoot = (Join-Path $root 'run'); ArtifactsDirectory = $script:Artifacts }
        $global:MsixE2ETest = @{ Data = $script:Data; OtherInstalled = $false }
        Mock Test-Administrator { $true }
        Mock Get-AppxPackage { if ($global:MsixE2ETest.OtherInstalled) { [pscustomobject]@{ PackageFullName = 'other' } } }
        Mock Add-AppxPackage { }
        Mock Remove-AppxPackage { }
        Mock Get-Process { }
        Mock Stop-Process { }
    }

    It '開始の確認の後にほかで作られたデータとパッケージを残す' {
        # 開始の確認と生成の間に、利用者がアプリを導入して起動した状況。
        Mock Copy-Item {
            New-Item -ItemType Directory -Path $global:MsixE2ETest.Data | Out-Null
            Set-Content -LiteralPath (Join-Path $global:MsixE2ETest.Data 'settings.json') -Value 'user settings'
            $global:MsixE2ETest.OtherInstalled = $true
        }
        $arguments = $script:Arguments

        & $script:ScriptPath @arguments 6> $null

        $LASTEXITCODE | Should -Be 1
        $result = Get-Content -LiteralPath (Join-Path $script:Artifacts 'msix.json') -Raw | ConvertFrom-Json
        $result.success | Should -BeFalse
        $result.failure | Should -BeLike '*PE 形式の実行ファイルではありません*'
        $result.cleanupErrors | Should -BeNullOrEmpty
        Get-Content -LiteralPath (Join-Path $script:Data 'settings.json') | Should -Be 'user settings'
        Should -Invoke Remove-AppxPackage -Times 0 -Exactly
        Should -Invoke Stop-Process -Times 0 -Exactly
    }

    It '既存の環境では開始せず、何も変えない: <Case>' -ForEach @(
        @{ Case = 'data'; Message = '*開始できません*' }
        @{ Case = 'package'; Message = '*開始できません*' }
        @{ Case = 'not-admin'; Message = '*管理者権限が必要です*' }
    ) {
        switch ($Case) {
            'data' { New-Item -ItemType Directory -Path $script:Data | Out-Null; Set-Content -LiteralPath (Join-Path $script:Data 'settings.json') -Value 'user settings' }
            'package' { $global:MsixE2ETest.OtherInstalled = $true }
            'not-admin' { Mock Test-Administrator { $false } }
        }
        $arguments = $script:Arguments

        & $script:ScriptPath @arguments 6> $null

        $LASTEXITCODE | Should -Be 1
        (Get-Content -LiteralPath (Join-Path $script:Artifacts 'msix.json') -Raw | ConvertFrom-Json).failure | Should -BeLike $Message
        if ($Case -eq 'data') { Get-Content -LiteralPath (Join-Path $script:Data 'settings.json') | Should -Be 'user settings' }
        Should -Invoke Add-AppxPackage -Times 0 -Exactly
        Should -Invoke Remove-AppxPackage -Times 0 -Exactly
        Should -Invoke Stop-Process -Times 0 -Exactly
    }
}
