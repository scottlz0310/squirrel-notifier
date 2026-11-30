// <copyright file="McpSubscriptionServiceTests.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

#pragma warning disable IDE0008


using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Moq;
using SquirrelNotifier.WinUI3.Helpers;
using SquirrelNotifier.WinUI3.Models;
using SquirrelNotifier.WinUI3.Services;
using Xunit;

namespace SquirrelNotifier.WinUI3.Tests.Services;

public class McpSubscriptionServiceTests : IDisposable
{
    private const string _waitingForGatewayLog = "Waiting for mcp-gateway to become ready";

    private readonly string _settingsDirectory;
    private readonly SettingsService _settingsService;
    private readonly Mock<INotificationService> _mockNotificationService;
    private readonly INotificationService _notificationService;
    private readonly LoggingService _loggingService;

    public McpSubscriptionServiceTests()
    {
        _settingsDirectory = Path.Combine(Path.GetTempPath(), $"McpSubscriptionServiceTests_{Guid.NewGuid()}");
        _settingsService = new SettingsService(_settingsDirectory, pnpmBinDir: string.Empty);
        // 実環境の .cmd shim を解決すると ArgumentList が使われないため、プロセスモックの判定を壊す。
        _settingsService.Settings.SubscriberCommandPath = "squirrel-notifier-test-subscriber";
        _mockNotificationService = new Mock<INotificationService>();
        _notificationService = _mockNotificationService.Object;
        _loggingService = new LoggingService(_settingsDirectory);
    }

    public void Dispose()
    {
        if (Directory.Exists(_settingsDirectory))
        {
            Directory.Delete(_settingsDirectory, true);
        }
    }

    private static IProcessInstance CreateMockProcess(int exitCode, string stdout, string stderr)
    {
        byte[] stdoutBytes = Encoding.UTF8.GetBytes(stdout);
        var stdoutStream = new MemoryStream(stdoutBytes);
        var stdoutReader = new StreamReader(stdoutStream);

        byte[] stderrBytes = Encoding.UTF8.GetBytes(stderr);
        var stderrStream = new MemoryStream(stderrBytes);
        var stderrReader = new StreamReader(stderrStream);

        var mock = new Mock<IProcessInstance>();
        mock.SetupGet(p => p.ExitCode).Returns(exitCode);
        mock.SetupGet(p => p.StandardOutput).Returns(stdoutReader);
        mock.SetupGet(p => p.StandardError).Returns(stderrReader);
        mock.Setup(p => p.WaitForExitAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        return mock.Object;
    }

    private static IProcessInstance CreateConnectionRefusedProcess()
        => CreateMockProcess(1, string.Empty, "connect ECONNREFUSED 127.0.0.1:3000");

    // 検証したい経路を通り終えたあとループを畳むための subscriber。購読ループの停止と
    // 同じ経路（トークンのキャンセル）で終わるため、余分な失敗ログや待機が記録されない
    private static IProcessInstance CreateLoopStoppingProcess(CancellationTokenSource loopCts)
    {
        loopCts.Cancel();

        var mock = new Mock<IProcessInstance>();
        mock.SetupGet(p => p.ExitCode).Returns(0);
        mock.SetupGet(p => p.StandardOutput).Returns(new StreamReader(new MemoryStream()));
        mock.SetupGet(p => p.StandardError).Returns(new StreamReader(new MemoryStream()));
        mock.Setup(p => p.WaitForExitAsync(It.IsAny<CancellationToken>()))
            .Returns<CancellationToken>(token => Task.FromCanceled(token));

        return mock.Object;
    }

    // preflight（--help）と購読の起動を区別し、購読側だけを呼び出し回数で切り替える
    private static Mock<IProcessRunner> CreateScriptedRunner(
        IProcessInstance preflightProcess,
        Func<int, IProcessInstance> respondToSubscriptionCall)
    {
        int subscriptionCallCount = 0;
        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Returns<ProcessStartInfo>(psi => psi.ArgumentList.Contains("--help")
                ? preflightProcess
                : respondToSubscriptionCall(Interlocked.Increment(ref subscriptionCallCount)));

        return mockRunner;
    }

    private static Task InvokeSubscriptionLoopAsync(McpSubscriptionService service, CancellationToken token)
    {
        var runMethod = typeof(McpSubscriptionService).GetMethod(
            "RunSubscriptionLoopAsync",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        runMethod.Should().NotBeNull();

        return (Task)runMethod!.Invoke(service, new object[] { token })!;
    }

    // 非認証エラーは確定後も自動回復待機（60s〜）へ入るため、確定エラーへの遷移だけを
    // 検証するテストでは自動回復待機に入った時点でループを畳む
    private async Task InvokeSubscriptionLoopUntilAutoRecoveryAsync(McpSubscriptionService service)
    {
        using var cts = new CancellationTokenSource();
        void OnLogAppended(object? sender, string line)
        {
            if (line.Contains("Entering auto-recovery mode", StringComparison.Ordinal))
            {
                cts.Cancel();
            }
        }

        _loggingService.LogAppended += OnLogAppended;
        try
        {
            await InvokeSubscriptionLoopAsync(service, cts.Token);
        }
        finally
        {
            _loggingService.LogAppended -= OnLogAppended;
        }
    }

    // 更新の適用中に開始されると、保留の保存より後に受信したレビューが再起動で失われる（#569）
    [Fact]
    public async Task SuspendForRestartAsync_ShouldRejectEveryStartUntilResumed()
    {
        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Throws(new InvalidOperationException("起動しない"));
        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object, maxRetries: 0);
        List<string> statuses = [];
        service.StatusTextChanged += (_, text) => statuses.Add(text);

        await service.SuspendForRestartAsync();
        service.Start();
        SubscriptionStartResult result = await service.StartAsync();

        service.State.Should().Be(SubscriptionState.Stopped);
        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Be("更新の適用中のため、購読を開始できません。");
        statuses.Should().Contain("更新の適用中のため、購読を開始できません。");
        mockRunner.Verify(r => r.Start(It.IsAny<ProcessStartInfo>()), Times.Never);

        service.ResumeAfterRestartFailure();
        service.State.Should().Be(SubscriptionState.Stopped, "解除だけでは開始しない");
        SubscriptionStartResult resumed = await service.StartAsync();

        resumed.ErrorMessage.Should().NotBe("更新の適用中のため、購読を開始できません。");
        mockRunner.Verify(r => r.Start(It.IsAny<ProcessStartInfo>()), Times.AtLeastOnce);
        await service.StopAsync();
    }

    [Fact]
    public async Task Start_ShouldSucceedAndResubscribeOnSuccessJson()
    {
        // Arrange
        string successJson = JsonSerializer.Serialize(new SubscriptionResult
        {
            Route = "subscription",
            NotificationReceived = true,
            FinalText = "New review event",
            RecommendedNextAction = "Review now",
            ServerUrl = "http://localhost:3000"
        });

        var preflightProcess = CreateMockProcess(0, "help", "");
        var subscriptionProcess = CreateMockProcess(0, successJson, "");

        var mockRunner = new Mock<IProcessRunner>();
        int startCount = 0;

        var testCts = new CancellationTokenSource();

        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Returns<ProcessStartInfo>(psi =>
            {
                startCount++;
                if (psi.ArgumentList.Contains("--help"))
                {
                    return preflightProcess;
                }

                testCts.Cancel();
                return subscriptionProcess;
            });

        Environment.SetEnvironmentVariable("MCP_PROBE_AUTH_TOKEN", "test-token-value");

        try
        {
            var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object);

            var runMethod = typeof(McpSubscriptionService).GetMethod("RunSubscriptionLoopAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            runMethod.Should().NotBeNull();

            // Act
            var task = (Task)runMethod!.Invoke(service, new object[] { testCts.Token })!;
            await task;

            // Assert
            startCount.Should().Be(2); // 1 preflight + 1 subscription
            service.State.Should().Be(SubscriptionState.Running);
            service.LastError.Should().BeEmpty();
        }
        finally
        {
            Environment.SetEnvironmentVariable("MCP_PROBE_AUTH_TOKEN", null);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task Start_ShouldResubscribeWithoutConsumingRetryOnNotificationTimeout(int exitCode)
    {
        // Arrange: NOTIFICATION_TIMEOUT は待機満了の正常応答。subscriber は非ゼロ終了することがある
        string timeoutJson = JsonSerializer.Serialize(new SubscriptionResult
        {
            Route = "timeout",
            ErrorCode = "NOTIFICATION_TIMEOUT",
            NotificationReceived = false,
        });

        var preflightProcess = CreateMockProcess(0, "help", "");

        var mockRunner = new Mock<IProcessRunner>();
        int subscriptionStartCount = 0;

        var testCts = new CancellationTokenSource();

        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Returns<ProcessStartInfo>(psi =>
            {
                if (psi.ArgumentList.Contains("--help"))
                {
                    return preflightProcess;
                }

                subscriptionStartCount++;
                if (subscriptionStartCount >= 2)
                {
                    testCts.Cancel();
                }

                return CreateMockProcess(exitCode, timeoutJson, "auth token source: cache");
            });

        // maxRetries: 0 → エラー扱いなら 1 回目のプロセス終了で即 max retries exceeded になる
        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object, maxRetries: 0);
        var runMethod = typeof(McpSubscriptionService).GetMethod("RunSubscriptionLoopAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        // Act
        var task = (Task)runMethod!.Invoke(service, new object[] { testCts.Token })!;
        await task;

        // Assert: リトライを消費せず 2 回目の購読プロセスが起動している
        subscriptionStartCount.Should().BeGreaterThanOrEqualTo(2);
        service.State.Should().NotBe(SubscriptionState.Error);
        service.LastError.Should().BeEmpty();
    }

    [Theory]
    [InlineData("failed", "ERR_01", "Gateway failed")]
    [InlineData("timeout", null, "Timeout occurred")]
    public async Task Start_ShouldTransitionToErrorOnFailureJson(string route, string? errorCode, string message)
    {
        // Arrange
        string failureJson = JsonSerializer.Serialize(new SubscriptionResult
        {
            Route = route,
            ErrorCode = errorCode,
            FinalText = message
        });

        var preflightProcess = CreateMockProcess(0, "help", "");
        var subscriptionProcess = CreateMockProcess(0, failureJson, "");

        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Returns<ProcessStartInfo>(psi => psi.ArgumentList.Contains("--help") ? preflightProcess : subscriptionProcess);

        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object, maxRetries: 0);

        // Act
        await InvokeSubscriptionLoopUntilAutoRecoveryAsync(service);

        // Assert
        service.State.Should().Be(SubscriptionState.Error);
        service.LastError.Should().Contain(route);
    }

    [Theory]
    [InlineData("{invalid-json}")]
    [InlineData("")]
    [InlineData("{\"serverUrl\":\"http://foo\"}")]
    public async Task Start_ShouldTransitionToErrorOnInvalidOrMissingRouteJson(string badStdout)
    {
        // Arrange
        var preflightProcess = CreateMockProcess(0, "help", "");
        var subscriptionProcess = CreateMockProcess(0, badStdout, "");

        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Returns<ProcessStartInfo>(psi => psi.ArgumentList.Contains("--help") ? preflightProcess : subscriptionProcess);

        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object, maxRetries: 0);

        // Act
        await InvokeSubscriptionLoopUntilAutoRecoveryAsync(service);

        // Assert
        service.State.Should().Be(SubscriptionState.Error);
        service.LastError.Should().NotBeEmpty();
    }

    [Fact]
    public async Task Start_ShouldHoldNonZeroExitAndStderr()
    {
        // Arrange
        var preflightProcess = CreateMockProcess(0, "help", "");
        var subscriptionProcess = CreateMockProcess(1, "", "Execution failed dramatically");

        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Returns<ProcessStartInfo>(psi => psi.ArgumentList.Contains("--help") ? preflightProcess : subscriptionProcess);

        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object, maxRetries: 0);

        // Act
        await InvokeSubscriptionLoopUntilAutoRecoveryAsync(service);

        // Assert
        service.State.Should().Be(SubscriptionState.Error);
        service.LastError.Should().Contain("non-zero code 1");
        service.LastError.Should().Contain("Execution failed dramatically");
        service.IsAuthenticationRequired.Should().BeFalse();
    }

    [Theory]
    [InlineData("{\"route\":\"failed\",\"serverUrl\":\"http://localhost:4010/mcp\",\"errorCode\":\"RESOURCE_NOT_FOUND\"}")]
    [InlineData("{\"route\":\"failed\",\"serverUrl\":\"http://localhost:401/mcp\",\"errorCode\":\"RESOURCE_NOT_FOUND\"}")]
    [InlineData("{\"route\":\"failed\",\"resourceUri\":\"queue://review/401/status\",\"errorCode\":\"RESOURCE_NOT_FOUND\"}")]
    [InlineData("{\"route\":\"timeout\",\"resourceUri\":\"queue://review/401/status\",\"errorCode\":\"SUBSCRIPTION_FAILED\"}")]
    public async Task Start_ShouldNotMisclassifyNumberInStdoutAsAuthRequired(string stdout)
    {
        // Arrange: stdout の serverUrl / resourceUri にポート番号 4010、単独ポート番号 401、
        // または URI パスセグメントとしての 401 を含むが、認証エラーではないケース。
        // RESOURCE_NOT_FOUND はホワイトリストにより structuredErrorCode を優先、
        // SUBSCRIPTION_FAILED はホワイトリスト外だが stderr が空で診断テキストも空になる
        // ため、いずれも legacy な "401" 部分一致で IsAuthenticationRequired = true に
        // 誤分類されないことを確認する（subscribeResource 失敗時は catch {} で詳細を
        // 握りつぶし stderr に何も出力しない、という現行 subscriber の出力契約どおり）。
        var preflightProcess = CreateMockProcess(0, "help", "");
        var subscriptionProcess = CreateMockProcess(1, stdout, "");

        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Returns<ProcessStartInfo>(psi => psi.ArgumentList.Contains("--help") ? preflightProcess : subscriptionProcess);

        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object, maxRetries: 0);

