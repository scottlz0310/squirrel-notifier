// <copyright file="UpdateCheckCoordinatorTests.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using FluentAssertions;
using Moq;
using SquirrelNotifier.WinUI3.Services;

namespace SquirrelNotifier.WinUI3.Tests.Services;

public sealed class UpdateCheckCoordinatorTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"UpdateCheckTests_{Guid.NewGuid()}");
    private readonly SettingsService _settings;
    private readonly LoggingService _logging;
    private readonly Mock<IUrlOpener> _urlOpener = new(MockBehavior.Strict);
    private readonly List<UpdateDialogPresentation> _dialogs = [];
    private readonly List<UpdateNotice> _notices = [];
    private readonly List<string?> _availableVersions = [];

    public UpdateCheckCoordinatorTests()
    {
        _settings = new SettingsService(_directory, pnpmBinDir: string.Empty);
        _logging = new LoggingService(_directory);
    }

    [Theory]
    [InlineData(false, false, null, 0)]
    [InlineData(true, false, null, 1)]
    [InlineData(false, true, null, 1)]
    [InlineData(true, true, null, 1)]
    [InlineData(false, true, "v2.0.0", 0)]
    [InlineData(true, true, "v2.0.0", 1)]
    [InlineData(false, true, "v1.5.0", 1)]
    public async Task CheckAsync_ShouldPresentResultAccordingToTriggerAndSkippedVersion(
        bool isManual, bool hasUpdate, string? skippedVersion, int dialogCount)
    {
        _settings.UpdateLastSkippedVersion(skippedVersion ?? string.Empty);
        UpdateCheckCoordinator coordinator = Create(_ => Task.FromResult(Result(hasUpdate)));

        await coordinator.CheckAsync(isManual, ShowDialogAsync);

        _dialogs.Should().HaveCount(dialogCount);
        if (dialogCount > 0)
        {
            UpdateDialogPresentation dialog = _dialogs.Single();
            dialog.IsUpdateAvailable.Should().Be(hasUpdate);
            dialog.Title.Should().Be(hasUpdate ? "新しいバージョンがあります" : "最新バージョンを利用中です");
            dialog.PrimaryButtonText.Should().Be(hasUpdate ? "ダウンロード" : string.Empty);
            dialog.SecondaryButtonText.Should().Be(hasUpdate ? "このバージョンをスキップ" : string.Empty);
            dialog.CloseButtonText.Should().Be(hasUpdate ? "後で" : "閉じる");
            dialog.Message.Should().Contain(hasUpdate ? "現在 1.0.0 → 最新 2.0.0" : "最新バージョン 1.0.0 を利用中です。");
        }

        _settings.Settings.LastSkippedVersion.Should().Be(skippedVersion ?? string.Empty);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CheckAsync_ShouldNeverPresentFailureAsUpToDate(bool isManual)
    {
        UpdateCheckCoordinator coordinator = Create(_ => Task.FromResult(Result(false) with { ErrorMessage = "HTTP 503" }));

        await coordinator.CheckAsync(isManual, ShowDialogAsync);

        _dialogs.Should().HaveCount(isManual ? 1 : 0);
        if (isManual)
        {
            _dialogs.Single().Title.Should().Be("更新チェックに失敗しました");
            _dialogs.Single().Message.Should().Be("HTTP 503");
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task CheckAsync_ShouldReportExceptionsAndReleaseGuard(bool isManual, bool isTimeout)
    {
        int calls = 0;
        UpdateCheckCoordinator coordinator = Create(_ =>
        {
            if (++calls == 1)
            {
                return Task.FromException<AutoUpdateResult>(isTimeout
                    ? new OperationCanceledException()
                    : new HttpRequestException("接続できません"));
            }

            return Task.FromResult(Result(false));
        });

        await coordinator.CheckAsync(isManual, ShowDialogAsync);

        string expected = isTimeout ? "更新チェックがタイムアウトしました。" : "接続できません";
        (await File.ReadAllTextAsync(Path.Combine(_directory, "winui3.log"))).Should().Contain(expected);
        _dialogs.Should().HaveCount(isManual ? 1 : 0);
        if (isManual)
        {
            _dialogs.Single().Message.Should().Be(expected);
        }

        await coordinator.CheckAsync(false, ShowDialogAsync);
        calls.Should().Be(2);
    }

    [Theory]
    [InlineData("v2.0.0", "v2.0.0")]
    [InlineData(null, "2.0.0")]
    public async Task CheckAsync_ShouldPersistSkippedVersion(string? tag, string expected)
    {
        UpdateCheckCoordinator coordinator = Create(_ => Task.FromResult(Result(true) with { Tag = tag }));

        await coordinator.CheckAsync(true, _ => Task.FromResult(UpdateDialogAction.Skip));

        new SettingsService(_directory, pnpmBinDir: string.Empty).Settings.LastSkippedVersion.Should().Be(expected);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CheckAsync_ShouldOpenDownloadAndReportLaunchFailure(bool succeeds)
    {
        _urlOpener.Setup(opener => opener.TryOpen("https://example.com/releases/v2.0.0")).Returns(succeeds);
        UpdateCheckCoordinator coordinator = Create(_ => Task.FromResult(Result(true)));

        await coordinator.CheckAsync(true, dialog =>
        {
            _dialogs.Add(dialog);
            return Task.FromResult(dialog.IsUpdateAvailable ? UpdateDialogAction.Accept : UpdateDialogAction.Close);
        });

        _urlOpener.Verify(opener => opener.TryOpen("https://example.com/releases/v2.0.0"), Times.Once);
        _dialogs.Should().HaveCount(succeeds ? 1 : 2);
        if (!succeeds)
        {
            _dialogs.Last().Message.Should().Be("ダウンロードページを開けませんでした。");
        }
    }

    [Fact]
    public async Task CheckAsync_ShouldSuppressReentryDuringCheckAndDialog()
    {
        var checkCompletion = new TaskCompletionSource<AutoUpdateResult>();
        var dialogCompletion = new TaskCompletionSource<UpdateDialogAction>();
        var dialogShown = new TaskCompletionSource();
        int calls = 0;
        UpdateCheckCoordinator coordinator = Create(_ =>
        {
            calls++;
            return checkCompletion.Task;
        });

        Task first = coordinator.CheckAsync(true, _ =>
        {
            dialogShown.SetResult();
            return dialogCompletion.Task;
        });
        await coordinator.CheckAsync(true, ShowDialogAsync);
        calls.Should().Be(1);
        checkCompletion.SetResult(Result(true));
        await dialogShown.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await coordinator.CheckAsync(false, ShowDialogAsync);
        calls.Should().Be(1);
        _dialogs.Should().BeEmpty();

        dialogCompletion.SetResult(UpdateDialogAction.Close);
        await first;
        await coordinator.CheckAsync(true, ShowDialogAsync);
        calls.Should().Be(2);
        _dialogs.Should().ContainSingle();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CheckAsync_ShouldRequestApplyAndOfferCancelWhileWaiting(bool staysWaiting, bool cancels)
    {
        var applier = new Mock<IUpdateApplier>();
        applier.Setup(a => a.RequestAsync()).Callback(() =>
        {
            applier.SetupGet(a => a.IsWaiting).Returns(staysWaiting);
        }).Returns(Task.CompletedTask);
        applier.Setup(a => a.GetWaitStatus()).Returns(new UpdateWaitStatus(true, TimeSpan.FromSeconds(30)));
        UpdateCheckCoordinator coordinator = Create(_ => Task.FromResult(Result(true)), applier.Object);

        await coordinator.CheckAsync(true, dialog =>
        {
            _dialogs.Add(dialog);
            bool accepts = dialog.IsUpdateAvailable || cancels;
            return Task.FromResult(accepts ? UpdateDialogAction.Accept : UpdateDialogAction.Close);
        });

        _dialogs.First().PrimaryButtonText.Should().Be("更新して再起動");
        _dialogs.First().Message.Should().Contain("終了を待って適用します");
        _dialogs.Should().HaveCount(staysWaiting ? 2 : 1);
        if (staysWaiting)
        {
            _dialogs.Last().Title.Should().Be("更新の適用を待っています");
            _dialogs.Last().Message.Should().Contain("実行中のレビューがなくなり").And.Contain("あと約 30 秒");
            _dialogs.Last().IsUpdateAvailable.Should().BeFalse("取りやめを既定のボタンにしない");
        }

        applier.Verify(a => a.RequestAsync(), Times.Once);
        applier.Verify(a => a.Cancel(), cancels ? Times.Once() : Times.Never());
        _urlOpener.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(true, 3)]
    [InlineData(false, 2)]
    public async Task CheckAsync_ShouldExplainWhenCancelComesAfterApplyStarted(bool isPending, int dialogCount)
    {
        var applier = new Mock<IUpdateApplier>();
        applier.Setup(a => a.RequestAsync()).Callback(() => applier.SetupGet(a => a.IsWaiting).Returns(true))
            .Returns(Task.CompletedTask);
        UpdateCheckCoordinator coordinator = Create(_ => Task.FromResult(Result(true)), applier.Object);

        await coordinator.CheckAsync(true, dialog =>
        {
            _dialogs.Add(dialog);

            // 待機のダイアログを表示している間に、適用が始まる（または失敗して終わる）
            if (dialog.IsWaitingNotice)
            {
                applier.SetupGet(a => a.IsWaiting).Returns(false);
                applier.SetupGet(a => a.IsPending).Returns(isPending);
            }

            return Task.FromResult(UpdateDialogAction.Accept);
        });

        _dialogs.Should().HaveCount(dialogCount);
        if (isPending)
        {
            _dialogs.Last().Title.Should().Be("更新を適用しています");
            _dialogs.Last().Message.Should().Contain("取りやめられません");
        }

        applier.Verify(a => a.Cancel(), Times.Never);
    }

    [Theory]
    [InlineData(true, true, 1)]
    [InlineData(false, true, 0)]
    [InlineData(true, false, 1)]
    [InlineData(false, false, 0)]
    public async Task CheckAsync_ShouldNotCheckAgainWhileApplyIsPending(bool isManual, bool isWaiting, int dialogCount)
    {
        var applier = new Mock<IUpdateApplier>();
        applier.SetupGet(a => a.IsPending).Returns(true);
        applier.SetupGet(a => a.IsWaiting).Returns(isWaiting);
        int calls = 0;
        UpdateCheckCoordinator coordinator = Create(
            _ =>
            {
                calls++;
                return Task.FromResult(Result(true));
            },
            applier.Object);

        await coordinator.CheckAsync(isManual, ShowDialogAsync);

        calls.Should().Be(0);
        _dialogs.Should().HaveCount(dialogCount);
        applier.Verify(a => a.Cancel(), Times.Never);
    }

    [Fact]
    public async Task CheckAsync_ShouldPropagateErrorDialogFailureAndReleaseGuard()
    {
        UpdateCheckCoordinator coordinator = Create(_ => Task.FromResult(Result(false) with { ErrorMessage = "HTTP 503" }));
        int calls = 0;

        Func<Task> act = () => coordinator.CheckAsync(true, _ =>
        {
            calls++;
            throw new InvalidOperationException("ダイアログ表示に失敗しました");
        });

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("ダイアログ表示に失敗しました");
        calls.Should().Be(1);
        await coordinator.CheckAsync(true, ShowDialogAsync);
        _dialogs.Should().ContainSingle();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task CheckAsync_ShouldShowAutomaticUpdateWhenTagIsAbsent(string? tag)
    {
        UpdateCheckCoordinator coordinator = Create(_ => Task.FromResult(Result(true) with { Tag = tag }));

        await coordinator.CheckAsync(false, ShowDialogAsync);

        _dialogs.Should().ContainSingle();
    }

    [Fact]
    public async Task CheckAsync_ShouldPassTimeoutCancellationToService()
    {
        UpdateCheckCoordinator coordinator = Create(async token =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return Result(false);
        }, TimeSpan.FromMilliseconds(10));

        await coordinator.CheckAsync(true, ShowDialogAsync).WaitAsync(TimeSpan.FromSeconds(5));

        _dialogs.Single().Message.Should().Be("更新チェックがタイムアウトしました。");
    }

    [Fact]
    public async Task CheckInBackgroundAsync_ShouldNotifyEachNewVersionOnce()
    {
        AutoUpdateResult current = Result(true);
        UpdateCheckCoordinator coordinator = Create(_ => Task.FromResult(current));

        await coordinator.CheckInBackgroundAsync(_notices.Add);
        await coordinator.CheckInBackgroundAsync(_notices.Add);
        current = current with { LatestVersion = new Version(3, 0, 0), Tag = "v3.0.0" };
        await coordinator.CheckInBackgroundAsync(_notices.Add);

        _notices.Should().HaveCount(2);
        _notices[0].Title.Should().Be("新しいバージョンがあります");
        _notices[0].Message.Should().Contain("2.0.0").And.Contain("クリックすると更新の画面を開きます");
        _notices[1].Message.Should().Contain("3.0.0");
        _dialogs.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false, null, null)]
    [InlineData(true, "v2.0.0", null)]
    [InlineData(true, null, "HTTP 503")]
    public async Task CheckInBackgroundAsync_ShouldStaySilentWithoutNewsForUser(bool hasUpdate, string? skippedVersion, string? error)
    {
        _settings.UpdateLastSkippedVersion(skippedVersion ?? string.Empty);
        UpdateCheckCoordinator coordinator = Create(_ => Task.FromResult(Result(hasUpdate) with { ErrorMessage = error }));

        await coordinator.CheckInBackgroundAsync(_notices.Add);

        _notices.Should().BeEmpty();
        _dialogs.Should().BeEmpty();
    }

    // 起動時や手動の確認で見せた版は、定期確認で繰り返さない。起動時と手動の確認は何度でも表示する
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CheckInBackgroundAsync_ShouldNotRepeatVersionShownInDialog(bool isManual)
    {
        UpdateCheckCoordinator coordinator = Create(_ => Task.FromResult(Result(true)));
        await coordinator.CheckAsync(isManual, ShowDialogAsync);

        await coordinator.CheckInBackgroundAsync(_notices.Add);
        await coordinator.CheckAsync(isManual, ShowDialogAsync);

        _notices.Should().BeEmpty();
        _dialogs.Should().HaveCount(2);
    }

    [Fact]
    public async Task CheckInBackgroundAsync_ShouldNotifyVersionWhoseDialogFailedToShow()
    {
        UpdateCheckCoordinator coordinator = Create(_ => Task.FromResult(Result(true)));
        await coordinator.CheckAsync(false, _ => throw new InvalidOperationException("表示できません"));

        await coordinator.CheckInBackgroundAsync(_notices.Add);

        _notices.Should().ContainSingle();
    }

    [Theory]
    [InlineData(false, "接続できません")]
    [InlineData(true, "更新チェックがタイムアウトしました。")]
    public async Task CheckInBackgroundAsync_ShouldLogExceptionAndCheckAgainLater(bool isTimeout, string expected)
    {
        int calls = 0;
        UpdateCheckCoordinator coordinator = Create(_ => ++calls == 1
            ? Task.FromException<AutoUpdateResult>(isTimeout ? new OperationCanceledException() : new HttpRequestException("接続できません"))
            : Task.FromResult(Result(true)));

        await coordinator.CheckInBackgroundAsync(_notices.Add);
        (await File.ReadAllTextAsync(Path.Combine(_directory, "winui3.log"))).Should().Contain($"定期の更新チェック中にエラーが発生しました: {expected}");
        _notices.Should().BeEmpty();

        await coordinator.CheckInBackgroundAsync(_notices.Add);
        _notices.Should().ContainSingle();
    }

    [Fact]
    public async Task CheckInBackgroundAsync_ShouldNotCheckWhileApplyIsPending()
    {
        var applier = new Mock<IUpdateApplier>();
        applier.SetupGet(a => a.IsPending).Returns(true);
        int calls = 0;
        UpdateCheckCoordinator coordinator = Create(
            _ =>
            {
                calls++;
                return Task.FromResult(Result(true));
            },
            applier.Object);

        await coordinator.CheckInBackgroundAsync(_notices.Add);

        calls.Should().Be(0);
        _notices.Should().BeEmpty();
    }

    [Fact]
    public async Task CheckInBackgroundAsync_ShouldNeitherOverlapNorBlockUserCheck()
    {
        var background = new TaskCompletionSource<AutoUpdateResult>();
        int calls = 0;
        UpdateCheckCoordinator coordinator = Create(_ => ++calls == 1 ? background.Task : Task.FromResult(Result(true)));

        Task first = coordinator.CheckInBackgroundAsync(_notices.Add);
        await coordinator.CheckInBackgroundAsync(_notices.Add);
        calls.Should().Be(1);

        // 定期確認の途中でも、利用者の確認は結果を表示する
        await coordinator.CheckAsync(true, ShowDialogAsync);
        _dialogs.Should().ContainSingle();

        background.SetResult(Result(true));
        await first;
        _notices.Should().BeEmpty("同じ版はダイアログで知らせている");
    }

    [Fact]
    public async Task CheckInBackgroundAsync_ShouldYieldToUserCheckInProgress()
    {
        var background = new TaskCompletionSource<AutoUpdateResult>();
        var dialog = new TaskCompletionSource<UpdateDialogAction>();
        var dialogShown = new TaskCompletionSource();
        int calls = 0;
        UpdateCheckCoordinator coordinator = Create(_ => ++calls == 1 ? background.Task : Task.FromResult(Result(false)));

        Task first = coordinator.CheckInBackgroundAsync(_notices.Add);
        Task user = coordinator.CheckAsync(true, _ =>
        {
            dialogShown.SetResult();
            return dialog.Task;
        });
        await dialogShown.Task.WaitAsync(TimeSpan.FromSeconds(5));
        background.SetResult(Result(true));
        await first;
        await coordinator.CheckInBackgroundAsync(_notices.Add);

        _notices.Should().BeEmpty();
        calls.Should().Be(2);
        dialog.SetResult(UpdateDialogAction.Close);
        await user;
    }

    // 通知の記録を書く間に利用者の確認が進んでも、その後からトレイ通知を出さない
    [Fact]
    public async Task CheckInBackgroundAsync_ShouldNotifyBeforeUserCanInterruptWhileLogging()
    {
        var logging = new TaskCompletionSource();
        using var release = new ManualResetEventSlim();
        _logging.LogAppended += (_, line) =>
        {
            if (line.Contains("[Update] 新しいバージョン", StringComparison.Ordinal))
            {
                logging.SetResult();
                release.Wait(TimeSpan.FromSeconds(5));
            }
        };
        List<string> operations = [];
        UpdateCheckCoordinator coordinator = Create(_ => Task.FromResult(Result(true)));

        Task background = Task.Run(() => coordinator.CheckInBackgroundAsync(_ => operations.Add("notify")));
        await logging.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await coordinator.CheckAsync(true, _ =>
        {
            operations.Add("dialog");
            return Task.FromResult(UpdateDialogAction.Skip);
        });
        release.Set();
        await background;

        operations.Should().Equal("notify", "dialog");
    }

    // 起動時・手動・定期のどの確認でも、新しい版が分かれば示し、無くなれば消す。失敗では変えない
    [Theory]
    [InlineData("startup")]
    [InlineData("manual")]
    [InlineData("background")]
    public async Task Check_ShouldShowAvailableVersionUntilNoUpdate(string trigger)
    {
        AutoUpdateResult current = Result(true);
        UpdateCheckCoordinator coordinator = CreateShowingAvailability(() => current);
        Task CheckAsync() => trigger == "background"
            ? coordinator.CheckInBackgroundAsync(_notices.Add)
            : coordinator.CheckAsync(trigger == "manual", ShowDialogAsync);

        await CheckAsync();
        await CheckAsync();
        coordinator.AvailableVersion.Should().Be("2.0.0", "「後で」を選んでも残る");

        current = Result(false) with { ErrorMessage = "HTTP 503" };
        await CheckAsync();
        coordinator.AvailableVersion.Should().Be("2.0.0");

        current = Result(false);
        await CheckAsync();

        coordinator.AvailableVersion.Should().BeNull();
        _availableVersions.Should().Equal("2.0.0", null);
    }

    [Fact]
    public async Task Check_ShouldNotShowSkippedVersion()
    {
        UpdateCheckCoordinator coordinator = CreateShowingAvailability(() => Result(true));
        await coordinator.CheckAsync(true, _ => Task.FromResult(UpdateDialogAction.Skip));

        coordinator.AvailableVersion.Should().BeNull();
        await coordinator.CheckInBackgroundAsync(_notices.Add);
        await coordinator.CheckAsync(true, ShowDialogAsync);

        coordinator.AvailableVersion.Should().BeNull("スキップした版は、手動で見ても印を戻さない");
        _availableVersions.Should().Equal("2.0.0", null);
    }

    // 先に始めた定期確認の応答が後の手動確認より遅れても、新しい結果を上書きせず、古い版を通知しない
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CheckInBackgroundAsync_ShouldIgnoreResultOlderThanUserCheck(bool staleHasUpdate)
    {
        var background = new TaskCompletionSource<AutoUpdateResult>();
        int calls = 0;
        UpdateCheckCoordinator coordinator = new(
            _ => ++calls == 1 ? background.Task : Task.FromResult(Result(true)),
            _settings,
            _logging,
            _urlOpener.Object,
            showAvailableVersion: _availableVersions.Add);
        Task first = coordinator.CheckInBackgroundAsync(_notices.Add);
        await coordinator.CheckAsync(true, ShowDialogAsync);

        background.SetResult(Result(staleHasUpdate) with { LatestVersion = new Version(1, 5, 0), Tag = "v1.5.0" });
        await first;

        coordinator.AvailableVersion.Should().Be("2.0.0");
        _availableVersions.Should().Equal("2.0.0");
        _notices.Should().BeEmpty();
    }

    // 後の手動確認が失敗した場合は、先に始めた定期確認の結果を使う
    [Fact]
    public async Task CheckInBackgroundAsync_ShouldUseResultWhenLaterUserCheckFailed()
    {
        var background = new TaskCompletionSource<AutoUpdateResult>();
        int calls = 0;
        UpdateCheckCoordinator coordinator = Create(_ => ++calls == 1
            ? background.Task
            : Task.FromResult(Result(false) with { ErrorMessage = "HTTP 503" }));
        Task first = coordinator.CheckInBackgroundAsync(_notices.Add);
        await coordinator.CheckAsync(true, ShowDialogAsync);

        background.SetResult(Result(true));
        await first;

        coordinator.AvailableVersion.Should().Be("2.0.0");
        _notices.Should().ContainSingle();
    }

    public void Dispose()
    {
        Directory.Delete(_directory, recursive: true);
    }

    private static AutoUpdateResult Result(bool hasUpdate) => new(
        new Version(1, 0, 0), new Version(2, 0, 0), hasUpdate, "v2.0.0", "https://example.com/releases/v2.0.0");

    private UpdateCheckCoordinator Create(Func<CancellationToken, Task<AutoUpdateResult>> check, TimeSpan? timeout = null)
        => new(check, _settings, _logging, _urlOpener.Object, timeout);

    private UpdateCheckCoordinator Create(Func<CancellationToken, Task<AutoUpdateResult>> check, IUpdateApplier applier)
        => new(check, _settings, _logging, _urlOpener.Object, applier: applier);

    private UpdateCheckCoordinator CreateShowingAvailability(Func<AutoUpdateResult> result)
        => new(
            _ => Task.FromResult(result()),
            _settings,
            _logging,
            _urlOpener.Object,
            showAvailableVersion: _availableVersions.Add);

    private Task<UpdateDialogAction> ShowDialogAsync(UpdateDialogPresentation dialog)
    {
        _dialogs.Add(dialog);
        return Task.FromResult(UpdateDialogAction.Close);
    }
}
