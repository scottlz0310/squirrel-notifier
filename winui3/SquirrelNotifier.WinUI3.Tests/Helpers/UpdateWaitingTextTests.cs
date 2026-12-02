// <copyright file="UpdateWaitingTextTests.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using FluentAssertions;
using SquirrelNotifier.WinUI3.Helpers;

namespace SquirrelNotifier.WinUI3.Tests.Helpers;

public sealed class UpdateWaitingTextTests
{
    private static readonly TimeSpan _minimumUptime = TimeSpan.FromSeconds(65);

    // 待つ理由（実行中のレビュー、起動からの経過）に応じて、本文と残り時間が変わる
    [Theory]
    [InlineData(true, 0, "実行中のレビューがなくなったら、更新して再起動します。それまで新しいレビューは開始しません。")]
    [InlineData(false, 0, "実行中のレビューがなくなったら、更新して再起動します。それまで新しいレビューは開始しません。")]
    [InlineData(false, 40, "アプリの起動から 65 秒がたつまで（あと約 40 秒）待ってから、更新して再起動します。起動して間もないアプリは、Windows が再起動しないためです。それまで新しいレビューは開始しません。")]
    [InlineData(true, 40, "実行中のレビューがなくなり、かつ、アプリの起動から 65 秒がたったら（あと約 40 秒）、更新して再起動します。起動して間もないアプリは、Windows が再起動しないためです。それまで新しいレビューは開始しません。")]
    public void Format_ShouldExplainWhyApplyWaits(bool isReviewActive, int remainingSeconds, string expected)
    {
        UpdateWaitingText.Format(isReviewActive, TimeSpan.FromSeconds(remainingSeconds), _minimumUptime).Should().Be(expected);
    }

    // 秒未満は切り上げる。「あと約 0 秒」と表示して、待機が残っているのに終わったように見せない
    [Theory]
    [InlineData(0.2, 1)]
    [InlineData(1.0, 1)]
    [InlineData(1.1, 2)]
    [InlineData(64.5, 65)]
    public void Format_ShouldRoundRemainingTimeUp(double remainingSeconds, int expectedSeconds)
    {
        string message = UpdateWaitingText.Format(false, TimeSpan.FromSeconds(remainingSeconds), _minimumUptime);

        message.Should().Contain($"あと約 {expectedSeconds} 秒");
    }
}
