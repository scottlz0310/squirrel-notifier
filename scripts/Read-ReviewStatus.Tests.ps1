# Pester v5 tests for Read-ReviewStatus.ps1
# E2E が公開状態（review-status.json）を、アプリの置き換えと重なっても読めることを固定する（#585）。

BeforeAll {
    . (Join-Path $PSScriptRoot 'Read-ReviewStatus.ps1')

    function Get-Deadline([int]$Seconds = 10) { [DateTimeOffset]::UtcNow.AddSeconds($Seconds) }
}

Describe 'Read-ReviewStatus' {
    BeforeEach {
        $script:Path = Join-Path $TestDrive ('review-status-' + [guid]::NewGuid() + '.json')
        Set-Content -LiteralPath $script:Path -Value '{"schemaVersion":1,"updatedAt":"2026-12-01T00:00:00Z"}'
    }

    It '公開状態を読んで返す' {
        (Read-ReviewStatus -Path $script:Path -Deadline (Get-Deadline)).schemaVersion | Should -Be 1
    }

    It '別の処理がファイルを占有している間は読み直し、解放後の内容を返す' {
        $ready = [Threading.ManualResetEventSlim]::new($false)
        $holder = Start-ThreadJob -ScriptBlock {
            $stream = [IO.File]::Open($using:Path, 'Open', 'Read', 'None')
            try { ($using:ready).Set(); Start-Sleep -Milliseconds 700 } finally { $stream.Dispose() }
        }
        try {
            $ready.Wait([TimeSpan]::FromSeconds(10)) | Should -BeTrue

            (Read-ReviewStatus -Path $script:Path -Deadline (Get-Deadline) -RetryIntervalMilliseconds 50).schemaVersion |
                Should -Be 1
        }
        finally {
            $holder | Wait-Job | Remove-Job
            $ready.Dispose()
        }
    }

    It '期限まで占有が続く場合は、理由を示して失敗する' {
        $stream = [IO.File]::Open($script:Path, 'Open', 'Read', 'None')
        try {
            { Read-ReviewStatus -Path $script:Path -Deadline ([DateTimeOffset]::UtcNow.AddMilliseconds(300)) -RetryIntervalMilliseconds 50 } |
                Should -Throw '公開状態を期限内に読めませんでした*'
        }
        finally { $stream.Dispose() }
    }

    It 'ファイルが無いままの場合は、期限で失敗する' {
        { Read-ReviewStatus -Path (Join-Path $TestDrive 'absent.json') -Deadline ([DateTimeOffset]::UtcNow.AddMilliseconds(200)) -RetryIntervalMilliseconds 50 } |
            Should -Throw '公開状態を期限内に読めませんでした*'
    }

    It '読み取りの競合ではない失敗は、読み直さない: <Case>' -ForEach @(
        @{ Case = '権限の不足'; Failure = [UnauthorizedAccessException]::new('denied') }
        @{ Case = '想定外の例外'; Failure = [InvalidOperationException]::new('unexpected') }
    ) {
        $script:Attempts = 0
        $reader = { $script:Attempts++; throw $Failure }

        { Read-ReviewStatus -Path $script:Path -Deadline (Get-Deadline) -ReadText $reader } | Should -Throw
        $script:Attempts | Should -Be 1
    }

    It '内容が不正な場合は、読み直さずに失敗する' {
        $script:Attempts = 0
        $reader = { $script:Attempts++; '{"schemaVersion":' }

        { Read-ReviewStatus -Path $script:Path -Deadline (Get-Deadline) -ReadText $reader } | Should -Throw
        $script:Attempts | Should -Be 1
    }

    It '読み取りはアプリの置き換えを妨げない共有指定で開く' {
        $stream = [IO.File]::Open($script:Path, 'Open', 'Read', 'ReadWrite, Delete')
        try {
            (Read-ReviewStatus -Path $script:Path -Deadline (Get-Deadline 1)).schemaVersion | Should -Be 1
        }
        finally { $stream.Dispose() }
    }
}

Describe 'E2E の公開状態の読み取り' {
    It '<Script> は Read-ReviewStatus で読む' -ForEach @(
        @{ Script = 'Invoke-MsiUpgradeE2E.ps1' }
        @{ Script = 'Invoke-MsixE2E.ps1' }
    ) {
        $text = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..' 'tests' 'e2e' 'scripts' $Script) -Raw

        $text | Should -Match 'Read-ReviewStatus -Path \$statusFile'
        $text | Should -Not -Match 'Get-Content -LiteralPath \$statusFile'
    }
}
