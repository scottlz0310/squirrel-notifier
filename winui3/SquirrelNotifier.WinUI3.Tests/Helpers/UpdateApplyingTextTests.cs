// <copyright file="UpdateApplyingTextTests.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using FluentAssertions;
using SquirrelNotifier.WinUI3.Helpers;
using SquirrelNotifier.WinUI3.Models;

namespace SquirrelNotifier.WinUI3.Tests.Helpers;

public sealed class UpdateApplyingTextTests
{
    [Theory]
    [InlineData("Idle", "0.27.1")]
    [InlineData("Downloading", "0.27.1 - 更新をダウンロード中")]
    [InlineData("Registering", "0.27.1 - 更新を登録中")]
    public void FormatHeader_ShouldAppendStageWhileApplying(string stage, string expected)
    {
        UpdateApplyingText.FormatHeader("0.27.1", Enum.Parse<UpdateApplyStage>(stage)).Should().Be(expected);
    }

    [Theory]
    [InlineData("Idle", null)]
    [InlineData("Downloading", "更新をダウンロード中")]
    [InlineData("Registering", "更新を登録中")]
    public void FormatStatus_ShouldDescribeStage(string stage, string? expected)
    {
        UpdateApplyingText.FormatStatus(Enum.Parse<UpdateApplyStage>(stage)).Should().Be(expected);
    }
}
