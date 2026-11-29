BeforeAll {
    . (Join-Path $PSScriptRoot 'Get-MsiPayloadProductVersion.ps1')
    # バージョン情報を持つ実ファイル。Windows 以外でも読めるマネージドアセンブリを使う。
    $script:VersionedFile = [System.Management.Automation.PSObject].Assembly.Location

    function New-FakeProcess([int]$ExitCode, [bool]$Finished) {
        $process = [pscustomobject]@{ ExitCode = $ExitCode; Finished = $Finished }
        $process | Add-Member -MemberType ScriptMethod -Name WaitForExit -Value { param($milliseconds) $this.Finished }
        return $process
    }
}

AfterAll {
    Remove-Variable -Scope Global -Name MsiPayloadTestExitCode, MsiPayloadTestFinished, MsiPayloadTestCopies, MsiPayloadTestArguments -ErrorAction SilentlyContinue
}

Describe 'MSI の中の版の読み取り' {
    BeforeEach {
        $script:Root = Join-Path $TestDrive ('msi payload ' + [guid]::NewGuid())
        New-Item -ItemType Directory -Path $script:Root | Out-Null
        $script:Msi = Join-Path $script:Root 'setup.msi'
        Set-Content -LiteralPath $script:Msi -Value 'MSI fixture'
        $script:Target = Join-Path $script:Root 'extracted'
        $global:MsiPayloadTestExitCode = 0
        $global:MsiPayloadTestFinished = $true
        $global:MsiPayloadTestCopies = @('LocalAppData/Programs/SquirrelNotifier')
        Mock Start-Process {
            $global:MsiPayloadTestArguments = $ArgumentList
            $target = ($ArgumentList | Where-Object { $_ -like 'TARGETDIR=*' }) -replace '^TARGETDIR="(.*)"$', '$1'
            foreach ($relative in $global:MsiPayloadTestCopies) {
                $directory = Join-Path $target $relative
                New-Item -ItemType Directory -Path $directory -Force | Out-Null
                Copy-Item -LiteralPath $script:VersionedFile -Destination (Join-Path $directory 'SquirrelNotifier.WinUI3.exe')
            }
            New-FakeProcess $global:MsiPayloadTestExitCode $global:MsiPayloadTestFinished
        }
    }

    It '管理インストールで展開した実行ファイルの ProductVersion を返す' {
        $version = Get-MsiPayloadProductVersion -MsiPath $script:Msi -ExtractDirectory $script:Target

        $version | Should -Be ([Diagnostics.FileVersionInfo]::GetVersionInfo($script:VersionedFile).ProductVersion)
        $global:MsiPayloadTestArguments[0] | Should -Be '/a'
        $global:MsiPayloadTestArguments | Should -Contain '/qn'
        Should -Invoke Start-Process -Times 1 -Exactly -ParameterFilter { $FilePath -eq 'msiexec.exe' }
    }

    It '展開先が空でなければ msiexec を実行しない' {
        New-Item -ItemType Directory -Path $script:Target | Out-Null
        Set-Content -LiteralPath (Join-Path $script:Target 'old.txt') -Value 'old'

        { Get-MsiPayloadProductVersion -MsiPath $script:Msi -ExtractDirectory $script:Target } | Should -Throw '*空ではありません*'
        Should -Invoke Start-Process -Times 0 -Exactly
    }

    It '展開の失敗と時間切れを伝える: <Case>' -ForEach @(
        @{ Case = 'exit'; ExitCode = 1603; Finished = $true; Message = '*終了コード 1603*' }
        @{ Case = 'timeout'; ExitCode = 0; Finished = $false; Message = '*秒以内に終了しませんでした*' }
    ) {
        $global:MsiPayloadTestExitCode = $ExitCode
        $global:MsiPayloadTestFinished = $Finished

        { Get-MsiPayloadProductVersion -MsiPath $script:Msi -ExtractDirectory $script:Target } | Should -Throw $Message
    }

    It '実行ファイルが一意でなければ失敗する: <Count> 件' -ForEach @(
        @{ Count = 0; Copies = @() }
        @{ Count = 2; Copies = @('first', 'second') }
    ) {
        $global:MsiPayloadTestCopies = $Copies

        { Get-MsiPayloadProductVersion -MsiPath $script:Msi -ExtractDirectory $script:Target } | Should -Throw "*一意に存在しません: $Count 件*"
    }
}
