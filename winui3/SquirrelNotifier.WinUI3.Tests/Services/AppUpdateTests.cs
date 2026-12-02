// <copyright file="AppUpdateTests.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using System.Net;
using FluentAssertions;
using Moq;
using SquirrelNotifier.WinUI3.Models;
using SquirrelNotifier.WinUI3.Services;

namespace SquirrelNotifier.WinUI3.Tests.Services;

public sealed class AppUpdateTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"AppUpdateTests_{Guid.NewGuid()}");
    private readonly PendingReviewStartQueue _queue = new();
    private readonly List<string> _operations = [];
    private readonly List<UpdateDialogPresentation> _dialogs = [];
    private SubscriptionState _subscriptionState = SubscriptionState.Running;
    private readonly List<UpdateNotice> _notices = [];
    private readonly List<UpdateNotice> _updatedNotices = [];
    private readonly List<string?> _availableVersions = [];
    private readonly List<ReviewEvent> _processing = [];
    private readonly List<UpdateApplyStage> _applying = [];
    private int _applyingNotices;
    private bool _isWindowVisible;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Check_ShouldOpenReleasePageWithoutAppInstaller(bool isPackaged)
    {
        // パッケージ化していない場合（MSI）と、.appinstaller 以外で導入した場合
        Mock<IPackageUpdateAccessor>? accessor = isPackaged ? new Mock<IPackageUpdateAccessor>() : null;
        accessor?.SetupGet(a => a.CurrentVersion).Returns(new Version(1, 0, 0, 0));
        using AppUpdate update = Create(accessor?.Object, "{\"tag_name\":\"v99.0.0\",\"html_url\":\"https://example.com/r\"}");

        await update.Check.CheckAsync(true, ShowAndCloseAsync);

        _dialogs.Should().ContainSingle().Which.PrimaryButtonText.Should().Be("ダウンロード");
        update.IsApplyPending.Should().BeFalse();
        await update.TryApplyAsync();
    }

    [Theory]
    [InlineData(true, "--updated-from=1.0.0")]
    [InlineData(false, "--tray --updated-from=1.0.0")]
    public async Task Check_ShouldApplyAppInstallerUpdateAndCarryHeldReviews(bool isWindowVisible, string restartArguments)
    {
        _isWindowVisible = isWindowVisible;
        var held = new ReviewEvent { EventId = "held", Repository = "owner/repo", PrNumber = 1 };
        _queue.AddOrReplace(held);
        _processing.Add(held);
        _processing.Add(new ReviewEvent { EventId = "checking", Repository = "owner/repo", PrNumber = 2 });
        var processExit = new TaskCompletionSource();
        Mock<IPackageUpdateAccessor> accessor = CreateAccessor();
        accessor.Setup(a => a.ApplyAsync(It.IsAny<Uri>(), It.IsAny<string>(), It.IsAny<Action<int>>())).Returns(() =>
        {
            _operations.Add("apply");
            return processExit.Task;
        });
        using AppUpdate update = Create(accessor.Object, "<AppInstaller><MainPackage Version=\"2.0.0.0\" /></AppInstaller>");

        Task check = update.Check.CheckAsync(true, dialog =>
        {
            _dialogs.Add(dialog);
            return Task.FromResult(UpdateDialogAction.Accept);
        });
        await WaitUntilAsync(() => _operations.Contains("apply"));

        check.IsCompleted.Should().BeFalse();
        update.IsApplyPending.Should().BeTrue();
        _dialogs.Should().ContainSingle().Which.PrimaryButtonText.Should().Be("更新して再起動");
        _operations.Should().Equal("suspend", "apply");
        accessor.Verify(a => a.ApplyAsync(It.IsAny<Uri>(), restartArguments, It.IsAny<Action<int>>()), Times.Once);
        update.TakeCarriedReviews().Select(reviewEvent => reviewEvent.EventId).Should().Equal("held", "checking");
        _applyingNotices.Should().Be(1);
        _applying.Should().Equal(UpdateApplyStage.Downloading);
    }

    [Theory]
    [InlineData("Running", true)]
    [InlineData("Starting", true)]
    [InlineData("Error", true)]
    [InlineData("Stopped", false)]
    [InlineData("Stopping", false)]
    public async Task Check_ShouldRestoreSubscriptionWhenApplyFails(string state, bool expectsRestart)
    {
        _subscriptionState = Enum.Parse<SubscriptionState>(state);
        _queue.AddOrReplace(new ReviewEvent { EventId = "held", Repository = "owner/repo", PrNumber = 1 });
        Mock<IPackageUpdateAccessor> accessor = CreateAccessor();
        accessor.Setup(a => a.ApplyAsync(It.IsAny<Uri>(), It.IsAny<string>(), It.IsAny<Action<int>>()))
            .ThrowsAsync(new InvalidOperationException("登録に失敗"));
        using AppUpdate update = Create(accessor.Object, "<AppInstaller><MainPackage Version=\"2.0.0.0\" /></AppInstaller>");

        await update.Check.CheckAsync(true, _ => Task.FromResult(UpdateDialogAction.Accept));

        List<string> expected = expectsRestart
            ? ["suspend", "resume", "start", "failure:登録に失敗", "reevaluate"]
            : ["suspend", "resume", "failure:登録に失敗", "reevaluate"];
        _operations.Should().Equal(expected);
        update.IsApplyPending.Should().BeFalse();
        update.TakeCarriedReviews().Should().BeEmpty();
    }

    [Fact]
    public async Task Check_ShouldRestoreSubscriptionEvenWhenCarryOverCannotBeDeleted()
    {
        _queue.AddOrReplace(new ReviewEvent { EventId = "held", Repository = "owner/repo", PrNumber = 1 });
        FileStream? lockedFile = null;
        Mock<IPackageUpdateAccessor> accessor = CreateAccessor();
        accessor.Setup(a => a.ApplyAsync(It.IsAny<Uri>(), It.IsAny<string>(), It.IsAny<Action<int>>())).Returns(() =>
        {
            // 削除を許さない共有モードで開いたままにして、復旧時の削除を失敗させる
            lockedFile = new FileStream(Path.Combine(_directory, "update-carryover.json"), FileMode.Open, FileAccess.Read, FileShare.Read);
            return Task.FromException(new InvalidOperationException("登録に失敗"));
        });
        using AppUpdate update = Create(accessor.Object, "<AppInstaller><MainPackage Version=\"2.0.0.0\" /></AppInstaller>");

        try
        {
            await update.Check.CheckAsync(true, _ => Task.FromResult(UpdateDialogAction.Accept));
        }
        finally
        {
            lockedFile?.Dispose();
        }

        _operations.Should().HaveCount(5);
        _operations.Take(3).Should().Equal("suspend", "resume", "start");
        _operations[3].Should().StartWith("failure:登録に失敗").And.Contain("適用前の状態へ戻す処理にも失敗しました");
        _operations[4].Should().Be("reevaluate");
        update.IsApplyPending.Should().BeFalse();

        // 削除できなかった引き継ぎは、次の起動で処理しない
        update.TakeCarriedReviews().Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CheckInBackgroundAsync_ShouldNotifyAfterScheduleRequestsCheck(bool usesAppInstaller)
    {
        var time = new ScheduleTimeProvider();
        using AppUpdate update = Create(
            usesAppInstaller ? CreateAccessor().Object : null,
            usesAppInstaller
                ? "<AppInstaller><MainPackage Version=\"2.0.0.0\" /></AppInstaller>"
                : "{\"tag_name\":\"v99.0.0\",\"html_url\":\"https://example.com/r\"}",
            time);

        time.Advance(TimeSpan.FromMinutes(15));

        _operations.Should().Equal("background-check");
        await update.CheckInBackgroundAsync();
        string latest = usesAppInstaller ? "2.0.0" : "99.0.0";
        _notices.Should().ContainSingle().Which.Message.Should().Contain(latest);
        _availableVersions.Should().Equal(latest);
    }

    // パッケージ版はパッケージの版、それ以外は実行ファイルの版を表示する
    [Theory]
    [InlineData(null, "1.0.0")]
    [InlineData("3.4.5.0", "3.4.5")]
    public void CurrentVersionText_ShouldShowRunningVersion(string? packageVersion, string expected)
    {
        Mock<IPackageUpdateAccessor>? accessor = null;
        if (packageVersion is not null)
        {
            accessor = CreateAccessor();
            accessor.SetupGet(a => a.CurrentVersion).Returns(new Version(packageVersion));
        }

        using AppUpdate update = Create(accessor?.Object, string.Empty);

        update.CurrentVersionText.Should().Be(expected);
    }

    // 直接導入した MSIX は、パッケージの版がアセンブリの版と違っていても、見出し・ダイアログ・判定がそろう
    [Theory]
    [InlineData("v3.4.5", "最新バージョン 3.4.5 を利用中です。")]
    [InlineData("v3.4.6", "現在 3.4.5 → 最新 3.4.6")]
    public async Task Check_ShouldCompareReleaseWithPackageVersion(string tag, string expected)
    {
        Mock<IPackageUpdateAccessor> accessor = new();
        accessor.SetupGet(a => a.CurrentVersion).Returns(new Version(3, 4, 5, 0));
        using AppUpdate update = Create(accessor.Object, $"{{\"tag_name\":\"{tag}\",\"html_url\":\"https://example.com/r\"}}");

        await update.Check.CheckAsync(true, ShowAndCloseAsync);

        update.CurrentVersionText.Should().Be("3.4.5");
        _dialogs.Should().ContainSingle().Which.Message.Should().Contain(expected);
    }

    // 更新を適用して再起動した新版だけが、更新が終わったことを通知する。適用されていない（版が同じ）場合は通知しない
    [Theory]
    [InlineData("", false)]
    [InlineData("--tray", false)]
    [InlineData("--updated-from=", false)]
    [InlineData("--updated-from=3.4.5", false)]
    [InlineData("--updated-from=3.4.4", true)]
    [InlineData("--tray --updated-from=3.4.4", true)]
    public void NotifyIfUpdated_ShouldNotifyOnlyAfterVersionChanged(string commandLine, bool expectsNotice)
    {
        Mock<IPackageUpdateAccessor> accessor = CreateAccessor();
        accessor.SetupGet(a => a.CurrentVersion).Returns(new Version(3, 4, 5, 0));
        using AppUpdate update = Create(accessor.Object, string.Empty);
        string[] args = commandLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        update.NotifyIfUpdated(args);

        if (expectsNotice)
        {
            _updatedNotices.Should().ContainSingle().Which.Should().Be(
                new UpdateNotice("更新が完了しました", "バージョン 3.4.4 から 3.4.5 に更新しました。"));
        }
        else
        {
            _updatedNotices.Should().BeEmpty();
        }
    }

    [Fact]
    public void TakeCarriedReviews_ShouldLogUnreadableFile()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, "update-carryover.json"), "broken");
        using AppUpdate update = Create(null, string.Empty);

        update.TakeCarriedReviews().Should().BeEmpty();
    }

    [Fact]
    public void Constructor_ShouldCreateOwnClientForAppInstaller()
    {
        var settings = new SettingsService(_directory, pnpmBinDir: string.Empty);
        var logging = new LoggingService(_directory);
        using var gitHub = new AutoUpdateService(logging);

        using var update = new AppUpdate(CreateAccessor().Object, gitHub, settings, logging, Mock.Of<IUrlOpener>(), CreateHost());

        update.IsApplyPending.Should().BeFalse();
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private static Mock<IPackageUpdateAccessor> CreateAccessor()
    {
        var accessor = new Mock<IPackageUpdateAccessor>();
        accessor.SetupGet(a => a.AppInstallerUri).Returns(new Uri("https://example.com/app.appinstaller"));
        accessor.SetupGet(a => a.CurrentVersion).Returns(new Version(1, 0, 0, 0));
        return accessor;
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!condition())
        {
            await Task.Delay(10, timeout.Token);
        }
    }

    private AppUpdateHost CreateHost()
        => new(
            () => false,
            _queue,
            new UpdateCarryOverStore(_directory),
            () => _subscriptionState,
            () =>
            {
                _operations.Add("suspend");
                return Task.CompletedTask;
            },
            () => _operations.Add("resume"),
            () => _operations.Add("start"),
            () => _isWindowVisible,
            message => _operations.Add($"failure:{message}"),
            () => _operations.Add("reevaluate"),
            () => _operations.Add("background-check"),
            _notices.Add,
            _availableVersions.Add,
            () => [.. _processing],
            () => _applyingNotices++,
            _applying.Add,
            _updatedNotices.Add);

    private AppUpdate Create(IPackageUpdateAccessor? accessor, string response, TimeProvider? timeProvider = null)
    {
        var logging = new LoggingService(_directory);
        var client = new HttpClient(new StubHandler(response));
        return new AppUpdate(
            accessor,
            new AutoUpdateService(logging, client, new Version(1, 0, 0)),
            new SettingsService(_directory, pnpmBinDir: string.Empty),
            logging,
            Mock.Of<IUrlOpener>(),
            CreateHost(),
            client,
            () => TimeSpan.FromMinutes(10),
            timeProvider);
    }

    private Task<UpdateDialogAction> ShowAndCloseAsync(UpdateDialogPresentation dialog)
    {
        _dialogs.Add(dialog);
        return Task.FromResult(UpdateDialogAction.Close);
    }

    private sealed class StubHandler(string content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(content) });
    }
}
