<#
.SYNOPSIS
  終了の要求の後も Squirrel Notifier が終了しない場合に、外からダンプを保存する（#621）。
.DESCRIPTION
  更新や削除を実行する直前に起動しておく。ログに終了処理の開始が記録されてから、ThresholdSeconds 秒たっても
  プロセスが残っていれば、ダンプを OutputDirectory に保存する。アプリ内の診断を持たない版（0.30.1 まで）でも使える。
  ダンプはメモリの内容（認証情報を含みうる）を持つため、共有しないこと。
.EXAMPLE
  pwsh -File scripts/Watch-ExitHang.ps1
#>
[CmdletBinding()]
param(
    # 省略した場合は、起動中の SquirrelNotifier.WinUI3 が 1 つだけであることを前提に選ぶ
    [int]$ProcessId,
    [string]$LogPath = (Join-Path $env:LOCALAPPDATA 'SquirrelNotifier\logs\winui3.log'),
    [string]$OutputDirectory = (Join-Path $env:LOCALAPPDATA 'SquirrelNotifier\logs\dumps'),
    [int]$ThresholdSeconds = 5,
    [int]$WaitMinutes = 30,
    [int]$ExitTimeoutSeconds = 60,
    # ダンプの書き込み（対象のプロセスと出力先を受け取る）。省略した場合は MiniDumpWriteDump を使う（Windows だけ）
    [scriptblock]$WriteDump
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if (-not ('SquirrelNotifierDump' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

public static class SquirrelNotifierDump
{
    [DllImport("dbghelp.dll", SetLastError = true)]
    public static extern bool MiniDumpWriteDump(SafeProcessHandle process, uint processId, SafeFileHandle file, uint dumpType, IntPtr exception, IntPtr userStream, IntPtr callback);
}
'@
}

# アプリ内の診断（ExitDumpService）と同じ内容。ヒープを含まない形式では、マネージドのスレッドを読めない
$dumpType = 0x0001 -bor 0x0004 -bor 0x0020 -bor 0x0200 -bor 0x0800 -bor 0x1000

if (-not $WriteDump) {
    $WriteDump = {
        param([Diagnostics.Process]$Target, [string]$Path)
        $file = [IO.File]::Create($Path)
        try {
            if (-not [SquirrelNotifierDump]::MiniDumpWriteDump($Target.SafeHandle, [uint32]$Target.Id, $file.SafeFileHandle, [uint32]$dumpType, [IntPtr]::Zero, [IntPtr]::Zero, [IntPtr]::Zero)) {
                throw "ダンプを保存できませんでした（Win32 エラー $([Runtime.InteropServices.Marshal]::GetLastWin32Error())）。"
            }
        }
        finally {
            $file.Dispose()
        }
    }
}

# ログは開いたままにする。LoggingService が名前を変えて退避した後も、同じハンドルから未読の残りを読めるため
function Open-LogReader([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path)) { return $null }
    return [IO.StreamReader]::new([IO.File]::Open($Path, 'Open', 'Read', 'ReadWrite, Delete'))
}

# LoggingService が退避したログ（winui3-20260101000000.log）の名前
function Get-LogArchive([string]$Path) {
    $pattern = '{0}-*{1}' -f [IO.Path]::GetFileNameWithoutExtension($Path), [IO.Path]::GetExtension($Path)
    @(Get-ChildItem -LiteralPath (Split-Path -Parent $Path) -Filter $pattern -File -ErrorAction SilentlyContinue |
        ForEach-Object Name)
}

function Read-AppendedText([hashtable]$Log) {
    # 退避の有無は、読む前に確かめる。この後に退避されても、残りを次の回に読んでから切り替えられる
    $archives = @(Get-LogArchive -Path $Log.Path)
    $text = ''
    if ($Log.Reader) {
        $text = $Log.Reader.ReadToEnd()
        if (-not @($archives | Where-Object { $_ -notin $Log.Archives })) { return $text }
        $Log.Reader.Dispose()
    }
    $Log.Archives = $archives
    $Log.Reader = Open-LogReader -Path $Log.Path
    if ($Log.Reader) { $text += $Log.Reader.ReadToEnd() }
    return $text
}

$process = if ($ProcessId) {
    Get-Process -Id $ProcessId
}
else {
    $found = @(Get-Process -Name 'SquirrelNotifier.WinUI3' -ErrorAction SilentlyContinue)
    if ($found.Count -ne 1) {
        throw "SquirrelNotifier.WinUI3 が $($found.Count) 件あります。-ProcessId で対象を指定してください。"
    }
    $found[0]
}
# 終了した後も状態を読めるように、先にハンドルを開く
$null = $process.Handle

$LogPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($LogPath)
$log = @{ Path = $LogPath; Archives = @(Get-LogArchive -Path $LogPath); Reader = Open-LogReader -Path $LogPath }
# 監視より前の記録は数えない
if ($log.Reader) { $null = $log.Reader.BaseStream.Seek(0, 'End') }

try {
    Write-Output "監視を始めました（PID $($process.Id)）。更新または削除を実行してください。"

    $deadline = (Get-Date).AddMinutes($WaitMinutes)
    $tail = ''
    while ($true) {
        $exited = $process.HasExited
        $tail += Read-AppendedText -Log $log
        if ($tail.Contains('終了処理を始めます')) { break }
        if ($exited) {
            Write-Output '終了処理の記録がないまま、プロセスが終了しました。ダンプはありません。'
            return
        }
        if ((Get-Date) -ge $deadline) {
            throw "$WaitMinutes 分の間に、終了処理が始まりませんでした。"
        }
        # 行の途中で区切って読んでも見落とさないように、末尾を残す
        if ($tail.Length -gt 200) { $tail = $tail.Substring($tail.Length - 200) }
        Start-Sleep -Milliseconds 200
    }
}
finally {
    if ($log.Reader) { $log.Reader.Dispose() }
}

if ($process.WaitForExit($ThresholdSeconds * 1000)) {
    Write-Output "$ThresholdSeconds 秒以内に終了しました。ダンプはありません。"
    return
}

$null = New-Item -ItemType Directory -Force -Path $OutputDirectory
$path = Join-Path $OutputDirectory ('exit-hang-external-{0:yyyyMMddHHmmss}.dmp' -f (Get-Date))
try {
    & $WriteDump $process $path
}
catch {
    # 書きかけのダンプは解析できないため残さない
    Remove-Item -LiteralPath $path -ErrorAction SilentlyContinue
    throw
}
Write-Output "ダンプを保存しました: $path"

if ($process.WaitForExit($ExitTimeoutSeconds * 1000)) {
    Write-Output 'その後、プロセスは終了しました。'
}
else {
    Write-Output "$ExitTimeoutSeconds 秒待っても、プロセスは残っています。"
}
