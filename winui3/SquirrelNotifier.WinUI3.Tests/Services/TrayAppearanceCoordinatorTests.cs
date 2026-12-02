// <copyright file="TrayAppearanceCoordinatorTests.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using FluentAssertions;
using SquirrelNotifier.WinUI3.Models;
using SquirrelNotifier.WinUI3.Services;

namespace SquirrelNotifier.WinUI3.Tests.Services;

public sealed class TrayAppearanceCoordinatorTests
{
    private readonly List<string> _icons = [];
    private readonly List<string> _tooltips = [];

    [Theory]
    [InlineData("squirrel-notifier.ico", "Squirrel Notifier", "squirrel-notifier-update.ico", "Squirrel Notifier - 更新があります（0.26.4）")]
    [InlineData(
        "squirrel-notifier-error.ico",
        "Squirrel Notifier - Error: 接続できません",
        "squirrel-notifier-error-update.ico",
        "Squirrel Notifier - 更新があります（0.26.4） - Error: 接続できません")]
    public void ApplyAvailableVersion_ShouldMarkCurrentAppearanceAndRestoreIt(
        string icon, string tooltip, string markedIcon, string markedTooltip)
    {
        TrayAppearanceCoordinator coordinator = Create();
        coordinator.ApplySubscription(icon, tooltip);

        coordinator.ApplyAvailableVersion("0.26.4");

        _icons[^1].Should().Be(markedIcon);
        _tooltips[^1].Should().Be(markedTooltip);

        coordinator.ApplyAvailableVersion(null);

        _icons[^1].Should().Be(icon);
        _tooltips[^1].Should().Be(tooltip);
    }

    // 印を付けた後に購読状態が変わっても、印は残る
    [Fact]
    public void ApplySubscription_ShouldKeepMark()
    {
        TrayAppearanceCoordinator coordinator = Create();
        coordinator.ApplyAvailableVersion("0.26.4");
        _icons[^1].Should().Be("squirrel-notifier-update.ico");

        coordinator.ApplySubscription("squirrel-notifier-error.ico", "Squirrel Notifier - Error: x");

        _icons[^1].Should().Be("squirrel-notifier-error-update.ico");
        _tooltips[^1].Should().Be("Squirrel Notifier - 更新があります（0.26.4） - Error: x");
    }

    [Theory]
    [InlineData("Downloading", "更新をダウンロード中")]
    [InlineData("Registering", "更新を登録中")]
    public void ApplyUpdateInProgress_ShouldShowStatusInsteadOfAvailabilityAndRestoreIt(string stage, string status)
    {
        TrayAppearanceCoordinator coordinator = Create();
        coordinator.ApplySubscription("squirrel-notifier.ico", "Squirrel Notifier");
        coordinator.ApplyAvailableVersion("0.27.1");

        coordinator.ApplyUpdateInProgress(Enum.Parse<UpdateApplyStage>(stage));

        _icons[^1].Should().Be("squirrel-notifier-update.ico");
        _tooltips[^1].Should().Be($"Squirrel Notifier - {status}");

        // 適用中に購読状態が変わっても、適用中の表示を保つ
        coordinator.ApplySubscription("squirrel-notifier-error.ico", "Squirrel Notifier - Error: x");
        _tooltips[^1].Should().Be($"Squirrel Notifier - {status} - Error: x");

        coordinator.ApplyUpdateInProgress(UpdateApplyStage.Idle);

        _tooltips[^1].Should().Be("Squirrel Notifier - 更新があります（0.27.1） - Error: x");
    }

    // 組み立てるファイル名のアイコンが配布物に含まれる
    [Theory]
    [InlineData("squirrel-notifier.ico")]
    [InlineData("squirrel-notifier-error.ico")]
    [InlineData("squirrel-notifier-update.ico")]
    [InlineData("squirrel-notifier-error-update.ico")]
    public void Icons_ShouldBeCopiedToOutput(string fileName)
    {
        File.Exists(Path.Combine(AppContext.BaseDirectory, "Assets", fileName)).Should().BeTrue();
    }

    private TrayAppearanceCoordinator Create() => new(_icons.Add, _tooltips.Add);
}
