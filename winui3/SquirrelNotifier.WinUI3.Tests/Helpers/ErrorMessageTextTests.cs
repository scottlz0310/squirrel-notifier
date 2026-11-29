// <copyright file="ErrorMessageTextTests.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using FluentAssertions;
using SquirrelNotifier.WinUI3.Helpers;

namespace SquirrelNotifier.WinUI3.Tests.Helpers;

public sealed class ErrorMessageTextTests
{
    [Theory]
    [InlineData("見つかりません (404)。\r\n\r\n見つかりません (404)。\r\n", "見つかりません (404)。")]
    [InlineData("一行目\r\n二行目\n一行目", "一行目 二行目")]
    [InlineData("  前後の空白  ", "前後の空白")]
    [InlineData("改行なし", "改行なし")]
    [InlineData("", "")]
    public void Collapse_ShouldJoinDistinctLines(string message, string expected)
    {
        ErrorMessageText.Collapse(message).Should().Be(expected);
    }
}
