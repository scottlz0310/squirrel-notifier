// <copyright file="ExitDiagnosticsTests.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using SquirrelNotifier.WinUI3.Services;
using Xunit;

namespace SquirrelNotifier.WinUI3.Tests.Services;

public sealed class ExitDiagnosticsTests
{
    private readonly List<string> _logs = [];
    private readonly ManualTimeProvider _time = new();

    [Fact]
    public void Stage_ShouldLogElapsedTimeSinceBegin()
    {
        using ExitDiagnostics diagnostics = Create();

        diagnostics.Begin("要求");
        _time.Advance(TimeSpan.FromMilliseconds(1500));
        diagnostics.Stage(ExitDiagnostics.RequestLane, "購読の解除");

        _logs.Should().Equal(
            "[INFO] 終了処理を始めます: 要求",
            "[INFO] 終了処理: 購読の解除（要求から 1.5 秒）");
    }

    [Fact]
    public void Begin_ShouldIgnoreSubsequentCalls()
    {
        using ExitDiagnostics diagnostics = Create();

        diagnostics.Begin("1 回目");
        diagnostics.Begin("2 回目");

        _logs.Should().Equal("[INFO] 終了処理を始めます: 1 回目");
        _time.Timers.Should().ContainSingle();
    }

    [Fact]
    public void Stage_ShouldBeginMonitoringWhenNoRequestWasRecorded()
    {
        using ExitDiagnostics diagnostics = Create();

        diagnostics.Stage(ExitDiagnostics.ShutdownLane, "後始末: 購読");

        _logs.Should().Equal("[INFO] 終了処理を始めます: 後始末: 購読（開始の記録なし）");
        _time.Timers.Should().ContainSingle();
    }

    [Fact]
    public void Complete_ShouldLogTheLane()
    {
        using ExitDiagnostics diagnostics = Create();
        diagnostics.Begin("要求");
        _time.Advance(TimeSpan.FromSeconds(2));

        diagnostics.Complete(ExitDiagnostics.ShutdownLane);

        _logs.Should().EndWith("[INFO] 終了処理: 後始末が完了しました（要求から 2.0 秒）");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(ExitDiagnostics.MaxStallReports)]
    public void Stall_ShouldReportLaneStatusAndProcessStateAtEachInterval(int reports)
    {
        using ExitDiagnostics diagnostics = Create(describeProcess: () => "ウィンドウ 1 件");
        diagnostics.Begin("要求");
        diagnostics.Stage(ExitDiagnostics.RequestLane, "ウィンドウを閉じる");
        _logs.Clear();

        FireStalls(reports);

        _logs.Should().HaveCount(reports);
        _logs[^1].Should().StartWith("[WARN] 終了の要求から ")
            .And.Contain($"（{reports}/{ExitDiagnostics.MaxStallReports}）")
            .And.Contain("段階の状況: 終了の要求=ウィンドウを閉じる（進行中）。ウィンドウ 1 件");
    }

    [Fact]
    public void Stall_ShouldKeepAnUnfinishedLaneVisibleWhenAnotherLaneKeepsGoing()
    {
        using ExitDiagnostics diagnostics = Create();
        diagnostics.Begin("要求");
        diagnostics.Stage(ExitDiagnostics.RequestLane, "ウィンドウを閉じる");

        // ウィンドウを閉じる処理の中で、非同期の後始末が始まり、その後で要求の側が先に終わる
        diagnostics.Stage(ExitDiagnostics.ShutdownLane, "後始末: 購読");
        diagnostics.Stage(ExitDiagnostics.RequestLane, "ウィンドウを閉じた後の解放");
        diagnostics.Complete(ExitDiagnostics.RequestLane);
        _logs.Clear();

        FireStalls(1);

        _logs.Should().ContainSingle().Which
            .Should().Contain("段階の状況: 終了の要求=ウィンドウを閉じた後の解放（完了）、後始末=後始末: 購読（進行中）。");
    }

    [Fact]
    public void Stall_ShouldNotMarkALaneCompleteAgainWhenANewStageStarts()
    {
        using ExitDiagnostics diagnostics = Create();
        diagnostics.Begin("要求");
        diagnostics.Stage(ExitDiagnostics.ShutdownLane, "後始末: A");
        diagnostics.Complete(ExitDiagnostics.ShutdownLane);
        diagnostics.Stage(ExitDiagnostics.ShutdownLane, "後始末: B");
        _logs.Clear();

        FireStalls(1);

        _logs.Should().ContainSingle().Which.Should().Contain("後始末=後始末: B（進行中）");
    }

