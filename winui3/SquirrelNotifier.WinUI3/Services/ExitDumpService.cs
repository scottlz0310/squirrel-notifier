// <copyright file="ExitDumpService.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SquirrelNotifier.WinUI3.Services;

/// <summary>
/// 終了の要求の後もプロセスが残っている場合に、自分のダンプを保存する（#621）。
/// ダンプはメモリの内容（認証情報を含みうる）を持つため、ログのフォルダーの中にだけ保存し、数を絞る.
/// </summary>
internal sealed class ExitDumpService
{
    /// <summary>残すダンプの数。1 つが 100 MB を超えるため、増やさない.</summary>
    internal const int RetainedDumps = 2;

    private const string _filePrefix = "exit-hang-";

    // DataSegs、HandleData、UnloadedModules、PrivateReadWriteMemory、FullMemoryInfo、ThreadInfo。
    // ヒープを含まない形式では、マネージドのスレッドを読めない
    private const uint _dumpType = 0x0001 | 0x0004 | 0x0020 | 0x0200 | 0x0800 | 0x1000;

    private readonly string _dumpDirectory;
    private readonly TimeProvider _timeProvider;
    private readonly Action<string> _writeDump;

    public ExitDumpService(string logDirectory)
        : this(logDirectory, TimeProvider.System, WriteCurrentProcess)
    {
    }

    internal ExitDumpService(string logDirectory, TimeProvider timeProvider, Action<string> writeDump)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logDirectory);
        _dumpDirectory = Path.Combine(logDirectory, "dumps");
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _writeDump = writeDump ?? throw new ArgumentNullException(nameof(writeDump));
    }

    /// <summary>古いダンプを消してから、新しいダンプを保存する.</summary>
    /// <returns>ログに書く結果.</returns>
    public string Capture()
    {
        _ = Directory.CreateDirectory(_dumpDirectory);
        foreach (string old in Directory.GetFiles(_dumpDirectory, _filePrefix + "*.dmp")
            .OrderByDescending(Path.GetFileName, StringComparer.Ordinal)
            .Skip(RetainedDumps - 1))
        {
            File.Delete(old);
        }

        string stamp = _timeProvider.GetLocalNow().ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        string path = Path.Combine(_dumpDirectory, $"{_filePrefix}{stamp}.dmp");
        try
        {
            _writeDump(path);
        }
        catch
        {
            // 書きかけのダンプは解析できないため残さない
            File.Delete(path);
            throw;
        }

        long megabytes = new FileInfo(path).Length / (1024 * 1024);
        return string.Create(CultureInfo.InvariantCulture, $"ダンプを保存しました: {path}（{megabytes} MB）");
    }

    /// <summary>プロセスのダンプをファイルに書く.</summary>
    /// <param name="process">対象のプロセス.</param>
    /// <param name="path">出力先.</param>
    internal static void WriteProcess(Process process, string path)
    {
        using FileStream file = new(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        if (!MiniDumpWriteDump(process.SafeHandle, (uint)process.Id, file.SafeFileHandle, _dumpType, nint.Zero, nint.Zero, nint.Zero))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }

    private static void WriteCurrentProcess(string path)
    {
        using Process process = Process.GetCurrentProcess();
        WriteProcess(process, path);
    }

    [DllImport("dbghelp.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MiniDumpWriteDump(
        SafeProcessHandle process,
        uint processId,
        SafeFileHandle file,
        uint dumpType,
        nint exception,
        nint userStream,
        nint callback);
}
