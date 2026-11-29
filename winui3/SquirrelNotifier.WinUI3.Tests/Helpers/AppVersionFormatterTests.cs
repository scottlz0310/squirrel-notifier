// <copyright file="AppVersionFormatterTests.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using FluentAssertions;
using SquirrelNotifier.WinUI3.Helpers;

namespace SquirrelNotifier.WinUI3.Tests.Helpers;

public sealed class AppVersionFormatterTests
{
    [Theory]
    [InlineData("0.26.1.0", "0.26.1")]
    [InlineData("0.26.1", "0.26.1")]
    [InlineData("0.26.1.5", "0.26.1.5")]
    public void Format_ShouldDropOnlyZeroRevision(string version, string expected)
    {
        AppVersionFormatter.Format(new Version(version)).Should().Be(expected);
    }
}
