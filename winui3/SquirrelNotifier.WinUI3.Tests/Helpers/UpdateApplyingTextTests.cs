// <copyright file="UpdateApplyingTextTests.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using FluentAssertions;
using SquirrelNotifier.WinUI3.Helpers;

namespace SquirrelNotifier.WinUI3.Tests.Helpers;

public sealed class UpdateApplyingTextTests
{
    [Theory]
    [InlineData(false, "0.27.1")]
    [InlineData(true, "0.27.1 - 更新を適用中")]
    public void FormatHeader_ShouldAppendStatusWhileApplying(bool isApplying, string expected)
    {
        UpdateApplyingText.FormatHeader("0.27.1", isApplying).Should().Be(expected);
    }
}
