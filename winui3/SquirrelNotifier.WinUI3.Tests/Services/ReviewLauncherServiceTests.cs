// <copyright file="ReviewLauncherServiceTests.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using SquirrelNotifier.WinUI3.Helpers;
using SquirrelNotifier.WinUI3.Models;
using SquirrelNotifier.WinUI3.Services;
using SquirrelNotifier.WinUI3.Tests.Helpers;
using Xunit;

namespace SquirrelNotifier.WinUI3.Tests.Services;

public class ReviewLauncherServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SettingsService _settingsService;
    private readonly LoggingService _loggingService;

    public ReviewLauncherServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"ReviewLauncherTests_{Guid.NewGuid()}");
        Directory.CreateDirectory(_tempDir);
        _settingsService = new SettingsService(_tempDir);
        _loggingService = new LoggingService(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, true);
        }
    }

    private ReviewLauncherService CreateLauncher(
        IProcessRunner? processRunner = null,
        TimeProvider? timeProvider = null,
        LauncherWorkingDirectoryResolver? workingDirectoryResolver = null,
        SecretMasker? secretMasker = null,
        ISessionResumeStore? sessionResumeStore = null,
        IGhApiClient? ghApiClient = null,
        IRunnerEscalationReporter? escalationReporter = null,
        INotificationService? notificationService = null,
        Func<string?>? codexStatuslineServerResolver = null)
    {
        var client = new Mock<IGhApiClient>();
        client.Setup(x => x.GetAsync(It.IsAny<string>(), It.IsAny<string>(), false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(GhApiResult.Success("""{"state":"open","headSha":"0123456789abcdef0123456789abcdef01234567","baseRef":"main"}"""));
        return new ReviewLauncherService(
            _settingsService,
            _loggingService,
            processRunner,
            timeProvider,
            workingDirectoryResolver,
            secretMasker,
            sessionResumeStore,
            ghApiClient ?? client.Object,
            escalationReporter ?? Mock.Of<IRunnerEscalationReporter>(),
            notificationService,
            codexStatuslineServerResolver ?? (static () => null));
    }

    private Mock<IProcessInstance> CreateMockProcess(int exitCode, string stdout, string stderr, int delayMs = 0)
    {
        var mockProcess = new Mock<IProcessInstance>();
        mockProcess.SetupGet(p => p.ExitCode).Returns(exitCode);
        // ReviewLauncherService は本番でも Latin1 で reader を開く（#231）。バイト列を素通しし、
        // 行ごとに ProcessOutputDecoder が実際のエンコーディングへ復元する経路をテストでも再現する
        mockProcess.SetupGet(p => p.StandardOutput).Returns(new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes(stdout)), Encoding.Latin1));
        mockProcess.SetupGet(p => p.StandardError).Returns(new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes(stderr)), Encoding.Latin1));
        mockProcess.SetupGet(p => p.StandardInput).Returns(new StreamWriter(new MemoryStream()));

        if (delayMs > 0)
        {
            mockProcess.Setup(p => p.WaitForExitAsync(It.IsAny<CancellationToken>()))
                .Returns(async (CancellationToken t) => await Task.Delay(delayMs, t));
        }
        else
        {
            mockProcess.Setup(p => p.WaitForExitAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
        }

        return mockProcess;
    }

    private void ConfigureSettings(
        string reviewerCmd = "reviewer-cmd",
        string reviewerArgs = "--reviewer-arg",
        string reviewerResumeArgs = "",
        string reviewedCmd = "reviewed-cmd",
        string reviewedArgs = "--reviewed-arg",
        string reviewedResumeArgs = "",
        int timeoutMs = 10000,
        bool sessionResumeEnabled = false,
        string reviewerPresetId = "custom",
        string reviewedPresetId = "custom")
    {
        _settingsService.UpdateSettings(
            "my-review-cmd", "--repo {owner}/{repo}",
            "http://localhost:3000", new[] { "queue://res" }, 30000,
            reviewerCmd, reviewerArgs, reviewerResumeArgs,
            reviewedCmd, reviewedArgs, reviewedResumeArgs,
            timeoutMs, sessionResumeEnabled,
            reviewerPresetId, reviewedPresetId);

        string checkoutPath = Path.Combine(_tempDir, "checkouts", "squirrel-notifier");
        Directory.CreateDirectory(Path.Combine(checkoutPath, ".git"));
        _settingsService.UpdateRepositoryCheckoutMappings(new Dictionary<string, string>
        {
            ["scottlz0310/squirrel-notifier"] = checkoutPath,
        });
    }

    [Fact]
    public async Task LaunchAsync_ShouldRunSuccessfullyAndReturnExitCodeZero()
    {
        // Arrange
        var reviewEvent = new ReviewEvent
        {
            EventId = "test-event-1",
            Repository = "scottlz0310/squirrel-notifier",
            PrNumber = 52,
            PrUrl = "https://github.com/scottlz0310/squirrel-notifier/pull/52",
            Source = "queue://review/queue",
        };

        ConfigureSettings(reviewerCmd: "launcher-cmd", reviewerArgs: "--launcher-arg");

        Mock<IProcessInstance> mockProcess = CreateMockProcess(0, "Success Output", "");
        ProcessStartInfo? capturedPsi = null;

        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Callback<ProcessStartInfo>(psi => capturedPsi = psi)
            .Returns(mockProcess.Object);

        ReviewLauncherService service = CreateLauncher(mockRunner.Object);

        // Act
        LauncherResult result = await service.LaunchAsync(reviewEvent, LauncherRole.Reviewer, CancellationToken.None);

        // Assert
        result.Success.Should().BeTrue();
        result.ExitCode.Should().Be(0);
        result.Stdout.Should().Be("Success Output");
        result.Stderr.Should().BeEmpty();

        capturedPsi.Should().NotBeNull();
        capturedPsi!.FileName.Should().Contain("launcher-cmd");
        capturedPsi.ArgumentList.Should().Contain("--launcher-arg");
        capturedPsi.WorkingDirectory.Should().Be(Path.Combine(_tempDir, "launcher-workspace", "reviewer", "scottlz0310", "squirrel-notifier", "52"));
        Directory.Exists(capturedPsi.WorkingDirectory).Should().BeTrue();
        mockProcess.Verify(p => p.Dispose(), Times.Once);
    }

    [Fact]
    public async Task LaunchAsync_ShouldDecodeMixedEncodingOutput()
    {
        // .cmd シム経由では cmd.exe 自身のメッセージ（OEM コードページ）と実エージェントの出力
        // （UTF-8）が 1 本のハンドルに混在する。行ごとに正しく復元されることを検証する（#231）。
        // OEM コードページはロケール依存のため、特定のコードページを決め打ちしない
        Encoding oem = ProcessOutputDecoder.OemEncoding;
        if (oem.CodePage == Encoding.UTF8.CodePage)
        {
            // Windows の UTF-8 システムロケール（CP65001）環境では cmd.exe 出力も UTF-8 となるため、
            // 混在エンコーディングのフォールバック検証はスキップする
            return;
        }

        string? oemSample = OemEncodingSample.PickNonUtf8Sample(oem);
        oemSample.Should().NotBeNull(
            $"OEM コードページ {oem.CodePage} で往復し、かつ UTF-8 として不正になるサンプルが必要");

        string cmdErrorLine = $"'this-command-does-not-exist-12345' {oemSample}";
        const string agentOutputLine = "エージェントからの UTF-8 出力";

        var reviewEvent = new ReviewEvent
        {
            EventId = "test-event-encoding",
            Repository = "scottlz0310/squirrel-notifier",
            PrNumber = 52,
            PrUrl = "https://github.com/scottlz0310/squirrel-notifier/pull/52",
            Source = "queue://review/queue",
        };

        ConfigureSettings(reviewerCmd: "launcher-cmd", reviewerArgs: "--launcher-arg");

        var stdoutBytes = new List<byte>();
        stdoutBytes.AddRange(Encoding.UTF8.GetBytes(agentOutputLine + "\n"));
        stdoutBytes.AddRange(oem.GetBytes(cmdErrorLine + "\n"));

        var mockProcess = new Mock<IProcessInstance>();
        mockProcess.SetupGet(p => p.ExitCode).Returns(9009);
        mockProcess.SetupGet(p => p.StandardOutput)
            .Returns(new StreamReader(new MemoryStream([.. stdoutBytes]), Encoding.Latin1));
        mockProcess.SetupGet(p => p.StandardError)
            .Returns(new StreamReader(new MemoryStream(oem.GetBytes(cmdErrorLine)), Encoding.Latin1));
        mockProcess.SetupGet(p => p.StandardInput).Returns(new StreamWriter(new MemoryStream()));

        ProcessStartInfo? capturedPsi = null;
        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Callback<ProcessStartInfo>(psi => capturedPsi = psi)
            .Returns(mockProcess.Object);

        ReviewLauncherService service = CreateLauncher(mockRunner.Object);

        LauncherResult result = await service.LaunchAsync(reviewEvent, LauncherRole.Reviewer, CancellationToken.None);

        result.Stdout.Should().Be($"{agentOutputLine}\n{cmdErrorLine}");
        result.Stderr.Should().Be(cmdErrorLine);
        capturedPsi.Should().NotBeNull();
        capturedPsi!.StandardOutputEncoding.Should().Be(Encoding.Latin1);
        capturedPsi.StandardErrorEncoding.Should().Be(Encoding.Latin1);
    }

    [Fact]
    public async Task LaunchAsync_ShouldPreventDoubleActivation()
    {
        // Arrange
        var reviewEvent = new ReviewEvent
        {
            EventId = "test-event-2",
            Repository = "scottlz0310/squirrel-notifier",
            PrNumber = 52,
            PrUrl = "https://github.com/scottlz0310/squirrel-notifier/pull/52",
            Source = "queue://review/queue",
        };

        ConfigureSettings();

        Mock<IProcessInstance> mockProcess = CreateMockProcess(0, "Success Output", "", delayMs: 1000);

        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Returns(mockProcess.Object);

        ReviewLauncherService service = CreateLauncher(mockRunner.Object);

        // Act & Assert
        Task<LauncherResult> firstRunTask = service.LaunchAsync(reviewEvent, LauncherRole.Reviewer, CancellationToken.None);

        // Wait a small delay to make sure the first run has set _isRunning to true
        await Task.Delay(100);

        LauncherResult secondResult = await service.LaunchAsync(reviewEvent, LauncherRole.Reviewer, CancellationToken.None);
        secondResult.Success.Should().BeFalse();
        secondResult.ErrorMessage.Should().Contain("already running");

        LauncherResult firstResult = await firstRunTask;
        firstResult.Success.Should().BeTrue();
    }

    [Fact]
    public async Task LaunchAsync_ShouldSupportCancellation()
    {
        // Arrange
        var reviewEvent = new ReviewEvent
        {
            EventId = "test-event-3",
            Repository = "scottlz0310/squirrel-notifier",
            PrNumber = 52,
            PrUrl = "https://github.com/scottlz0310/squirrel-notifier/pull/52",
            Source = "queue://review/queue",
        };

        ConfigureSettings();

        // Delay mock process to simulate execution time
        Mock<IProcessInstance> mockProcess = CreateMockProcess(0, "Pending...", "", delayMs: 5000);
        var processStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Callback(() => processStarted.SetResult())
            .Returns(mockProcess.Object);

        ReviewLauncherService service = CreateLauncher(mockRunner.Object);
        using var cts = new CancellationTokenSource();

        // Act
        Task<LauncherResult> launchTask = service.LaunchAsync(reviewEvent, LauncherRole.Reviewer, cts.Token);

        await processStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cts.Cancel();

        LauncherResult result = await launchTask;

        // Assert
        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Contain("cancelled by user");
        mockProcess.Verify(p => p.Kill(true), Times.Once);
    }

    [Fact]
    public async Task LaunchAsync_ShouldTimeoutProcess()
    {
        // Arrange
        var reviewEvent = new ReviewEvent
        {
            EventId = "test-event-4",
            Repository = "scottlz0310/squirrel-notifier",
            PrNumber = 52,
            PrUrl = "https://github.com/scottlz0310/squirrel-notifier/pull/52",
            Source = "queue://review/queue",
        };

        ConfigureSettings(timeoutMs: 200);

        // Process takes 5000ms
        Mock<IProcessInstance> mockProcess = CreateMockProcess(0, "Slow...", "", delayMs: 5000);

        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Returns(mockProcess.Object);

        ReviewLauncherService service = CreateLauncher(mockRunner.Object);

        // Act
        LauncherResult result = await service.LaunchAsync(reviewEvent, LauncherRole.Reviewer, CancellationToken.None);

        // Assert
        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Contain("timed out");
        mockProcess.Verify(p => p.Kill(true), Times.Once);
    }

    [Theory]
    [InlineData("reviewer", "reviewer-cmd")]
    [InlineData("reviewed", "reviewed-cmd")]
    public async Task LaunchAsync_ShouldSelectCorrectSlotByRole(
        string roleName, string expectedCmd)
    {
        // Arrange
        LauncherRole role = roleName == "reviewer" ? LauncherRole.Reviewer : LauncherRole.Reviewed;
        var reviewEvent = new ReviewEvent
        {
            EventId = "test-slot",
            Repository = "scottlz0310/squirrel-notifier",
            PrNumber = 52,
            PrUrl = "https://github.com/scottlz0310/squirrel-notifier/pull/52",
            Source = "queue://review/queue",
        };

        ConfigureSettings(
            reviewerCmd: "reviewer-cmd", reviewerArgs: "--reviewer-arg",
            reviewedCmd: "reviewed-cmd", reviewedArgs: "--reviewed-arg");

        Mock<IProcessInstance> mockProcess = CreateMockProcess(0, string.Empty, string.Empty);
        ProcessStartInfo? capturedPsi = null;

        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Callback<ProcessStartInfo>(psi => capturedPsi = psi)
            .Returns(mockProcess.Object);

        ReviewLauncherService service = CreateLauncher(mockRunner.Object);

        // Act
        await service.LaunchAsync(reviewEvent, role, CancellationToken.None);

        // Assert
        capturedPsi.Should().NotBeNull();
        capturedPsi!.FileName.Should().Contain(expectedCmd);
        string expectedWorkingDirectory = role == LauncherRole.Reviewer
            ? Path.Combine(_tempDir, "launcher-workspace", "reviewer", "scottlz0310", "squirrel-notifier", "52")
            : Path.Combine(_tempDir, "checkouts", "squirrel-notifier");
        capturedPsi.WorkingDirectory.Should().Be(expectedWorkingDirectory);

        // 一時領域の付け替えは reviewer だけに行い、reviewed は利用者の checkout と環境をそのまま使う（#403）
        string scratchDirectory = Path.Combine(_tempDir, "s", "scottlz0310", "squirrel-notifier", "52");
        if (role == LauncherRole.Reviewer)
        {
            capturedPsi.Environment["TEMP"].Should().Be(scratchDirectory);
            capturedPsi.Environment["TMP"].Should().Be(scratchDirectory);
            capturedPsi.Environment[ReviewerWorkspaceLayout.ScratchDirectoryEnvironmentVariable].Should().Be(scratchDirectory);
            Directory.Exists(scratchDirectory).Should().BeTrue();
        }
        else
        {
            // テストを実行する環境が同じ変数を持つ場合（レビュー用の起動元など）は、その値がそのまま渡る
            capturedPsi.Environment.TryGetValue(ReviewerWorkspaceLayout.ScratchDirectoryEnvironmentVariable, out string? passed);
            passed.Should().Be(Environment.GetEnvironmentVariable(ReviewerWorkspaceLayout.ScratchDirectoryEnvironmentVariable));
            capturedPsi.Environment["TEMP"].Should().NotBe(scratchDirectory);
        }
    }

    [Fact]
    public async Task LaunchAsync_ShouldFailBeforeStartingProcess_WhenReviewedCheckoutMappingIsMissing()
    {
        ReviewEvent reviewEvent = CreateReviewEvent("missing-checkout");
        ConfigureSettings();
        _settingsService.UpdateRepositoryCheckoutMappings(new Dictionary<string, string>());
        var mockRunner = new Mock<IProcessRunner>();
        ReviewLauncherService service = CreateLauncher(mockRunner.Object);

        LauncherResult result = await service.LaunchAsync(reviewEvent, LauncherRole.Reviewed, CancellationToken.None);

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Contain("checkout mapping");
        mockRunner.Verify(r => r.Start(It.IsAny<ProcessStartInfo>()), Times.Never);
    }

    [Fact]
    public async Task LaunchAsync_ShouldPersistMaskedFailureDiagnostics()
    {
        const string secret = "diagnostic-secret-value";
        ReviewEvent reviewEvent = CreateReviewEvent("failed-diagnostics");
        ConfigureSettings();
        Mock<IProcessInstance> mockProcess = CreateMockProcess(17, string.Empty, $"first failure {secret}\nsecond failure");
        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Returns(mockProcess.Object);
        ReviewLauncherService service = CreateLauncher(
            mockRunner.Object,
            secretMasker: new SecretMasker([secret]));

        LauncherResult result = await service.LaunchAsync(reviewEvent, LauncherRole.Reviewer, CancellationToken.None);
        string log = await File.ReadAllTextAsync(Path.Combine(_tempDir, "winui3.log"));

        result.Success.Should().BeFalse();
        log.Should().Contain("ExitCode=17");
        log.Should().Contain($"WorkingDirectory={Path.Combine(_tempDir, "launcher-workspace", "reviewer", "scottlz0310", "squirrel-notifier", "52")}");
        log.Should().Contain("ResolvedExecutable=");
        log.Should().Contain("ExecutableKind=");
        log.Should().Contain("first failure *** | second failure");
        log.Should().NotContain(secret);
    }

    [Fact]
    public async Task LaunchAsync_ShouldRecordMaskedReviewerOutputWithExitCode()
    {
        const string secret = "recorded-secret-value";
        ReviewEvent reviewEvent = CreateReviewEvent("record-output");
        ConfigureSettings();
        Mock<IProcessInstance> mockProcess = CreateMockProcess(3, $"stdout line {secret}", "stderr line");
        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Returns(mockProcess.Object);
        ReviewLauncherService service = CreateLauncher(mockRunner.Object, secretMasker: new SecretMasker([secret]));

        await service.LaunchAsync(reviewEvent, LauncherRole.Reviewer, CancellationToken.None);

        string outputRoot = ReviewerOutputLayout.GetRoot(_tempDir);
        string file = Directory.GetFiles(outputRoot, "*.log", SearchOption.AllDirectories).Should().ContainSingle().Subject;
        string text = await File.ReadAllTextAsync(file);
        string log = await File.ReadAllTextAsync(Path.Combine(_tempDir, "winui3.log"));
        Path.GetDirectoryName(file).Should().Be(Path.Combine(outputRoot, "scottlz0310", "squirrel-notifier", "52"));
        text.Should().Contain("[note] Squirrel reviewer output. Repository=scottlz0310/squirrel-notifier; Pr=52; Agent=(custom); Resume=False; SessionId=(none)");
        text.Should().Contain("[stdout] stdout line ***");
        text.Should().Contain("[stderr] stderr line");
        text.Should().Contain("[note] プロセスが終了しました。ExitCode=3");
        text.Should().NotContain(secret);
        log.Should().Contain($"Recording reviewer output to: {file}");
    }

    [Fact]
    public async Task LaunchAsync_ShouldRecordTimeoutNote()
    {
        ReviewEvent reviewEvent = CreateReviewEvent("record-timeout");
        ConfigureSettings(timeoutMs: 200);
        Mock<IProcessInstance> mockProcess = CreateMockProcess(0, "Slow...", string.Empty, delayMs: 5000);
        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Returns(mockProcess.Object);
        ReviewLauncherService service = CreateLauncher(mockRunner.Object);

        await service.LaunchAsync(reviewEvent, LauncherRole.Reviewer, CancellationToken.None);

        string file = Directory.GetFiles(ReviewerOutputLayout.GetRoot(_tempDir), "*.log", SearchOption.AllDirectories).Should().ContainSingle().Subject;
        string text = await File.ReadAllTextAsync(file);
        text.Should().Contain("[stdout] Slow...");
        text.Should().Contain("[note] Review process was timed out. Watchdog=None");
    }

    [Theory]
    [InlineData("Reviewed", true)]
    [InlineData("Reviewer", false)]
    public async Task LaunchAsync_ShouldNotRecordOutput_WhenRoleIsReviewedOrCaptureIsDisabled(string roleName, bool captureEnabled)
    {
        ReviewEvent reviewEvent = CreateReviewEvent("no-record");
        ConfigureSettings();
        _settingsService.Settings.ReviewerOutputCaptureEnabled = captureEnabled;
        Mock<IProcessInstance> mockProcess = CreateMockProcess(0, "out", "err");
        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Returns(mockProcess.Object);
        ReviewLauncherService service = CreateLauncher(mockRunner.Object);

        LauncherResult result = await service.LaunchAsync(reviewEvent, Enum.Parse<LauncherRole>(roleName), CancellationToken.None);

        result.Success.Should().BeTrue();
        Directory.Exists(ReviewerOutputLayout.GetRoot(_tempDir)).Should().BeFalse();
    }

    [Fact]
    public async Task LaunchAsync_ShouldContinueWithoutRecording_WhenOutputFileCannotBeCreated()
    {
        ReviewEvent reviewEvent = CreateReviewEvent("record-fails");
        ConfigureSettings();
        await File.WriteAllTextAsync(ReviewerOutputLayout.GetRoot(_tempDir), "not a directory");
        Mock<IProcessInstance> mockProcess = CreateMockProcess(0, "out", "err");
        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Returns(mockProcess.Object);
        ReviewLauncherService service = CreateLauncher(mockRunner.Object);

        LauncherResult result = await service.LaunchAsync(reviewEvent, LauncherRole.Reviewer, CancellationToken.None);
        string log = await File.ReadAllTextAsync(Path.Combine(_tempDir, "winui3.log"));

        result.Success.Should().BeTrue();
        result.Stdout.Should().Be("out");
        log.Should().Contain("Reviewer output recording is disabled for this run:");
    }

    [Theory]
    [InlineData("codex")]
    [InlineData("claude")]
    public async Task LaunchAsync_ShouldExplainSkillInvocationFailure(string presetId)
    {
        LauncherAgentDefinition definition = LauncherAgentCatalog.Find(presetId)!;
        ConfigureSettings(
            reviewerCmd: definition.Command,
            reviewerArgs: definition.ReviewerArgumentsTemplate,
            reviewerResumeArgs: definition.ReviewerResumeArgumentsTemplate,
            reviewerPresetId: definition.Id);
        Mock<IProcessInstance> process = CreateMockProcess(
            42,
            string.Empty,
            "unknown skill: thread-owl-pr-reviewer");
        var runner = new Mock<IProcessRunner>();
        runner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Returns(process.Object);
        ReviewLauncherService service = CreateLauncher(runner.Object);

        LauncherResult result = await service.LaunchAsync(
            CreateReviewEvent("skill-failure"),
            LauncherRole.Reviewer,
            CancellationToken.None);

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Contain("skill が未配布");
        result.ErrorMessage.Should().Contain("unknown skill: thread-owl-pr-reviewer");
        string log = await File.ReadAllTextAsync(Path.Combine(_tempDir, "winui3.log"));
        log.Should().Contain("Review process failure:");
        log.Should().Contain("unknown skill: thread-owl-pr-reviewer");
    }

    [Theory]
    [InlineData("reviewer", "reviewer-cmd", "--reviewer-arg")]
    [InlineData("reviewed", "reviewed-cmd", "--reviewed-arg")]
    public async Task BuildCommandLine_ShouldSelectCorrectSlotByRole(
        string roleName, string expectedCmd, string expectedArg)
    {
        // Arrange
        LauncherRole role = roleName == "reviewer" ? LauncherRole.Reviewer : LauncherRole.Reviewed;
        var reviewEvent = new ReviewEvent
        {
            EventId = "test-copy",
            Repository = "scottlz0310/squirrel-notifier",
            PrNumber = 52,
            PrUrl = "https://github.com/scottlz0310/squirrel-notifier/pull/52",
            Source = "queue://review/queue",
        };

        ConfigureSettings(
            reviewerCmd: "reviewer-cmd", reviewerArgs: "--reviewer-arg",
            reviewedCmd: "reviewed-cmd", reviewedArgs: "--reviewed-arg");

        var mockRunner = new Mock<IProcessRunner>();
        ReviewLauncherService service = CreateLauncher(mockRunner.Object);

        // Act
        string commandLine = await service.BuildCommandLineAsync(reviewEvent, role);

        // Assert
        commandLine.Should().Be($"{expectedCmd} {expectedArg}");
        mockRunner.Verify(r => r.Start(It.IsAny<ProcessStartInfo>()), Times.Never);
    }

    [Fact]
    public async Task BuildCommandLine_ShouldExpandPlaceholdersAndQuoteArgumentsWithSpaces()
    {
        // Arrange: 既定のテンプレートは -p "<prompt>" 形式で、prompt にプレースホルダーを含む
        var reviewEvent = new ReviewEvent
        {
            EventId = "test-copy-2",
            Repository = "scottlz0310/squirrel-notifier",
            PrNumber = 123,
            PrUrl = "https://github.com/scottlz0310/squirrel-notifier/pull/123",
            Source = "queue://review/queue",
            Reason = "opened",
        };

        ConfigureSettings(
            reviewerCmd: "claude",
            reviewerArgs: "-p \"/thread-owl-pr-reviewer {owner}/{repo}#{prNumber} を {reason} モードでレビューしてください\" --verbose --output-format stream-json");

        var mockRunner = new Mock<IProcessRunner>();
        ReviewLauncherService service = CreateLauncher(mockRunner.Object);

        // Act
        string commandLine = await service.BuildCommandLineAsync(reviewEvent, LauncherRole.Reviewer);

        // Assert
        commandLine.Should().Be("claude -p \"/thread-owl-pr-reviewer scottlz0310/squirrel-notifier#123 を opened モードでレビューしてください\" --verbose --output-format stream-json");
    }

    [Theory]
    [InlineData("Reviewer", "codex", "codex exec --skip-git-repo-check --json '$thread-owl-pr-reviewer scottlz0310/squirrel-notifier#123 を opened モードでレビューしてください'")]
    [InlineData("Reviewed", "codex", "codex exec --json '$review-raven-thread-owl-cycle scottlz0310/squirrel-notifier#123 のレビュー指摘に対応してください'")]
    public async Task BuildCommandLine_ShouldUseSkillInvocationForCodex(string roleName, string presetId, string expected)
    {
        LauncherRole role = Enum.Parse<LauncherRole>(roleName);
        LauncherAgentDefinition definition = LauncherAgentCatalog.Find(presetId)!;
        ConfigureSettings(
            reviewerCmd: definition.Command,
            reviewerArgs: definition.ReviewerArgumentsTemplate,
            reviewedCmd: definition.Command,
            reviewedArgs: definition.ReviewedArgumentsTemplate,
            reviewerPresetId: presetId,
            reviewedPresetId: presetId);
        ReviewEvent reviewEvent = CreateReviewEvent("codex-skill-prompt");
        reviewEvent.Reason = "opened";
        reviewEvent.PrNumber = 123;
        reviewEvent.PrUrl = "https://github.com/scottlz0310/squirrel-notifier/pull/123";
        ReviewLauncherService service = CreateLauncher(new Mock<IProcessRunner>().Object);

        string commandLine = await service.BuildCommandLineAsync(reviewEvent, role);

        commandLine.Should().Be(expected);
    }

    [Fact]
    public async Task CodexLaunch_ShouldPrependDisableConfigForConfiguredStatuslineProvider()
    {
        LauncherAgentDefinition definition = LauncherAgentCatalog.Find("codex")!;
        ConfigureSettings(
            reviewerCmd: definition.Command,
            reviewerArgs: definition.ReviewerArgumentsTemplate,
            reviewerPresetId: "codex");
        ReviewEvent reviewEvent = CreateReviewEvent("codex-statusline-suppress");
        reviewEvent.Reason = "opened";
        reviewEvent.PrNumber = 123;
        reviewEvent.PrUrl = "https://github.com/scottlz0310/squirrel-notifier/pull/123";

        ProcessStartInfo? capturedStartInfo = null;
        var mockRunner = new Mock<IProcessRunner>();
        mockRunner
            .Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Callback<ProcessStartInfo>(psi => capturedStartInfo = psi)
            .Returns(CreateMockProcess(0, string.Empty, string.Empty).Object);

        ReviewLauncherService service = CreateLauncher(
            mockRunner.Object,
            codexStatuslineServerResolver: static () => "agent-statusline");

        LauncherLaunchInfo info = await service.GetLaunchInfoAsync(reviewEvent, LauncherRole.Reviewer);
        string commandLine = await service.BuildCommandLineAsync(reviewEvent, LauncherRole.Reviewer);
        LauncherResult launchResult = await service.LaunchAsync(reviewEvent, LauncherRole.Reviewer, CancellationToken.None);

        launchResult.Success.Should().BeTrue();
        info.Arguments.Take(3).Should().Equal("-c", "mcp_servers.agent-statusline.enabled=false", "exec");
        commandLine.Should().StartWith("codex -c mcp_servers.agent-statusline.enabled=false exec ");
        capturedStartInfo.Should().NotBeNull();
        GetLauncherArguments(capturedStartInfo!).Take(3).Should().Equal("-c", "mcp_servers.agent-statusline.enabled=false", "exec");
    }

    [Fact]
    public async Task NonCodexLaunch_ShouldNotPrependCodexStatuslineDisableConfig()
    {
        LauncherAgentDefinition definition = LauncherAgentCatalog.Find("claude")!;
        ConfigureSettings(
            reviewerCmd: definition.Command,
            reviewerArgs: definition.ReviewerArgumentsTemplate,
            reviewerPresetId: "claude");
        ReviewEvent reviewEvent = CreateReviewEvent("claude-no-codex-override");
        reviewEvent.Reason = "opened";
        reviewEvent.PrNumber = 123;
        reviewEvent.PrUrl = "https://github.com/scottlz0310/squirrel-notifier/pull/123";

        ReviewLauncherService service = CreateLauncher(
            new Mock<IProcessRunner>().Object,
            codexStatuslineServerResolver: static () => "agent-statusline");

        LauncherLaunchInfo info = await service.GetLaunchInfoAsync(reviewEvent, LauncherRole.Reviewer);

        info.Arguments.Should().NotContain("-c");
        info.Arguments.Should().NotContain("mcp_servers.agent-statusline.enabled=false");
    }

    // 完了を受け取った側が直後に次を起動しても、前の実行が残っている扱いで拒否しない
    [Theory]
    [InlineData("success")]
    [InlineData("start-failed")]
    [InlineData("cancelled")]
    public async Task StartSession_ShouldReleaseRunningStateBeforeCompletion(string scenario)
    {
        ConfigureSettings();
        var runner = new Mock<IProcessRunner>();
        if (scenario == "start-failed")
        {
            runner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Throws(new InvalidOperationException("start failed"));
        }
        else
        {
            runner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Returns(() => CreateMockProcess(0, string.Empty, string.Empty).Object);
        }

        var timeProvider = new RunningStateTimeProvider();
        ReviewLauncherService service = CreateLauncher(runner.Object, timeProvider);
        timeProvider.IsRunning = () => service.IsRunning;
        using var cancellation = new CancellationTokenSource();
        if (scenario == "cancelled")
        {
            await cancellation.CancelAsync();
        }

        AgentExecutionSession session = service.StartSession(CreateReviewEvent($"release-{scenario}"), LauncherRole.Reviewer, cancellation.Token);
        var events = new List<AgentExecutionEvent>();
        await foreach (AgentExecutionEvent executionEvent in session.ReadEventsAsync())
        {
            events.Add(executionEvent);
        }

        LauncherResult result = await session.Completion;
        result.Success.Should().Be(scenario == "success");
        AgentExecutionEvent completed = events.Single(item => item.Kind == AgentExecutionEventKind.Completed);
        completed.Timestamp.Should().Be(RunningStateTimeProvider.Released);
    }

    [Theory]
    [InlineData("claude", "Reviewer", "--resume")]
    [InlineData("claude", "Reviewed", "--resume")]
    [InlineData("copilot", "Reviewer", "--session-id")]
    [InlineData("copilot", "Reviewed", "--session-id")]
    public async Task LaunchAsync_ShouldSaveSessionThenResumeAndRemoveAfterResumeFailure(
        string presetId,
        string roleName,
        string resumeOption)
    {
        ConfigureClientAssignedSettings(presetId);
        LauncherRole role = Enum.Parse<LauncherRole>(roleName);
        var store = new RecordingSessionResumeStore();
        var processes = new Queue<IProcessInstance>(new[]
        {
            CreateMockProcess(0, "first", string.Empty).Object,
            CreateMockProcess(0, "second", string.Empty).Object,
            CreateMockProcess(1, string.Empty, "resume failed").Object,
        });
        var capturedArguments = new List<IReadOnlyList<string>>();
        var runner = new Mock<IProcessRunner>();
        runner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Callback<ProcessStartInfo>(psi => capturedArguments.Add(GetLauncherArguments(psi)))
            .Returns(() => processes.Dequeue());

        ReviewLauncherService service = CreateLauncher(
            runner.Object,
            sessionResumeStore: store);
        ReviewEvent reviewEvent = CreateReviewEvent("client-assigned-transition");

        LauncherResult first = await service.LaunchAsync(reviewEvent, role, CancellationToken.None);
        LauncherResult second = await service.LaunchAsync(reviewEvent, role, CancellationToken.None);
        LauncherResult failedResume = await service.LaunchAsync(reviewEvent, role, CancellationToken.None);

        first.Success.Should().BeTrue();
        second.Success.Should().BeTrue();
        failedResume.Success.Should().BeFalse();
        capturedArguments.Should().HaveCount(3);

        string sessionId = GetArgumentValue(capturedArguments[0], "--session-id");
        Guid.TryParseExact(sessionId, "D", out _).Should().BeTrue();
        capturedArguments[1].Should().ContainInOrder(resumeOption, sessionId);
        capturedArguments[2].Should().ContainInOrder(resumeOption, sessionId);
        store.SavedSessionIds.Should().Equal(Guid.Parse(sessionId), Guid.Parse(sessionId));
        store.RemoveCalls.Should().Be(1);
        store.Entry.Should().BeNull();
        failedResume.ResumeFailureMessage.Should().Be(SessionResumeMessageFormatter.BuildFailure());
        string log = await File.ReadAllTextAsync(Path.Combine(_tempDir, "winui3.log"));
        log.Should().Contain($"resumed session {sessionId[..8]}…");
        log.Should().Contain(SessionResumeMessageFormatter.BuildFailure());
        log.Should().NotContain(sessionId);
        runner.Verify(r => r.Start(It.IsAny<ProcessStartInfo>()), Times.Exactly(3));
    }

    [Theory]
    [InlineData("NotFound", "保存済みエントリがありません")]
    [InlineData("Expired", "TTL が切れています")]
    [InlineData("WorkingDirectoryMismatch", "working directory が保存時と一致しません")]
    public async Task LaunchAsync_ShouldStartNewSessionWhenResumeLookupMisses(
        string statusName,
        string expectedLog)
    {
        ConfigureClientAssignedSettings();
        SessionResumeLookupStatus status = Enum.Parse<SessionResumeLookupStatus>(statusName);
        var store = new RecordingSessionResumeStore { NextLookupStatus = status };
        Mock<IProcessInstance> process = CreateMockProcess(0, string.Empty, string.Empty);
        IReadOnlyList<string>? capturedArguments = null;
        var runner = new Mock<IProcessRunner>();
        runner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Callback<ProcessStartInfo>(psi => capturedArguments = GetLauncherArguments(psi))
            .Returns(process.Object);

        ReviewLauncherService service = CreateLauncher(runner.Object, sessionResumeStore: store);

        LauncherResult result = await service.LaunchAsync(
            CreateReviewEvent($"client-assigned-miss-{status}"),
            LauncherRole.Reviewer,
            CancellationToken.None);

        result.Success.Should().BeTrue();
        capturedArguments.Should().NotBeNull();
        capturedArguments!.Should().Contain("--session-id");
        capturedArguments.Should().NotContain("--resume");
        store.TryGetCalls.Should().Be(1);
        store.SavedSessionIds.Should().ContainSingle();
        string log = await File.ReadAllTextAsync(Path.Combine(_tempDir, "winui3.log"));
        log.Should().Contain(expectedLog);
    }

    [Theory]
    [InlineData("cancelled", 10000, "cancelled by user")]
    [InlineData("timed-out", 100, "timed out")]
    public async Task LaunchAsync_ShouldSaveNewSessionAfterCancellationOrTimeout(
        string completionMode,
        int timeoutMs,
        string expectedError)
    {
        ConfigureClientAssignedSettings();
        _settingsService.Settings.LauncherTimeoutMs = timeoutMs;
        var store = new RecordingSessionResumeStore();
        Mock<IProcessInstance> process = CreateMockProcess(0, string.Empty, string.Empty, delayMs: 5000);
        var processStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new Mock<IProcessRunner>();
        runner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Callback(() => processStarted.SetResult())
            .Returns(process.Object);
        ReviewLauncherService service = CreateLauncher(runner.Object, sessionResumeStore: store);
        using var cancellation = new CancellationTokenSource();

        Task<LauncherResult> launch = service.LaunchAsync(
            CreateReviewEvent($"client-assigned-{completionMode}"),
            LauncherRole.Reviewer,
            cancellation.Token);
        await processStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        if (completionMode == "cancelled")
        {
            cancellation.Cancel();
        }

        LauncherResult result = await launch;

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Contain(expectedError);
        store.SavedSessionIds.Should().ContainSingle();
        store.Entry.Should().NotBeNull();
        store.RemoveCalls.Should().Be(0);
    }

    [Fact]
    public async Task LaunchAsync_ShouldNotSaveNewSessionAfterNonZeroExit()
    {
        ConfigureClientAssignedSettings();
        var store = new RecordingSessionResumeStore();
        Mock<IProcessInstance> process = CreateMockProcess(17, string.Empty, "failed");
        var runner = new Mock<IProcessRunner>();
        runner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Returns(process.Object);
        ReviewLauncherService service = CreateLauncher(runner.Object, sessionResumeStore: store);

        LauncherResult result = await service.LaunchAsync(
            CreateReviewEvent("client-assigned-failed"),
            LauncherRole.Reviewer,
            CancellationToken.None);

        result.Success.Should().BeFalse();
        result.ExitCode.Should().Be(17);
        store.SavedSessionIds.Should().BeEmpty();
        store.RemoveCalls.Should().Be(0);
        store.Entry.Should().BeNull();
    }

    [Fact]
    public async Task LaunchAsync_ShouldNotReadOrWriteStoreWhenResumeIsDisabled()
    {
        ConfigureClientAssignedSettings();
        _settingsService.Settings.SessionResumeEnabled = false;
        var store = new RecordingSessionResumeStore
        {
            Entry = new SessionResumeEntry(
                Guid.NewGuid(),
                "claude",
                Path.Combine(_tempDir, "launcher-workspace", "reviewer", "scottlz0310", "squirrel-notifier", "52"),
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow),
        };
        Mock<IProcessInstance> process = CreateMockProcess(0, string.Empty, string.Empty);
        IReadOnlyList<string>? capturedArguments = null;
        var runner = new Mock<IProcessRunner>();
        runner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Callback<ProcessStartInfo>(psi => capturedArguments = GetLauncherArguments(psi))
            .Returns(process.Object);

        ReviewLauncherService service = CreateLauncher(runner.Object, sessionResumeStore: store);

        LauncherResult result = await service.LaunchAsync(CreateReviewEvent("resume-disabled"), LauncherRole.Reviewer, CancellationToken.None);

        result.Success.Should().BeTrue();
        capturedArguments.Should().NotBeNull();
        capturedArguments!.Should().NotContain("--session-id");
        capturedArguments.Should().NotContain("--resume");
        store.TryGetCalls.Should().Be(0);
        store.SavedSessionIds.Should().BeEmpty();
        store.RemoveCalls.Should().Be(0);
    }

    [Fact]
    public async Task LaunchAsync_ShouldKeepExistingCommandForUnsupportedResumePreset()
    {
        ConfigureSettings();

        _settingsService.Settings.SessionResumeEnabled = true;
        var store = new RecordingSessionResumeStore();
        Mock<IProcessInstance> process = CreateMockProcess(0, string.Empty, string.Empty);
        IReadOnlyList<string>? capturedArguments = null;
        var runner = new Mock<IProcessRunner>();
        runner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Callback<ProcessStartInfo>(psi => capturedArguments = GetLauncherArguments(psi))
            .Returns(process.Object);

        ReviewLauncherService service = CreateLauncher(runner.Object, sessionResumeStore: store);

        ReviewEvent reviewEvent = CreateReviewEvent("unsupported-custom");
        List<string> expectedArguments = LauncherArgumentBuilder.BuildArguments(
            _settingsService.Settings.ReviewerLauncherArguments,
            reviewEvent);

        LauncherResult result = await service.LaunchAsync(reviewEvent, LauncherRole.Reviewer, CancellationToken.None);

        result.Success.Should().BeTrue();
        capturedArguments.Should().NotBeNull();
        capturedArguments!.Should().Equal(expectedArguments);
        capturedArguments.Should().NotContain("--session-id");
        capturedArguments.Should().NotContain("--resume");
        store.TryGetCalls.Should().Be(0);
        store.SavedSessionIds.Should().BeEmpty();
        string log = await File.ReadAllTextAsync(Path.Combine(_tempDir, "winui3.log"));
        log.Should().Contain("現在の launcher 設定は resume に対応していません");
    }

    [Theory]
    [InlineData("codex", "resume")]
    [InlineData("agy", "--conversation")]
    public async Task LaunchAsync_ShouldPersistParsedSessionIdThenResume(string presetId, string resumeOption)
    {
        ConfigureParsedOutputSettings(presetId);
        Guid sessionId = Guid.Parse("01234567-89ab-cdef-0123-456789abcdef");
        string output = presetId == "codex"
            ? "{\"type\":\"thread.started\",\"thread_id\":\"" + sessionId.ToString("D") + "\"}\n"
                + "{\"type\":\"item.completed\",\"item\":{\"type\":\"agent_message\",\"text\":\"レビュー本文\"}}"
            : "{\"event\":\"step_update\",\"step_update\":{\"conversation_id\":\"" + sessionId.ToString("D")
                + "\",\"step_type\":\"agent_response\",\"text_delta\":\"レビュー本文\"}}\n"
                + "{\"event\":\"result\",\"result\":{\"conversation_id\":\"" + sessionId.ToString("D") + "\",\"status\":\"SUCCESS\"}}";
        var processes = new Queue<IProcessInstance>(new[]
        {
            CreateMockProcess(0, output, string.Empty).Object,
            CreateMockProcess(0, output, string.Empty).Object,
        });
        var capturedArguments = new List<IReadOnlyList<string>>();
        var runner = new Mock<IProcessRunner>();
        runner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Callback<ProcessStartInfo>(psi => capturedArguments.Add(GetLauncherArguments(psi)))
            .Returns(() => processes.Dequeue());
        var store = new RecordingSessionResumeStore();
        ReviewLauncherService service = CreateLauncher(runner.Object, sessionResumeStore: store);
        ReviewEvent reviewEvent = CreateReviewEvent($"parsed-session-{presetId}");

        LauncherResult first = await service.LaunchAsync(reviewEvent, LauncherRole.Reviewer, CancellationToken.None);
        LauncherResult second = await service.LaunchAsync(reviewEvent, LauncherRole.Reviewer, CancellationToken.None);

        first.Success.Should().BeTrue();
        second.Success.Should().BeTrue();
        capturedArguments.Should().HaveCount(2);
        capturedArguments[0].Should().NotContain(resumeOption);
        capturedArguments[1].Should().ContainInOrder(resumeOption, sessionId.ToString("D"));
        string.Join(" ", capturedArguments[0]).Should().Contain("thread-owl-pr-reviewer");
        string.Join(" ", capturedArguments[1]).Should().Contain("thread-owl-pr-reviewer");
        store.SavedSessionIds.Should().Equal(sessionId, sessionId);
        (first.Stdout.Contains("thread.started", StringComparison.Ordinal)
            || first.Stdout.Contains("step_update", StringComparison.Ordinal)).Should().BeTrue();
    }

    [Fact]
    public async Task StartSession_ShouldPublishCodexAgentMessageAsHumanReadableLog()
    {
        ConfigureParsedOutputSettings("codex");
        Guid sessionId = Guid.Parse("01234567-89ab-cdef-0123-456789abcdef");
        string output = "{\"type\":\"thread.started\",\"thread_id\":\"" + sessionId.ToString("D") + "\"}\n"
            + "{\"type\":\"item.completed\",\"item\":{\"type\":\"agent_message\",\"text\":\"レビュー本文\"}}";
        Mock<IProcessInstance> process = CreateMockProcess(0, output, string.Empty);
        var runner = new Mock<IProcessRunner>();
        runner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Returns(process.Object);
        ReviewLauncherService service = CreateLauncher(
            runner.Object,
            sessionResumeStore: new RecordingSessionResumeStore());

        AgentExecutionSession session = service.StartSession(
            CreateReviewEvent("codex-human-log"),
            LauncherRole.Reviewer,
            CancellationToken.None);
        var events = new List<AgentExecutionEvent>();
        await foreach (AgentExecutionEvent executionEvent in session.ReadEventsAsync())
        {
            events.Add(executionEvent);
        }

        events.Should().Contain(e => e.Kind == AgentExecutionEventKind.Stdout && e.Text == "レビュー本文");
        events.Should().NotContain(e => e.Text != null
            && e.Text.Contains("item.completed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task StartSession_ShouldPublishCopilotTextWithoutRepeatingFinalMessage()
    {
        ConfigureClientAssignedSettings("copilot");
        const string output = """
            {"type":"tool.execution_start","data":{"toolCallId":"one","arguments":"機密の引数"}}
            {"type":"tool.execution_complete","data":{"toolCallId":"one"}}
            {"type":"assistant.message_delta","data":{"messageId":"answer","deltaContent":"レビュー本文"}}
            {"type":"assistant.message","data":{"messageId":"answer","content":"レビュー本文"}}
            """;
        var runner = new Mock<IProcessRunner>();
        runner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Returns(CreateMockProcess(0, output, string.Empty).Object);
        ReviewLauncherService service = CreateLauncher(runner.Object);
        AgentExecutionSession session = service.StartSession(CreateReviewEvent("copilot-human-log"), LauncherRole.Reviewer, CancellationToken.None);
        var events = new List<AgentExecutionEvent>();
        await foreach (AgentExecutionEvent executionEvent in session.ReadEventsAsync())
        {
            events.Add(executionEvent);
        }

        (await session.Completion).Success.Should().BeTrue();
        events.Count(e => e.Kind == AgentExecutionEventKind.Stdout && e.Text == "レビュー本文").Should().Be(1);
        events.Should().NotContain(e => e.Text != null && (e.Text.Contains("機密の引数", StringComparison.Ordinal) || e.Text.Contains("assistant.message", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task LaunchAsync_ShouldNotReadOrWriteStoreWhenParsedOutputResumeIsDisabled()
    {
        ConfigureParsedOutputSettings("codex");
        _settingsService.Settings.SessionResumeEnabled = false;
        Guid sessionId = Guid.Parse("01234567-89ab-cdef-0123-456789abcdef");
        string output = "{\"type\":\"thread.started\",\"thread_id\":\"" + sessionId.ToString("D") + "\"}";
        var store = new RecordingSessionResumeStore
        {
            Entry = new SessionResumeEntry(
                sessionId,
                "codex",
                Path.Combine(_tempDir, "launcher-workspace", "reviewer", "scottlz0310", "squirrel-notifier", "52"),
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow),
        };
        Mock<IProcessInstance> process = CreateMockProcess(0, output, string.Empty);
        var runner = new Mock<IProcessRunner>();
        runner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Returns(process.Object);
        ReviewLauncherService service = CreateLauncher(runner.Object, sessionResumeStore: store);

        LauncherResult result = await service.LaunchAsync(
            CreateReviewEvent("parsed-resume-disabled"),
            LauncherRole.Reviewer,
            CancellationToken.None);

        result.Success.Should().BeTrue();
        store.TryGetCalls.Should().Be(0);
        store.SavedSessionIds.Should().BeEmpty();
        store.RemoveCalls.Should().Be(0);
    }

    [Fact]
    public async Task LaunchAsync_ShouldLogFailureAndAvoidSavingWhenParsedSessionIdIsInvalid()
    {
        ConfigureParsedOutputSettings("codex");
        const string output = "{\"type\":\"thread.started\",\"thread_id\":\"not-a-uuid\"}";
        var store = new RecordingSessionResumeStore();
        Mock<IProcessInstance> process = CreateMockProcess(0, output, string.Empty);
        var runner = new Mock<IProcessRunner>();
        runner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Returns(process.Object);
        ReviewLauncherService service = CreateLauncher(runner.Object, sessionResumeStore: store);

        LauncherResult result = await service.LaunchAsync(
            CreateReviewEvent("parsed-session-invalid"),
            LauncherRole.Reviewer,
            CancellationToken.None);
        string log = await File.ReadAllTextAsync(Path.Combine(_tempDir, "winui3.log"));

        result.Success.Should().BeTrue();
        store.SavedSessionIds.Should().BeEmpty();
        log.Should().Contain("セッション ID を抽出できませんでした");
        log.Should().Contain("D 形式 UUID");
    }

    [Fact]
    public async Task StartSession_ShouldPublishShortResumeMessageBeforeProcessOutput()
    {
        ConfigureClientAssignedSettings();
        Guid sessionId = Guid.Parse("01234567-89ab-cdef-0123-456789abcdef");
        var store = new RecordingSessionResumeStore
        {
            Entry = new SessionResumeEntry(
                sessionId,
                "claude",
                Path.Combine(_tempDir, "launcher-workspace", "reviewer", "scottlz0310", "squirrel-notifier", "52"),
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow),
        };
        Mock<IProcessInstance> process = CreateMockProcess(0, "agent-output", string.Empty);
        var runner = new Mock<IProcessRunner>();
        runner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Returns(process.Object);
        ReviewLauncherService service = CreateLauncher(
            runner.Object,
            sessionResumeStore: store);

        AgentExecutionSession session = service.StartSession(
            CreateReviewEvent("resume-live-log"),
            LauncherRole.Reviewer,
            CancellationToken.None);
        var events = new List<AgentExecutionEvent>();
        await foreach (AgentExecutionEvent executionEvent in session.ReadEventsAsync())
        {
            events.Add(executionEvent);
        }

        events[0].Kind.Should().Be(AgentExecutionEventKind.Stdout);
        events[0].Text.Should().Be("resumed session 01234567…");
        events[0].Text.Should().NotContain(sessionId.ToString("D"));
        events.Should().Contain(e => e.Text == "agent-output");
    }

    [Fact]
    public async Task BuildCommandLineAsync_ShouldUseSameResumeTemplateAndSessionIdAsLaunch()
    {
        ConfigureClientAssignedSettings();
        Guid sessionId = Guid.Parse("01234567-89ab-cdef-0123-456789abcdef");
        var store = new RecordingSessionResumeStore
        {
            Entry = new SessionResumeEntry(
                sessionId,
                "claude",
                Path.Combine(_tempDir, "launcher-workspace", "reviewer", "scottlz0310", "squirrel-notifier", "52"),
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow),
        };
        ReviewEvent reviewEvent = CreateReviewEvent("copy-resume");
        var runner = new Mock<IProcessRunner>();
        Mock<IProcessInstance> process = CreateMockProcess(0, string.Empty, string.Empty);
        IReadOnlyList<string>? capturedArguments = null;
        runner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Callback<ProcessStartInfo>(psi => capturedArguments = GetLauncherArguments(psi))
            .Returns(process.Object);
        ReviewLauncherService service = CreateLauncher(runner.Object, sessionResumeStore: store);

        string commandLine = await service.BuildCommandLineAsync(reviewEvent, LauncherRole.Reviewer);
        LauncherLaunchInfo resolved = await service.GetLaunchInfoAsync(reviewEvent, LauncherRole.Reviewer);
        LauncherResult result = await service.LaunchAsync(reviewEvent, LauncherRole.Reviewer, CancellationToken.None);

        result.Success.Should().BeTrue();
        commandLine.Should().Contain($"--resume {sessionId:D}");
        capturedArguments.Should().NotBeNull();
        capturedArguments!.Should().ContainInOrder("--resume", sessionId.ToString("D"));
        resolved.Arguments.Should().Equal(capturedArguments);
        runner.Verify(r => r.Start(It.IsAny<ProcessStartInfo>()), Times.Once);
    }

    [Theory]
    [InlineData("claude", "Reviewer", false)]
    [InlineData("claude", "Reviewed", false)]
    [InlineData("claude", "Reviewer", true)]
    [InlineData("claude", "Reviewed", true)]
    [InlineData("copilot", "Reviewer", false)]
    [InlineData("copilot", "Reviewed", false)]
    [InlineData("copilot", "Reviewer", true)]
    [InlineData("copilot", "Reviewed", true)]
    public async Task LaunchAsync_ShouldResumeSameSessionAndStopOnRepeatedStall(string presetId, string roleName, bool repeatFailure)
    {
        ConfigureClientAssignedSettings(presetId);
        _settingsService.Settings.LauncherTimeoutMs = 1800000;
        var clock = new LauncherWatchdogTests.ManualClock();
        Mock<IProcessInstance> first = CreateMockProcess(0, string.Empty, string.Empty);
        Mock<IProcessInstance> second = CreateMockProcess(0, string.Empty, string.Empty);
        first.Setup(p => p.WaitForExitAsync(It.IsAny<CancellationToken>()))
            .Returns((CancellationToken token) => token.CanBeCanceled ? Task.Delay(Timeout.Infinite, token) : Task.CompletedTask);
        if (repeatFailure)
        {
            second.Setup(p => p.WaitForExitAsync(It.IsAny<CancellationToken>()))
                .Returns((CancellationToken token) => token.CanBeCanceled ? Task.Delay(Timeout.Infinite, token) : Task.CompletedTask);
        }

        var processes = new Queue<IProcessInstance>([first.Object, second.Object, CreateMockProcess(0, string.Empty, string.Empty).Object]);
        var arguments = new List<IReadOnlyList<string>>();
        var runner = new Mock<IProcessRunner>();
        runner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Callback<ProcessStartInfo>(info => arguments.Add(GetLauncherArguments(info)))
            .Returns(() => processes.Dequeue());
        ReviewLauncherService service = CreateLauncher(runner.Object, timeProvider: clock);
        Task<LauncherResult> pending = service.LaunchAsync(CreateReviewEvent("stall-resume"), Enum.Parse<LauncherRole>(roleName), CancellationToken.None);
        Action tick = await clock.Timers.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        clock.Advance(TimeSpan.FromSeconds(600));
        tick();
        if (repeatFailure)
        {
            tick = await clock.Timers.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
            clock.Advance(TimeSpan.FromSeconds(600));
            tick();
        }

        LauncherResult result = await pending.WaitAsync(TimeSpan.FromSeconds(10));
        result.Success.Should().Be(!repeatFailure);
        arguments.Should().HaveCount(repeatFailure && roleName == "Reviewed" ? 3 : 2);
        GetArgumentValue(arguments[0], "--session-id").Should().Be(GetArgumentValue(arguments[1], presetId == "copilot" ? "--session-id" : "--resume"));
        first.Verify(p => p.Kill(true), Times.Once);
        first.Verify(p => p.WaitForExitAsync(CancellationToken.None), Times.Once);
    }

    [Theory]
    [InlineData("closed", "0123456789abcdef0123456789abcdef01234567")]
    [InlineData("open", "1123456789abcdef0123456789abcdef01234567")]
    public async Task LaunchAsync_ShouldNotResumeClosedOrMovedPullRequest(string state, string nextHead)
    {
        ConfigureClientAssignedSettings();
        _settingsService.Settings.LauncherTimeoutMs = 1800000;
        var clock = new LauncherWatchdogTests.ManualClock();
        var client = new Mock<IGhApiClient>();
        client.SetupSequence(x => x.GetAsync(It.IsAny<string>(), It.IsAny<string>(), false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(GhApiResult.Success("""{"state":"open","headSha":"0123456789abcdef0123456789abcdef01234567","baseRef":"main"}"""))
            .ReturnsAsync(GhApiResult.Success($$"""{"state":"{{state}}","headSha":"{{nextHead}}","baseRef":"main"}"""));
        Mock<IProcessInstance> process = CreateMockProcess(0, string.Empty, string.Empty);
        process.Setup(p => p.WaitForExitAsync(It.IsAny<CancellationToken>()))
            .Returns((CancellationToken token) => token.CanBeCanceled ? Task.Delay(Timeout.Infinite, token) : Task.CompletedTask);
        var runner = new Mock<IProcessRunner>();
        runner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Returns(process.Object);
        ReviewLauncherService service = CreateLauncher(runner.Object, timeProvider: clock, ghApiClient: client.Object);
        Task<LauncherResult> pending = service.LaunchAsync(CreateReviewEvent("head-guard"), LauncherRole.Reviewer, CancellationToken.None);
        Action tick = await clock.Timers.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        clock.Advance(TimeSpan.FromSeconds(600));
        tick();
        LauncherResult result = await pending.WaitAsync(TimeSpan.FromSeconds(10));
        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Contain("PR");
        runner.Verify(r => r.Start(It.IsAny<ProcessStartInfo>()), Times.Once);
    }

    [Theory]
    [InlineData(true, "0")]
    [InlineData(false, "30m")]
    public async Task GetLaunchInfoAsync_ShouldExposeEffectiveAgyTimeout(bool enabled, string expected)
    {
        ConfigureParsedOutputSettings("agy");
        _settingsService.Settings.SessionResumeEnabled = enabled;
        ReviewLauncherService service = CreateLauncher();
        LauncherLaunchInfo info = await service.GetLaunchInfoAsync(CreateReviewEvent("agy-timeout"), LauncherRole.Reviewer);
        GetArgumentValue(info.Arguments, "--print-timeout").Should().Be(expected);
    }

    [Theory]
    [InlineData("Reviewer")]
    [InlineData("Reviewed")]
    public async Task LaunchAsync_ShouldNotMonitorOrReadHeadWhenResumeDisabled(string roleName)
    {
        ConfigureClientAssignedSettings();
        _settingsService.Settings.SessionResumeEnabled = false;
        var clock = new LauncherWatchdogTests.ManualClock();
        var client = new Mock<IGhApiClient>(MockBehavior.Strict);
        Mock<IProcessInstance> process = CreateMockProcess(0, string.Empty, string.Empty);
        var runner = new Mock<IProcessRunner>();
        runner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Returns(process.Object);
        ReviewLauncherService service = CreateLauncher(runner.Object, timeProvider: clock, ghApiClient: client.Object);
        LauncherResult result = await service.LaunchAsync(CreateReviewEvent("resume-disabled"), Enum.Parse<LauncherRole>(roleName), CancellationToken.None);
        result.Success.Should().BeTrue();
        clock.Timers.Reader.TryRead(out _).Should().BeFalse();
        client.VerifyNoOtherCalls();
        runner.Verify(r => r.Start(It.IsAny<ProcessStartInfo>()), Times.Once);
    }

    [Theory]
    [InlineData("claude", "Reviewer", "success")]
    [InlineData("codex", "Reviewer", "success")]
    [InlineData("agy", "Reviewer", "success")]
    [InlineData("copilot", "Reviewer", "success")]
    [InlineData("claude", "Reviewed", "success")]
    [InlineData("codex", "Reviewed", "success")]
    [InlineData("agy", "Reviewed", "success")]
    [InlineData("copilot", "Reviewed", "success")]
    [InlineData("copilot", "Reviewer", "failed")]
    [InlineData("claude", "Reviewer", "failed")]
    [InlineData("claude", "Reviewed", "failed")]
    [InlineData("claude", "Reviewer", "timeout")]
    [InlineData("claude", "Reviewed", "cancel")]
    [InlineData("claude", "Reviewer", "missing")]
    [InlineData("claude", "Reviewer", "moved-before-notify")]
    [InlineData("claude", "Reviewer", "moved-before-post")]
    public async Task LaunchAsync_ShouldNotifyExistingReviewedSessionAndEscalateOnce(string presetId, string roleName, string deliveryMode)
    {
        ConfigureClientAssignedSettings(presetId);
        _settingsService.Settings.LauncherTimeoutMs = 1800000;
        ReviewEvent reviewEvent = CreateReviewEvent("recovery-notification");
        LauncherRole role = Enum.Parse<LauncherRole>(roleName);
        var store = new SessionResumeStore(_tempDir);
        var resolver = new LauncherWorkingDirectoryResolver(_settingsService);
        Guid reviewedId = Guid.NewGuid();
        Guid reviewerId = Guid.NewGuid();
        await store.SaveAsync(reviewEvent, LauncherRole.Reviewer, presetId, resolver.Resolve(reviewEvent, LauncherRole.Reviewer), reviewerId);
        if (deliveryMode != "missing")
        {
            await store.SaveAsync(reviewEvent, LauncherRole.Reviewed, presetId, resolver.Resolve(reviewEvent, LauncherRole.Reviewed), reviewedId);
        }

        var clock = new LauncherWatchdogTests.ManualClock();
        Mock<IProcessInstance> first = CreateMockProcess(0, string.Empty, string.Empty);
        Mock<IProcessInstance> second = CreateMockProcess(0, string.Empty, string.Empty);
        Mock<IProcessInstance> notification = CreateMockProcess(deliveryMode == "success" ? 0 : 1, string.Empty, string.Empty);
        foreach (Mock<IProcessInstance> process in new[] { first, second })
        {
            process.Setup(p => p.WaitForExitAsync(It.IsAny<CancellationToken>()))
                .Returns((CancellationToken token) => token.CanBeCanceled ? Task.Delay(Timeout.Infinite, token) : Task.CompletedTask);
        }

        if (deliveryMode is "timeout" or "cancel")
        {
            notification.Setup(p => p.WaitForExitAsync(It.IsAny<CancellationToken>()))
                .Returns((CancellationToken token) => token.CanBeCanceled ? Task.Delay(Timeout.Infinite, token) : Task.CompletedTask);
        }

        var processes = new Queue<IProcessInstance>([first.Object, second.Object, notification.Object]);
        var launched = new List<ProcessStartInfo>();
        var runner = new Mock<IProcessRunner>();
        runner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Callback<ProcessStartInfo>(launched.Add).Returns(() => processes.Dequeue());
        var reporter = new Mock<IRunnerEscalationReporter>();
        reporter.Setup(r => r.ReportAsync(reviewEvent, It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync("PR に対応依頼を投稿しました。");
        var notifications = new Mock<INotificationService>();
        var client = new Mock<IGhApiClient>();
        int reads = 0;
        client.Setup(c => c.GetAsync(It.IsAny<string>(), It.IsAny<string>(), false, It.IsAny<CancellationToken>())).ReturnsAsync(() =>
        {
            reads++;
            bool moved = (deliveryMode == "moved-before-notify" && reads >= 3) || (deliveryMode == "moved-before-post" && reads >= 5);
            string head = (moved ? "1" : "0") + "123456789abcdef0123456789abcdef01234567";
            return GhApiResult.Success($$"""{"state":"open","headSha":"{{head}}","baseRef":"main"}""");
        });
        ReviewLauncherService service = CreateLauncher(runner.Object, clock, sessionResumeStore: store, ghApiClient: client.Object, escalationReporter: reporter.Object, notificationService: notifications.Object);
        Task<LauncherResult> pending = service.LaunchAsync(reviewEvent, role, CancellationToken.None);
        for (int attempt = 0; attempt < 2; attempt++)
        {
            Action tick = await clock.Timers.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
            clock.Advance(TimeSpan.FromSeconds(600));
            tick();
        }

        if (deliveryMode is "timeout" or "cancel")
        {
            Action tick = await clock.Timers.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
            if (deliveryMode == "cancel")
            {
                service.Cancel();
            }
            else
            {
                clock.Advance(TimeSpan.FromSeconds(600));
                tick();
            }
        }

        LauncherResult result = await pending.WaitAsync(TimeSpan.FromSeconds(10));
        result.Success.Should().BeFalse();
        bool escalated = deliveryMode is "failed" or "timeout" or "missing";
        reporter.Verify(r => r.ReportAsync(reviewEvent, It.IsAny<string>(), It.IsAny<CancellationToken>()), escalated ? Times.Once() : Times.Never());
        notifications.Verify(n => n.NotifyRunnerEscalation(It.IsAny<string>()), deliveryMode is "success" or "cancel" ? Times.Never() : Times.Once());
        launched.Should().HaveCount(deliveryMode is "missing" or "moved-before-notify" ? 2 : 3);
        if (launched.Count == 3)
        {
            IReadOnlyList<string> arguments = GetLauncherArguments(launched[2]);
            arguments.Should().Contain(reviewedId.ToString("D"));
            arguments.Should().Contain(arg => arg.StartsWith("ランナー通知:", StringComparison.Ordinal));
            arguments.Should().NotContain(arg => arg.Contains("review-raven-thread-owl-cycle", StringComparison.Ordinal));
            launched[2].WorkingDirectory.Should().Be(resolver.Resolve(reviewEvent, LauncherRole.Reviewed));
        }

        if (deliveryMode == "failed")
        {
            (await store.TryGetAsync(reviewEvent, LauncherRole.Reviewed, presetId, resolver.Resolve(reviewEvent, LauncherRole.Reviewed))).Status.Should().Be(SessionResumeLookupStatus.Found);
        }

        service.IsRunning.Should().BeFalse();
    }

    private void ConfigureClientAssignedSettings(string presetId = "claude")
    {
        LauncherAgentDefinition definition = LauncherAgentCatalog.Find(presetId)!;
        ConfigureSettings(
            reviewerCmd: definition.Command,
            reviewerArgs: definition.ReviewerArgumentsTemplate,
            reviewerResumeArgs: definition.ReviewerResumeArgumentsTemplate,
            reviewedCmd: definition.Command,
            reviewedArgs: definition.ReviewedArgumentsTemplate,
            reviewedResumeArgs: definition.ReviewedResumeArgumentsTemplate,
            sessionResumeEnabled: true,
            reviewerPresetId: definition.Id,
            reviewedPresetId: definition.Id);
    }

    private void ConfigureParsedOutputSettings(string presetId)
    {
        LauncherAgentDefinition definition = LauncherAgentCatalog.Find(presetId)!;
        definition.SessionIdSupply.Should().Be(SessionIdSupply.ParsedFromOutput);
        ConfigureSettings(
            reviewerCmd: definition.Command,
            reviewerArgs: definition.ReviewerArgumentsTemplate,
            reviewerResumeArgs: definition.ReviewerResumeArgumentsTemplate,
            reviewedCmd: definition.Command,
            reviewedArgs: definition.ReviewedArgumentsTemplate,
            reviewedResumeArgs: definition.ReviewedResumeArgumentsTemplate,
            sessionResumeEnabled: true,
            reviewerPresetId: definition.Id,
            reviewedPresetId: definition.Id);
    }

    private static string GetArgumentValue(IReadOnlyList<string> arguments, string option)
    {
        int optionIndex = -1;
        for (int index = 0; index < arguments.Count; index++)
        {
            if (arguments[index] == option)
            {
                optionIndex = index;
                break;
            }
        }

        optionIndex.Should().BeGreaterThanOrEqualTo(
            0,
            "arguments に {0} が含まれること。実際の引数: {1}",
            option,
            string.Join(" | ", arguments));
        optionIndex.Should().BeLessThan(arguments.Count - 1);
        return arguments[optionIndex + 1];
    }

    private static IReadOnlyList<string> GetLauncherArguments(ProcessStartInfo startInfo)
    {
        if (startInfo.ArgumentList.Count > 0)
        {
            return [.. startInfo.ArgumentList];
        }

        var arguments = new List<string>();
        for (int index = 0; ; index++)
        {
            string name = AgentProcessStartInfoFactory.ArgumentEnvironmentVariablePrefix + index;
            if (!startInfo.Environment.TryGetValue(name, out string? value))
            {
                break;
            }

            value.Should().NotBeNull();
            arguments.Add(value!);
        }

        return arguments;
    }

    // ---- #566: 本体の終了後も出力パイプが閉じない場合 ----
    [Theory]
    [InlineData(0, true, true)]
    [InlineData(0, true, false)]
    [InlineData(0, false, true)]
    [InlineData(1, true, true)]
    public async Task LaunchAsync_ShouldCompleteByExitCodeWhenOutputStaysOpenAfterExit(int exitCode, bool stdoutOpen, bool stderrOpen)
    {
        ConfigureSettings();
        var clock = new LauncherWatchdogTests.ManualClock();
        Mock<IProcessInstance> process = CreateLingeringOutputProcess(exitCode, stdoutOpen, stderrOpen);
        var runner = new Mock<IProcessRunner>();
        runner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Returns(process.Object);
        ReviewLauncherService service = CreateLauncher(runner.Object, timeProvider: clock);

        AgentExecutionSession session = service.StartSession(CreateReviewEvent("lingering-output"), LauncherRole.Reviewer, CancellationToken.None);
        Action drainTimeout = await clock.Timers.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        session.Completion.IsCompleted.Should().BeFalse("猶予が切れるまでは出力を読み切ろうとする");
        drainTimeout();
        LauncherResult result = await session.Completion.WaitAsync(TimeSpan.FromSeconds(10));

        result.Success.Should().Be(exitCode == 0);
        result.ExitCode.Should().Be(exitCode);
        result.Stdout.Should().Be("out-line");
        result.Stderr.Should().Be("err-line");
        process.Verify(p => p.Kill(It.IsAny<bool>()), Times.Never);

        var published = new List<string>();
        await foreach (AgentExecutionEvent executionEvent in session.ReadEventsAsync())
        {
            if (executionEvent.Kind == AgentExecutionEventKind.Stdout)
            {
                published.Add(executionEvent.Text!);
            }
        }

        string openStreams = string.Join(", ", new[] { stdoutOpen ? "stdout" : null, stderrOpen ? "stderr" : null }.OfType<string>());
        published.Should().ContainSingle(line => line.Contains("読み取りを打ち切りました", StringComparison.Ordinal))
            .Which.Should().EndWith($"未クローズ: {openStreams}");
        string recordPath = Directory.GetFiles(ReviewerOutputLayout.GetRoot(_tempDir), "*.log", SearchOption.AllDirectories).Should().ContainSingle().Subject;
        (await File.ReadAllTextAsync(recordPath)).Should().Contain("読み取りを打ち切りました").And.Contain($"ExitCode={exitCode}");
    }

    [Theory]
    [InlineData("claude", "Reviewer")]
    [InlineData("codex", "Reviewer")]
    [InlineData("claude", "Reviewed")]
    [InlineData("codex", "Reviewed")]
    public async Task LaunchAsync_ShouldNotFailOrResumeWhenWatchdogFiresWhileDrainingExitedProcess(string presetId, string roleName)
    {
        ConfigureClientAssignedSettings(presetId);
        _settingsService.Settings.LauncherTimeoutMs = 1800000;
        var clock = new LauncherWatchdogTests.ManualClock();
        Mock<IProcessInstance> process = CreateLingeringOutputProcess(0, stdoutOpen: true, stderrOpen: true);
        var runner = new Mock<IProcessRunner>();
        runner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Returns(process.Object);
        ReviewLauncherService service = CreateLauncher(runner.Object, timeProvider: clock);

        Task<LauncherResult> pending = service.LaunchAsync(CreateReviewEvent("drain-watchdog"), Enum.Parse<LauncherRole>(roleName), CancellationToken.None);
        Action watchdogTick = await clock.Timers.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        Action drainTimeout = await clock.Timers.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        clock.Advance(TimeSpan.FromSeconds(600));
        watchdogTick();
        pending.IsCompleted.Should().BeFalse();
        drainTimeout();
        LauncherResult result = await pending.WaitAsync(TimeSpan.FromSeconds(10));

        result.Success.Should().BeTrue();
        runner.Verify(r => r.Start(It.IsAny<ProcessStartInfo>()), Times.Once);
        process.Verify(p => p.Kill(It.IsAny<bool>()), Times.Never);
    }

    [Fact]
    public async Task LaunchAsync_ShouldNotTimeOutWhileDrainingExitedProcess()
    {
        ConfigureSettings(timeoutMs: 2000);
        var clock = new LauncherWatchdogTests.ManualClock();
        Mock<IProcessInstance> process = CreateLingeringOutputProcess(0, stdoutOpen: true, stderrOpen: true);
        var runner = new Mock<IProcessRunner>();
        runner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Returns(process.Object);
        ReviewLauncherService service = CreateLauncher(runner.Object, timeProvider: clock);

        Task<LauncherResult> pending = service.LaunchAsync(CreateReviewEvent("drain-launcher-timeout"), LauncherRole.Reviewer, CancellationToken.None);
        Action drainTimeout = await clock.Timers.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        await Task.Delay(2500);
        pending.IsCompleted.Should().BeFalse("本体の終了後は LauncherTimeoutMs の対象外");
        drainTimeout();
        LauncherResult result = await pending.WaitAsync(TimeSpan.FromSeconds(10));

        result.Success.Should().BeTrue();
    }

    [Fact]
    public async Task Cancel_ShouldStopDrainingExitedProcess()
    {
        ConfigureSettings();
        var clock = new LauncherWatchdogTests.ManualClock();
        Mock<IProcessInstance> process = CreateLingeringOutputProcess(0, stdoutOpen: true, stderrOpen: true);
        var runner = new Mock<IProcessRunner>();
        runner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Returns(process.Object);
        ReviewLauncherService service = CreateLauncher(runner.Object, timeProvider: clock);

        AgentExecutionSession session = service.StartSession(CreateReviewEvent("drain-cancel"), LauncherRole.Reviewer, CancellationToken.None);
        await clock.Timers.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        service.Cancel();
        LauncherResult result = await session.Completion.WaitAsync(TimeSpan.FromSeconds(10));

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Contain("cancelled by user");
    }

    // 子孫プロセスが書き込み側を保持するパイプを再現する。内容を返した後は EOF を返さず、
    // 読み取りがキャンセルされるまで待たせる.
    private Mock<IProcessInstance> CreateLingeringOutputProcess(int exitCode, bool stdoutOpen, bool stderrOpen)
    {
        Mock<IProcessInstance> process = CreateMockProcess(exitCode, string.Empty, string.Empty);
        process.SetupGet(p => p.StandardOutput).Returns(CreateReader("out-line\n", stdoutOpen));
        process.SetupGet(p => p.StandardError).Returns(CreateReader("err-line\n", stderrOpen));
        return process;

        static StreamReader CreateReader(string content, bool keepOpen)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(content);
            return new StreamReader(keepOpen ? new LingeringPipeStream(bytes) : new MemoryStream(bytes), Encoding.Latin1);
        }
    }

    private sealed class LingeringPipeStream(byte[] content) : MemoryStream(content)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            int read = await base.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
            }

            return read;
        }
    }

    // ---- #143: 実行イベントのストリーミング ----

    // イベント時刻の DI を検証するための固定時刻プロバイダー
    // 時刻を作る時点で実行中かどうかを、返す値で観測する
    private sealed class RunningStateTimeProvider : TimeProvider
    {
        public static readonly DateTimeOffset Released = DateTimeOffset.UnixEpoch;

        public Func<bool> IsRunning { get; set; } = () => false;

        public override DateTimeOffset GetUtcNow() => IsRunning() ? Released.AddDays(1) : Released;
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        public static readonly DateTimeOffset FixedNow = new(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => FixedNow;
    }

    private static ReviewEvent CreateReviewEvent(string eventId = "test-stream") => new()
    {
        EventId = eventId,
        Repository = "scottlz0310/squirrel-notifier",
        PrNumber = 52,
        PrUrl = "https://github.com/scottlz0310/squirrel-notifier/pull/52",
        Source = "queue://review/queue",
    };

    // stdout を実行中に逐次供給できる mock process。実プロセス同様、Kill でパイプが閉じて
    // 読み取り側が EOF / IOException で終了する挙動を再現する.
    private Mock<IProcessInstance> CreatePipeMockProcess(
        out StreamWriter stdoutWriter,
        out TaskCompletionSource exitTcs,
        TaskCompletionSource? processStarted = null)
    {
        var server = new AnonymousPipeServerStream(PipeDirection.Out);
        var client = new AnonymousPipeClientStream(PipeDirection.In, server.ClientSafePipeHandle);
        stdoutWriter = new StreamWriter(server, new UTF8Encoding(false)) { AutoFlush = true };

        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        exitTcs = tcs;

        var mockProcess = new Mock<IProcessInstance>();
        mockProcess.SetupGet(p => p.ExitCode).Returns(0);
        mockProcess.SetupGet(p => p.StandardOutput).Returns(new StreamReader(client, Encoding.Latin1));
        mockProcess.SetupGet(p => p.StandardError).Returns(new StreamReader(new MemoryStream(), Encoding.Latin1));
        mockProcess.SetupGet(p => p.StandardInput).Returns(new StreamWriter(new MemoryStream()));
        mockProcess.Setup(p => p.WaitForExitAsync(It.IsAny<CancellationToken>()))
            .Returns((CancellationToken t) =>
            {
                processStarted?.TrySetResult();
                return tcs.Task.WaitAsync(t);
            });
        mockProcess.Setup(p => p.Kill(It.IsAny<bool>())).Callback(server.Dispose);
        return mockProcess;
    }

    [Fact]
    public async Task StartSession_ShouldStreamStdoutAndProgressBeforeProcessExit()
    {
        // Arrange
        const string progressLine = "@squirrel-progress {\"schemaVersion\":1,\"phaseIndex\":3,\"totalPhases\":8,\"phaseLabel\":\"修正\",\"message\":\"accept 2件\"}";
        const string malformedLine = "@squirrel-progress {broken";

        ConfigureSettings();
        Mock<IProcessInstance> mockProcess = CreatePipeMockProcess(out StreamWriter stdout, out TaskCompletionSource exitTcs);

        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Returns(mockProcess.Object);

        ReviewLauncherService service = CreateLauncher(mockRunner.Object, new FixedTimeProvider());

        // Act
        AgentExecutionSession session = service.StartSession(CreateReviewEvent(), LauncherRole.Reviewer, CancellationToken.None);

        using var readTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using IAsyncEnumerator<AgentExecutionEvent> events = session.ReadEventsAsync(readTimeout.Token).GetAsyncEnumerator();

        // Assert: 通常ログはプロセス終了前に届く（#143 AC）
        await stdout.WriteLineAsync("plain log line");
        (await events.MoveNextAsync()).Should().BeTrue();
        events.Current.Kind.Should().Be(AgentExecutionEventKind.Stdout);
        events.Current.Text.Should().Be("plain log line");
        events.Current.Timestamp.Should().Be(FixedTimeProvider.FixedNow);
        session.Completion.IsCompleted.Should().BeFalse("プロセス終了前に stdout が購読側へ届くこと");

        // 構造化 progress event は型付きモデルへ変換される
        await stdout.WriteLineAsync(progressLine);
        (await events.MoveNextAsync()).Should().BeTrue();
        events.Current.Kind.Should().Be(AgentExecutionEventKind.Progress);
        events.Current.Progress.Should().NotBeNull();
        events.Current.Progress!.PhaseIndex.Should().Be(3);
        events.Current.Progress.TotalPhases.Should().Be(8);
        events.Current.Progress.PhaseLabel.Should().Be("修正");

        // malformed な progress 行は通常ログとして流れ、実行は失敗しない
        await stdout.WriteLineAsync(malformedLine);
        (await events.MoveNextAsync()).Should().BeTrue();
        events.Current.Kind.Should().Be(AgentExecutionEventKind.Stdout);
        events.Current.Text.Should().Be(malformedLine);

        // EOF + プロセス終了 → terminal event で列挙が終端する
        stdout.Dispose();
        exitTcs.SetResult();

        (await events.MoveNextAsync()).Should().BeTrue();
        events.Current.Kind.Should().Be(AgentExecutionEventKind.Completed);
        events.Current.Outcome.Should().Be(AgentExecutionOutcome.Succeeded);
        events.Current.Result.Should().NotBeNull();
        events.Current.Result!.ExitCode.Should().Be(0);
        (await events.MoveNextAsync()).Should().BeFalse("terminal event の後にイベントは無い");

        // LauncherResult の集約 stdout は progress 行も含めた全行を保持する（既存セマンティクス維持）
        LauncherResult result = await session.Completion;
        result.Success.Should().BeTrue();
        result.Stdout.Should().Be($"plain log line\n{progressLine}\n{malformedLine}");
    }

    [Fact]
    public async Task StartSession_ShouldExtractProgressFromClaudeStreamJsonEvents()
    {
        // Arrange: claude -p --verbose --output-format stream-json の stdout を模す（#187）
        const string initEvent = """{"type":"system","subtype":"init","session_id":"s1","tools":["Bash"]}""";
        const string assistantTextEvent = """{"type":"assistant","message":{"role":"assistant","content":[{"type":"text","text":"レビューを開始します。"}]},"session_id":"s1"}""";
        const string toolResultEvent = """{"type":"user","message":{"role":"user","content":[{"type":"tool_result","tool_use_id":"toolu_01","content":[{"type":"text","text":"@squirrel-progress {\"schemaVersion\":1,\"phaseIndex\":2,\"totalPhases\":8,\"phaseLabel\":\"分類\"}"}]}]},"session_id":"s1"}""";
        const string unknownEvent = """{"type":"unknown_future_event","data":"x"}""";

        ConfigureSettings();
        Mock<IProcessInstance> mockProcess = CreatePipeMockProcess(out StreamWriter stdout, out TaskCompletionSource exitTcs);

        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Returns(mockProcess.Object);

        ReviewLauncherService service = CreateLauncher(mockRunner.Object, new FixedTimeProvider());

        // Act
        AgentExecutionSession session = service.StartSession(CreateReviewEvent(), LauncherRole.Reviewer, CancellationToken.None);

        using var readTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using IAsyncEnumerator<AgentExecutionEvent> events = session.ReadEventsAsync(readTimeout.Token).GetAsyncEnumerator();

        // Assert: init イベントは抑制され、assistant テキストが通常ログとして届く
        await stdout.WriteLineAsync(initEvent);
        await stdout.WriteLineAsync(assistantTextEvent);
        (await events.MoveNextAsync()).Should().BeTrue();
        events.Current.Kind.Should().Be(AgentExecutionEventKind.Stdout);
        events.Current.Text.Should().Be("レビューを開始します。");
        session.Completion.IsCompleted.Should().BeFalse("プロセス終了前にログが購読側へ届くこと");

        // tool_result 内のマーカーはプロセス終了前に progress event として届く（#187 AC）
        await stdout.WriteLineAsync(toolResultEvent);
        (await events.MoveNextAsync()).Should().BeTrue();
        events.Current.Kind.Should().Be(AgentExecutionEventKind.Progress);
        events.Current.Progress!.PhaseIndex.Should().Be(2);
        events.Current.Progress.PhaseLabel.Should().Be("分類");

        // 未知 type の JSON 行は生の行のまま通常ログとして流れ、実行は失敗しない
        await stdout.WriteLineAsync(unknownEvent);
        (await events.MoveNextAsync()).Should().BeTrue();
        events.Current.Kind.Should().Be(AgentExecutionEventKind.Stdout);
        events.Current.Text.Should().Be(unknownEvent);

        stdout.Dispose();
        exitTcs.SetResult();

        (await events.MoveNextAsync()).Should().BeTrue();
        events.Current.Kind.Should().Be(AgentExecutionEventKind.Completed);
        events.Current.Outcome.Should().Be(AgentExecutionOutcome.Succeeded);
    }

    [Fact]
    public async Task StartSession_ShouldEmitCancelledTerminalEvent_WhenCancelled()
    {
        // Arrange: Kill のコールバックがパイプを閉じるため、writer 側の後始末は不要
        ConfigureSettings();
        var processStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Mock<IProcessInstance> mockProcess = CreatePipeMockProcess(out _, out _, processStarted);

        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Returns(mockProcess.Object);

        ReviewLauncherService service = CreateLauncher(mockRunner.Object);
        using var cts = new CancellationTokenSource();

        // Act
        AgentExecutionSession session = service.StartSession(CreateReviewEvent("test-stream-cancel"), LauncherRole.Reviewer, cts.Token);
        await processStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        cts.Cancel();

        LauncherResult result = await session.Completion;

        // Assert: キャンセルは terminal event（Cancelled）として通知され、reader task も残存しない
        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Contain("cancelled by user");
        mockProcess.Verify(p => p.Kill(true), Times.Once);

        var events = new List<AgentExecutionEvent>();
        await foreach (AgentExecutionEvent e in session.ReadEventsAsync())
        {
            events.Add(e);
        }

        events.Should().ContainSingle(e => e.Kind == AgentExecutionEventKind.Completed)
            .Which.Outcome.Should().Be(AgentExecutionOutcome.Cancelled);
    }

    [Fact]
    public async Task StartSession_ShouldEmitCancelledTerminalEvent_WhenCancelMethodInvoked()
    {
        // Arrange: Cancel() は内部 CTS のみを cancel し、呼び出し元トークンは cancel されない経路。
        // timeout（TimedOut）に誤分類されないことを固定する（#143 レビュー対応）
        ConfigureSettings();
        var processStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Mock<IProcessInstance> mockProcess = CreatePipeMockProcess(out _, out _, processStarted);

        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Returns(mockProcess.Object);

        ReviewLauncherService service = CreateLauncher(mockRunner.Object);

        // Act
        AgentExecutionSession session = service.StartSession(CreateReviewEvent("test-stream-cancel-method"), LauncherRole.Reviewer, CancellationToken.None);
        await processStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        service.Cancel();

        LauncherResult result = await session.Completion;

        // Assert: Cancel() 自身と OCE ハンドラの両方が Kill を呼ぶため AtLeastOnce で検証
        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Contain("cancelled by user");
        mockProcess.Verify(p => p.Kill(true), Times.AtLeastOnce);

        var events = new List<AgentExecutionEvent>();
        await foreach (AgentExecutionEvent e in session.ReadEventsAsync())
        {
            events.Add(e);
        }

        events.Should().ContainSingle(e => e.Kind == AgentExecutionEventKind.Completed)
            .Which.Outcome.Should().Be(AgentExecutionOutcome.Cancelled);
    }

    [Fact]
    public async Task StartSession_ShouldNotStartProcess_WhenCancelledImmediatelyAfterStartSession()
    {
        // Arrange: StartSession 直後（fire-and-forget の RunSessionAsync がプロセスを起動する前）に
        // Cancel() を呼ぶ開始前レース。CTS は StartSession 内で生成済みのため cancel が
        // combinedToken に届き、プロセスは起動されず Cancelled で終端する（#143 レビュー対応）
        ConfigureSettings();
        Mock<IProcessInstance> mockProcess = CreateMockProcess(0, "should not run", "");

        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Returns(mockProcess.Object);

        ReviewLauncherService service = CreateLauncher(mockRunner.Object);

        // Act: StartSession が戻った直後に同期的に Cancel する
        AgentExecutionSession session = service.StartSession(CreateReviewEvent("test-stream-cancel-before-start"), LauncherRole.Reviewer, CancellationToken.None);
        service.Cancel();

        LauncherResult result = await session.Completion;

        // Assert
        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Contain("cancelled by user");
        mockRunner.Verify(r => r.Start(It.IsAny<ProcessStartInfo>()), Times.Never);

        var events = new List<AgentExecutionEvent>();
        await foreach (AgentExecutionEvent e in session.ReadEventsAsync())
        {
            events.Add(e);
        }

        events.Should().ContainSingle(e => e.Kind == AgentExecutionEventKind.Completed)
            .Which.Outcome.Should().Be(AgentExecutionOutcome.Cancelled);
    }

    [Fact]
    public async Task StartSession_ShouldEmitTimedOutTerminalEvent_WhenTimedOut()
    {
        // Arrange
        ConfigureSettings(timeoutMs: 200);
        Mock<IProcessInstance> mockProcess = CreateMockProcess(0, "Slow...", "", delayMs: 5000);

        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Returns(mockProcess.Object);

        ReviewLauncherService service = CreateLauncher(mockRunner.Object);

        // Act
        AgentExecutionSession session = service.StartSession(CreateReviewEvent("test-stream-timeout"), LauncherRole.Reviewer, CancellationToken.None);
        LauncherResult result = await session.Completion;

        // Assert
        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Contain("timed out");

        var events = new List<AgentExecutionEvent>();
        await foreach (AgentExecutionEvent e in session.ReadEventsAsync())
        {
            events.Add(e);
        }

        events.Should().ContainSingle(e => e.Kind == AgentExecutionEventKind.Completed)
            .Which.Outcome.Should().Be(AgentExecutionOutcome.TimedOut);
    }

    [Fact]
    public async Task StartSession_ShouldReturnFailedSession_WhenAlreadyRunning()
    {
        // Arrange
        ConfigureSettings();
        Mock<IProcessInstance> mockProcess = CreateMockProcess(0, "Running...", "", delayMs: 1000);

        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Returns(mockProcess.Object);

        ReviewLauncherService service = CreateLauncher(mockRunner.Object);

        // Act: 1 本目の実行中に 2 本目のセッションを開始する
        Task<LauncherResult> firstRun = service.LaunchAsync(CreateReviewEvent("test-stream-busy-1"), LauncherRole.Reviewer, CancellationToken.None);
        await Task.Delay(100);
        AgentExecutionSession second = service.StartSession(CreateReviewEvent("test-stream-busy-2"), LauncherRole.Reviewer, CancellationToken.None);

        // Assert: 同時実行抑止は即座に Failed の terminal event を持つセッションになる
        LauncherResult secondResult = await second.Completion;
        secondResult.Success.Should().BeFalse();
        secondResult.ErrorMessage.Should().Contain("already running");

        var events = new List<AgentExecutionEvent>();
        await foreach (AgentExecutionEvent e in second.ReadEventsAsync())
        {
            events.Add(e);
        }

        events.Should().ContainSingle().Which.Outcome.Should().Be(AgentExecutionOutcome.Failed);

        (await firstRun).Success.Should().BeTrue();
    }

    // 保留したレビューの再評価（#339）は、IsRunning が false に戻った後でないと再び実行中と判定される
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(0, true)]
    public async Task RunCompleted_ShouldBeRaisedOnceAfterIsRunningReturnsToFalse(int exitCode, bool processStartThrows)
    {
        // Arrange
        ConfigureSettings();
        var mockRunner = new Mock<IProcessRunner>();
        if (processStartThrows)
        {
            mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Throws(new InvalidOperationException("start failed"));
        }
        else
        {
            mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Returns(CreateMockProcess(exitCode, "", "").Object);
        }

        ReviewLauncherService service = CreateLauncher(mockRunner.Object);
        var raised = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        int raisedCount = 0;
        service.RunCompleted += (_, _) =>
        {
            Interlocked.Increment(ref raisedCount);
            raised.TrySetResult(service.IsRunning);
        };

        // Act
        await service.LaunchAsync(CreateReviewEvent("test-run-completed"), LauncherRole.Reviewer, CancellationToken.None);
        bool isRunningWhenRaised = await raised.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Assert
        isRunningWhenRaised.Should().BeFalse();
        raisedCount.Should().Be(1);
    }

    [Fact]
    public async Task RunCompleted_ShouldNotBeRaised_WhenStartIsRejectedWhileRunning()
    {
        // Arrange
        ConfigureSettings();
        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Returns(CreateMockProcess(0, "", "", delayMs: 500).Object);
        ReviewLauncherService service = CreateLauncher(mockRunner.Object);
        int raisedCount = 0;
        service.RunCompleted += (_, _) => Interlocked.Increment(ref raisedCount);

        // Act: 1 本目の実行中に拒否される 2 本目を開始し、1 本目の終了まで待つ
        var firstCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        service.RunCompleted += (_, _) => firstCompleted.TrySetResult();
        AgentExecutionSession first = service.StartSession(CreateReviewEvent("test-run-completed-1"), LauncherRole.Reviewer, CancellationToken.None);
        AgentExecutionSession rejected = service.StartSession(CreateReviewEvent("test-run-completed-2"), LauncherRole.Reviewer, CancellationToken.None);
        await rejected.Completion;
        await first.Completion;
        await firstCompleted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Assert
        raisedCount.Should().Be(1);
    }

    // 作業領域の片付け（#403）は、実行中の reviewer と同じ PR の領域を消さない
    [Theory]
    [InlineData("Reviewer", "SCOTTLZ0310/Squirrel-Notifier", 52, true)]
    [InlineData("Reviewer", "scottlz0310/squirrel-notifier", 53, false)]
    [InlineData("Reviewer", "scottlz0310/other", 52, false)]
    [InlineData("Reviewed", "scottlz0310/squirrel-notifier", 52, false)]
    public async Task IsReviewerRunningFor_ShouldMatchOnlyRunningReviewerPullRequest(
        string roleName, string repository, int prNumber, bool expectedWhileRunning)
    {
        ConfigureSettings();
        ReviewLauncherService? service = null;
        bool? whileRunning = null;
        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Callback<ProcessStartInfo>(_ => whileRunning = service!.IsReviewerRunningFor(repository, prNumber))
            .Returns(CreateMockProcess(0, "", "").Object);
        service = CreateLauncher(mockRunner.Object);

        await service.LaunchAsync(CreateReviewEvent("test-running-for"), Enum.Parse<LauncherRole>(roleName), CancellationToken.None);

        whileRunning.Should().Be(expectedWhileRunning);
        service.IsReviewerRunningFor(repository, prNumber).Should().BeFalse();
    }

    [Fact]
    public async Task LaunchAsync_ShouldDecodeUtf8BomOutputCorrectly_WithoutLatin1Corruption()
    {
        // 子プロセス出力が UTF-8 BOM で始まる場合、StreamReader(detectEncodingFromByteOrderMarks: true) は
        // 自動的に UTF-8 へ切り替わる。Latin-1 範囲の非 ASCII 文字（café, señor 等）も含めて
        // 壊れずに復元されることを検証する（#252 レビュー指摘）
        const string line1 = "café au lait";
        const string line2 = "grüße";
        const string line3 = "señor";
        const string line4 = "日本語テスト";

        var stdoutMs = new MemoryStream();
        using (var writer = new StreamWriter(stdoutMs, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), bufferSize: 1024, leaveOpen: true))
        {
            writer.WriteLine(line1);
            writer.WriteLine(line2);
            writer.WriteLine(line3);
            writer.WriteLine(line4);
        }

        stdoutMs.Position = 0;
        var reader = new StreamReader(stdoutMs, Encoding.Latin1, detectEncodingFromByteOrderMarks: true);

        ConfigureSettings(reviewerCmd: "launcher-cmd", reviewerArgs: "--launcher-arg");

        var mockProcess = new Mock<IProcessInstance>();
        mockProcess.SetupGet(p => p.ExitCode).Returns(0);
        mockProcess.SetupGet(p => p.StandardOutput).Returns(reader);
        mockProcess.SetupGet(p => p.StandardError).Returns(new StreamReader(new MemoryStream(), Encoding.Latin1));
        mockProcess.SetupGet(p => p.StandardInput).Returns(new StreamWriter(new MemoryStream()));
        mockProcess.Setup(p => p.WaitForExitAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Returns(mockProcess.Object);

        ReviewLauncherService service = CreateLauncher(mockRunner.Object);
        LauncherResult result = await service.LaunchAsync(
            CreateReviewEvent("test-bom-encoding"),
            LauncherRole.Reviewer,
            CancellationToken.None);

        result.Success.Should().BeTrue();
        result.Stdout.Should().Contain(line1);
        result.Stdout.Should().Contain(line2);
        result.Stdout.Should().Contain(line3);
        result.Stdout.Should().Contain(line4);
    }


    [Theory]
    [InlineData("success", true, 2)]
    [InlineData("retry-failed", false, 2)]
    [InlineData("retry-conflict", false, 2)]
    [InlineData("authentication", false, 1)]
    [InlineData("different-session", false, 1)]
    [InlineData("stdout-started", false, 1)]
    [InlineData("fresh-session", false, 1)]
    [InlineData("reviewed-role", false, 1)]
    [InlineData("other-agent", false, 1)]
    public async Task StartSession_ShouldRecoverOnlyCodexReviewerStartupConflict(string scenario, bool success, int starts)
    {
        string preset = scenario == "other-agent" ? "agy" : "codex";
        ConfigureParsedOutputSettings(preset);
        Guid oldId = Guid.Parse("01234567-89ab-cdef-0123-456789abcdef");
        Guid newId = Guid.Parse("11111111-2222-3333-4444-555555555555");
        LauncherRole role = scenario == "reviewed-role" ? LauncherRole.Reviewed : LauncherRole.Reviewer;
        ReviewEvent reviewEvent = CreateReviewEvent("session-conflict");
        var resolver = new LauncherWorkingDirectoryResolver(_settingsService);
        var store = new RecordingSessionResumeStore
        {
            Entry = scenario == "fresh-session" ? null : new SessionResumeEntry(oldId, preset, resolver.Resolve(reviewEvent, role), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow),
        };
        string conflict = $"failed to initialize thread persistence: thread-store conflict: thread {oldId:D} already has an active writer";
        string stderr = scenario switch
        {
            "authentication" => "authentication failed",
            "different-session" => conflict.Replace(oldId.ToString("D"), newId.ToString("D"), StringComparison.Ordinal),
            _ => conflict,
        };
        string newOutput = "{\"type\":\"thread.started\",\"thread_id\":\"" + newId.ToString("D") + "\"}\n";
        var processes = new Queue<IProcessInstance>(new[]
        {
            CreateMockProcess(1, scenario == "stdout-started" ? newOutput : string.Empty, stderr).Object,
            CreateMockProcess(success ? 0 : 1, success ? newOutput : string.Empty, scenario == "retry-conflict" ? conflict : "new process failed").Object,
        });
        var launched = new List<ProcessStartInfo>();
        var runner = new Mock<IProcessRunner>();
        runner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Callback<ProcessStartInfo>(launched.Add)
            .Returns(() => processes.Dequeue());
        ReviewLauncherService service = CreateLauncher(runner.Object, sessionResumeStore: store);
        AgentExecutionSession session = service.StartSession(reviewEvent, role, CancellationToken.None);
        LauncherResult result = await session.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        var events = new List<AgentExecutionEvent>();
        await foreach (AgentExecutionEvent executionEvent in session.ReadEventsAsync())
        {
            events.Add(executionEvent);
        }

        result.Success.Should().Be(success);
        launched.Should().HaveCount(starts);
        store.RemoveCalls.Should().Be(scenario == "fresh-session" ? 0 : 1);
        if (starts == 2)
        {
            GetLauncherArguments(launched[0]).Should().ContainInOrder("resume", oldId.ToString("D"));
            GetLauncherArguments(launched[1]).Should().NotContain("resume").And.NotContain(oldId.ToString("D"));
            launched[1].WorkingDirectory.Should().Be(launched[0].WorkingDirectory);
            events.Should().Contain(e => e.Kind == AgentExecutionEventKind.Stdout && e.Text != null && e.Text.Contains("新規セッションで一度だけ", StringComparison.Ordinal));
            string log = await File.ReadAllTextAsync(Path.Combine(_tempDir, "winui3.log"));
            log.Should().Contain("セッションの起動競合を検出しました");
            events.FindAll(e => e.Kind == AgentExecutionEventKind.Completed).Should().HaveCount(1);
        }

        if (success)
        {
            store.SavedSessionIds.Should().Equal(newId);
            result.Stdout.Should().Be(newOutput.TrimEnd('\n'));
        }
        else
        {
            store.SavedSessionIds.Should().BeEmpty();
        }
    }

    [Theory]
    [InlineData("head-moved")]
    [InlineData("settings-changed")]
    [InlineData("cancelled")]
    [InlineData("store-failed")]
    public async Task LaunchAsync_ShouldNotRecoverConflictWhenRunCannotContinue(string reason)
    {
        ConfigureParsedOutputSettings("codex");
        Guid sessionId = Guid.Parse("01234567-89ab-cdef-0123-456789abcdef");
        ReviewEvent reviewEvent = CreateReviewEvent("conflict-guard");
        var store = new RecordingSessionResumeStore
        {
            Entry = new SessionResumeEntry(sessionId, "codex", new LauncherWorkingDirectoryResolver(_settingsService).Resolve(reviewEvent, LauncherRole.Reviewer), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow),
            FailRemove = reason == "store-failed",
        };
        var client = new Mock<IGhApiClient>();
        string head = "0123456789abcdef0123456789abcdef01234567";
        client.Setup(c => c.GetAsync(It.IsAny<string>(), It.IsAny<string>(), false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => GhApiResult.Success("{\"state\":\"open\",\"headSha\":\"" + head + "\",\"baseRef\":\"main\"}"));
        using var cancellation = new CancellationTokenSource();
        var runner = new Mock<IProcessRunner>();
        runner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Callback(() =>
            {
                if (reason == "head-moved")
                {
                    head = new string('a', 40);
                }
                else if (reason == "settings-changed")
                {
                    _settingsService.Settings.SessionResumeEnabled = false;
                }
                else if (reason == "cancelled")
                {
                    cancellation.Cancel();
                }
            })
            .Returns(CreateMockProcess(1, string.Empty, $"failed to initialize thread persistence: thread-store conflict: thread {sessionId:D} already has an active writer").Object);
        ReviewLauncherService service = CreateLauncher(runner.Object, sessionResumeStore: store, ghApiClient: client.Object);
        LauncherResult result = await service.LaunchAsync(reviewEvent, LauncherRole.Reviewer, cancellation.Token).WaitAsync(TimeSpan.FromSeconds(10));
        result.Success.Should().BeFalse();
        runner.Verify(r => r.Start(It.IsAny<ProcessStartInfo>()), Times.Once());
        result.ErrorMessage.Should().Contain(reason switch
        {
            "head-moved" => "HEADが変わりました",
            "settings-changed" => "設定が変わった",
            "store-failed" => "保存または破棄に失敗",
            _ => "cancelled",
        });
    }

    private sealed class RecordingSessionResumeStore : ISessionResumeStore
    {
        public SessionResumeEntry? Entry { get; set; }

        public SessionResumeLookupStatus NextLookupStatus { get; set; } = SessionResumeLookupStatus.NotFound;

        public int TryGetCalls { get; private set; }

        public int RemoveCalls { get; private set; }

        public bool FailRemove { get; set; }

        public List<Guid> SavedSessionIds { get; } = [];

        public Task<SessionResumeLookupResult> TryGetAsync(
            ReviewEvent reviewEvent,
            LauncherRole role,
            string agentId,
            string workingDirectory,
            CancellationToken cancellationToken = default)
        {
            TryGetCalls++;
            if (Entry is not null)
            {
                return Task.FromResult(new SessionResumeLookupResult(SessionResumeLookupStatus.Found, Entry));
            }

            return Task.FromResult(new SessionResumeLookupResult(NextLookupStatus, null));
        }

        public Task SaveAsync(
            ReviewEvent reviewEvent,
            LauncherRole role,
            string agentId,
            string workingDirectory,
            Guid sessionId,
            CancellationToken cancellationToken = default)
        {
            SavedSessionIds.Add(sessionId);
            Entry = new SessionResumeEntry(
                sessionId,
                agentId,
                workingDirectory,
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow);
            return Task.CompletedTask;
        }

        public Task RemoveAsync(
            ReviewEvent reviewEvent,
            LauncherRole role,
            string agentId,
            CancellationToken cancellationToken = default)
        {
            RemoveCalls++;
            if (FailRemove)
            {
                throw new IOException("store remove failed");
            }

            Entry = null;
            return Task.CompletedTask;
        }
    }
}
