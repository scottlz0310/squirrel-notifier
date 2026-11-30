// <copyright file="AutoPauseInfoBarFormatterTests.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using FluentAssertions;
using SquirrelNotifier.WinUI3.Helpers;
using SquirrelNotifier.WinUI3.Services;

namespace SquirrelNotifier.WinUI3.Tests.Helpers;

public sealed class AutoPauseInfoBarFormatterTests
{
    private static readonly DateTimeOffset _observedAt = new(2026, 9, 7, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void BuildPausedMessage_ShouldReturnNull_WhenNothingIsPaused()
    {
        AutoPauseInfoBarFormatter.BuildPausedMessage([]).Should().BeNull();
    }

    [Fact]
    public void BuildPausedMessage_ShouldListEveryPausedAgentAndReleaseCondition()
    {
        string? message = AutoPauseInfoBarFormatter.BuildPausedMessage(
            [CreatePausedLimit("claude-code", 96), CreatePausedLimit("codex", 99)]);

        message.Should().NotBeNull();
        message!.Should().Contain("96%").And.Contain("99%");
        message.Split(Environment.NewLine).Should().HaveCount(3);
        message.Should().EndWith("fresh なレートリミット情報で使用率 95% 未満を確認すると自動解除されます。");
    }

    [Theory]
    [InlineData("claude-code", 96)]
    [InlineData("codex", 99)]
    public void BuildAgentPausedMessage_ShouldDescribeOnlyTheGivenAgent(string agentId, double usedPercentage)
    {
        AutoPausedLimit[] limits = [CreatePausedLimit("claude-code", 96), CreatePausedLimit("codex", 99)];
        string reason = CreatePausedLimit(agentId, usedPercentage).BuildReasonText();

        string? message = AutoPauseInfoBarFormatter.BuildAgentPausedMessage(limits, agentId);

        message.Should().Be($"{reason}。fresh なレートリミット情報で使用率 95% 未満を確認すると自動解除されます。");
    }

    [Theory]
    [InlineData("agy")]
    [InlineData(null)]
    public void BuildAgentPausedMessage_ShouldReturnNull_WhenTheAgentIsNotPaused(string? agentId)
    {
        AutoPauseInfoBarFormatter.BuildAgentPausedMessage([CreatePausedLimit("codex", 99)], agentId)
            .Should().BeNull();
    }

    [Fact]
    public void BuildOverrideConfirmationMessage_ShouldExplainReasonReleaseAndOverride()
    {
        AutoPausedLimit limit = CreatePausedLimit("codex", 99);

        string message = AutoPauseInfoBarFormatter.BuildOverrideConfirmationMessage(limit);

        message.Should().Be(
            $"{limit.BuildReasonText()}\n\n"
            + "新規エージェント起動を停止しています。fresh なレートリミット情報で使用率 95% 未満を確認すると自動解除されます。\n"
            + "「今回だけ起動を強行」を選ぶと Paused 状態を維持したままこの 1 回のみ起動します。");
    }

    [Fact]
    public void BuildNotApplicableMessage_ShouldExplainTheCustomCommandMismatchWithEveryPreset()
    {
        string? message = AutoPauseInfoBarFormatter.BuildNotApplicableMessage(null, "codex");

        message.Should().Be(
            "reviewer ランチャーは Auto-Pause の対象外です。"
            + "レートリミットが危険水域でも新規起動は停止されません。"
            + "「カスタム」設定のコマンドが、プリセットのコマンド名（claude / codex / agy / copilot）と一致しないためです。");
    }

    [Theory]
    [InlineData("claude-code", "agy", null)]
    [InlineData(null, "agy", "reviewer")]
    [InlineData("claude-code", null, "reviewed")]
    [InlineData(null, null, "reviewer、reviewed")]
    public void BuildNotApplicableMessage_ShouldNameOnlyUnprotectedSlots(
        string? reviewerAgentId,
        string? reviewedAgentId,
        string? expectedSlotNames)
    {
        string? message = AutoPauseInfoBarFormatter.BuildNotApplicableMessage(reviewerAgentId, reviewedAgentId);

        if (expectedSlotNames is null)
        {
            message.Should().BeNull();
            return;
        }

        message.Should().StartWith($"{expectedSlotNames} ランチャーは Auto-Pause の対象外です。");
    }

    private static AutoPausedLimit CreatePausedLimit(string agentId, double usedPercentage)
        => new(agentId, "five-hour", "5時間枠", usedPercentage, _observedAt.AddHours(5), _observedAt);
}
