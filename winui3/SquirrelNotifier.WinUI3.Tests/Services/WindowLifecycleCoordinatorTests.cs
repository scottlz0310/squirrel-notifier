// <copyright file="WindowLifecycleCoordinatorTests.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using FluentAssertions;
using SquirrelNotifier.WinUI3.Services;
using Xunit;

namespace SquirrelNotifier.WinUI3.Tests.Services;

public sealed class WindowLifecycleCoordinatorTests
{
    private static readonly string[] _expectedActions =
        ["unsubscribe", "dispose first", "dispose second", "close", "release"];

    [Fact]
    public void RequestExit_ShouldRunCleanupBeforeClosingAndReleaseResourcesAfterClosing()
    {
        List<string> actions = [];
        WindowLifecycleCoordinator coordinator = CreateCoordinator(actions, out _);

        coordinator.IsExitRequested.Should().BeFalse();

        coordinator.RequestExit();

        coordinator.IsExitRequested.Should().BeTrue();
        actions.Should().Equal(_expectedActions);
    }

    [Fact]
    public void RequestExit_ShouldIgnoreSubsequentRequests()
    {
        List<string> actions = [];
        WindowLifecycleCoordinator coordinator = CreateCoordinator(actions, out _);

        coordinator.RequestExit();
        coordinator.RequestExit();

        actions.Should().Equal(_expectedActions);
    }

    [Fact]
    public void RequestExit_ShouldRecordEachStageBeforeRunningIt()
    {
        List<string> actions = [];
        WindowLifecycleCoordinator coordinator = CreateCoordinator(actions, out List<string> logs);

        coordinator.RequestExit();

        logs.Should().HaveCount(7);
        logs[0].Should().Be("[INFO] 終了処理を始めます: アプリの終了の要求");
        logs.Should().Contain(message => message.StartsWith("[INFO] 終了処理: イベントの購読を解除", StringComparison.Ordinal))
            .And.Contain(message => message.StartsWith("[INFO] 終了処理: 資源を破棄: 1 番目", StringComparison.Ordinal))
            .And.Contain(message => message.StartsWith("[INFO] 終了処理: 資源を破棄: 2 番目", StringComparison.Ordinal))
            .And.Contain(message => message.StartsWith("[INFO] 終了処理: ウィンドウを閉じる（", StringComparison.Ordinal))
            .And.Contain(message => message.StartsWith("[INFO] 終了処理: ウィンドウを閉じた後の解放", StringComparison.Ordinal))
            .And.Contain(message => message.StartsWith("[INFO] 終了処理: 終了の要求が完了しました", StringComparison.Ordinal));
    }

    [Fact]
    public void RequestExit_ShouldReportTheStageThatNeverReturned()
    {
        List<string> logs = [];
        ManualTimeProvider time = new();
        using ExitDiagnostics diagnostics = new(
            message =>
            {
                logs.Add(message);
                return Task.CompletedTask;
            },
            time,
            () => "ウィンドウ 2 件");
        WindowLifecycleCoordinator coordinator = new(
            diagnostics,
            () => { },
            [("止まる資源", () => time.Timers[0].Fire())],
            () => { },
            () => { });

        coordinator.RequestExit();

        logs.Should().Contain(message => message.Contains("段階の状況: 終了の要求=資源を破棄: 止まる資源（進行中）。ウィンドウ 2 件", StringComparison.Ordinal));
    }

    [Fact]
    public void RequestExit_ShouldKeepReportingShutdownStartedWhileClosingTheWindow()
    {
        List<string> logs = [];
        ManualTimeProvider time = new();
        using ExitDiagnostics diagnostics = new(
            message =>
            {
                logs.Add(message);
                return Task.CompletedTask;
            },
            time,
            () => "状態");

        // Close() の中で Closed イベントが発生し、非同期の後始末が始まって、完了しないまま戻る
        WindowLifecycleCoordinator coordinator = new(
            diagnostics,
            () => { },
            [],
            () => diagnostics.Stage(ExitDiagnostics.ShutdownLane, "後始末: 購読"),
            () => { });

        coordinator.RequestExit();
        time.Timers[0].Fire();

        logs[^1].Should().Contain("段階の状況: 終了の要求=ウィンドウを閉じた後の解放（完了）、後始末=後始末: 購読（進行中）。");
    }

    private static WindowLifecycleCoordinator CreateCoordinator(List<string> actions, out List<string> logs)
    {
        List<string> written = [];
        logs = written;
        ExitDiagnostics diagnostics = new(
            message =>
            {
                written.Add(message);
                return Task.CompletedTask;
            },
            TimeProvider.System,
            () => "状態");
        return new WindowLifecycleCoordinator(
            diagnostics,
            () => actions.Add("unsubscribe"),
            [
                ("1 番目", () => actions.Add("dispose first")),
                ("2 番目", () => actions.Add("dispose second")),
            ],
            () => actions.Add("close"),
            () => actions.Add("release"));
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        public List<ManualTimer> Timers { get; } = [];

        public override System.Threading.ITimer CreateTimer(System.Threading.TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            ManualTimer timer = new(callback, state);
            Timers.Add(timer);
            return timer;
        }
    }

    private sealed class ManualTimer(System.Threading.TimerCallback callback, object? state) : System.Threading.ITimer
    {
        public void Fire() => callback(state);

        public bool Change(TimeSpan dueTime, TimeSpan period) => true;

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
