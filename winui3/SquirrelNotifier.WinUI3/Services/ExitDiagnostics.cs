// <copyright file="ExitDiagnostics.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace SquirrelNotifier.WinUI3.Services;

/// <summary>
/// アプリの終了の要求から、プロセスが終わるまでの段階を記録する（#621）。
/// 終了が遅れている場合は、一定の間隔で、最後の段階と、残っているウィンドウなどの状態を記録する。
/// MSIX の削除で、アプリが終了の通知を受けた後に終了せず、約 30 秒後に強制終了された事象の、止まった位置を残すためである.
/// </summary>
internal sealed class ExitDiagnostics : IDisposable
{
    /// <summary>終了が遅れている場合に、状態を記録する間隔.</summary>
    internal static readonly TimeSpan StallInterval = TimeSpan.FromSeconds(5);

    /// <summary>終了が遅れている場合に、状態を記録する最大の回数。Windows が強制終了するまでの約 30 秒を覆う.</summary>
    internal const int MaxStallReports = 6;

    private readonly Func<string, Task> _writeLogAsync;
    private readonly TimeProvider _timeProvider;
    private readonly Func<string> _describeProcess;
    private readonly object _lock = new();
    private ITimer? _watchdog;
    private DateTimeOffset _startedAt;
    private string _lastStage = string.Empty;
    private int _stallReports;
    private bool _isBegun;

    public ExitDiagnostics(Func<string, Task> writeLogAsync, TimeProvider timeProvider, Func<string> describeProcess)
    {
        _writeLogAsync = writeLogAsync ?? throw new ArgumentNullException(nameof(writeLogAsync));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _describeProcess = describeProcess ?? throw new ArgumentNullException(nameof(describeProcess));
    }

    /// <summary>終了の要求を記録し、終了の遅れの監視を始める。2 回目以降は何もしない.</summary>
    /// <param name="reason">終了を要求した理由.</param>
    public void Begin(string reason)
    {
        if (!TryBegin(reason))
        {
            return;
        }

        _ = _writeLogAsync($"[INFO] 終了処理を始めます: {reason}");
    }

    /// <summary>これから始める段階を記録する。終了の要求の前に呼ばれた場合は、そこから監視を始める.</summary>
    /// <param name="name">段階の名前.</param>
    public void Stage(string name)
    {
        if (TryBegin(name))
        {
            _ = _writeLogAsync($"[INFO] 終了処理を始めます: {name}（開始の記録なし）");
            return;
        }

        string elapsed;
        lock (_lock)
        {
            _lastStage = name;
            elapsed = FormatElapsed();
        }

        _ = _writeLogAsync($"[INFO] 終了処理: {name}（要求から {elapsed}）");
    }

    /// <summary>後始末がすべて終わったことを記録する。プロセスがまだ残っている場合は、監視が続けて記録する.</summary>
    public void Complete() => Stage("後始末が完了しました");

    /// <summary>監視を止める.</summary>
    public void Dispose()
    {
        lock (_lock)
        {
            _watchdog?.Dispose();
            _watchdog = null;
        }
    }

    private bool TryBegin(string stage)
    {
        lock (_lock)
        {
            if (_isBegun)
            {
                return false;
            }

            _isBegun = true;
            _startedAt = _timeProvider.GetUtcNow();
            _lastStage = stage;
            _watchdog = _timeProvider.CreateTimer(OnStall, null, StallInterval, StallInterval);
            return true;
        }
    }

    private string FormatElapsed()
        => (_timeProvider.GetUtcNow() - _startedAt).TotalSeconds.ToString("F1", CultureInfo.InvariantCulture) + " 秒";

    private void OnStall(object? state)
    {
        string stage;
        string elapsed;
        int report;
        lock (_lock)
        {
            if (_watchdog is null)
            {
                return;
            }

            report = ++_stallReports;
            stage = _lastStage;
            elapsed = FormatElapsed();
            if (report >= MaxStallReports)
            {
                _watchdog.Dispose();
                _watchdog = null;
            }
        }

        // タイマーのコールバックで例外が起きると、終了を調べている最中にプロセスを異常終了させてしまう。
        // 状態を取得できなかったことは、取得できなかった理由として記録する
        string processState;
        try
        {
            processState = _describeProcess();
        }
        catch (Exception ex)
        {
            processState = $"状態を取得できませんでした: {ex.GetType().Name}: {ex.Message}";
        }

        _ = _writeLogAsync(
            $"[WARN] 終了の要求から {elapsed} が経過しても、プロセスが残っています（{report}/{MaxStallReports}）。最後の段階: {stage}。{processState}");
    }
}
