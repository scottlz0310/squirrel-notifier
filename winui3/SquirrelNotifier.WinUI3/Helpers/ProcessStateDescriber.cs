// <copyright file="ProcessStateDescriber.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace SquirrelNotifier.WinUI3.Helpers;

/// <summary>
/// 実行中のプロセスの状態（残っているウィンドウとスレッド数）を、ログ用の 1 行にする（#621）。
/// 終了が遅れているときに、別のウィンドウが残っているのか、処理が止まっているのかを分けるために使う。
/// ウィンドウを持つスレッドが止まっていても戻るよう、ウィンドウへメッセージを送る API（<c>GetWindowText</c> など）は使わない.
/// </summary>
internal static class ProcessStateDescriber
{
    private const int _maxTextLength = 60;

    /// <summary>このプロセスのトップレベルのウィンドウとスレッド数を、1 行で返す.</summary>
    /// <returns>ログに書く状態.</returns>
    public static string Describe()
    {
        uint processId = (uint)Environment.ProcessId;
        List<string> windows = [];
        _ = EnumWindows(
            (window, callbackParameter) =>
            {
                _ = GetWindowThreadProcessId(window, out uint owner);
                if (owner == processId)
                {
                    windows.Add(DescribeWindow(window));
                }

                return true;
            },
            nint.Zero);

        using Process process = Process.GetCurrentProcess();
        string list = windows.Count == 0 ? "なし" : string.Join(" / ", windows);
        return string.Create(CultureInfo.InvariantCulture, $"ウィンドウ {windows.Count} 件: {list}。スレッド {process.Threads.Count} 件。");
    }

    private static string DescribeWindow(nint window)
    {
        string className = Truncate(ReadText(window, GetClassName));
        string title = Truncate(ReadText(window, InternalGetWindowText));
        string visibility = IsWindowVisible(window) ? "表示" : "非表示";
        string responsiveness = IsHungAppWindow(window) ? "・応答なし" : string.Empty;
        return $"{className}「{title}」{visibility}{responsiveness}";
    }

    private static string ReadText(nint window, TextReader reader)
    {
        char[] buffer = new char[256];
        int length = reader(window, buffer, buffer.Length);
        return new string(buffer, 0, Math.Max(length, 0));
    }

    private static string Truncate(string text)
        => text.Length <= _maxTextLength ? text : text[.._maxTextLength] + "…";

    private delegate bool EnumWindowsProcedure(nint window, nint parameter);

    private delegate int TextReader(nint window, char[] text, int capacity);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProcedure procedure, nint parameter);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint window, [Out] char[] text, int capacity);

    // GetWindowText は、同じプロセスのウィンドウに WM_GETTEXT を同期で送るため、ウィンドウを持つスレッドが止まっていると戻らない。
    // InternalGetWindowText は、メッセージを送らずにウィンドウの文字列を読む
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int InternalGetWindowText(nint window, [Out] char[] text, int capacity);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsHungAppWindow(nint window);
}
