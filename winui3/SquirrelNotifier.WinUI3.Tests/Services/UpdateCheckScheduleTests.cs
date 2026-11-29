// <copyright file="UpdateCheckScheduleTests.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using FluentAssertions;
using SquirrelNotifier.WinUI3.Services;

namespace SquirrelNotifier.WinUI3.Tests.Services;

public sealed class UpdateCheckScheduleTests
{
    [Fact]
    public void Constructor_ShouldPollPeriodicallyWithoutImmediateRequest()
    {
        var time = new ScheduleTimeProvider();
        int requests = 0;

        using var schedule = new UpdateCheckSchedule(() => requests++, time);

        requests.Should().Be(0);
        time.DueTime.Should().Be(TimeSpan.FromMinutes(15));
        time.Period.Should().Be(TimeSpan.FromMinutes(15));
    }

    // 最初の確認の後は、6 時間が経過した最初の起床で依頼する。起床の回数ではなく時計で判定する
    [Theory]
    [InlineData(359, 1)]
    [InlineData(360, 2)]
    [InlineData(1440, 2)]
    public void Timer_ShouldRequestAgainOnlyAfterInterval(int elapsedMinutes, int expectedRequests)
    {
        var time = new ScheduleTimeProvider();
        int requests = 0;
        using var schedule = new UpdateCheckSchedule(() => requests++, time);
        time.Advance(TimeSpan.FromMinutes(15));

        time.Advance(TimeSpan.FromMinutes(elapsedMinutes));

        requests.Should().Be(expectedRequests);
    }

    [Fact]
    public void Dispose_ShouldStopTimer()
    {
        var time = new ScheduleTimeProvider();
        var schedule = new UpdateCheckSchedule(() => { }, time);

        schedule.Dispose();

        time.IsTimerDisposed.Should().BeTrue();
    }
}
