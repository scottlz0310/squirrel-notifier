// <copyright file="AppShutdownSequenceTests.cs" company="PlaceholderCompany">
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

public sealed class AppShutdownSequenceTests
{
    private readonly List<string> _events = [];

    [Fact]
    public async Task RunAsync_ShouldRecordEachStageBeforeRunningItAndCompleteAtTheEnd()
    {
        using ExitDiagnostics diagnostics = CreateDiagnostics();
        AppShutdownSequence sequence = new(
            diagnostics,
            [
                ("A", () => Record("run A")),
                ("B", () => Record("run B")),
            ]);

        await sequence.RunAsync();

        _events.Should().Equal(
            "[INFO] 終了処理を始めます: 後始末: A（開始の記録なし）",
            "run A",
            "[INFO] 終了処理: 後始末: B（要求から 0.0 秒）",
            "run B",
            "[INFO] 終了処理: 後始末が完了しました（要求から 0.0 秒）");
    }

    [Fact]
    public async Task Synchronous_ShouldRunTheActionWhenTheStageIsInvoked()
    {
        int calls = 0;
        Func<Task> stage = AppShutdownSequence.Synchronous(() => calls++);

        calls.Should().Be(0);
        await stage();

        calls.Should().Be(1);
    }

    [Fact]
    public async Task RunAsync_ShouldStopAtTheFailedStageAndPropagateTheException()
    {
        using ExitDiagnostics diagnostics = CreateDiagnostics();
        AppShutdownSequence sequence = new(
            diagnostics,
            [
                ("A", () => throw new InvalidOperationException("失敗")),
                ("B", () => Record("run B")),
            ]);

        Func<Task> act = sequence.RunAsync;

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("失敗");
        _events.Should().NotContain("run B");
        _events.Should().NotContain(message => message.Contains("後始末が完了しました", StringComparison.Ordinal));
    }

    private ExitDiagnostics CreateDiagnostics()
    {
        return new ExitDiagnostics(
            message =>
            {
                _events.Add(message);
                return Task.CompletedTask;
            },
            new FixedTimeProvider(),
            () => "状態");
    }

    private Task Record(string name)
    {
        _events.Add(name);
        return Task.CompletedTask;
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 2, 0, 0, 0, TimeSpan.Zero);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) => new NoOpTimer();
    }

    private sealed class NoOpTimer : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period) => true;

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