        // Act
        await InvokeSubscriptionLoopUntilAutoRecoveryAsync(service);

        // Assert
        service.State.Should().Be(SubscriptionState.Error);
        service.IsAuthenticationRequired.Should().BeFalse();
    }

    [Fact]
    public async Task Start_ShouldClassifyStructuredAuthLoginRequiredError()
    {
        // Arrange
        string failureJson = JsonSerializer.Serialize(new SubscriptionResult
        {
            Route = "failed",
            ErrorCode = "AUTH_LOGIN_REQUIRED",
            FinalText = null
        });
        var preflightProcess = CreateMockProcess(0, "help", "");
        var subscriptionProcess = CreateMockProcess(1, failureJson, "cached refresh token was rejected; run --login again");

        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Returns<ProcessStartInfo>(psi => psi.ArgumentList.Contains("--help") ? preflightProcess : subscriptionProcess);

        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object, maxRetries: 0);
        var runMethod = typeof(McpSubscriptionService).GetMethod("RunSubscriptionLoopAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        // Act
        var task = (Task)runMethod!.Invoke(service, new object[] { CancellationToken.None })!;
        await task;

        // Assert
        service.State.Should().Be(SubscriptionState.Error);
        service.IsAuthenticationRequired.Should().BeTrue();
        service.LastError.Should().StartWith("mcp-gateway への認証が必要です。");
    }

    [Fact]
    public async Task Start_ShouldDetectAuthErrorFromStderrWhenErrorCodeIsGenericInternalError()
    {
        // Arrange: MCP_PROBE_AUTH_TOKEN を明示指定している場合、resource-bridge-cli は
        // resolveBearerToken 以外の経路（client.connect でのトークン拒否等）で失敗し、
        // errorCode は詳細不明な汎用コード "INTERNAL_ERROR" になる。実際の認証エラー
        // 詳細（invalid_token）は stderr にのみ出力されるため、legacy 文字列マッチングへの
        // フォールバックで引き続き認証エラーとして検出できることを確認する（Issue #113 の回帰防止）。
        string failureJson = JsonSerializer.Serialize(new SubscriptionResult
        {
            Route = "failed",
            ErrorCode = "INTERNAL_ERROR",
            FinalText = null
        });
        var preflightProcess = CreateMockProcess(0, "help", "");
        var subscriptionProcess = CreateMockProcess(1, failureJson, "subscribe-probe failed: gateway rejected token: invalid_token");

        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Returns<ProcessStartInfo>(psi => psi.ArgumentList.Contains("--help") ? preflightProcess : subscriptionProcess);

        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object, maxRetries: 0);
        var runMethod = typeof(McpSubscriptionService).GetMethod("RunSubscriptionLoopAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        // Act
        var task = (Task)runMethod!.Invoke(service, new object[] { CancellationToken.None })!;
        await task;

        // Assert
        service.State.Should().Be(SubscriptionState.Error);
        service.IsAuthenticationRequired.Should().BeTrue();
        service.LastError.Should().StartWith("mcp-gateway への認証が必要です。");
    }

    [Fact]
    public async Task Start_ShouldPassArgumentsAndSecretsCorrectly()
    {
        // Arrange
        _settingsService.UpdateSettings("my-cmd", "--foo bar", "http://gateway:80", new[] { "queue://res" }, 30000, "review-raven", "", "", "review-raven", "", "", 300000, false, "custom", "custom");
        Environment.SetEnvironmentVariable("MCP_PROBE_AUTH_TOKEN", "super-secret-token");

        var preflightProcess = CreateMockProcess(0, "help", "");
        var subscriptionProcess = CreateMockProcess(0, JsonSerializer.Serialize(new SubscriptionResult { Route = "subscription" }), "");

        ProcessStartInfo? capturedPsi = null;

        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Callback<ProcessStartInfo>(psi =>
            {
                if (!psi.ArgumentList.Contains("--help"))
                {
                    capturedPsi = psi;
                }
            })
            .Returns<ProcessStartInfo>(psi => psi.ArgumentList.Contains("--help") ? preflightProcess : subscriptionProcess);

        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object);
        var runMethod = typeof(McpSubscriptionService).GetMethod("RunSubscriptionLoopAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        // Act
        var testCts = new CancellationTokenSource();
        testCts.CancelAfter(500);

        var task = Task.Run(async () =>
        {
            var t = (Task)runMethod!.Invoke(service, new object[] { testCts.Token })!;
            await t;
        });

        await Task.Delay(100);
        testCts.Cancel();
        try
        {
            await task;
        }
        catch
        {
            // ignore
        }

        // Assert
        capturedPsi.Should().NotBeNull();
        capturedPsi!.FileName.Should().Be("my-cmd");
        capturedPsi.ArgumentList.Should().ContainInOrder("--foo", "bar");
        capturedPsi.ArgumentList.Should().ContainInOrder("--url", "http://gateway:80");
        capturedPsi.ArgumentList.Should().ContainInOrder("--uri", "queue://res");
        capturedPsi.ArgumentList.Should().ContainInOrder("--timeout-ms", "30000");
        capturedPsi.ArgumentList.Should().Contain("--json");

        capturedPsi.Environment.Should().ContainKey("MCP_PROBE_AUTH_TOKEN");
        capturedPsi.Environment["MCP_PROBE_AUTH_TOKEN"].Should().Be("super-secret-token");

        string serialized = JsonSerializer.Serialize(_settingsService.Settings);
        serialized.Should().NotContain("super-secret-token");

        Environment.SetEnvironmentVariable("MCP_PROBE_AUTH_TOKEN", null);
    }

    [Fact]
    public async Task StopAsync_ShouldKillProcessTreeAndCancelLoop()
    {
        // Arrange
        var mockProcess = new Mock<IProcessInstance>();
        mockProcess.SetupGet(p => p.ExitCode).Returns(0);
        mockProcess.SetupGet(p => p.StandardOutput).Returns(new StreamReader(new MemoryStream()));
        mockProcess.SetupGet(p => p.StandardError).Returns(new StreamReader(new MemoryStream()));
        mockProcess.Setup(p => p.WaitForExitAsync(It.IsAny<CancellationToken>())).Returns(Task.Delay(10000));

        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Returns(mockProcess.Object);

        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object);

        // Act
        var activeProcField = typeof(McpSubscriptionService).GetField("_activeProcess", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var activeCtsField = typeof(McpSubscriptionService).GetField("_activeProcessCts", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        activeProcField.Should().NotBeNull();
        activeCtsField.Should().NotBeNull();

        activeProcField!.SetValue(service, mockProcess.Object);
        var dummyCts = new CancellationTokenSource();
        activeCtsField!.SetValue(service, dummyCts);

        await service.StopAsync();

        // Assert
        mockProcess.Verify(p => p.Kill(true), Times.Once);
        dummyCts.IsCancellationRequested.Should().BeTrue();
    }

    [Fact]
    public async Task Start_ShouldHandleNotificationReceivedFalse()
    {
        // Arrange
        string resultJson = JsonSerializer.Serialize(new SubscriptionResult
        {
            Route = "subscription",
            NotificationReceived = false,
            FinalText = "No notification"
        });

        var preflightProcess = CreateMockProcess(0, "help", "");
        var subscriptionProcess = CreateMockProcess(0, resultJson, "");

        var mockRunner = new Mock<IProcessRunner>();
        var testCts = new CancellationTokenSource();

        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Returns<ProcessStartInfo>(psi =>
            {
                if (psi.ArgumentList.Contains("--help"))
                {
                    return preflightProcess;
                }

                testCts.Cancel();
                return subscriptionProcess;
            });

        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object);
        var runMethod = typeof(McpSubscriptionService).GetMethod("RunSubscriptionLoopAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        // Act
        var task = (Task)runMethod!.Invoke(service, new object[] { testCts.Token })!;
        await task;

        // Assert
        service.State.Should().Be(SubscriptionState.Running);
    }

    [Fact]
    public async Task PreflightCheck_ShouldReturnFalseOnException()
    {
        // Arrange
        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Throws(new InvalidOperationException("Command not found"));

        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object);

        // Act
        bool result = await service.PreflightCheckAsync(CancellationToken.None);

        // Assert
        result.Should().BeFalse();
        service.LastError.Should().Contain("Command not found");
    }

    [Fact]
    public async Task Start_ShouldSkipTokenAndArgumentsWhenEmpty()
    {
        // Arrange
        _settingsService.UpdateSettings("my-cmd", "", "http://gateway:80", new[] { "queue://res" }, 30000, "review-raven", "", "", "review-raven", "", "", 300000, false, "custom", "custom");
        Environment.SetEnvironmentVariable("MCP_PROBE_AUTH_TOKEN", null);

        var preflightProcess = CreateMockProcess(0, "help", "");
        var subscriptionProcess = CreateMockProcess(0, JsonSerializer.Serialize(new SubscriptionResult { Route = "subscription" }), "");

        ProcessStartInfo? capturedPsi = null;
        var mockRunner = new Mock<IProcessRunner>();
        var testCts = new CancellationTokenSource();

        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Callback<ProcessStartInfo>(psi =>
            {
                if (!psi.ArgumentList.Contains("--help"))
                {
                    capturedPsi = psi;
                    testCts.Cancel();
                }
            })
            .Returns<ProcessStartInfo>(psi => psi.ArgumentList.Contains("--help") ? preflightProcess : subscriptionProcess);

        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object);
        var runMethod = typeof(McpSubscriptionService).GetMethod("RunSubscriptionLoopAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        // Act
        var task = (Task)runMethod!.Invoke(service, new object[] { testCts.Token })!;
        await task;

        // Assert
        capturedPsi.Should().NotBeNull();
        capturedPsi!.Environment.Should().NotContainKey("MCP_PROBE_AUTH_TOKEN");
        capturedPsi.ArgumentList.Should().NotContain("--foo");

        Environment.SetEnvironmentVariable("MCP_PROBE_AUTH_TOKEN", null);
    }

    [Theory]
    [InlineData(1, "", "subscriber: unknown option '--help'", "unknown option '--help'")]
    [InlineData(127, "usage error: gateway url is required", "", "gateway url is required")]
    [InlineData(2, "", "", "")]
    public async Task PreflightCheck_ShouldReportExitCodeAndOutput_WhenExitCodeIsNonZero(
        int exitCode, string stdout, string stderr, string expectedDetail)
    {
        // Arrange: 終了コードだけでは原因が判別できないため、LastError には終了コードと
        // 出力の要約が入る。stderr が空なら stdout を使う（#201）
        var mockProcess = CreateMockProcess(exitCode, stdout, stderr);
        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Returns(mockProcess);

        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object);

        // Act
        bool result = await service.PreflightCheckAsync(CancellationToken.None);

        // Assert
        result.Should().BeFalse();
        service.LastError.Should().NotBeEmpty();
        service.LastError.Should().Contain(exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (!string.IsNullOrEmpty(expectedDetail))
        {
            service.LastError.Should().Contain(expectedDetail);
        }
    }

    [Fact]
    public async Task PreflightCheck_ShouldNameTheSettingAsShownOnScreen_WhenThereIsNoOutput()
    {
        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Returns(CreateMockProcess(1, string.Empty, string.Empty));
        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object);

        bool result = await service.PreflightCheckAsync(CancellationToken.None);

        result.Should().BeFalse();
        service.LastError.Should().Contain("Command Path 設定").And.NotContain("Subscriber Command Path");
    }

    [Fact]
    public async Task PreflightCheck_ShouldMaskSecretsInLastError()
    {
        // Arrange
        const string secret = "super-secret-token-value";
        var mockProcess = CreateMockProcess(1, "", $"auth rejected: MCP_PROBE_AUTH_TOKEN={secret}");
        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Returns(mockProcess);

        var service = new McpSubscriptionService(
            _settingsService,
            _notificationService,
            _loggingService,
            mockRunner.Object,
            secretMasker: new SecretMasker([secret]));

        // Act
        bool result = await service.PreflightCheckAsync(CancellationToken.None);

        // Assert
        result.Should().BeFalse();
        service.LastError.Should().NotContain(secret);
        service.LastError.Should().Contain("***");
    }

    [Fact]
    public async Task Start_ShouldSurfacePreflightFailureDetail_InsteadOfEmptyError()
    {
        // Arrange: preflight 失敗で Error 状態になったとき、UI（トレイバルーン）が
        // 空メッセージを表示しないことを保証する（#201）
        var preflightProcess = CreateMockProcess(1, "", "connection refused to gateway");
        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Returns(preflightProcess);

        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object, maxRetries: 0);
        var statusTexts = new List<string>();
        service.StatusTextChanged += (_, text) => statusTexts.Add(text);

        var runMethod = typeof(McpSubscriptionService).GetMethod("RunSubscriptionLoopAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        // Act
        var task = (Task)runMethod!.Invoke(service, new object[] { CancellationToken.None })!;
        await task;

        // Assert
        service.State.Should().Be(SubscriptionState.Error);
        service.LastError.Should().NotBeEmpty();
        service.LastError.Should().Contain("connection refused to gateway");
        statusTexts.Should().Contain(text => text.Contains("connection refused to gateway", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DisposeAsync_ShouldKillActiveProcessAndCancelLoop()
    {
        // Arrange
        var mockProcess = new Mock<IProcessInstance>();
        mockProcess.SetupGet(p => p.ExitCode).Returns(0);
        mockProcess.SetupGet(p => p.StandardOutput).Returns(new StreamReader(new MemoryStream()));
        mockProcess.SetupGet(p => p.StandardError).Returns(new StreamReader(new MemoryStream()));
        mockProcess.Setup(p => p.WaitForExitAsync(It.IsAny<CancellationToken>())).Returns(Task.Delay(10000));

        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Returns(mockProcess.Object);

        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object);

        var activeProcField = typeof(McpSubscriptionService).GetField("_activeProcess", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var activeCtsField = typeof(McpSubscriptionService).GetField("_activeProcessCts", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        activeProcField.Should().NotBeNull();
        activeCtsField.Should().NotBeNull();

        activeProcField!.SetValue(service, mockProcess.Object);
        var dummyCts = new CancellationTokenSource();
        activeCtsField!.SetValue(service, dummyCts);

        // Act
        await service.DisposeAsync();

        // Assert
        mockProcess.Verify(p => p.Kill(true), Times.Once);
        dummyCts.IsCancellationRequested.Should().BeTrue();
    }

    [Fact]
    public async Task Start_ShouldTransitionToErrorWhenOperationCanceledExceptionThrownWithoutLoopCancellation()
    {
        // Arrange
        var preflightProcess = CreateMockProcess(0, "help", "");

        var mockProcess = new Mock<IProcessInstance>();
        mockProcess.SetupGet(p => p.ExitCode).Returns(0);
        mockProcess.SetupGet(p => p.StandardOutput).Returns(new StreamReader(new MemoryStream()));
        mockProcess.SetupGet(p => p.StandardError).Returns(new StreamReader(new MemoryStream()));
        mockProcess.Setup(p => p.WaitForExitAsync(It.IsAny<CancellationToken>()))
            .Throws(new OperationCanceledException("Process was canceled"));

        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Returns<ProcessStartInfo>(psi => psi.ArgumentList.Contains("--help") ? preflightProcess : mockProcess.Object);

        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object, maxRetries: 0);

        // Act
        await InvokeSubscriptionLoopUntilAutoRecoveryAsync(service);

        // Assert: OCE without loop/process cancellation is treated as an error and triggers retry/error path
        service.State.Should().Be(SubscriptionState.Error);
        service.LastError.Should().Contain("canceled");
    }

    [Fact]
    public void Start_ShouldReturnImmediatelyIfAlreadyRunningOrStarting()
    {
        // Arrange
        var mockRunner = new Mock<IProcessRunner>();
        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object);

        var stateProp = typeof(McpSubscriptionService).GetProperty("State", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
        stateProp.Should().NotBeNull();
        stateProp!.SetValue(service, SubscriptionState.Running);

        // Act
        service.Start();

        // Assert
        mockRunner.Verify(r => r.Start(It.IsAny<ProcessStartInfo>()), Times.Never);
    }

    [Fact]
    public async Task StopAsync_ShouldDoNothingIfLoopTaskIsNull()
    {
        // Arrange
        var mockRunner = new Mock<IProcessRunner>();
        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object);

        // Act
        Func<Task> act = async () => await service.StopAsync();

        // Assert
        await act.Should().NotThrowAsync();
        service.State.Should().Be(SubscriptionState.Stopped);
    }

    [Fact]
    public async Task PreflightCheck_ShouldKillProcessOnCancellation()
    {
        // Arrange
        var mockProcess = new Mock<IProcessInstance>();
        mockProcess.SetupGet(p => p.ExitCode).Returns(0);
        mockProcess.SetupGet(p => p.StandardOutput).Returns(new StreamReader(new MemoryStream()));
        mockProcess.SetupGet(p => p.StandardError).Returns(new StreamReader(new MemoryStream()));
        mockProcess.Setup(p => p.WaitForExitAsync(It.IsAny<CancellationToken>()))
            .Returns<CancellationToken>(async ct => await Task.Delay(10000, ct));

        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>())).Returns(mockProcess.Object);

        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object);

        var cts = new CancellationTokenSource();
        var task = service.PreflightCheckAsync(cts.Token);

        await Task.Delay(100);
        await service.StopAsync();

        // Assert
        mockProcess.Verify(p => p.Kill(true), Times.Once);
        var result = await task;
        result.Should().BeFalse();
    }

    [Fact]
    public async Task IntegrationTest_ShouldExecuteCommandSuccessfully()
    {
        // Arrange
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var tempDir = Path.Combine(Path.GetTempPath(), $"IntegrationTests_{Guid.NewGuid()}");
        Directory.CreateDirectory(tempDir);

        var testCmd = Path.Combine(tempDir, "test-helper.cmd");
        await File.WriteAllTextAsync(testCmd, "@echo off\r\nif \"%1\"==\"--help\" (\r\n    exit /b 0\r\n)\r\nexit /b 1\r\n", Encoding.ASCII);

        var settingsService = new SettingsService(tempDir);
        settingsService.UpdateSettings(testCmd, "", "http://localhost:3000", new[] { "queue://res" }, 30000, "review-raven", "", "", "review-raven", "", "", 300000, false, "custom", "custom");

        var runner = new ProcessRunner();
        await using var service = new McpSubscriptionService(settingsService, _notificationService, _loggingService, runner);

        try
        {
            // Act
            var result = await service.PreflightCheckAsync(CancellationToken.None);

            // Assert
            result.Should().BeTrue(because: service.LastError);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try
                {
                    Directory.Delete(tempDir, true);
                }
                catch
                {
                    // ignore
                }
            }
        }
    }

    [Fact]
    public async Task IntegrationTest_ShouldResolveAndRunSubscriberFromPathWithSpaces()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var baseTempDir = Path.Combine(Path.GetTempPath(), $"IntegrationTests_{Guid.NewGuid()}");
        var testDir = Path.Combine(baseTempDir, "Test Folder With Spaces");
        Directory.CreateDirectory(testDir);

        var cmdPath = Path.Combine(testDir, "resource-bridge-cli.cmd");
        var resultJson = JsonSerializer.Serialize(new SubscriptionResult
        {
            Route = "subscription",
            NotificationReceived = true,
            FinalText = "Notification from dummy CLI",
            RecommendedNextAction = "Check reviews"
        });

        var scriptContent = $"@echo off\r\nif \"%1\"==\"--help\" (\r\n    exit /b 0\r\n)\r\necho {resultJson}\r\nping 127.0.0.1 -n 10 > nul\r\nexit /b 0\r\n";
        await File.WriteAllTextAsync(cmdPath, scriptContent, Encoding.ASCII);

        var shimPath = Path.Combine(testDir, "resource-bridge-cli");
        await File.WriteAllTextAsync(shimPath, "@echo off\r\necho ERROR: Extensionless shim executed!\r\nexit /b 1\r\n", Encoding.ASCII);

        var oldPath = Environment.GetEnvironmentVariable("PATH");
        Environment.SetEnvironmentVariable("PATH", $"{testDir};{oldPath}");

        var settingsDir = Path.Combine(baseTempDir, "settings");
        Directory.CreateDirectory(settingsDir);

        try
        {
            var settingsService = new SettingsService(settingsDir);
            settingsService.Settings.SubscriberCommandPath.Should().Be(Path.GetFullPath(cmdPath));

            var runner = new ProcessRunner();
            await using var service = new McpSubscriptionService(settingsService, _notificationService, _loggingService, runner);

            var preflightResult = await service.PreflightCheckAsync(CancellationToken.None);
            preflightResult.Should().BeTrue();

            var cts = new CancellationTokenSource();
            service.Start();

            await Task.Delay(2000);

            service.State.Should().Be(SubscriptionState.Running, because: service.LastError);
            service.LastError.Should().BeEmpty();

            await service.StopAsync();
            service.State.Should().Be(SubscriptionState.Stopped);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", oldPath);
            if (Directory.Exists(baseTempDir))
            {
                try
                {
                    Directory.Delete(baseTempDir, true);
                }
                catch
                {
                    // ignore
                }
            }
        }
    }



    [Theory]
    [InlineData("arg1 arg2", new[] { "arg1", "arg2" })]
    [InlineData("\"C:\\\\Program Files\\\\app.js\" --arg", new[] { "C:\\\\Program Files\\\\app.js", "--arg" })]
    [InlineData("--profile \"my queue\"", new[] { "--profile", "my queue" })]
    [InlineData("", new string[0])]
    [InlineData("\"\" --flag", new[] { "", "--flag" })]
    [InlineData("arg1\targ2", new[] { "arg1", "arg2" })]
    [InlineData("--label \"review \\\"queue\\\"\"", new[] { "--label", "review \"queue\"" })]
    public void ParseArguments_ShouldParseComplexArgumentsCorrectly(string input, string[] expected)
    {
        // Act
        var result = McpSubscriptionService.ParseArguments(input);

        // Assert
        result.Should().BeEquivalentTo(expected);
    }

    [Fact]
    public void Deduplication_ShouldWorkCorrectly()
    {
        // Arrange
        var mockRunner = new Mock<IProcessRunner>();
        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object);
        var tryMarkAsSeenMethod = typeof(McpSubscriptionService).GetMethod("TryMarkAsSeen", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        tryMarkAsSeenMethod.Should().NotBeNull();

        // Act & Assert
        // First call: not seen yet → returns true (claimed)
        var result1 = (bool)tryMarkAsSeenMethod!.Invoke(service, new object[] { "evt_1", null! })!;
        result1.Should().BeTrue();

        // Second call: already seen → returns false
        var result2 = (bool)tryMarkAsSeenMethod.Invoke(service, new object[] { "evt_1", null! })!;
        result2.Should().BeFalse();

        // Different ID: not seen → returns true
        var result3 = (bool)tryMarkAsSeenMethod.Invoke(service, new object[] { "evt_2", null! })!;
        result3.Should().BeTrue();
    }

    [Fact]
    public async Task Start_ShouldRetryOnTransientErrorAndRecoverOnSuccess()
    {
        // Arrange
        string successJson = JsonSerializer.Serialize(new SubscriptionResult
        {
            Route = "subscription",
            NotificationReceived = true,
            FinalText = "Notification received",
        });

        var preflightProcess = CreateMockProcess(0, "help", "");
        var failureProcess = CreateMockProcess(1, "", "transient error");
        var successProcess = CreateMockProcess(0, successJson, "");

        var mockRunner = new Mock<IProcessRunner>();
        int subscriptionCallCount = 0;
        var testCts = new CancellationTokenSource();

        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Returns<ProcessStartInfo>(psi =>
            {
                if (psi.ArgumentList.Contains("--help"))
                {
                    return preflightProcess;
                }

                subscriptionCallCount++;
                if (subscriptionCallCount == 1)
                {
                    return failureProcess;
                }

                testCts.Cancel();
                return successProcess;
            });

        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object, maxRetries: 1);
        var runMethod = typeof(McpSubscriptionService).GetMethod("RunSubscriptionLoopAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        // Act
        var task = (Task)runMethod!.Invoke(service, new object[] { testCts.Token })!;
        await task;

        // Assert
        subscriptionCallCount.Should().Be(2);
        service.State.Should().Be(SubscriptionState.Running);
        service.LastError.Should().BeEmpty();
    }

    [Fact]
    public async Task Start_ShouldTransitionToErrorAfterMaxRetries()
    {
        // Arrange
        var preflightProcess = CreateMockProcess(0, "help", "");

        var mockRunner = new Mock<IProcessRunner>();
        int subscriptionCallCount = 0;
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Returns<ProcessStartInfo>(psi =>
            {
                if (psi.ArgumentList.Contains("--help"))
                {
                    return preflightProcess;
                }

                subscriptionCallCount++;
                return CreateMockProcess(1, "", "persistent error");
            });

        // maxRetries: 1 → 1 initial + 1 retry = 2 total subscription calls
        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object, maxRetries: 1);

        // Act
        await InvokeSubscriptionLoopUntilAutoRecoveryAsync(service);

        // Assert
        subscriptionCallCount.Should().Be(2);
        service.State.Should().Be(SubscriptionState.Error);
        service.LastError.Should().Contain("non-zero code 1");
        service.LastError.Should().Contain("persistent error");
    }

    [Theory]
    [InlineData("connect ECONNREFUSED 127.0.0.1:3000")]
    [InlineData("fetch failed")]
    public async Task Start_WithGatewayNotReady_ShouldWaitInsteadOfFailing(string stderr)
    {
        // Arrange: PC 起動直後に mcp-gateway コンテナがまだ Ready でない状況（#236）。
        // maxRetries: 0 でも接続拒否は確定エラーにせず待機に入ること
        var preflightProcess = CreateMockProcess(0, "help", string.Empty);
        var testCts = new CancellationTokenSource();
        var logLines = new List<string>();
        void OnLogAppended(object? sender, string line)
        {
            lock (logLines)
            {
                logLines.Add(line);
            }

            // 待機に入ったことを確認できれば十分。5 秒の待機に入った時点で loop を畳む
            if (line.Contains("Waiting for mcp-gateway to become ready", StringComparison.Ordinal))
            {
                testCts.Cancel();
            }
        }

        _loggingService.LogAppended += OnLogAppended;

        int subscriptionCallCount = 0;
        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Returns<ProcessStartInfo>(psi =>
            {
                if (psi.ArgumentList.Contains("--help"))
                {
                    return preflightProcess;
                }

                subscriptionCallCount++;
                if (subscriptionCallCount >= 3)
                {
                    // 待機ログが出ないまま回り続けた場合にテストが止まらなくなるのを防ぐ保険
                    testCts.Cancel();
                }

                return CreateMockProcess(1, string.Empty, stderr);
            });

        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object, maxRetries: 0);
        var runMethod = typeof(McpSubscriptionService).GetMethod("RunSubscriptionLoopAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        // Act
        try
        {
            var task = (Task)runMethod!.Invoke(service, new object[] { testCts.Token })!;
            await task;
        }
        finally
        {
            _loggingService.LogAppended -= OnLogAppended;
        }

        // Assert
        List<string> captured;
        lock (logLines)
        {
            captured = new List<string>(logLines);
        }

        subscriptionCallCount.Should().Be(1);
        captured.Should().Contain(line => line.Contains("Waiting for mcp-gateway to become ready", StringComparison.Ordinal));
        captured.Should().NotContain(line => line.Contains("max retries exceeded", StringComparison.Ordinal));
        service.State.Should().NotBe(SubscriptionState.Error);
        service.LastError.Should().BeEmpty();
    }

    [Fact]
    public async Task Start_WithGatewayNotReady_ShouldTransitionToErrorAfterWaitBudget()
    {
        // Arrange: 待機予算を使い切った場合は確定エラーにする（#236）
        var preflightProcess = CreateMockProcess(0, "help", string.Empty);
        var logLines = new List<string>();
        void OnLogAppended(object? sender, string line)
        {
            lock (logLines)
            {
                logLines.Add(line);
            }
        }

        _loggingService.LogAppended += OnLogAppended;

        int subscriptionCallCount = 0;
        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Returns<ProcessStartInfo>(psi =>
            {
                if (psi.ArgumentList.Contains("--help"))
                {
                    return preflightProcess;
                }

                subscriptionCallCount++;
                return CreateMockProcess(1, string.Empty, "connect ECONNREFUSED 127.0.0.1:3000");
            });

        var service = new McpSubscriptionService(
            _settingsService,
            _notificationService,
            _loggingService,
            mockRunner.Object,
            maxRetries: 0,
            dependencyWaitBudgetMs: 0);

        // Act
        try
        {
            await InvokeSubscriptionLoopUntilAutoRecoveryAsync(service);
        }
        finally
        {
            _loggingService.LogAppended -= OnLogAppended;
        }

        // Assert
        List<string> captured;
        lock (logLines)
        {
            captured = new List<string>(logLines);
        }

        subscriptionCallCount.Should().Be(1);
        service.State.Should().Be(SubscriptionState.Error);
        service.LastError.Should().Contain("mcp-gateway への接続に失敗しました");
        captured.Should().Contain(line => line.Contains("dependency wait budget exceeded", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    public async Task Start_WithGatewayNotReady_ShouldRecoverWhenGatewayBecomesReady(int waitCount)
    {
        // Arrange: 待機のあと mcp-gateway が Ready になり、同じ購読ループが購読に成功する経路（#332）。
        // PR #260 が固定していたのは待機に入るところまでで、復帰そのものは検証されていなかった
        string successJson = JsonSerializer.Serialize(new SubscriptionResult
        {
            Route = "subscription",
            NotificationReceived = false,
        });

        var preflightProcess = CreateMockProcess(0, "help", string.Empty);
        var testCts = new CancellationTokenSource();
        var mockRunner = CreateScriptedRunner(preflightProcess, call =>
        {
            if (call <= waitCount)
            {
                return CreateConnectionRefusedProcess();
            }

            if (call == waitCount + 1)
            {
                return CreateMockProcess(0, successJson, string.Empty);
            }

            return CreateLoopStoppingProcess(testCts);
        });

        var service = new McpSubscriptionService(
            _settingsService,
            _notificationService,
            _loggingService,
            mockRunner.Object,
            maxRetries: 0,
            timeProvider: new InstantWaitTimeProvider());

        using var logCapture = new LogCapture(_loggingService);

        // Act
        await InvokeSubscriptionLoopAsync(service, testCts.Token);

        // Assert
        IReadOnlyList<string> captured = logCapture.Lines;
        captured.Count(line => line.Contains(_waitingForGatewayLog, StringComparison.Ordinal)).Should().Be(waitCount);
        captured.Should().ContainSingle(line => line.Contains("Subscriber finished execution. Route=subscription", StringComparison.Ordinal));
        captured.Should().NotContain(line => line.Contains("dependency wait budget exceeded", StringComparison.Ordinal));
        service.State.Should().Be(SubscriptionState.Running);
        service.LastError.Should().BeEmpty();
    }

    [Fact]
    public async Task Start_WithGatewayNotReady_ShouldRestartWaitBudgetAfterRecovery()
    {
        // Arrange: 待機予算は直近の成功以降の最初の失敗から数え直す（#332）。
        // 予算 12 秒・待機間隔 5 秒のため、数え直されなければ復帰後の最初の失敗
        // （経過 15 秒）で確定エラーになる
        string successJson = JsonSerializer.Serialize(new SubscriptionResult
        {
            Route = "subscription",
            NotificationReceived = false,
        });

        var preflightProcess = CreateMockProcess(0, "help", string.Empty);
        var testCts = new CancellationTokenSource();
        var mockRunner = CreateScriptedRunner(preflightProcess, call => call switch
        {
            1 or 2 or 3 or 5 => CreateConnectionRefusedProcess(),
            4 => CreateMockProcess(0, successJson, string.Empty),
            _ => CreateLoopStoppingProcess(testCts),
        });

        var service = new McpSubscriptionService(
            _settingsService,
            _notificationService,
            _loggingService,
            mockRunner.Object,
            maxRetries: 0,
            dependencyWaitBudgetMs: 12000,
            timeProvider: new InstantWaitTimeProvider());

        using var logCapture = new LogCapture(_loggingService);

        // Act
        await InvokeSubscriptionLoopAsync(service, testCts.Token);

        // Assert
        IReadOnlyList<string> captured = logCapture.Lines;
        List<string> waitLogs = captured
            .Where(line => line.Contains(_waitingForGatewayLog, StringComparison.Ordinal))
            .ToList();

        waitLogs.Should().HaveCount(4);
        waitLogs[0].Should().Contain("(0s / 12s)");
        waitLogs[1].Should().Contain("(5s / 12s)");
        waitLogs[2].Should().Contain("(10s / 12s)");
        waitLogs[3].Should().Contain("(0s / 12s)");
        captured.Should().NotContain(line => line.Contains("dependency wait budget exceeded", StringComparison.Ordinal));
        service.State.Should().Be(SubscriptionState.Running);
        service.LastError.Should().BeEmpty();
    }

    [Fact]
    public async Task Start_AfterRecoveryFromWait_ShouldRestartRetryCount()
    {
        // Arrange: 待機を経由して復帰したあとの通常エラーは、待機中の失敗を引き継がず
        // retry 1 から数え直す（#332）
        string successJson = JsonSerializer.Serialize(new SubscriptionResult
        {
            Route = "subscription",
            NotificationReceived = false,
        });

        var preflightProcess = CreateMockProcess(0, "help", string.Empty);
        var testCts = new CancellationTokenSource();
        var mockRunner = CreateScriptedRunner(preflightProcess, call => call switch
        {
            1 => CreateConnectionRefusedProcess(),
            2 => CreateMockProcess(0, successJson, string.Empty),
            3 => CreateMockProcess(1, string.Empty, "transient error"),
            _ => CreateLoopStoppingProcess(testCts),
        });

        var service = new McpSubscriptionService(
            _settingsService,
            _notificationService,
            _loggingService,
            mockRunner.Object,
            maxRetries: 2,
            timeProvider: new InstantWaitTimeProvider());

        using var logCapture = new LogCapture(_loggingService);

        // Act
        await InvokeSubscriptionLoopAsync(service, testCts.Token);

        // Assert
        IReadOnlyList<string> captured = logCapture.Lines;
        captured.Should().ContainSingle(line => line.Contains("(retry 1/2)", StringComparison.Ordinal));
        captured.Should().NotContain(line => line.Contains("(retry 2/2)", StringComparison.Ordinal));
        captured.Should().NotContain(line => line.Contains("max retries exceeded", StringComparison.Ordinal));
        service.State.Should().Be(SubscriptionState.Running);
        service.LastError.Should().BeEmpty();
    }

    [Fact]
    public async Task StopAsync_ShouldCancelBackoffDelayPromptly()
    {
        // Arrange
        var preflightProcess = CreateMockProcess(0, "help", "");
        var mockRunner = new Mock<IProcessRunner>();
        var retryingTcs = new TaskCompletionSource();

        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Returns<ProcessStartInfo>(psi =>
            {
                if (psi.ArgumentList.Contains("--help"))
                {
                    return preflightProcess;
                }

                return CreateMockProcess(1, "", "transient error");
            });

        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object, maxRetries: 5);
        service.StatusTextChanged += (_, text) =>
        {
            if (text.StartsWith("Retrying"))
            {
                retryingTcs.TrySetResult();
            }
        };

        service.Start();

        // Wait until backoff starts (first failure → "Retrying" status)
        await retryingTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Act: StopAsync should cancel the backoff delay (1000ms) and return promptly
        var sw = System.Diagnostics.Stopwatch.StartNew();
        await service.StopAsync();
        sw.Stop();

        // Assert: completed well under the 1000ms backoff delay
        sw.ElapsedMilliseconds.Should().BeLessThan(800);
        service.State.Should().Be(SubscriptionState.Stopped);
    }

    [Fact]
    public void Deduplication_ShouldLimitCacheSizeTo100()
    {
        // Arrange
        var mockRunner = new Mock<IProcessRunner>();
        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object);
        var tryMarkAsSeenMethod = typeof(McpSubscriptionService).GetMethod("TryMarkAsSeen", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        tryMarkAsSeenMethod.Should().NotBeNull();

        // Add 101 items
        for (int i = 0; i < 101; i++)
        {
            tryMarkAsSeenMethod!.Invoke(service, new object[] { $"evt_{i}", null! });
        }

        // The first item should be evicted now, so TryMarkAsSeen returns true (not in cache)
        var result = (bool)tryMarkAsSeenMethod!.Invoke(service, new object[] { "evt_0", null! })!;
        result.Should().BeTrue();
    }

    [Fact]
    public async Task Start_WithCandidateInInitialText_ShouldNotifyAndContinueSubscribing()
    {
        // Arrange
        string initialPayload = @"{""eventId"":""evt_initial"",""repository"":""owner/repo"",""prNumber"":1,""prUrl"":""https://github.com/owner/repo/pull/1"",""reason"":""review_requested"",""source"":""thread-owl"",""message"":""Review requested""}";
        string timeoutJson = JsonSerializer.Serialize(new SubscriptionResult
        {
            Route = "timeout",
            ErrorCode = "NOTIFICATION_TIMEOUT",
            NotificationReceived = false,
            InitialText = initialPayload,
        });

        var preflightProcess = CreateMockProcess(0, "help", "");
        var testCts = new CancellationTokenSource();
        int subscriptionCallCount = 0;
        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Returns<ProcessStartInfo>(psi =>
            {
                if (psi.ArgumentList.Contains("--help"))
                {
                    return preflightProcess;
                }

                subscriptionCallCount++;
                if (subscriptionCallCount >= 2)
                {
                    testCts.Cancel();
                }

                return CreateMockProcess(1, timeoutJson, "");
            });

        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object, maxRetries: 0);
        var runMethod = typeof(McpSubscriptionService).GetMethod("RunSubscriptionLoopAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        // Act
        var task = (Task)runMethod!.Invoke(service, new object[] { testCts.Token })!;
        await task;

        // Assert
        _mockNotificationService.Verify(
            n => n.NotifyReviewEvent(It.Is<ReviewEvent>(reviewEvent => reviewEvent.EventId == "evt_initial")),
            Times.Once);
        subscriptionCallCount.Should().Be(2);
        service.State.Should().Be(SubscriptionState.Running);
        service.LastError.Should().BeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{invalid-json}")]
    public async Task Start_WithEmptyOrMalformedInitialText_ShouldContinueSubscribing(string? initialText)
    {
        // Arrange
        string timeoutJson = JsonSerializer.Serialize(new SubscriptionResult
        {
            Route = "timeout",
            ErrorCode = "NOTIFICATION_TIMEOUT",
            NotificationReceived = false,
            InitialText = initialText,
        });

        var preflightProcess = CreateMockProcess(0, "help", "");
        var testCts = new CancellationTokenSource();
        int subscriptionCallCount = 0;
        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Returns<ProcessStartInfo>(psi =>
            {
                if (psi.ArgumentList.Contains("--help"))
                {
                    return preflightProcess;
                }

                subscriptionCallCount++;
                if (subscriptionCallCount >= 2)
                {
                    testCts.Cancel();
                }

                return CreateMockProcess(1, timeoutJson, "");
            });

        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object, maxRetries: 0);
        var runMethod = typeof(McpSubscriptionService).GetMethod("RunSubscriptionLoopAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        // Act
        var task = (Task)runMethod!.Invoke(service, new object[] { testCts.Token })!;
        await task;

        // Assert
        _mockNotificationService.Verify(n => n.NotifyReviewEvent(It.IsAny<ReviewEvent>()), Times.Never);
        subscriptionCallCount.Should().Be(2);
        service.State.Should().Be(SubscriptionState.Running);
        service.LastError.Should().BeEmpty();
    }

    [Theory]
    [InlineData("[]", false)] // 空キュー: 候補が無い正常状態。警告も payload ログも出さない（#230）
    [InlineData("[ ]", false)]
    [InlineData("{invalid-json}", true)]
    [InlineData("[{\"owner\":\"\",\"repo\":\"\",\"prNumber\":1}]", true)]
    public async Task Start_WithEventlessInitialText_ShouldWarnOnlyForMalformedPayload(string initialText, bool expectWarning)
    {
        // Arrange
        string timeoutJson = JsonSerializer.Serialize(new SubscriptionResult
        {
            Route = "timeout",
            ErrorCode = "NOTIFICATION_TIMEOUT",
            NotificationReceived = false,
            InitialText = initialText,
        });

        var logLines = new List<string>();
        void OnLogAppended(object? sender, string line)
        {
            lock (logLines)
            {
                logLines.Add(line);
            }
        }

        _loggingService.LogAppended += OnLogAppended;

        var preflightProcess = CreateMockProcess(0, "help", "");
        var testCts = new CancellationTokenSource();
        int subscriptionCallCount = 0;
        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Returns<ProcessStartInfo>(psi =>
            {
                if (psi.ArgumentList.Contains("--help"))
                {
                    return preflightProcess;
                }

                subscriptionCallCount++;
                if (subscriptionCallCount >= 2)
                {
                    testCts.Cancel();
                }

                return CreateMockProcess(1, timeoutJson, "");
            });

        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object, maxRetries: 0);
        var runMethod = typeof(McpSubscriptionService).GetMethod("RunSubscriptionLoopAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        // Act
        try
        {
            var task = (Task)runMethod!.Invoke(service, new object[] { testCts.Token })!;
            await task;
        }
        finally
        {
            _loggingService.LogAppended -= OnLogAppended;
        }

        // Assert
        List<string> captured;
        lock (logLines)
        {
            captured = new List<string>(logLines);
        }

        _mockNotificationService.Verify(n => n.NotifyReviewEvent(It.IsAny<ReviewEvent>()), Times.Never);

        bool hasMalformedWarning = captured.Exists(line => line.Contains("Malformed or unsupported", StringComparison.Ordinal));
        hasMalformedWarning.Should().Be(expectWarning);

        // イベントが 1 件も無い payload は、警告の有無にかかわらず生 payload を再掲しない
        bool hasPayloadEcho = captured.Exists(line => line.Contains("InitialText payload received", StringComparison.Ordinal));
        hasPayloadEcho.Should().BeFalse();
    }

    [Fact]
    public async Task Start_WithSameCandidateInInitialAndFinalText_ShouldNotifyOnce()
    {
        // Arrange
        string eventPayload = @"{""eventId"":""evt_duplicate"",""repository"":""owner/repo"",""prNumber"":1,""prUrl"":""https://github.com/owner/repo/pull/1"",""reason"":""review_requested"",""source"":""thread-owl"",""message"":""Review requested""}";
        string resultJson = JsonSerializer.Serialize(new SubscriptionResult
        {
            Route = "subscription",
            NotificationReceived = true,
            InitialText = eventPayload,
            FinalText = eventPayload,
        });

        var preflightProcess = CreateMockProcess(0, "help", "");
        var testCts = new CancellationTokenSource();
        int subscriptionCallCount = 0;
        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Returns<ProcessStartInfo>(psi =>
            {
                if (psi.ArgumentList.Contains("--help"))
                {
                    return preflightProcess;
                }

                subscriptionCallCount++;
                if (subscriptionCallCount >= 2)
                {
                    testCts.Cancel();
                }

                return CreateMockProcess(0, resultJson, "");
            });

        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object);
        var runMethod = typeof(McpSubscriptionService).GetMethod("RunSubscriptionLoopAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        // Act
        var task = (Task)runMethod!.Invoke(service, new object[] { testCts.Token })!;
        await task;

        // Assert
        _mockNotificationService.Verify(
            n => n.NotifyReviewEvent(It.Is<ReviewEvent>(reviewEvent => reviewEvent.EventId == "evt_duplicate")),
            Times.Once);
    }

    [Fact]
    public async Task Start_WithPreCompletionRoute_ShouldNotifyFromInitialAndFinalText()
    {
        // Arrange
        string initialPayload = @"{""eventId"":""evt_pre_initial"",""repository"":""owner/repo"",""prNumber"":1,""prUrl"":""https://github.com/owner/repo/pull/1"",""reason"":""review_requested"",""source"":""thread-owl"",""message"":""Initial review requested""}";
        string finalPayload = @"{""eventId"":""evt_pre_final"",""repository"":""owner/repo"",""prNumber"":2,""prUrl"":""https://github.com/owner/repo/pull/2"",""reason"":""synchronize"",""source"":""thread-owl"",""message"":""Updated review requested""}";
        string resultJson = JsonSerializer.Serialize(new SubscriptionResult
        {
            Route = "pre-completion",
            NotificationReceived = false,
            InitialText = initialPayload,
            FinalText = finalPayload,
        });

        var preflightProcess = CreateMockProcess(0, "help", "");
        var testCts = new CancellationTokenSource();
        int subscriptionCallCount = 0;
        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Returns<ProcessStartInfo>(psi =>
            {
                if (psi.ArgumentList.Contains("--help"))
                {
                    return preflightProcess;
                }

                subscriptionCallCount++;
                if (subscriptionCallCount >= 2)
                {
                    testCts.Cancel();
                }

                return CreateMockProcess(0, resultJson, "");
            });

        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object);
        var runMethod = typeof(McpSubscriptionService).GetMethod("RunSubscriptionLoopAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        // Act
        var task = (Task)runMethod!.Invoke(service, new object[] { testCts.Token })!;
        await task;

        // Assert
        _mockNotificationService.Verify(
            n => n.NotifyReviewEvent(It.Is<ReviewEvent>(reviewEvent => reviewEvent.EventId == "evt_pre_initial")),
            Times.Once);
        _mockNotificationService.Verify(
            n => n.NotifyReviewEvent(It.Is<ReviewEvent>(reviewEvent => reviewEvent.EventId == "evt_pre_final")),
            Times.Once);
        service.State.Should().Be(SubscriptionState.Running);
        service.LastError.Should().BeEmpty();
    }

    [Fact]
    public async Task CacheService_ShouldRestoreSeenIdsOnStart()
    {
        // Arrange: キャッシュに evt_cached を保存
        var mockCacheService = new Mock<ICacheService>();
        mockCacheService.Setup(c => c.LoadAsync()).ReturnsAsync(new NotificationCache
        {
            SeenEventIds = new List<string> { "evt_cached" },
            RecentEvents = new List<CachedReviewEvent>(),
        });
        mockCacheService.Setup(c => c.SaveAsync(It.IsAny<NotificationCache>())).Returns(Task.CompletedTask);

        string eventJson = JsonSerializer.Serialize(new SubscriptionResult
        {
            Route = "timeout",
            ErrorCode = "NOTIFICATION_TIMEOUT",
            NotificationReceived = false,
            InitialText = @"{""eventId"":""evt_cached"",""repository"":""owner/repo"",""prNumber"":1,""prUrl"":""https://github.com/owner/repo/pull/1"",""reason"":""review_requested"",""source"":""thread-owl"",""message"":""Review requested""}",
        });

        var preflightProcess = CreateMockProcess(0, "help", "");

        var mockRunner = new Mock<IProcessRunner>();
        var testCts = new CancellationTokenSource();
        int subscriptionCallCount = 0;
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Returns<ProcessStartInfo>(psi =>
            {
                if (psi.ArgumentList.Contains("--help"))
                {
                    return preflightProcess;
                }

                subscriptionCallCount++;
                if (subscriptionCallCount >= 2)
                {
                    testCts.Cancel();
                }

                return CreateMockProcess(1, eventJson, "");
            });

        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object, cacheService: mockCacheService.Object);
        var runMethod = typeof(McpSubscriptionService).GetMethod("RunSubscriptionLoopAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        // Act
        var task = (Task)runMethod!.Invoke(service, new object[] { testCts.Token })!;
        await task;

        // Assert: 既にキャッシュにあった evt_cached は通知されない
        _mockNotificationService.Verify(n => n.NotifyReviewEvent(It.IsAny<ReviewEvent>()), Times.Never);
    }

    [Fact]
    public async Task CacheService_ShouldSaveAfterNewNotification()
    {
        // Arrange
        var mockCacheService = new Mock<ICacheService>();
        mockCacheService.Setup(c => c.LoadAsync()).ReturnsAsync(new NotificationCache());
        mockCacheService.Setup(c => c.SaveAsync(It.IsAny<NotificationCache>())).Returns(Task.CompletedTask);

        string eventJson = JsonSerializer.Serialize(new SubscriptionResult
        {
            Route = "subscription",
            NotificationReceived = true,
            FinalText = @"{""eventId"":""evt_new"",""repository"":""owner/repo"",""prNumber"":2,""prUrl"":""https://github.com/owner/repo/pull/2"",""reason"":""review_requested"",""source"":""thread-owl"",""message"":""Review requested""}",
        });

        var preflightProcess = CreateMockProcess(0, "help", "");
        var subscriptionProcess = CreateMockProcess(0, eventJson, "");

        var mockRunner = new Mock<IProcessRunner>();
        var testCts = new CancellationTokenSource();

        // 2回目のStart呼び出し（再購読）でキャンセルする
        // 1回目のStart呼び出し時点でキャンセルすると processToken が即キャンセルされ
        // ReadToEndAsync がOCEを投げてPersistCacheAsyncに到達しないため
        int subscriptionCallCount = 0;
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Returns<ProcessStartInfo>(psi =>
            {
                if (psi.ArgumentList.Contains("--help"))
                {
                    return preflightProcess;
                }

                subscriptionCallCount++;
                if (subscriptionCallCount >= 2)
                {
                    testCts.Cancel();
                }

                return subscriptionProcess;
            });

        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object, cacheService: mockCacheService.Object);
        var runMethod = typeof(McpSubscriptionService).GetMethod("RunSubscriptionLoopAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        // Act
        var task = (Task)runMethod!.Invoke(service, new object[] { testCts.Token })!;
        await task;

        // Assert: 新規通知後にキャッシュが保存される
        mockCacheService.Verify(c => c.SaveAsync(It.Is<NotificationCache>(nc => nc.SeenEventIds.Contains("evt_new"))), Times.Once);
    }

    [Fact]
    public async Task Start_WithMultipleResourceUris_ShouldLaunchProcessForEachUri()
    {
        // Arrange: 2つの URI を設定
        _settingsService.UpdateSettings(
            "my-cmd", "", "http://gateway:80",
            new[] { "queue://uri-one", "queue://uri-two" },
            30000, "review-raven", "", "", "review-raven", "", "", 300000, false, "custom", "custom");

        var preflightProcess = CreateMockProcess(0, "help", "");
        var launchedUris = new System.Collections.Concurrent.ConcurrentBag<string>();
        var bothStartedTcs = new TaskCompletionSource();

        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Returns<ProcessStartInfo>(psi =>
            {
                if (psi.ArgumentList.Contains("--help"))
                {
                    return preflightProcess;
                }

                int uriIndex = new List<string>(psi.ArgumentList).IndexOf("--uri");
                if (uriIndex >= 0 && uriIndex + 1 < psi.ArgumentList.Count)
                {
                    launchedUris.Add(psi.ArgumentList[uriIndex + 1]);
                    if (launchedUris.Count >= 2)
                    {
                        bothStartedTcs.TrySetResult();
                    }
                }

                var mock = new Mock<IProcessInstance>();
                mock.SetupGet(p => p.ExitCode).Returns(0);
                mock.SetupGet(p => p.StandardOutput).Returns(new StreamReader(new MemoryStream(Array.Empty<byte>())));
                mock.SetupGet(p => p.StandardError).Returns(new StreamReader(new MemoryStream(Array.Empty<byte>())));
                mock.Setup(p => p.WaitForExitAsync(It.IsAny<CancellationToken>()))
                    .Returns<CancellationToken>(ct => Task.Delay(Timeout.Infinite, ct));
                return mock.Object;
            });

        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object);

        // Act
        service.Start();
        await bothStartedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await service.StopAsync();

        // Assert: 両方の URI に対してプロセスが起動された
        launchedUris.Should().Contain("queue://uri-one");
        launchedUris.Should().Contain("queue://uri-two");
    }

    [Fact]
    public async Task Start_WithRateLimitUriMixedIn_ShouldExcludeItFromContinuousSubscription()
    {
        // Arrange: ratelimit:// は手動 resources/read 専用であり、常時購読対象に含めてはならない
        _settingsService.UpdateSettings(
            "my-cmd", "", "http://gateway:80",
            new[] { "queue://uri-one", "ratelimit://status/claude" },
            30000, "review-raven", "", "", "review-raven", "", "", 300000, false, "custom", "custom");

        var preflightProcess = CreateMockProcess(0, "help", "");
        var launchedUris = new System.Collections.Concurrent.ConcurrentBag<string>();
        var startedTcs = new TaskCompletionSource();

        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Returns<ProcessStartInfo>(psi =>
            {
                if (psi.ArgumentList.Contains("--help"))
                {
                    return preflightProcess;
                }

                int uriIndex = new List<string>(psi.ArgumentList).IndexOf("--uri");
                if (uriIndex >= 0 && uriIndex + 1 < psi.ArgumentList.Count)
                {
                    launchedUris.Add(psi.ArgumentList[uriIndex + 1]);
                    startedTcs.TrySetResult();
                }

                var mock = new Mock<IProcessInstance>();
                mock.SetupGet(p => p.ExitCode).Returns(0);
                mock.SetupGet(p => p.StandardOutput).Returns(new StreamReader(new MemoryStream(Array.Empty<byte>())));
                mock.SetupGet(p => p.StandardError).Returns(new StreamReader(new MemoryStream(Array.Empty<byte>())));
                mock.Setup(p => p.WaitForExitAsync(It.IsAny<CancellationToken>()))
                    .Returns<CancellationToken>(ct => Task.Delay(Timeout.Infinite, ct));
                return mock.Object;
            });

        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object);

        // Act
        service.Start();
        await startedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await service.StopAsync();

        // Assert: queue:// のみ起動され、ratelimit:// は購読対象から除外される
        launchedUris.Should().Contain("queue://uri-one");
        launchedUris.Should().NotContain("ratelimit://status/claude");
    }

    [Fact]
    public async Task Start_WithOnlyRateLimitUris_ShouldNotLaunchAnyProcessAndStayRunning()
    {
        // Arrange: 全 URI が ratelimit:// の場合、常時購読対象が空になる
        _settingsService.UpdateSettings(
            "my-cmd", "", "http://gateway:80",
            new[] { "ratelimit://status/claude" },
            30000, "review-raven", "", "", "review-raven", "", "", 300000, false, "custom", "custom");

        var preflightProcess = CreateMockProcess(0, "help", "");
        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Returns<ProcessStartInfo>(psi =>
            {
                if (psi.ArgumentList.Contains("--help"))
                {
                    return preflightProcess;
                }

                throw new InvalidOperationException("ratelimit:// URI に対してプロセスが起動されるべきではありません。");
            });

        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object);
        var testCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        var runMethod = typeof(McpSubscriptionService).GetMethod("RunSubscriptionLoopAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        runMethod.Should().NotBeNull();

        // Act
        var task = (Task)runMethod!.Invoke(service, new object[] { testCts.Token })!;
        await task;

        // Assert
        service.State.Should().Be(SubscriptionState.Running);
    }

    [Fact]
    public async Task StopAsync_WithMultipleResourceUris_ShouldStopAllLoopsPromptly()
    {
        // Arrange: 2つの URI を設定し、両ループがバックオフ待機中に StopAsync を呼ぶ
        _settingsService.UpdateSettings(
            "my-cmd", "", "http://gateway:80",
            new[] { "queue://uri-one", "queue://uri-two" },
            30000, "review-raven", "", "", "review-raven", "", "", 300000, false, "custom", "custom");

        var preflightProcess = CreateMockProcess(0, "help", "");
        int retryingCount = 0;
        var bothRetryingTcs = new TaskCompletionSource();

        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Returns<ProcessStartInfo>(psi =>
            {
                if (psi.ArgumentList.Contains("--help"))
                {
                    return preflightProcess;
                }

                return CreateMockProcess(1, "", "transient error");
            });

        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object, maxRetries: 5);
        service.StatusTextChanged += (_, text) =>
        {
            if (text.StartsWith("Retrying"))
            {
                int count = Interlocked.Increment(ref retryingCount);
                if (count >= 2)
                {
                    bothRetryingTcs.TrySetResult();
                }
            }
        };

        service.Start();
        await bothRetryingTcs.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // Act: 両ループがバックオフ待機中に StopAsync を呼ぶ
        var sw = System.Diagnostics.Stopwatch.StartNew();
        await service.StopAsync();
        sw.Stop();

        // Assert: 1000ms のバックオフ遅延より十分早く完了する
        sw.ElapsedMilliseconds.Should().BeLessThan(800);
        service.State.Should().Be(SubscriptionState.Stopped);
    }

    [Fact]
    public async Task NotifyReviewEvent_WhenExceptionThrown_ShouldRedeliverOnNextSubscription()
    {
        // Arrange: 通知サービスが例外を投げる場合、seen cache から削除されて再配信で通知される
        string eventPayload = @"{""eventId"":""evt_redeliver"",""repository"":""owner/repo"",""prNumber"":10,""prUrl"":""https://github.com/owner/repo/pull/10"",""reason"":""review_requested"",""source"":""thread-owl"",""message"":""Review requested""}";
        string eventJson = JsonSerializer.Serialize(new SubscriptionResult
        {
            Route = "subscription",
            NotificationReceived = true,
            FinalText = eventPayload,
        });

        var preflightProcess = CreateMockProcess(0, "help", "");
        int subscriptionCallCount = 0;
        var testCts = new CancellationTokenSource();
        int notifyCallCount = 0;

        _mockNotificationService.Setup(n => n.NotifyReviewEvent(It.IsAny<ReviewEvent>()))
            .Callback<ReviewEvent>(_ =>
            {
                notifyCallCount++;
                if (notifyCallCount == 1)
                {
                    throw new InvalidOperationException("Simulated notification failure");
                }
            });

        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Returns<ProcessStartInfo>(psi =>
            {
                if (psi.ArgumentList.Contains("--help"))
                {
                    return preflightProcess;
                }

                subscriptionCallCount++;
                if (subscriptionCallCount >= 3)
                {
                    testCts.Cancel();
                }

                return CreateMockProcess(0, eventJson, "");
            });

        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object);
        var runMethod = typeof(McpSubscriptionService).GetMethod("RunSubscriptionLoopAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        // Act
        var task = (Task)runMethod!.Invoke(service, new object[] { testCts.Token })!;
        await task;

        // Assert: 1回目は失敗・ロールバック、2回目の再配信で通知が届く
        notifyCallCount.Should().Be(2);
    }

    [Fact]
    public async Task NotifyReviewEvent_WhenExceptionThrown_ShouldPersistUndoSoRestartDoesNotDeduplicate()
    {
        // Arrange: 通知失敗 → UndoMarkAsSeen → PersistCacheAsync の順で、
        // 再起動後も event が seen として残らないことを検証する
        var savedCaches = new System.Collections.Generic.List<NotificationCache>();
        var mockCacheService = new Mock<ICacheService>();
        mockCacheService.Setup(c => c.LoadAsync()).ReturnsAsync(new NotificationCache());
        mockCacheService.Setup(c => c.SaveAsync(It.IsAny<NotificationCache>()))
            .Callback<NotificationCache>(nc => savedCaches.Add(new NotificationCache
            {
                SeenEventIds = new List<string>(nc.SeenEventIds),
                RecentEvents = new List<CachedReviewEvent>(nc.RecentEvents),
            }))
            .Returns(Task.CompletedTask);

        string evtA = @"{""eventId"":""evt_fail"",""repository"":""owner/repo"",""prNumber"":1,""prUrl"":""https://github.com/owner/repo/pull/1"",""reason"":""review_requested"",""source"":""thread-owl"",""message"":""msg""}";
        string evtAJson = JsonSerializer.Serialize(new SubscriptionResult { Route = "subscription", NotificationReceived = true, FinalText = evtA });

        var preflightProcess = CreateMockProcess(0, "help", "");
        var testCts = new CancellationTokenSource();
        int callCount = 0;

        _mockNotificationService.Setup(n => n.NotifyReviewEvent(It.IsAny<ReviewEvent>()))
            .Throws(new InvalidOperationException("notify failed"));

        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Returns<ProcessStartInfo>(psi =>
            {
                if (psi.ArgumentList.Contains("--help"))
                {
                    return preflightProcess;
                }

                if (++callCount >= 2)
                {
                    testCts.Cancel();
                }

                return CreateMockProcess(0, evtAJson, "");
            });

        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object, cacheService: mockCacheService.Object);
        var runMethod = typeof(McpSubscriptionService).GetMethod("RunSubscriptionLoopAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        // Act
        var task = (Task)runMethod!.Invoke(service, new object[] { testCts.Token })!;
        await task;

        // Assert: 最後に保存された cache には evt_fail が含まれていない（undo が永続化された）
        savedCaches.Should().NotBeEmpty();
        NotificationCache lastCache = savedCaches[^1];
        lastCache.SeenEventIds.Should().NotContain("evt_fail");
    }

    [Fact]
    public async Task PersistCacheAsync_ConcurrentSaves_ShouldPreserveLatestSnapshot()
    {
        // Arrange: 並行保存で最新 snapshot が保存されることを検証
        var saveOrder = new System.Collections.Concurrent.ConcurrentQueue<List<string>>();
        var mockCacheService = new Mock<ICacheService>();
        mockCacheService.Setup(c => c.LoadAsync()).ReturnsAsync(new NotificationCache());
        mockCacheService.Setup(c => c.SaveAsync(It.IsAny<NotificationCache>()))
            .Callback<NotificationCache>(nc => saveOrder.Enqueue(new List<string>(nc.SeenEventIds)))
            .Returns(Task.CompletedTask);

        var mockRunner = new Mock<IProcessRunner>();
        var service = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, mockRunner.Object, cacheService: mockCacheService.Object);

        var tryMarkMethod = typeof(McpSubscriptionService).GetMethod("TryMarkAsSeen", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var persistMethod = typeof(McpSubscriptionService).GetMethod("PersistCacheAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        // RestoreCacheAsync を先に呼んで初期化する
        var restoreMethod = typeof(McpSubscriptionService).GetMethod("RestoreCacheAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        await (Task)restoreMethod!.Invoke(service, null)!;

        // evt_A と evt_B を登録してから並行保存する
        tryMarkMethod!.Invoke(service, new object[] { "evt_A", null! });
        tryMarkMethod!.Invoke(service, new object[] { "evt_B", null! });

        var task1 = (Task)persistMethod!.Invoke(service, null)!;
        var task2 = (Task)persistMethod!.Invoke(service, null)!;
        await Task.WhenAll(task1, task2);

        // Assert: 最終的に保存された snapshot は両方の event ID を含む
        saveOrder.Should().NotBeEmpty();
        List<string>? last = null;
        while (saveOrder.TryDequeue(out var item))
        {
            last = item;
        }

        last.Should().Contain("evt_A").And.Contain("evt_B");
    }

    [Theory]
    [InlineData("fetch failed", "mcp-gateway への接続に失敗しました。mcp-gateway コンテナが起動しているか、または Gateway URL の設定が正しいか確認してください。", "[CONN_REFUSED]")]
    [InlineData("connect ECONNREFUSED 127.0.0.1:8080", "mcp-gateway への接続に失敗しました。mcp-gateway コンテナが起動しているか、または Gateway URL の設定が正しいか確認してください。", "[CONN_REFUSED]")]
    [InlineData("404 page not found", "指定されたエンドポイントが見つかりませんでした (404)。Gateway URL のポート番号やパスプレフィックス、または Resource URI が正しいか確認してください。", "[HTTP_404]")]
    [InlineData("Error POSTing to endpoint: 404", "指定されたエンドポイントが見つかりませんでした (404)。Gateway URL のポート番号やパスプレフィックス、または Resource URI が正しいか確認してください。", "[HTTP_404]")]
    [InlineData("AUTH_LOGIN_REQUIRED", "mcp-gateway への認証が必要です。resource-bridge-cli の --login を実行して再認証してください。", "[AUTH_REQUIRED]")]
    [InlineData("REAUTH_REQUIRED", "mcp-gateway への認証が必要です。resource-bridge-cli の --login を実行して再認証してください。", "[AUTH_REQUIRED]")]
    [InlineData("{\"error\":\"invalid_token\"}", "mcp-gateway への認証が必要です。resource-bridge-cli の --login を実行して再認証してください。", "[AUTH_REQUIRED]")]
    [InlineData("No access token provided", "mcp-gateway への認証が必要です。resource-bridge-cli の --login を実行して再認証してください。", "[AUTH_REQUIRED]")]
    [InlineData("invalid_grant: run --login again", "mcp-gateway への認証が必要です。resource-bridge-cli の --login を実行して再認証してください。", "[AUTH_REQUIRED]")]
    [InlineData("{\"error\":\"invalid_client\"}", "mcp-gateway への認証が必要です。resource-bridge-cli の --login を実行して再認証してください。", "[AUTH_REQUIRED]")]
    [InlineData("{\"error\":\"unauthorized_client\"}", "mcp-gateway への認証が必要です。resource-bridge-cli の --login を実行して再認証してください。", "[AUTH_REQUIRED]")]
    [InlineData("401 Unauthorized", "mcp-gateway への認証が必要です。resource-bridge-cli の --login を実行して再認証してください（MCP_PROBE_AUTH_TOKEN を指定している場合は、そのトークンが有効か確認してください）。", "[AUTH_REQUIRED]")]
    [InlineData(
        "Subscriber process exited with non-zero code 1. ErrorCode: RESOURCE_NOT_FOUND. Stdout: {\"route\":\"failed\",\"serverUrl\":\"http://localhost:4010/mcp\",\"errorCode\":\"RESOURCE_NOT_FOUND\"}. Stderr: ",
        "予期しないエラーが発生しました: Subscriber process exited with non-zero code 1. ErrorCode: RESOURCE_NOT_FOUND. Stdout: {\"route\":\"failed\",\"serverUrl\":\"http://localhost:4010/mcp\",\"errorCode\":\"RESOURCE_NOT_FOUND\"}. Stderr: ",
        "[GENERAL_ERROR]")]
    [InlineData("Forbidden", "mcp-gateway で認証エラーが発生しました。認証トークン（MCP_PROBE_AUTH_TOKEN）の設定を確認してください。", "[AUTH_ERROR]")]
    [InlineData("AUTH_REFRESH_FAILED", "予期しないエラーが発生しました: AUTH_REFRESH_FAILED", "[GENERAL_ERROR]")]
    [InlineData("AUTH_TIMEOUT", "予期しないエラーが発生しました: AUTH_TIMEOUT", "[GENERAL_ERROR]")]
    [InlineData("something went wrong", "予期しないエラーが発生しました: something went wrong", "[GENERAL_ERROR]")]
    [InlineData("", "不明なエラーが発生しました。", "[UNKNOWN_ERROR]")]
    [InlineData(null, "不明なエラーが発生しました。", "[UNKNOWN_ERROR]")]
    public void ErrorMessageMapping_ShouldReturnFriendlyMessageAndTag(string? input, string expectedFriendly, string expectedTag)
    {
        // Act
        var (friendlyResult, tagResult) = McpSubscriptionService.GetErrorInfo(input!);

        // Assert
        friendlyResult.Should().Be(expectedFriendly);
        tagResult.Should().Be(expectedTag);
    }

    [Theory]
    [InlineData("AUTH_LOGIN_REQUIRED", "some raw message", "mcp-gateway への認証が必要です。resource-bridge-cli の --login を実行して再認証してください。", "[AUTH_REQUIRED]")]
    [InlineData("REAUTH_REQUIRED", "some raw message", "mcp-gateway への認証が必要です。resource-bridge-cli の --login を実行して再認証してください。", "[AUTH_REQUIRED]")]
    [InlineData("AUTH_REFRESH_FAILED", "raw", "予期しないエラーが発生しました: raw", "[GENERAL_ERROR]")]
    [InlineData("AUTH_TIMEOUT", "raw", "予期しないエラーが発生しました: raw", "[GENERAL_ERROR]")]
    [InlineData(
        "RESOURCE_NOT_FOUND",
        "Subscription failure: Route=failed, ErrorCode=RESOURCE_NOT_FOUND, Message=serverUrl=http://localhost:401/mcp",
        "予期しないエラーが発生しました: Subscription failure: Route=failed, ErrorCode=RESOURCE_NOT_FOUND, Message=serverUrl=http://localhost:401/mcp",
        "[GENERAL_ERROR]")]
    [InlineData(
        "SERVER_URL_UNKNOWN",
        "resourceUri=\"queue://review/401/status\"",
        "予期しないエラーが発生しました: resourceUri=\"queue://review/401/status\"",
        "[GENERAL_ERROR]")]
    [InlineData(
        "NOTIFICATION_TIMEOUT",
        "resourceUri=\"queue://review/401/status\"",
        "予期しないエラーが発生しました: resourceUri=\"queue://review/401/status\"",
        "[GENERAL_ERROR]")]
    public void ErrorMessageMapping_WithStructuredErrorCode_ShouldPreferStructuredCodeOverLegacyStringMatching(
        string structuredErrorCode, string rawError, string expectedFriendly, string expectedTag)
    {
        // Act: structuredErrorCode が意味の確定した非認証コード（ホワイトリスト）の場合、
        // rawError 内に "401" という部分文字列（ポート番号や URI パスセグメント由来）が
        // 含まれていても、legacy な文字列マッチングより structuredErrorCode を優先し、
        // 誤って AUTH_REQUIRED にしない。
        var (friendlyResult, tagResult) = McpSubscriptionService.GetErrorInfo(rawError, structuredErrorCode);

        // Assert
        friendlyResult.Should().Be(expectedFriendly);
        tagResult.Should().Be(expectedTag);
    }

    // resource-bridge-cli v0.6.0（MCP 2026-07-28）で新設された ErrorCode。
    // ホワイトリスト外のまま legacy 文字列マッチングへ落とすと、原因が分からない
    // 「予期しないエラー」になる（stderr が空のケースが多いため）。
    [Theory]
    [InlineData("SUBSCRIPTION_DISCONNECTED", "切断されました")]
    [InlineData("SUBSCRIPTION_CLOSED", "閉じられました")]
    [InlineData("SUBSCRIPTION_NOT_HONORED", "受け付けませんでした")]
    [InlineData("PROTOCOL_UNSUPPORTED", "2026-07-28")]
    public void ErrorMessageMapping_WithSubscriber060ErrorCode_ShouldExplainCause(
        string structuredErrorCode, string expectedFragment)
    {
        // Arrange: これらの経路は stdout の JSON にのみ ErrorCode が乗り、stderr は空になる。
        string rawError = $"Subscriber process exited with non-zero code 1. ErrorCode: {structuredErrorCode}. Stderr: ";

        // Act
        var (friendlyResult, tagResult) = McpSubscriptionService.GetErrorInfo(
            rawError, structuredErrorCode, diagnosticText: string.Empty);

        // Assert
        friendlyResult.Should().Contain(expectedFragment);
        friendlyResult.Should().NotContain("予期しないエラー");
        tagResult.Should().NotBe("[AUTH_REQUIRED]");
    }

    // resource-bridge-cli の networkErrorClassification が返す 3 コード（#236 レビュー指摘）。
    // undici はいずれも "fetch failed" として包むため、legacy 文字列判定へ落とすと TLS 証明書
    // 不信頼・DNS 解決失敗まで [CONN_REFUSED] になり、gateway 起動待ち（5 分）に入って
    // 設定エラーの確定が遅れる。待機してよいのは CONNECTION_REFUSED だけ。
    [Theory]
    [InlineData("CONNECTION_REFUSED", "接続を拒否されました", "[CONN_REFUSED]", true)]
    [InlineData("TLS_CERT_UNTRUSTED", "NODE_EXTRA_CA_CERTS", "[TLS_CERT_UNTRUSTED]", false)]
    [InlineData("DNS_LOOKUP_FAILED", "ホスト名を解決できませんでした", "[DNS_LOOKUP_FAILED]", false)]
    public void ErrorMessageMapping_WithNetworkErrorCode_ShouldOnlyTreatConnectionRefusedAsDependencyWait(
        string structuredErrorCode,
        string expectedFragment,
        string expectedTag,
        bool expectedWaitsForDependency)
    {
        // Arrange: undici の "fetch failed" が diagnosticText に含まれる実際の形
        string rawError = $"Subscriber process exited with non-zero code 3. ErrorCode: {structuredErrorCode}.";
        string diagnosticText = "subscribe-probe failed: fetch failed";

        // Act
        var (friendlyResult, tagResult) = McpSubscriptionService.GetErrorInfo(
            rawError, structuredErrorCode, diagnosticText);

        // Assert
        friendlyResult.Should().Contain(expectedFragment);
        tagResult.Should().Be(expectedTag);

        // 待機経路に入るのは CONNECTION_REFUSED のみであること
        SubscriptionRetryPolicy.Decide(tagResult, 1, 0, maxRetries: 5)
            .IsWaitingForDependency.Should().Be(expectedWaitsForDependency);
    }

    [Theory]
    [InlineData("TLS_CERT_UNTRUSTED")]
    [InlineData("DNS_LOOKUP_FAILED")]
    public void ErrorMessageMapping_WithNonRetriableNetworkErrorCode_ShouldGiveUpAfterMaxRetries(string structuredErrorCode)
    {
        // 待っても解決しない設定エラーは、経過時間に関係なく回数上限で確定させる
        var (_, tagResult) = McpSubscriptionService.GetErrorInfo(
            "Subscriber process exited with non-zero code 3.", structuredErrorCode, "subscribe-probe failed: fetch failed");

        SubscriptionRetryPolicy.Decide(tagResult, 6, consecutiveFailureElapsedMs: 0, maxRetries: 5)
            .ShouldRetry.Should().BeFalse();
    }

    [Theory]
    [InlineData("INTERNAL_ERROR", "full raw message", "gateway rejected token: invalid_token", "mcp-gateway への認証が必要です。resource-bridge-cli の --login を実行して再認証してください。", "[AUTH_REQUIRED]")]
    [InlineData("SUBSCRIPTION_FAILED", "full raw message", "gateway rejected token: invalid_token", "mcp-gateway への認証が必要です。resource-bridge-cli の --login を実行して再認証してください。", "[AUTH_REQUIRED]")]
    [InlineData("INTERNAL_ERROR", "something unrelated happened", "something unrelated happened", "予期しないエラーが発生しました: something unrelated happened", "[GENERAL_ERROR]")]
    public void ErrorMessageMapping_WithGenericStructuredErrorCode_ShouldFallBackToLegacyStringMatchingOnDiagnosticText(
        string structuredErrorCode, string rawError, string diagnosticText, string expectedFriendly, string expectedTag)
    {
        // Act: INTERNAL_ERROR / SUBSCRIPTION_FAILED は意味が確定していない汎用 ErrorCode
        // （resolveBearerToken 以外の経路の失敗、または subscribeResource 失敗の詳細不明な
        // コード）であり、実際の認証エラー詳細（invalid_token 等）が stderr にのみ出力
        // される場合があるため、legacy 文字列マッチングにフォールバックし、Issue #113 の
        // 認証検出経路を維持する。判定対象は diagnosticText（stderr / FinalText のみ）。
        var (friendlyResult, tagResult) = McpSubscriptionService.GetErrorInfo(rawError, structuredErrorCode, diagnosticText);

        // Assert
        friendlyResult.Should().Be(expectedFriendly);
        tagResult.Should().Be(expectedTag);
    }

    [Fact]
    public void ErrorMessageMapping_WithSubscriptionFailedAndEmptyDiagnosticText_ShouldNotMatchUriPathSegment401()
    {
        // Arrange: SUBSCRIPTION_FAILED は subscribeResource の例外を catch {} で握りつぶし、
        // JSON stdout に resourceUri のみを含めて返す（stderr は空、FinalText も無し）。
        // rawError（表示用フルメッセージ）には resourceUri="queue://review/401/status" の
        // ような URI パスセグメントとしての "401" が含まれ得るが、判定対象は
        // diagnosticText（この場合は空文字列）に限定されるため、誤って AUTH_REQUIRED に
        // ならないことを確認する。
        string rawError = "Subscriber process exited with non-zero code 1. ErrorCode: SUBSCRIPTION_FAILED. " +
            "Stdout: {\"route\":\"timeout\",\"resourceUri\":\"queue://review/401/status\",\"errorCode\":\"SUBSCRIPTION_FAILED\"}. Stderr: ";

        // Act
        var (friendlyResult, tagResult) = McpSubscriptionService.GetErrorInfo(rawError, "SUBSCRIPTION_FAILED", diagnosticText: string.Empty);

        // Assert
        friendlyResult.Should().Be($"予期しないエラーが発生しました: {rawError}");
        tagResult.Should().Be("[GENERAL_ERROR]");
    }

    private sealed class LogCapture : IDisposable
    {
        private readonly LoggingService _loggingService;
        private readonly List<string> _lines = new();

        public LogCapture(LoggingService loggingService)
        {
            _loggingService = loggingService;
            _loggingService.LogAppended += OnLogAppended;
        }

        public IReadOnlyList<string> Lines
        {
            get
            {
                lock (_lines)
                {
                    return new List<string>(_lines);
                }
            }
        }

        public void Dispose() => _loggingService.LogAppended -= OnLogAppended;

        private void OnLogAppended(object? sender, string line)
        {
            lock (_lines)
            {
                _lines.Add(line);
            }
        }
    }

    [Fact]
    public async Task Start_AfterDependencyWaitBudgetExceeded_ShouldAutoRecoverWithExponentialBackoffWhenGatewayBecomesReady()
    {
        // Arrange: コンテナ再起動等で 5 分の待機予算を超過して Error に遷移したあとも、
        // 60s → 120s → 240s → 300s（最大 5 分）の指数バックオフで自動再試行を続け、
        // 接続できたら Running / "Subscribed." へ自動復帰し、その後の再障害では
        // 初回の待機予算から数え直すことを確認する
        string successJson = JsonSerializer.Serialize(new SubscriptionResult
        {
            Route = "subscription",
            NotificationReceived = false,
        });

        var preflightProcess = CreateMockProcess(0, "help", string.Empty);
        var testCts = new CancellationTokenSource();
        var mockRunner = CreateScriptedRunner(preflightProcess, call => call switch
        {
            // Call 1: 予算 0ms のため即座に Error 遷移 → recoveryAttempt=1 (60s)
            // Call 2: 失敗 → recoveryAttempt=2 (120s)
            // Call 3: 失敗 → recoveryAttempt=3 (240s)
            // Call 4: 失敗 → recoveryAttempt=4 (300s)
            // Call 5: 失敗 → recoveryAttempt=5 (300s cap)
            1 or 2 or 3 or 4 or 5 => CreateConnectionRefusedProcess(),
            // Call 6: gateway 起動完了により購読成功 → Running に復帰
            6 => CreateMockProcess(0, successJson, string.Empty),
            _ => CreateLoopStoppingProcess(testCts),
        });

        var timeProvider = new InstantWaitTimeProvider();
        var service = new McpSubscriptionService(
            _settingsService,
            _notificationService,
            _loggingService,
            mockRunner.Object,
            maxRetries: 0,
            dependencyWaitBudgetMs: 0,
            timeProvider: timeProvider);

        var observedStates = new List<SubscriptionState>();
        var statusTexts = new List<string>();
        service.StateChanged += (_, state) => observedStates.Add(state);
        service.StatusTextChanged += (_, text) => statusTexts.Add(text);

        using var logCapture = new LogCapture(_loggingService);

        // Act
        await InvokeSubscriptionLoopAsync(service, testCts.Token);

        // Assert
        service.State.Should().Be(SubscriptionState.Running);
        service.LastError.Should().BeEmpty();
        service.IsAuthenticationRequired.Should().BeFalse();

        observedStates.Should().ContainInOrder(
            SubscriptionState.Running,
            SubscriptionState.Error,
            SubscriptionState.Running);
        statusTexts[^1].Should().Be("Subscribed.");

        timeProvider.RecordedDelays.Should().Equal(
            TimeSpan.FromSeconds(60),
            TimeSpan.FromSeconds(120),
            TimeSpan.FromSeconds(240),
            TimeSpan.FromSeconds(300),
            TimeSpan.FromSeconds(300));

        IReadOnlyList<string> captured = logCapture.Lines;
        captured.Should().ContainSingle(line => line.Contains("Subscription loop error (dependency wait budget exceeded", StringComparison.Ordinal));
        captured.Should().ContainSingle(line => line.Contains("Entering auto-recovery mode (initial interval: 60s, max: 300s).", StringComparison.Ordinal));
        captured.Should().ContainSingle(line => line.Contains("Subscription recovered after error.", StringComparison.Ordinal));
        // 自動回復中の再失敗（Call 2〜5）では Launching subscriber ログを抑制し、復帰後の再購読（Call 7）で再開する
        captured.Count(line => line.Contains("Launching subscriber for resource:", StringComparison.Ordinal)).Should().Be(2);
    }

    [Fact]
    public async Task Start_DuringAutoRecovery_ShouldUpdateErrorWhenMessageChangesAndStopWhenAuthRequiredOccurs()
    {
        // Arrange: 自動回復待機中に別の非認証エラーへ変化した場合は LastError を更新して StateChanged も発火し、
        // 認証必須エラー（[AUTH_REQUIRED]）へ変化した場合は StateChanged で UI（SubscriptionStateCoordinator）の
        // 認証必須表示・バルーン通知まで更新した上で自動回復を停止してループを抜ける
        string authFailureJson = JsonSerializer.Serialize(new SubscriptionResult
        {
            Route = "failed",
            ErrorCode = "AUTH_LOGIN_REQUIRED",
        });

        var preflightProcess = CreateMockProcess(0, "help", string.Empty);
        int subscriptionCalls = 0;
        var mockRunner = CreateScriptedRunner(preflightProcess, call =>
        {
            subscriptionCalls = call;
            return call switch
            {
                1 => CreateConnectionRefusedProcess(),
                2 => CreateConnectionRefusedProcess(),
                3 => CreateMockProcess(1, string.Empty, "Error POSTing to endpoint: 404"),
                _ => CreateMockProcess(1, authFailureJson, "run --login again"),
            };
        });

        var timeProvider = new InstantWaitTimeProvider();
        var service = new McpSubscriptionService(
            _settingsService,
            _notificationService,
            _loggingService,
            mockRunner.Object,
            maxRetries: 0,
            dependencyWaitBudgetMs: 0,
            timeProvider: timeProvider);

        var statusTexts = new List<string>();
        var coordinator = new SubscriptionStateCoordinator();
        var presentations = new List<SubscriptionStatePresentation>();
        service.StatusTextChanged += (_, text) => statusTexts.Add(text);
        service.StateChanged += (_, state) =>
        {
            presentations.Add(coordinator.Update(state, service.LastError, service.IsAuthenticationRequired));
        };

        using var logCapture = new LogCapture(_loggingService);

        // Act: 認証エラーで自ら break するため CancellationToken.None で完走する
        await InvokeSubscriptionLoopAsync(service, CancellationToken.None);

        // Assert
        subscriptionCalls.Should().Be(4);
        service.State.Should().Be(SubscriptionState.Error);
        service.IsAuthenticationRequired.Should().BeTrue();
        service.LastError.Should().StartWith("mcp-gateway への認証が必要です。");

        statusTexts.Should().Contain(text => text.Contains("mcp-gateway への接続に失敗しました", StringComparison.Ordinal));
        statusTexts.Should().Contain(text => text.Contains("指定されたエンドポイントが見つかりませんでした (404)", StringComparison.Ordinal));
        statusTexts[^1].Should().Contain("mcp-gateway への認証が必要です。");

        // Running → Error(CONN_REFUSED) → Error(404) → Error(AUTH_REQUIRED)。Call 2 の同一エラーでは発火しない
        presentations.Should().HaveCount(4);
        presentations[1].State.Should().Be(SubscriptionState.Error);
        presentations[1].IsAuthenticationRequired.Should().BeFalse();
        presentations[1].Notification.Should().NotBeNull();
        presentations[2].State.Should().Be(SubscriptionState.Error);
        presentations[2].IsAuthenticationRequired.Should().BeFalse();
        presentations[2].Tooltip.Should().Contain("指定されたエンドポイントが見つかりませんでした (404)");
        presentations[2].Notification.Should().BeNull();
        presentations[3].State.Should().Be(SubscriptionState.Error);
        presentations[3].IsAuthenticationRequired.Should().BeTrue();
        presentations[3].Tooltip.Should().Contain("mcp-gateway への認証が必要です。");
        presentations[3].Notification.Should().NotBeNull();
        presentations[3].NotificationLogMessage.Should().Be("[UI] Showing authentication required balloon notification.");

        IReadOnlyList<string> captured = logCapture.Lines;
        captured.Should().ContainSingle(line => line.Contains("Subscription auto-recovery stopped [AUTH_REQUIRED]", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Start_WithMultipleResourceUris_WhenOneRecoversWhileAnotherHasAuthError_ShouldKeepErrorAndAuthRequired()
    {
        // Arrange: URI A が AUTH_REQUIRED で停止中、URI B が接続エラーから自動回復したとき、
        // B の復帰によって A の認証必須エラーが消されず、State == Error / IsAuthenticationRequired == true が維持され、
        // その後の手動 Start() も AlreadyActive で弾かれずに再実行できることを確認する
        _settingsService.UpdateSettings(
            "my-cmd",
            string.Empty,
            "http://gateway:80",
            new[] { "queue://uri-auth", "queue://uri-recover" },
            30000,
            "review-raven",
            string.Empty,
            string.Empty,
            "review-raven",
            string.Empty,
            string.Empty,
            300000,
            false,
            "custom",
            "custom");

        string authFailureJson = JsonSerializer.Serialize(new SubscriptionResult
        {
            Route = "failed",
            ErrorCode = "AUTH_LOGIN_REQUIRED",
        });
        string successJson = JsonSerializer.Serialize(new SubscriptionResult
        {
            Route = "subscription",
            NotificationReceived = false,
        });

        var preflightProcess = CreateMockProcess(0, "help", string.Empty);
        var testCts = new CancellationTokenSource();
        int uriACalls = 0;
        int uriBCalls = 0;

        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Returns<ProcessStartInfo>(psi =>
            {
                if (psi.ArgumentList.Contains("--help"))
                {
                    return preflightProcess;
                }

                int uriIndex = new List<string>(psi.ArgumentList).IndexOf("--uri");
                string uri = psi.ArgumentList[uriIndex + 1];

                if (uri == "queue://uri-auth")
                {
                    Interlocked.Increment(ref uriACalls);
                    return CreateMockProcess(1, authFailureJson, "run --login again");
                }

                int bCall = Interlocked.Increment(ref uriBCalls);
                return bCall switch
                {
                    1 => CreateConnectionRefusedProcess(),
                    2 => CreateMockProcess(0, successJson, string.Empty),
                    _ => CreateLoopStoppingProcess(testCts),
                };
            });

        var timeProvider = new InstantWaitTimeProvider();
        var service = new McpSubscriptionService(
            _settingsService,
            _notificationService,
            _loggingService,
            mockRunner.Object,
            maxRetries: 0,
            dependencyWaitBudgetMs: 0,
            timeProvider: timeProvider);

        var statusTexts = new List<string>();
        service.StatusTextChanged += (_, text) => statusTexts.Add(text);

        using var logCapture = new LogCapture(_loggingService);

        // Act
        await InvokeSubscriptionLoopAsync(service, testCts.Token);

        // Assert: URI B が復帰しても、URI A の認証必須エラーが残っているため Error / IsAuthenticationRequired が維持される
        uriACalls.Should().Be(1);
        uriBCalls.Should().BeGreaterThanOrEqualTo(2);
        service.State.Should().Be(SubscriptionState.Error);
        service.IsAuthenticationRequired.Should().BeTrue();
        service.LastError.Should().StartWith("mcp-gateway への認証が必要です。");
        statusTexts[^1].Should().Contain("mcp-gateway への認証が必要です。");

        logCapture.Lines.Should().ContainSingle(
            line => line.Contains("[queue://uri-recover] Subscription recovered after error.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Start_WithMultipleResourceUris_WhenAllUrisRecover_ShouldTransitionBackToRunning()
    {
        // Arrange: 2 つの URI がともに Error に陥ったあと、片方ずつ順に回復したとき、
        // 1 つ目の回復時点ではもう片方のエラーを残して Error を維持し、2 つ目も回復した時点で
        // Running / "Subscribed." に戻ることを確認する
        _settingsService.UpdateSettings(
            "my-cmd",
            string.Empty,
            "http://gateway:80",
            new[] { "queue://uri-one", "queue://uri-two" },
            30000,
            "review-raven",
            string.Empty,
            string.Empty,
            "review-raven",
            string.Empty,
            string.Empty,
            300000,
            false,
            "custom",
            "custom");

        string successJson = JsonSerializer.Serialize(new SubscriptionResult
        {
            Route = "subscription",
            NotificationReceived = false,
        });

        var preflightProcess = CreateMockProcess(0, "help", string.Empty);
        var testCts = new CancellationTokenSource();
        var uriOneFailedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var uriTwoFailedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int uriOneCalls = 0;
        int uriTwoCalls = 0;

        static IProcessInstance CreateInfiniteProcess()
        {
            var mock = new Mock<IProcessInstance>();
            mock.SetupGet(p => p.ExitCode).Returns(0);
            mock.SetupGet(p => p.StandardOutput).Returns(new StreamReader(new MemoryStream()));
            mock.SetupGet(p => p.StandardError).Returns(new StreamReader(new MemoryStream()));
            mock.Setup(p => p.WaitForExitAsync(It.IsAny<CancellationToken>()))
                .Returns<CancellationToken>(ct => Task.Delay(Timeout.Infinite, ct));
            return mock.Object;
        }

        static IProcessInstance CreateGatedProcess(Task gateTask, int exitCode, string stdout, string stderr)
        {
            byte[] stdoutBytes = Encoding.UTF8.GetBytes(stdout);
            byte[] stderrBytes = Encoding.UTF8.GetBytes(stderr);
            var mock = new Mock<IProcessInstance>();
            mock.SetupGet(p => p.ExitCode).Returns(exitCode);
            mock.SetupGet(p => p.StandardOutput).Returns(new StreamReader(new MemoryStream(stdoutBytes)));
            mock.SetupGet(p => p.StandardError).Returns(new StreamReader(new MemoryStream(stderrBytes)));
            mock.Setup(p => p.WaitForExitAsync(It.IsAny<CancellationToken>()))
                .Returns<CancellationToken>(ct => gateTask.WaitAsync(ct));
            return mock.Object;
        }

        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Returns<ProcessStartInfo>(psi =>
            {
                if (psi.ArgumentList.Contains("--help"))
                {
                    return preflightProcess;
                }

                int uriIndex = new List<string>(psi.ArgumentList).IndexOf("--uri");
                string uri = psi.ArgumentList[uriIndex + 1];

                if (uri == "queue://uri-one")
                {
                    int call = Interlocked.Increment(ref uriOneCalls);
                    if (call == 1)
                    {
                        uriOneFailedTcs.TrySetResult();
                        return CreateConnectionRefusedProcess();
                    }

                    if (call == 2)
                    {
                        return CreateGatedProcess(uriTwoFailedTcs.Task, 0, successJson, string.Empty);
                    }

                    return CreateInfiniteProcess();
                }
                else
                {
                    int call = Interlocked.Increment(ref uriTwoCalls);
                    if (call == 1)
                    {
                        uriTwoFailedTcs.TrySetResult();
                        return CreateMockProcess(1, string.Empty, "Error POSTing to endpoint: 404");
                    }

                    if (call == 2)
                    {
                        return CreateGatedProcess(uriOneFailedTcs.Task, 0, successJson, string.Empty);
                    }

                    return CreateLoopStoppingProcess(testCts);
                }
            });

        var timeProvider = new InstantWaitTimeProvider();
        var service = new McpSubscriptionService(
            _settingsService,
            _notificationService,
            _loggingService,
            mockRunner.Object,
            maxRetries: 0,
            dependencyWaitBudgetMs: 0,
            timeProvider: timeProvider);

        // Act
        await InvokeSubscriptionLoopAsync(service, testCts.Token);

        // Assert
        service.State.Should().Be(SubscriptionState.Running);
        service.LastError.Should().BeEmpty();
        service.IsAuthenticationRequired.Should().BeFalse();
    }

    [Fact]
    public async Task Start_WhenCalledManuallyDuringAutoRecovery_ShouldCancelPreviousLoopAndRestartImmediately()
    {
        // Arrange: Error 状態で自動回復の 60 秒待機に入っている最中に手動で Start() が呼ばれたら、
        // 古い待機ループをキャンセルして即座に新しい購読ループを開始できることを確認する
        string successJson = JsonSerializer.Serialize(new SubscriptionResult
        {
            Route = "subscription",
            NotificationReceived = false,
        });

        var preflightProcess = CreateMockProcess(0, "help", string.Empty);
        var enteringRecoveryTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var recoveredRunningTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int subscriptionCalls = 0;

        var mockRunner = new Mock<IProcessRunner>();
        mockRunner.Setup(r => r.Start(It.IsAny<ProcessStartInfo>()))
            .Returns<ProcessStartInfo>(psi =>
            {
                if (psi.ArgumentList.Contains("--help"))
                {
                    return CreateMockProcess(0, "help", string.Empty);
                }

                int call = Interlocked.Increment(ref subscriptionCalls);
                if (call == 1)
                {
                    return CreateMockProcess(1, string.Empty, "persistent failure on first start");
                }

                if (call == 2)
                {
                    return CreateMockProcess(0, successJson, string.Empty);
                }

                var waitingMock = new Mock<IProcessInstance>();
                waitingMock.SetupGet(p => p.ExitCode).Returns(0);
                waitingMock.SetupGet(p => p.StandardOutput).Returns(new StreamReader(new MemoryStream()));
                waitingMock.SetupGet(p => p.StandardError).Returns(new StreamReader(new MemoryStream()));
                waitingMock.Setup(p => p.WaitForExitAsync(It.IsAny<CancellationToken>()))
                    .Returns<CancellationToken>(ct => Task.Delay(Timeout.Infinite, ct));
                return waitingMock.Object;
            });

        void OnLogAppended(object? sender, string line)
        {
            if (line.Contains("Entering auto-recovery mode", StringComparison.Ordinal))
            {
                enteringRecoveryTcs.TrySetResult();
            }

            if (line.Contains("Subscriber finished execution. Route=subscription", StringComparison.Ordinal))
            {
                recoveredRunningTcs.TrySetResult();
            }
        }

        _loggingService.LogAppended += OnLogAppended;
        var service = new McpSubscriptionService(
            _settingsService,
            _notificationService,
            _loggingService,
            mockRunner.Object,
            maxRetries: 0);

        try
        {
            // Act 1: 初回起動 → 失敗して Error 状態・60 秒の自動回復待機に入る
            service.Start();
            await enteringRecoveryTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
            service.State.Should().Be(SubscriptionState.Error);

            // Act 2: 60 秒待たずに手動で Start() を呼ぶと即座に再開して Running になる
            service.Start();
            await recoveredRunningTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));

            // Assert
            service.State.Should().Be(SubscriptionState.Running);
            service.LastError.Should().BeEmpty();
        }
        finally
        {
            _loggingService.LogAppended -= OnLogAppended;
            await service.StopAsync();
        }
    }

    // 待機を要求された分だけ仮想時刻を進め、待機自体は即座に満了させる TimeProvider。
    // 経過時間の計算は実装のままなので、待機予算の判定は実時間を待たずに検証できる（#332）
    private sealed class InstantWaitTimeProvider : TimeProvider
    {
        private readonly List<TimeSpan> _recordedDelays = new();
        private long _ticks = new DateTimeOffset(2026, 9, 16, 0, 0, 0, TimeSpan.Zero).Ticks;

        public IReadOnlyList<TimeSpan> RecordedDelays
        {
            get
            {
                lock (_recordedDelays)
                {
                    return new List<TimeSpan>(_recordedDelays);
                }
            }
        }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);

        public override long GetTimestamp() => Interlocked.Read(ref _ticks);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime > TimeSpan.Zero)
            {
                lock (_recordedDelays)
                {
                    _recordedDelays.Add(dueTime);
                }

                Interlocked.Add(ref _ticks, dueTime.Ticks);
            }

            return new ImmediateTimer(callback, state, dueTime);
        }

        private sealed class ImmediateTimer : ITimer
        {
            private readonly TimerCallback _callback;
            private readonly object? _state;
            private int _disposed;

            public ImmediateTimer(TimerCallback callback, object? state, TimeSpan dueTime)
            {
                _callback = callback;
                _state = state;
                Fire(dueTime);
            }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                if (Volatile.Read(ref _disposed) != 0)
                {
                    return false;
                }

                Fire(dueTime);
                return true;
            }

            public void Dispose() => Volatile.Write(ref _disposed, 1);

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }

            private void Fire(TimeSpan dueTime)
            {
                if (dueTime == Timeout.InfiniteTimeSpan)
                {
                    return;
                }

                // 呼び出し元（Task.Delay）が ITimer を受け取る前に完了させないため、
                // コールバックは同期実行せず ThreadPool へ回す
                ThreadPool.QueueUserWorkItem(_ => _callback(_state));
            }
        }
    }
}
