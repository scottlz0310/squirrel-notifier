// <copyright file="SessionEndSubscription.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace SquirrelNotifier.WinUI3.Services;

/// <summary>
/// 監視するウィンドウに届く終了の通知（<c>WM_ENDSESSION</c>）を受け取る（#607）。
/// MSIX の更新と削除は、この通知に続けて各ウィンドウへ <c>WM_CLOSE</c> を送る。閉じる操作と区別できないため、
/// 通知を受けて終了しないと、アプリはトレイに隠れたまま残り、Windows に応答停止として強制終了される。
/// 通知の後の <c>WM_CLOSE</c> は処理させない。トレイの隠しウィンドウが閉じる要求で破棄されると、
/// 所有されるポップアップも破棄され、終了の処理でトレイアイコンを破棄する時に異常終了するためである.
/// 監視は、終了の処理でトレイアイコンを破棄した後にやめる。先にやめると、破棄の途中で届いた <c>WM_CLOSE</c> で
/// メインウィンドウが閉じ、後始末が完了してもメッセージループを抜けずにプロセスが残る（#621）.
/// </summary>
internal sealed class SessionEndSubscription : IDisposable
{
    private const uint _wmClose = 0x0010;
    private const uint _wmEndSession = 0x0016;
    private const uint _wmNcDestroy = 0x0082;
    private const nuint _subclassId = 1;

    private readonly HashSet<nint> _windowHandles = [];
    private readonly Action _onSessionEnding;
    private readonly Func<string, Task> _writeLogAsync;

    // ネイティブ側が保持する間に回収されないように、デリゲートを保持する
    private readonly SubclassProcedure _procedure;
    private bool _isSessionEnding;

    public SessionEndSubscription(Action onSessionEnding, Func<string, Task> writeLogAsync)
    {
        _onSessionEnding = onSessionEnding ?? throw new ArgumentNullException(nameof(onSessionEnding));
        _writeLogAsync = writeLogAsync ?? throw new ArgumentNullException(nameof(writeLogAsync));
        _procedure = OnWindowMessage;
    }

    private delegate nint SubclassProcedure(nint windowHandle, uint message, nint wParam, nint lParam, nuint subclassId, nuint referenceData);

    internal int WatchedWindowCount => _windowHandles.Count;

    /// <summary>ウィンドウの監視を始める。ウィンドウを作成したスレッドから呼び出す.</summary>
    /// <param name="windowHandle">監視するウィンドウ.</param>
    public void Watch(nint windowHandle)
    {
        if (!SetWindowSubclass(windowHandle, _procedure, _subclassId, 0))
        {
            _ = _writeLogAsync("[WARN] Windows の終了の通知を受け取れないウィンドウがあります。更新や削除の時に、アプリが正常に終了しないことがあります。");
            return;
        }

        _ = _windowHandles.Add(windowHandle);
    }

    /// <summary>監視をやめる。先に破棄されたウィンドウの監視は、破棄の通知で外れている.</summary>
    public void Dispose()
    {
        foreach (nint windowHandle in _windowHandles)
        {
            _ = RemoveWindowSubclass(windowHandle, _procedure, _subclassId);
        }

        _windowHandles.Clear();
    }

    private nint OnWindowMessage(nint windowHandle, uint message, nint wParam, nint lParam, nuint subclassId, nuint referenceData)
    {
        // wParam が 0 の通知は、終了が取りやめになったことを示す
        if (message == _wmEndSession && wParam != nint.Zero && !_isSessionEnding)
        {
            _isSessionEnding = true;
            _ = _writeLogAsync("[INFO] Windows から終了の通知を受けたため、アプリを終了します。");
            _onSessionEnding();
        }
        else if (message == _wmClose && _isSessionEnding)
        {
            return nint.Zero;
        }
        else if (message == _wmNcDestroy)
        {
            // 監視したまま破棄されるウィンドウがある。ウィンドウがなくなる前に監視を外す
            _ = RemoveWindowSubclass(windowHandle, _procedure, _subclassId);
            _ = _windowHandles.Remove(windowHandle);
        }

        return DefSubclassProc(windowHandle, message, wParam, lParam);
    }

    [DllImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowSubclass(nint windowHandle, SubclassProcedure procedure, nuint subclassId, nuint referenceData);

    [DllImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveWindowSubclass(nint windowHandle, SubclassProcedure procedure, nuint subclassId);

    [DllImport("comctl32.dll")]
    private static extern nint DefSubclassProc(nint windowHandle, uint message, nint wParam, nint lParam);
}
