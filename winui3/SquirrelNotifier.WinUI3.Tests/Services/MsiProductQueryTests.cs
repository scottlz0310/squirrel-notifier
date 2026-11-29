// <copyright file="MsiProductQueryTests.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using FluentAssertions;
using SquirrelNotifier.WinUI3.Services;
using Xunit;

namespace SquirrelNotifier.WinUI3.Tests.Services;

public class MsiProductQueryTests
{
    private const uint _errorNoMoreItems = 259;

    [Theory]
    [InlineData(new int[0], false)]
    [InlineData(new[] { 5 }, true)]
    [InlineData(new[] { 1 }, false)] // 広告登録だけ
    [InlineData(new[] { 2 }, false)] // 別の利用者に導入されている
    [InlineData(new[] { -1 }, false)] // 不明
    [InlineData(new[] { 1, 5 }, true)]
    public void IsInstalled_ShouldCountOnlyProductsInstalledForCurrentUser(int[] productStates, bool expected)
    {
        List<string> upgradeCodes = [];

        bool result = MsiProductQuery.IsInstalled(
            (upgradeCode, index) =>
            {
                upgradeCodes.Add(upgradeCode);
                return index < productStates.Length ? (0u, $"product-{index}") : (_errorNoMoreItems, string.Empty);
            },
            productCode => productStates[int.Parse(productCode["product-".Length..], System.Globalization.CultureInfo.InvariantCulture)]);

        result.Should().Be(expected);
        upgradeCodes.Should().NotBeEmpty().And.OnlyContain(code => code == MsiProductQuery.UpgradeCode);
    }

    [Theory]
    [InlineData(87u)]
    [InlineData(1610u)]
    public void IsInstalled_ShouldThrowWithErrorCodeWhenEnumerationFails(uint enumerationResult)
    {
        Action query = () => MsiProductQuery.IsInstalled((_, _) => (enumerationResult, string.Empty), _ => 5);

        query.Should().Throw<InvalidOperationException>().WithMessage($"*{enumerationResult}*");
    }

    [Fact]
    public void IsInstalled_ShouldThrowWhenProductStateQueryRejectsProductCode()
    {
        Action query = () => MsiProductQuery.IsInstalled((_, _) => (0u, "broken"), _ => -2);

        query.Should().Throw<InvalidOperationException>().WithMessage("*MsiQueryProductState*");
    }

    [Fact]
    public void IsInstalled_ShouldQueryWindowsInstaller()
    {
        // 結果は実行する環境に依存するため、Windows Installer の呼び出しが成立することだけを確認する
        Action query = () => MsiProductQuery.IsInstalled();

        query.Should().NotThrow();
    }
}
