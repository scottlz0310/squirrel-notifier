BeforeAll {
    $script:Watcher = Join-Path $PSScriptRoot 'Watch-ExitHang.ps1'

    # 監視を始めた後に、終了処理の開始をログへ書く
    function Start-MarkerWriter([string]$LogPath) {
        Start-ThreadJob -ScriptBlock {
            param($path)
            Start-Sleep -Seconds 2
            Add-Content -LiteralPath $path -Value '[2026-01-01 00:00:00] [INFO] 終了処理を始めます: テスト' -Encoding utf8
        } -ArgumentList $LogPath
    }

    # CI は Linux で実行するため、対象のプロセスには pwsh を使う
    function Start-Target([int]$Seconds) {
        $info = [Diagnostics.ProcessStartInfo]::new((Get-Process -Id $PID).Path)
        foreach ($argument in '-NoProfile', '-Command', "Start-Sleep -Seconds $Seconds") { $info.ArgumentList.Add($argument) }
        $info.UseShellExecute = $false
        $info.CreateNoWindow = $true
        [Diagnostics.Process]::Start($info)
    }

    $script:FakeDump = { param($Target, $Path) Set-Content -LiteralPath $Path -Value "MDMP $($Target.Id)" -NoNewline }
}

Describe 'Watch-ExitHang' {
    BeforeEach {
        $script:Log = Join-Path $TestDrive "winui3-$([guid]::NewGuid()).log"
        Set-Content -LiteralPath $script:Log -Value '[2026-01-01 00:00:00] 終了処理を始めます: 監視より前の記録' -Encoding utf8
        $script:Dumps = Join-Path $TestDrive "dumps-$([guid]::NewGuid())"
        $script:Target = $null
    }

    AfterEach {
        if ($script:Target -and -not $script:Target.HasExited) { $script:Target.Kill() }
        Get-Job | Remove-Job -Force
    }

    It '終了処理の後もプロセスが残っていれば、ダンプを保存する' {
        $script:Target = Start-Target -Seconds 60
        $null = Start-MarkerWriter -LogPath $script:Log

        $output = & $script:Watcher -ProcessId $script:Target.Id -LogPath $script:Log -OutputDirectory $script:Dumps -ThresholdSeconds 1 -ExitTimeoutSeconds 1 -WriteDump $script:FakeDump

        $dump = @(Get-ChildItem -LiteralPath $script:Dumps -Filter '*.dmp')
        $dump.Count | Should -Be 1
        Get-Content -LiteralPath $dump[0].FullName | Should -Be "MDMP $($script:Target.Id)"
        $output | Should -Contain "ダンプを保存しました: $($dump[0].FullName)"
        $output[-1] | Should -Be '1 秒待っても、プロセスは残っています。'
    }

    It '既定の書き込みは、実際のミニダンプを保存する' -Skip:(-not $IsWindows) {
        $script:Target = Start-Target -Seconds 60
        $null = Start-MarkerWriter -LogPath $script:Log

        $null = & $script:Watcher -ProcessId $script:Target.Id -LogPath $script:Log -OutputDirectory $script:Dumps -ThresholdSeconds 1 -ExitTimeoutSeconds 1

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
        $script:Target = Start-Target -Seconds 60
        $null = Start-MarkerWriter -LogPath $script:Log
        $failing = { param($Target, $Path) Set-Content -LiteralPath $Path -Value 'partial'; throw '書き込みに失敗' }

        { & $script:Watcher -ProcessId $script:Target.Id -LogPath $script:Log -OutputDirectory $script:Dumps -ThresholdSeconds 1 -WriteDump $failing } |
            Should -Throw '*書き込みに失敗*'

        @(Get-ChildItem -LiteralPath $script:Dumps).Count | Should -Be 0
    }

    It 'しきい値の時間内に終了すれば、ダンプを保存しない' {
        $script:Target = Start-Target -Seconds 5
        $null = Start-MarkerWriter -LogPath $script:Log

        $output = & $script:Watcher -ProcessId $script:Target.Id -LogPath $script:Log -OutputDirectory $script:Dumps -ThresholdSeconds 30 -WriteDump $script:FakeDump

        $output[-1] | Should -Be '30 秒以内に終了しました。ダンプはありません。'
        Test-Path -LiteralPath $script:Dumps | Should -BeFalse
    }

    It '監視より前の記録は数えず、記録がないまま終了したことを知らせる' {
        $script:Target = Start-Target -Seconds 2

        $output = & $script:Watcher -ProcessId $script:Target.Id -LogPath $script:Log -OutputDirectory $script:Dumps

        $output[-1] | Should -Be '終了処理の記録がないまま、プロセスが終了しました。ダンプはありません。'
    }

    It '待つ時間を過ぎても終了処理が始まらなければ失敗する' {
        $script:Target = Start-Target -Seconds 60

        { & $script:Watcher -ProcessId $script:Target.Id -LogPath $script:Log -OutputDirectory $script:Dumps -WaitMinutes 0 } |
            Should -Throw '*終了処理が始まりませんでした*'
    }

    It '対象を 1 つに決められなければ失敗する' {
        Mock Get-Process { @() }

        { & $script:Watcher -LogPath $script:Log -OutputDirectory $script:Dumps } | Should -Throw '*0 件あります*'
    }
}
