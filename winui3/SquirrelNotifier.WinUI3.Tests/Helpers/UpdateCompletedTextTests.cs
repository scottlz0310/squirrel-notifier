// <copyright file="UpdateCompletedTextTests.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using FluentAssertions;
using SquirrelNotifier.WinUI3.Helpers;

namespace SquirrelNotifier.WinUI3.Tests.Helpers;

public sealed class UpdateCompletedTextTests
{
    [Theory]
    [InlineData(null, "0.30.0", null)]
    [InlineData("0.30.0", "0.30.0", null)]
    [InlineData("0.29.0", "0.30.0", "バージョン 0.29.0 から 0.30.0 に更新しました。")]
    public void FormatMessage_ShouldDescribeOnlyAppliedUpdates(string? updatedFrom, string currentVersion, string? expected)
    {
        UpdateCompletedText.FormatMessage(updatedFrom, currentVersion).Should().Be(expected);
    }
}
