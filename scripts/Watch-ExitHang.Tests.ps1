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

    function Start-Target([int]$Seconds) {
        Start-Process -FilePath 'ping' -ArgumentList '-n', ($Seconds + 1), '127.0.0.1' -PassThru -WindowStyle Hidden
    }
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

        $output = & $script:Watcher -ProcessId $script:Target.Id -LogPath $script:Log -OutputDirectory $script:Dumps -ThresholdSeconds 1 -ExitTimeoutSeconds 1

        $dump = @(Get-ChildItem -LiteralPath $script:Dumps -Filter '*.dmp')
        $dump.Count | Should -Be 1
        [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($dump[0].FullName), 0, 4) | Should -Be 'MDMP'
        $output | Should -Contain "ダンプを保存しました: $($dump[0].FullName)"
        $output[-1] | Should -Be '1 秒待っても、プロセスは残っています。'
    }

    It 'しきい値の時間内に終了すれば、ダンプを保存しない' {
        $script:Target = Start-Target -Seconds 5
        $null = Start-MarkerWriter -LogPath $script:Log

        $output = & $script:Watcher -ProcessId $script:Target.Id -LogPath $script:Log -OutputDirectory $script:Dumps -ThresholdSeconds 30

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
