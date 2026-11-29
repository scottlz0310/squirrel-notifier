// <copyright file="UpdateCarryOverPipelineTests.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using FluentAssertions;
using SquirrelNotifier.WinUI3.Helpers;
using SquirrelNotifier.WinUI3.Models;
using SquirrelNotifier.WinUI3.Services;

namespace SquirrelNotifier.WinUI3.Tests.Services;

// 受信 → CI の確認中 → 別経路で起動して終了 → 更新の適用の保存 → 再起動後の引き継ぎ、を実際の部品をつないで通す（#569）
public sealed class UpdateCarryOverPipelineTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"UpdateCarryOverPipelineTests_{Guid.NewGuid():N}");
    private readonly PendingReviewStartQueue _pendingQueue = new();
    private readonly AutoPauseResumeScheduler _resumeScheduler = new();
    private readonly CiSettleTestClock _ciClock = new(new DateTimeOffset(2026, 10, 1, 1, 0, 0, TimeSpan.Zero));
    private readonly ControllableCiSettleSource _ciSource = new();
    private readonly StubLauncherService _launcher = new();
    private readonly LoggingService _logging;
    private readonly ReviewEventCleanupCoordinator _cleanup;
    private readonly ReviewCiSettleGate _ciGate;
    private readonly ReviewStartCoordinator _start;
    private readonly ReviewEventProcessingCoordinator _processing;
    private int _eventSequence;

    public UpdateCarryOverPipelineTests()
    {
        var settings = new SettingsService(_directory, pnpmBinDir: string.Empty);
        settings.UpdateAutoReviewStartEnabled(true);
        _logging = new LoggingService(Path.Combine(_directory, "logs"));
        _cleanup = new ReviewEventCleanupCoordinator(new OpenStatusClient(), _logging);
        _ciGate = new ReviewCiSettleGate(new CiSettleWaiter(_ciSource, _ciClock), _ciClock);
        _start = new ReviewStartCoordinator(
            _launcher,
            settings,
            new RateLimitSnapshotService(new RateLimitFileService(_directory)),
            new AutoPauseGate(),
            _pendingQueue,
            _resumeScheduler,
            _logging,
            null,
            _ciGate);
        _processing = new ReviewEventProcessingCoordinator(
            new ReviewEventCollectionCoordinator(),
            _cleanup,
            _pendingQueue,
            _logging,
            _start.TryStartAutomaticallyAsync,
            null,
            _start.IsWaitingForCiSettle,
            _start.GetReviewerStartGeneration);
    }

    [Theory]
    [InlineData("Reviewer", 42, false)]
    [InlineData("Reviewed", 42, true)]
    [InlineData("Reviewer", 43, true)]
    public async Task PrepareAsync_ShouldNotCarryEventHandledByManualReview(string role, int startedPrNumber, bool isCarried)
    {
        ReviewEvent received = CreateReviewEvent(42);
        Task<ReviewEventProcessingResult> processing = _processing.ProcessAsync(received);
        await WaitForCiChecksAsync(1);

        // CI の応答を待つ間に、手動のレビューを起動して終了する
        ReviewStartResult manual = await _start.StartAsync(
            CreateReviewEvent(startedPrNumber),
            Enum.Parse<LauncherRole>(role),
            ReviewStartTrigger.Manual,
            _ => Task.FromResult(true));
        manual.Status.Should().Be(ReviewStartStatus.Started);

        IReadOnlyList<ReviewEvent> carried = await PrepareAndRestartAsync();

        carried.Select(reviewEvent => reviewEvent.EventId).Should().Equal(isCarried ? [received.EventId] : []);
        _ciSource.Complete(0, ScriptedCiSettleSource.Snapshot("Passed"));
        await processing;
    }

    [Fact]
    public async Task PrepareAsync_ShouldNotCarryEventHandledByAnotherAutomaticStart()
    {
        Task<ReviewEventProcessingResult> first = _processing.ProcessAsync(CreateReviewEvent(42));
        await WaitForCiChecksAsync(1);
        Task<ReviewEventProcessingResult> second = _processing.ProcessAsync(CreateReviewEvent(42));
        await WaitForCiChecksAsync(2);
        _ciSource.Complete(1, ScriptedCiSettleSource.Snapshot("Passed"));
        (await second).StartResult!.Status.Should().Be(ReviewStartStatus.Started);

        IReadOnlyList<ReviewEvent> carried = await PrepareAndRestartAsync();

        carried.Should().BeEmpty();
        _ciSource.Complete(0, ScriptedCiSettleSource.Snapshot("Passed"));
        await first;
    }

    // 起動より後に受信したイベントは、起動したレビューが引き受けていないため引き継ぐ
    [Fact]
    public async Task PrepareAsync_ShouldCarryEventReceivedAfterReviewStarted()
    {
        await _start.StartAsync(CreateReviewEvent(42), LauncherRole.Reviewer, ReviewStartTrigger.Manual, _ => Task.FromResult(true));
        ReviewEvent received = CreateReviewEvent(42);
        Task<ReviewEventProcessingResult> processing = _processing.ProcessAsync(received);
        await WaitForCiChecksAsync(1);

        IReadOnlyList<ReviewEvent> carried = await PrepareAndRestartAsync();

        carried.Select(reviewEvent => reviewEvent.EventId).Should().Equal(received.EventId);
        _ciSource.Complete(0, ScriptedCiSettleSource.Snapshot("Passed"));
        await processing;
    }

    public void Dispose()
    {
        _cleanup.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _ciGate.Dispose();
        _resumeScheduler.Dispose();
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    // 適用の前の保存を行い、再起動後のプロセスと同じように別のインスタンスで読み出す
    private async Task<IReadOnlyList<ReviewEvent>> PrepareAndRestartAsync()
    {
        var preparation = new UpdateRestartPreparation(new AppUpdateHost(
            () => false,
            _pendingQueue,
            new UpdateCarryOverStore(_directory),
            () => SubscriptionState.Stopped,
            () => Task.CompletedTask,
            () => { },
            () => { },
            () => true,
            _ => { },
            () => { },
            () => { },
            _ => { },
            _ => { },
            _processing.ProcessingSnapshot,
            () => { },
            _ => { }));
        await preparation.PrepareAsync();
        return new UpdateCarryOverStore(_directory).Take();
    }

    private async Task WaitForCiChecksAsync(int count)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (_ciSource.CallCount < count)
        {
            await Task.Delay(10, timeout.Token);
        }
    }

    private ReviewEvent CreateReviewEvent(int prNumber)
    {
        int sequence = ++_eventSequence;
        return new ReviewEvent
        {
            EventId = $"event-{sequence}",
            Repository = "owner/repo",
            PrNumber = prNumber,
            PrUrl = $"https://github.com/owner/repo/pull/{prNumber}",
            Reason = "opened",
            Message = "opened",
            ReceivedTime = DateTime.UtcNow.AddSeconds(sequence),
        };
    }

    private sealed class OpenStatusClient : IPullRequestStatusClient
    {
        public Task<PullRequestLifecycleState> GetStateAsync(string repository, int prNumber, CancellationToken cancellationToken)
            => Task.FromResult(PullRequestLifecycleState.Open);
    }

    // 起動したレビューは、すぐに終了したものとして扱う（IsRunning は false のまま）
    private sealed class StubLauncherService : IReviewLauncherService
    {
        public event EventHandler? RunCompleted
        {
            add { }
            remove { }
        }

        public bool IsRunning => false;

        public AgentExecutionSession StartSession(ReviewEvent reviewEvent, LauncherRole role, CancellationToken cancellationToken)
            => new(TimeProvider.System);

        public Task<LauncherResult> LaunchAsync(ReviewEvent reviewEvent, LauncherRole role, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public void Cancel() => throw new NotSupportedException();

        public Task<LauncherLaunchInfo> GetLaunchInfoAsync(ReviewEvent reviewEvent, LauncherRole role, CancellationToken cancellationToken = default)
            => Task.FromResult(new LauncherLaunchInfo([], Path.GetTempPath()));

        public Task<string> BuildCommandLineAsync(ReviewEvent reviewEvent, LauncherRole role, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
