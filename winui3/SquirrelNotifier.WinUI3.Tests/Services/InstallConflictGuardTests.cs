// <copyright file="InstallConflictGuardTests.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using FluentAssertions;
using SquirrelNotifier.WinUI3.Services;
using Xunit;

namespace SquirrelNotifier.WinUI3.Tests.Services;

public class InstallConflictGuardTests
{
    private readonly List<string> _openedUris = [];
    private readonly List<string> _logs = [];
    private int _queries;
    private int _prompts;

    [Theory]
    [InlineData(false, false, 0)]
    [InlineData(false, true, 0)]
    [InlineData(true, false, 1)]
    public void ShouldExit_ShouldContinueStartupWithoutConflict(bool hasPackageIdentity, bool isMsiInstalled, int expectedQueries)
    {
        // MSI 版は MSI 版の有無を調べずに起動する
        bool result = Run(hasPackageIdentity, isMsiInstalled, openChosen: true);

        result.Should().BeFalse();
        _queries.Should().Be(expectedQueries);
        _prompts.Should().Be(0);
        _openedUris.Should().BeEmpty();
        _logs.Should().BeEmpty();
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void ShouldExit_ShouldStopPackagedStartupWhenMsiIsInstalled(bool openChosen, int expectedOpens)
    {
        bool result = Run(hasPackageIdentity: true, isMsiInstalled: true, openChosen);

        result.Should().BeTrue();
        _prompts.Should().Be(1);
        _openedUris.Should().Equal(Enumerable.Repeat(InstallConflictGuard.InstalledAppsUri, expectedOpens));
        _logs.Should().ContainSingle().Which.Should().Contain("MSI 版がインストールされているため");
    }

    private bool Run(bool hasPackageIdentity, bool isMsiInstalled, bool openChosen)
        => InstallConflictGuard.ShouldExit(
            hasPackageIdentity,
            () =>
            {
                _queries++;
                return isMsiInstalled;
            },
            () =>
            {
                _prompts++;
                return openChosen;
            },
            _openedUris.Add,
            _logs.Add);
}
