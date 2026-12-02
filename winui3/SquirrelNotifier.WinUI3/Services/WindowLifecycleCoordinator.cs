// <copyright file="WindowLifecycleCoordinator.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using System;
using System.Collections.Generic;

namespace SquirrelNotifier.WinUI3.Services;

/// <summary>メインウィンドウ終了時の状態遷移と後処理の順序を管理する.</summary>
internal sealed class WindowLifecycleCoordinator
{
    private readonly ExitDiagnostics _diagnostics;
    private readonly Action _unsubscribeEventHandlers;
    private readonly IReadOnlyList<(string Name, Action Dispose)> _ownedResources;
    private readonly Action _closeWindow;
    private readonly Action _releaseResourcesAfterClose;
    private bool _isExitRequested;

    public WindowLifecycleCoordinator(
        ExitDiagnostics diagnostics,
        Action unsubscribeEventHandlers,
        IReadOnlyList<(string Name, Action Dispose)> ownedResources,
        Action closeWindow,
        Action releaseResourcesAfterClose)
    {
        _diagnostics = diagnostics ?? throw new ArgumentNullException(nameof(diagnostics));
        _unsubscribeEventHandlers = unsubscribeEventHandlers ?? throw new ArgumentNullException(nameof(unsubscribeEventHandlers));
        _ownedResources = ownedResources ?? throw new ArgumentNullException(nameof(ownedResources));
        _closeWindow = closeWindow ?? throw new ArgumentNullException(nameof(closeWindow));
        _releaseResourcesAfterClose = releaseResourcesAfterClose ?? throw new ArgumentNullException(nameof(releaseResourcesAfterClose));
    }

    public bool IsExitRequested => _isExitRequested;

    /// <summary>終了処理を一度だけ実行し、後処理が完了してからウィンドウを閉じる.</summary>
    /// <remarks>
    /// ウィンドウアイコンなど、表示中のウィンドウが参照するリソースは閉じた後に解放する。
    /// 終了が遅れた場合に止まった位置が分かるよう、各段階を記録する（#621）.
    /// </remarks>
    public void RequestExit()
    {
        if (_isExitRequested)
        {
            return;
        }

        _isExitRequested = true;
        _diagnostics.Begin("アプリの終了の要求");
        _diagnostics.Stage(ExitDiagnostics.RequestLane, "イベントの購読を解除");
        _unsubscribeEventHandlers();
        foreach ((string name, Action dispose) in _ownedResources)
        {
            _diagnostics.Stage(ExitDiagnostics.RequestLane, $"資源を破棄: {name}");
            dispose();
        }

        _diagnostics.Stage(ExitDiagnostics.RequestLane, "ウィンドウを閉じる");
        _closeWindow();
        _diagnostics.Stage(ExitDiagnostics.RequestLane, "ウィンドウを閉じた後の解放");
        _releaseResourcesAfterClose();
        _diagnostics.Complete(ExitDiagnostics.RequestLane);
    }
}
