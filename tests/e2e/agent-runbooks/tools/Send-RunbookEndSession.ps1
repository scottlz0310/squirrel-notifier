<#
.SYNOPSIS
  隔離環境のテスト用インスタンスに、MSIX の更新や削除と同じ終了の通知を送る（#621）。
.DESCRIPTION
  Start-RunbookEnvironment.ps1 が起動したインスタンスだけを対象にする（常駐中のアプリには送らない）。
  WM_QUERYENDSESSION と WM_ENDSESSION を全ウィンドウに送った後、WM_CLOSE を送る。
  - Post: 全ウィンドウへ 1 回投稿する。終了の順序は通常になる
  - Flood: メインウィンドウへ送り続ける。終了の途中で閉じられ、実機の更新と同じ逆順（後始末が先）になる
  プロセスの終了の有無と経過時間を出力する。後始末は Stop-RunbookEnvironment.ps1 で行う。
.EXAMPLE
  pwsh -File tests/e2e/agent-runbooks/tools/Send-RunbookEndSession.ps1 -RunDirectory <runDirectory> -CloseMode Flood
#>
param(
    [Parameter(Mandatory)][string]$RunDirectory,
    [Parameter(Mandatory)][ValidateSet('Post', 'Flood')][string]$CloseMode,
    [int]$FloodMilliseconds = 1500,
    [int]$WaitSeconds = 40
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$run = Get-Content -LiteralPath (Join-Path $RunDirectory 'run.json') -Raw | ConvertFrom-Json
$process = Get-Process -Id $run.appProcessId
# PID が再利用されていても、テスト用インスタンス以外へは送らない
if ($process.Path -ne $run.appPath) {
    throw "PID $($run.appProcessId) は、この run のテスト用インスタンスではありません: $($process.Path)"
}
$null = $process.Handle

Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

public static class RunbookEndSession
{
    private delegate bool EnumProc(IntPtr window, IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, IntPtr parameter);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int InternalGetWindowText(IntPtr window, StringBuilder text, int max);
    [DllImport("user32.dll")] private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool SendNotifyMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    public static List<IntPtr> Windows(uint processId)
    {
        var list = new List<IntPtr>();
        EnumWindows((window, p) =>
        {
            uint owner;
            GetWindowThreadProcessId(window, out owner);
            if (owner == processId)
            {
                list.Add(window);
            }

            return true;
        }, IntPtr.Zero);
        return list;
    }

    public static string Title(IntPtr window)
    {
        var text = new StringBuilder(256);
        InternalGetWindowText(window, text, 256);
        return text.ToString();
    }

    public static void Send(IntPtr window, uint message, IntPtr wParam, IntPtr lParam)
    {
        IntPtr result;
        SendMessageTimeout(window, message, wParam, lParam, 2, 5000, out result);
    }

    public static void Post(IntPtr window, uint message)
    {
        PostMessage(window, message, IntPtr.Zero, IntPtr.Zero);
    }

    public static int Flood(IntPtr window, uint processId, int milliseconds)
    {
        var watch = Stopwatch.StartNew();
        int count = 0;
        uint owner;
        // ハンドルが再利用されても、他のプロセスへは送らない
        while (watch.ElapsedMilliseconds < milliseconds && GetWindowThreadProcessId(window, out owner) != 0 && owner == processId)
        {
            SendNotifyMessage(window, 0x0010, IntPtr.Zero, IntPtr.Zero);
            count++;
            var spin = Stopwatch.StartNew();
            while (spin.Elapsed.TotalMilliseconds < 0.5)
            {
            }
        }

        return count;
    }
}
'@

$processId = [uint32]$process.Id
$windows = [RunbookEndSession]::Windows($processId)
$main = $windows | Where-Object { [RunbookEndSession]::Title($_) -eq 'Squirrel Notifier' } | Select-Object -First 1
if (-not $main) { throw 'メインウィンドウが見つかりません。' }

# WM_QUERYENDSESSION と WM_ENDSESSION（lParam は ENDSESSION_CLOSEAPP）
foreach ($window in $windows) { [RunbookEndSession]::Send($window, 0x0011, [IntPtr]::Zero, [IntPtr]1) }
$watch = [Diagnostics.Stopwatch]::StartNew()
foreach ($window in $windows) { [RunbookEndSession]::Send($window, 0x0016, [IntPtr]1, [IntPtr]1) }

$sent = 0
if ($CloseMode -eq 'Post') {
    foreach ($window in $windows) { [RunbookEndSession]::Post($window, 0x0010) }
    $sent = $windows.Count
}
else {
    $sent = [RunbookEndSession]::Flood($main, $processId, $FloodMilliseconds)
}

$exited = $process.WaitForExit($WaitSeconds * 1000)
[ordered]@{
    closeMode = $CloseMode
    closeMessages = $sent
    exited = $exited
    exitCode = if ($exited) { $process.ExitCode } else { $null }
    elapsedSeconds = [Math]::Round($watch.Elapsed.TotalSeconds, 2)
} | ConvertTo-Json
