// <copyright file="UpdateCheckSchedule.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

namespace SquirrelNotifier.WinUI3.Services;

/// <summary>
/// 常駐中の定期的な更新確認の時期を決める（#569）。
/// .NET のタイマーはスリープ中の時間を数えないため、短い間隔で起きて、時計の経過で時期を判定する.
/// </summary>
internal sealed class UpdateCheckSchedule : IDisposable
{
    internal static readonly TimeSpan Interval = TimeSpan.FromHours(6);

    // 最初の確認は起動からこの時間の後。ログオン直後のネットワークの準備前に確認しない
    internal static readonly TimeSpan PollingPeriod = TimeSpan.FromMinutes(15);

    private readonly Action _requestCheck;
    private readonly TimeProvider _timeProvider;
    private readonly ITimer _timer;
    private DateTimeOffset? _lastRequestedAt;

    /// <summary>Initializes a new instance of the <see cref="UpdateCheckSchedule"/> class.</summary>
    /// <param name="requestCheck">確認の依頼先。タイマーのスレッドから呼ぶ.</param>
    /// <param name="timeProvider">時計とタイマーの提供元.</param>
    public UpdateCheckSchedule(Action requestCheck, TimeProvider timeProvider)
    {
        _requestCheck = requestCheck;
        _timeProvider = timeProvider;
        _timer = timeProvider.CreateTimer(_ => RequestIfDue(), null, PollingPeriod, PollingPeriod);
    }

    public void Dispose() => _timer.Dispose();

    private void RequestIfDue()
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (now - _lastRequestedAt < Interval)
        {
            return;
        }

        _lastRequestedAt = now;
        _requestCheck();
    }
}
