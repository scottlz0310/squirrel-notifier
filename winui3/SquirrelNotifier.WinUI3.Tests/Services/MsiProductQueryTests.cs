// <copyright file="MsiProductQueryTests.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using FluentAssertions;
using SquirrelNotifier.WinUI3.Services;
using Xunit;

namespace SquirrelNotifier.WinUI3.Tests.Services;

public class MsiProductQueryTests
{
    [Theory]
    [InlineData(0u, true)]
    [InlineData(259u, false)]
    public void IsInstalled_ShouldInterpretEnumerationResult(uint enumerationResult, bool expected)
    {
        string? queried = null;

        bool result = MsiProductQuery.IsInstalled(upgradeCode =>
        {
            queried = upgradeCode;
            return enumerationResult;
        });

        result.Should().Be(expected);
        queried.Should().Be(MsiProductQuery.UpgradeCode);
    }

    [Theory]
    [InlineData(87u)]
    [InlineData(1610u)]
    public void IsInstalled_ShouldThrowWithErrorCodeWhenQueryFails(uint enumerationResult)
    {
        Action query = () => MsiProductQuery.IsInstalled(_ => enumerationResult);

        query.Should().Throw<InvalidOperationException>().WithMessage($"*{enumerationResult}*");
    }

    [Fact]
    public void IsInstalled_ShouldQueryWindowsInstaller()
    {
        // 結果は実行する環境に依存するため、Windows Installer の呼び出しが成立することだけを確認する
        Action query = () => MsiProductQuery.IsInstalled();

        query.Should().NotThrow();
    }
}
