// <copyright file="UpdateApplyProgressTextTests.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using FluentAssertions;
using SquirrelNotifier.WinUI3.Helpers;

namespace SquirrelNotifier.WinUI3.Tests.Helpers;

public sealed class UpdateApplyProgressTextTests
{
    [Theory]
    [InlineData(null, "0.27.1")]
    [InlineData(0, "0.27.1 - 更新を適用中（0%）")]
    [InlineData(100, "0.27.1 - 更新を適用中（100%）")]
    public void FormatHeader_ShouldAppendProgressWhileApplying(int? percent, string expected)
    {
        UpdateApplyProgressText.FormatHeader("0.27.1", percent).Should().Be(expected);
    }
}
