// <copyright file="UpdateRestartArgumentsTests.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using FluentAssertions;
using SquirrelNotifier.WinUI3.Helpers;

namespace SquirrelNotifier.WinUI3.Tests.Helpers;

public sealed class UpdateRestartArgumentsTests
{
    [Theory]
    [InlineData(true, "0.29.0", "--updated-from=0.29.0")]
    [InlineData(false, "0.29.0", "--tray --updated-from=0.29.0")]
    public void Build_ShouldCarryVersionAndKeepTrayResidency(bool wasWindowVisible, string version, string expected)
    {
        UpdateRestartArguments.Build(wasWindowVisible, version).Should().Be(expected);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Build_ShouldRejectBlankVersion(string version)
    {
        Action build = () => UpdateRestartArguments.Build(true, version);

        build.Should().Throw<ArgumentException>();
    }

    // 再起動で受け取る引数は、Environment.GetCommandLineArgs() と同じく、実行ファイルのパスが先頭に付く
    [Theory]
    [InlineData(new string[] { }, null)]
    [InlineData(new[] { "app.exe" }, null)]
    [InlineData(new[] { "app.exe", "--tray" }, null)]
    [InlineData(new[] { "app.exe", "--updated-from=" }, null)]
    [InlineData(new[] { "app.exe", "--updated-from=0.29.0" }, "0.29.0")]
    [InlineData(new[] { "app.exe", "--tray", "--updated-from=0.29.0" }, "0.29.0")]
    [InlineData(new[] { "app.exe", "--UPDATED-FROM=0.29.0" }, null)]
    public void GetUpdatedFrom_ShouldReadVersionOnlyFromTheArgument(string[] commandLineArgs, string? expected)
    {
        UpdateRestartArguments.GetUpdatedFrom(commandLineArgs).Should().Be(expected);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GetUpdatedFrom_ShouldReadWhatBuildProduced(bool wasWindowVisible)
    {
        string[] args = ["app.exe", .. UpdateRestartArguments.Build(wasWindowVisible, "0.29.0").Split(' ')];

        UpdateRestartArguments.GetUpdatedFrom(args).Should().Be("0.29.0");
        LaunchWindowPolicy.ShouldShowWindow(args, Microsoft.Windows.AppLifecycle.ExtendedActivationKind.Launch)
            .Should().Be(wasWindowVisible);
    }
}
