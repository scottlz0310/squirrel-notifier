BeforeAll {
    $script:Watcher = Join-Path $PSScriptRoot 'Watch-ExitHang.ps1'

    $script:Marker = '[2026-01-01 00:00:00] [INFO] 終了処理を始めます: テスト'

    # CI は Linux で実行するため、対象のプロセスには pwsh を使う。標準入力を閉じるまで終了しない
    function Start-Target {
        $info = [Diagnostics.ProcessStartInfo]::new((Get-Process -Id $PID).Path)
        foreach ($argument in '-NoProfile', '-Command', '$null = [Console]::In.ReadLine()') { $info.ArgumentList.Add($argument) }
        $info.UseShellExecute = $false
        $info.CreateNoWindow = $true
        $info.RedirectStandardInput = $true
        [Diagnostics.Process]::Start($info)
    }

    # 監視の開始を知らせる行を受け取ってから OnStarted を実行する。監視の準備にかかる時間に依存させないため
    function Invoke-Watcher([hashtable]$Parameters = @{}, [scriptblock]$OnStarted = {}) {
        # 記録を見落とした場合に、監視の既定の 30 分を待たずに失敗させる
        if (-not $Parameters.ContainsKey('WaitMinutes')) { $Parameters.WaitMinutes = 1 }
        & $script:Watcher -ProcessId $script:Target.Id -LogPath $script:Log -OutputDirectory $script:Dumps @Parameters |
            ForEach-Object {
                if ($_ -like '監視を始めました*') { $null = & $OnStarted }
                $_
            }
    }

    function Add-Marker { Add-Content -LiteralPath $script:Log -Value $script:Marker -Encoding utf8 }

    # LoggingService のローテーションと同じく、名前を変えて退避する
    function Move-LogToArchive { Move-Item -LiteralPath $script:Log -Destination ($script:Log -replace '\.log$', '-20260101000000.log') }

    $script:FakeDump = { param($Target, $Path) Set-Content -LiteralPath $Path -Value "MDMP $($Target.Id)" -NoNewline }
}

Describe 'Watch-ExitHang' {
    BeforeEach {
        $script:Log = Join-Path $TestDrive "winui3-$([guid]::NewGuid()).log"
        Set-Content -LiteralPath $script:Log -Value '[2026-01-01 00:00:00] 終了処理を始めます: 監視より前の記録' -Encoding utf8
        $script:Dumps = Join-Path $TestDrive "dumps-$([guid]::NewGuid())"
        $script:Target = Start-Target
    }

    AfterEach {
        if ($script:Target -and -not $script:Target.HasExited) { $script:Target.Kill() }
    }

    It '終了処理の後もプロセスが残っていれば、ダンプを保存する' {
        $output = Invoke-Watcher -Parameters @{ ThresholdSeconds = 1; ExitTimeoutSeconds = 1; WriteDump = $script:FakeDump } -OnStarted { Add-Marker }

        $dump = @(Get-ChildItem -LiteralPath $script:Dumps -Filter '*.dmp')
        $dump.Count | Should -Be 1
        Get-Content -LiteralPath $dump[0].FullName | Should -Be "MDMP $($script:Target.Id)"
        $output | Should -Contain "ダンプを保存しました: $($dump[0].FullName)"
        $output[-1] | Should -Be '1 秒待っても、プロセスは残っています。'
    }

    It 'ログが退避されても、<Order>に書かれた記録を読んでダンプを保存する' -ForEach @(
        @{ Order = '退避の前'; BeforeRotation = $true }
        @{ Order = '退避の後'; BeforeRotation = $false }
    ) {
        $output = Invoke-Watcher -Parameters @{ ThresholdSeconds = 1; ExitTimeoutSeconds = 1; WriteDump = $script:FakeDump } -OnStarted {
            if ($BeforeRotation) { Add-Marker }
            Move-LogToArchive
            Set-Content -LiteralPath $script:Log -Value '[2026-01-01 00:00:00] [INFO] 次の記録' -Encoding utf8
            if (-not $BeforeRotation) { Add-Marker }
        }

        @(Get-ChildItem -LiteralPath $script:Dumps -Filter '*.dmp').Count | Should -Be 1
        $output[-1] | Should -Be '1 秒待っても、プロセスは残っています。'
    }

    It '監視を始めた時点でログがなくても、後から作られたログの記録を読む' {
        Remove-Item -LiteralPath $script:Log

        $output = Invoke-Watcher -Parameters @{ ThresholdSeconds = 1; ExitTimeoutSeconds = 1; WriteDump = $script:FakeDump } -OnStarted { Add-Marker }

        $output[-1] | Should -Be '1 秒待っても、プロセスは残っています。'
    }

    It '既定の書き込みは、実際のミニダンプを保存する' -Skip:(-not $IsWindows) {
        $null = Invoke-Watcher -Parameters @{ ThresholdSeconds = 1; ExitTimeoutSeconds = 1 } -OnStarted { Add-Marker }

        $dump = @(Get-ChildItem -LiteralPath $script:Dumps -Filter '*.dmp')
        $dump.Count | Should -Be 1
        $stream = [IO.File]::OpenRead($dump[0].FullName)
        try {
            $signature = [byte[]]::new(4)
            $stream.ReadExactly($signature)
        }
        finally {
            $stream.Dispose()
        }
        [Text.Encoding]::ASCII.GetString($signature) | Should -Be 'MDMP'
    }

    It 'ダンプの書き込みに失敗した場合は、書きかけを残さずに失敗する' {
        $failing = { param($Target, $Path) Set-Content -LiteralPath $Path -Value 'partial'; throw '書き込みに失敗' }

        { Invoke-Watcher -Parameters @{ ThresholdSeconds = 1; WriteDump = $failing } -OnStarted { Add-Marker } } |
            Should -Throw '*書き込みに失敗*'

        @(Get-ChildItem -LiteralPath $script:Dumps).Count | Should -Be 0
    }

    It 'しきい値の時間内に終了すれば、ダンプを保存しない' {
        $output = Invoke-Watcher -Parameters @{ ThresholdSeconds = 30; WriteDump = $script:FakeDump } -OnStarted {
            Add-Marker
            $script:Target.StandardInput.Close()
        }

        $output[-1] | Should -Be '30 秒以内に終了しました。ダンプはありません。'
        Test-Path -LiteralPath $script:Dumps | Should -BeFalse
    }

    It '監視より前の記録は数えず、記録がないまま終了したことを知らせる' {
        $output = Invoke-Watcher -OnStarted { $script:Target.StandardInput.Close() }

        $output[-1] | Should -Be '終了処理の記録がないまま、プロセスが終了しました。ダンプはありません。'
    }

    It '待つ時間を過ぎても終了処理が始まらなければ失敗する' {
        { Invoke-Watcher -Parameters @{ WaitMinutes = 0 } } |
            Should -Throw '*終了処理が始まりませんでした*'
    }

    It '対象を 1 つに決められなければ失敗する' {
        Mock Get-Process { @() }

        { & $script:Watcher -LogPath $script:Log -OutputDirectory $script:Dumps } | Should -Throw '*0 件あります*'
    }
}
