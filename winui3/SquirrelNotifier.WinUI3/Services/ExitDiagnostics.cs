// <copyright file="ExitDiagnostics.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SquirrelNotifier.WinUI3.Services;

/// <summary>
/// アプリの終了の要求から、プロセスが終わるまでの段階を記録する（#621）。
/// 終了が遅れている場合は、一定の間隔で、系列ごとの段階の状況と、残っているウィンドウなどの状態を記録する。
/// MSIX の削除で、アプリが終了の通知を受けた後に終了せず、約 30 秒後に強制終了された事象の、止まった位置を残すためである。
/// 終了の要求の処理（UI スレッド）と、ウィンドウが閉じた後の後始末（非同期）は並行して進むため、系列を分けて保持する.
/// </summary>
internal sealed class ExitDiagnostics : IDisposable
{
    /// <summary>終了の要求の処理（購読の解除、資源の破棄、ウィンドウを閉じる）の系列.</summary>
    internal const string RequestLane = "終了の要求";

    /// <summary>ウィンドウが閉じた後の、アプリの後始末の系列.</summary>
    internal const string ShutdownLane = "後始末";

    /// <summary>終了が遅れている場合に、状態を記録する最大の回数。Windows が強制終了するまでの約 30 秒を覆う.</summary>
    internal const int MaxStallReports = 6;

    /// <summary>終了が遅れている場合に、状態を記録する間隔.</summary>
    internal static readonly TimeSpan StallInterval = TimeSpan.FromSeconds(5);

    private readonly Func<string, Task> _writeLogAsync;
    private readonly TimeProvider _timeProvider;
    private readonly Func<string> _describeProcess;
    private readonly Func<string>? _captureDump;
    private readonly object _lock = new();
    private readonly List<LaneState> _lanes = [];
    private ITimer? _watchdog;
    private DateTimeOffset _startedAt;
    private int _stallReports;
    private bool _isBegun;
    private bool _isMessageLoopExited;

    public ExitDiagnostics(Func<string, Task> writeLogAsync, TimeProvider timeProvider, Func<string> describeProcess, Func<string>? captureDump = null)
    {
        _captureDump = captureDump;
        _writeLogAsync = writeLogAsync ?? throw new ArgumentNullException(nameof(writeLogAsync));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _describeProcess = describeProcess ?? throw new ArgumentNullException(nameof(describeProcess));
    }

    /// <summary>終了の要求を記録し、終了の遅れの監視を始める。2 回目以降は何もしない.</summary>
    /// <param name="reason">終了を要求した理由.</param>
    public void Begin(string reason)
    {
        if (!TryBegin())
        {
            return;
        }

        _ = _writeLogAsync($"[INFO] 終了処理を始めます: {reason}");
    }

    /// <summary>系列の、これから始める段階を記録する。終了の要求の前に呼ばれた場合は、そこから監視を始める.</summary>
    /// <param name="lane">段階の系列（<see cref="RequestLane"/> または <see cref="ShutdownLane"/>）.</param>
    /// <param name="name">段階の名前.</param>
    public void Stage(string lane, string name)
    {
        bool begunHere = TryBegin();
        string elapsed;
        lock (_lock)
        {
            LaneState state = GetLane(lane);
            state.Stage = name;
            state.IsComplete = false;
            elapsed = FormatElapsed();
        }

        _ = _writeLogAsync(begunHere
            ? $"[INFO] 終了処理を始めます: {name}（開始の記録なし）"
            : $"[INFO] 終了処理: {name}（要求から {elapsed}）");
    }

    /// <summary>系列のすべての段階が終わったことを記録する。プロセスがまだ残っている場合は、監視が続けて記録する.</summary>
    /// <param name="lane">終わった系列.</param>
    public void Complete(string lane)
    {
        string elapsed;
        lock (_lock)
        {
            GetLane(lane).IsComplete = true;
            elapsed = FormatElapsed();
        }

        _ = _writeLogAsync($"[INFO] 終了処理: {lane}が完了しました（要求から {elapsed}）");
    }

    /// <summary>
    /// UI のメッセージループを抜けたことを記録する。終了が遅れた場合に、ループが終わらないのか、
    /// 抜けた後のランタイムの終了が遅いのかを分ける.
    /// </summary>
    /// <returns>ログの書き込みの完了。直後にプロセスが終わるため、呼び出し元は完了を待つ.</returns>
    public Task RecordMessageLoopExitedAsync()
    {
        _ = TryBegin();
        string elapsed;
        lock (_lock)
        {
            _isMessageLoopExited = true;
            elapsed = FormatElapsed();
        }

        return _writeLogAsync($"[INFO] 終了処理: メッセージループを抜けました（要求から {elapsed}）");
    }

    /// <summary>監視を止める.</summary>
    public void Dispose()
    {
        lock (_lock)
        {
            _watchdog?.Dispose();
            _watchdog = null;
        }
    }

    private bool TryBegin()
    {
        lock (_lock)
        {
            if (_isBegun)
            {
                return false;
            }

            _isBegun = true;
            _startedAt = _timeProvider.GetUtcNow();
            _watchdog = _timeProvider.CreateTimer(OnStall, null, StallInterval, StallInterval);
            return true;
        }
    }

    private LaneState GetLane(string lane)
    {
        LaneState? state = _lanes.Find(candidate => candidate.Name == lane);
        if (state is null)
        {
            state = new LaneState(lane);
            _lanes.Add(state);
        }

        return state;
    }

    private string FormatElapsed()
        => (_timeProvider.GetUtcNow() - _startedAt).TotalSeconds.ToString("F1", CultureInfo.InvariantCulture) + " 秒";

    private void OnStall(object? state)
    {
        string lanes;
        string elapsed;
        int report;
        string messageLoop;
        lock (_lock)
        {
            if (_watchdog is null)
            {
                return;
            }

            report = ++_stallReports;
            elapsed = FormatElapsed();
            lanes = _lanes.Count == 0
                ? "記録なし"
                : string.Join("、", _lanes.Select(lane => $"{lane.Name}={lane.Stage}（{(lane.IsComplete ? "完了" : "進行中")}）"));
            messageLoop = _isMessageLoopExited ? "抜けた" : "抜けていない";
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
            $"[WARN] 終了の要求から {elapsed} が経過しても、プロセスが残っています（{report}/{MaxStallReports}）。段階の状況: {lanes}。{processState}メッセージループ: {messageLoop}。");

        if (report == 1 && _captureDump is not null)
        {
            CaptureDump();
        }
    }

    private void CaptureDump()
    {
        // ダンプの取得中は他のスレッドが止まるため、開始の記録を書き終えてから取る
        _ = _writeLogAsync("[WARN] 終了が遅れているため、ダンプの取得を始めます。").Wait(TimeSpan.FromSeconds(2));
        string result;
        try
        {
            result = _captureDump!();
        }
        catch (Exception ex)
        {
            result = $"ダンプを取得できませんでした: {ex.GetType().Name}: {ex.Message}";
        }

        _ = _writeLogAsync($"[WARN] {result}");
    }

    private sealed class LaneState(string name)
    {
        public string Name { get; } = name;

        public string Stage { get; set; } = string.Empty;

        public bool IsComplete { get; set; }
    }
}