    [Fact]
    public void Stall_ShouldReportWhenNoStageWasRecorded()
    {
        using ExitDiagnostics diagnostics = Create();
        diagnostics.Begin("要求");
        _logs.Clear();

        FireStalls(1);

        _logs.Should().ContainSingle().Which.Should().Contain("段階の状況: 記録なし。");
    }

    [Fact]
    public void Stall_ShouldStopReportingAfterMaximumReports()
    {
        using ExitDiagnostics diagnostics = Create();
        diagnostics.Begin("要求");
        _logs.Clear();

        FireStalls(ExitDiagnostics.MaxStallReports + 3);

        _logs.Should().HaveCount(ExitDiagnostics.MaxStallReports);
        _time.Timers[0].IsDisposed.Should().BeTrue();
    }

    [Fact]
    public void Stall_ShouldReportWhyProcessStateIsUnavailableWithoutThrowing()
    {
        using ExitDiagnostics diagnostics = Create(describeProcess: () => throw new InvalidOperationException("取得に失敗"));
        diagnostics.Begin("要求");
        _logs.Clear();

        Action act = () => _time.Timers[0].Fire();

        act.Should().NotThrow();
        _logs.Should().ContainSingle().Which.Should().Contain("状態を取得できませんでした: InvalidOperationException: 取得に失敗");
    }

    [Fact]
    public void Dispose_ShouldStopMonitoring()
    {
        ExitDiagnostics diagnostics = Create();
        diagnostics.Begin("要求");
        _logs.Clear();

        diagnostics.Dispose();
        _time.Timers[0].Fire();

        _logs.Should().BeEmpty();
        _time.Timers[0].IsDisposed.Should().BeTrue();
    }

    [Theory]
    [InlineData(false, "メッセージループ: 抜けていない。")]
    [InlineData(true, "メッセージループ: 抜けた。")]
    public async Task Stall_ShouldReportWhetherTheMessageLoopExited(bool exited, string expected)
    {
        using ExitDiagnostics diagnostics = Create();
        diagnostics.Begin("要求");
        if (exited)
        {
            await diagnostics.RecordMessageLoopExitedAsync();
            _logs.Should().EndWith("[INFO] 終了処理: メッセージループを抜けました（要求から 0.0 秒）");
        }

        _logs.Clear();

        FireStalls(1);

        _logs.Should().ContainSingle().Which.Should().EndWith(expected);
    }

    [Fact]
    public void Stall_ShouldCaptureADumpOnlyOnce()
    {
        int captures = 0;
        using ExitDiagnostics diagnostics = Create(captureDump: () => $"保存 {++captures}");
        diagnostics.Begin("要求");
        _logs.Clear();

        FireStalls(3);

        captures.Should().Be(1);
        _logs.Should().HaveCount(5);
        _logs[1].Should().Be("[WARN] 終了が遅れているため、ダンプの取得を始めます。");
        _logs[2].Should().Be("[WARN] 保存 1");
    }

    [Fact]
    public void Stall_ShouldReportWhyTheDumpCouldNotBeCaptured()
    {
        using ExitDiagnostics diagnostics = Create(captureDump: () => throw new InvalidOperationException("失敗"));
        diagnostics.Begin("要求");

        FireStalls(1);

        _logs.Should().EndWith("[WARN] ダンプを取得できませんでした: InvalidOperationException: 失敗");
    }

    private ExitDiagnostics Create(Func<string>? describeProcess = null, Func<string>? captureDump = null)
    {
        return new ExitDiagnostics(
            message =>
            {
                lock (_logs)
                {
                    _logs.Add(message);
                }

                return Task.CompletedTask;
            },
            _time,
            describeProcess ?? (() => "状態"),
            captureDump);
    }

    private void FireStalls(int count)
    {
        for (int i = 0; i < count; i++)
        {
            _time.Advance(ExitDiagnostics.StallInterval);
            _time.Timers[0].Fire();
        }
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 2, 0, 0, 0, TimeSpan.Zero);

        public List<ManualTimer> Timers { get; } = [];

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan duration) => _now += duration;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            ManualTimer timer = new(callback, state);
            Timers.Add(timer);
            return timer;
        }
    }

    private sealed class ManualTimer(TimerCallback callback, object? state) : ITimer
    {
        public bool IsDisposed { get; private set; }

        public void Fire() => callback(state);

        public bool Change(TimeSpan dueTime, TimeSpan period) => true;

        public void Dispose() => IsDisposed = true;

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
