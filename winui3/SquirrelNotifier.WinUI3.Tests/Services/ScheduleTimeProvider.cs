// <copyright file="ScheduleTimeProvider.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

namespace SquirrelNotifier.WinUI3.Tests.Services;

/// <summary>時計を進めるとタイマーを 1 回起こす、定期確認のテスト用の時刻.</summary>
internal sealed class ScheduleTimeProvider : TimeProvider
{
    private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private ScheduleTimer? _timer;

    public TimeSpan DueTime { get; private set; }

    public TimeSpan Period { get; private set; }

    public bool IsTimerDisposed => _timer?.IsDisposed ?? false;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan elapsed)
    {
        _now += elapsed;
        _timer!.Callback(null);
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        DueTime = dueTime;
        Period = period;
        _timer = new ScheduleTimer(callback);
        return _timer;
    }

    private sealed class ScheduleTimer(TimerCallback callback) : ITimer
    {
        public TimerCallback Callback { get; } = callback;

        public bool IsDisposed { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period) => true;

        public void Dispose() => IsDisposed = true;

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
