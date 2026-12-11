// <copyright file="App.xaml.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using System.Diagnostics.CodeAnalysis;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using SquirrelNotifier.WinUI3.Helpers;
using SquirrelNotifier.WinUI3.Services;

namespace SquirrelNotifier.WinUI3;

[ExcludeFromCodeCoverage]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1515", Justification = "WinUI entry point requires public accessibility")]
public partial class App : Application
{
    private readonly ExtendedActivationKind _activationKind;
    private MainWindow? _window;
    private readonly NotificationService _notificationService = new();
    private readonly LoggingService _loggingService = new();
    private readonly SettingsService _settingsService = new();
    private readonly CacheService? _cacheService;
    private readonly McpSubscriptionService _subscriptionService;
    private readonly AutoUpdateService _autoUpdateService;
    private readonly GitHubPullRequestStatusClient _pullRequestStatusClient;
    private readonly ReviewEventCleanupCoordinator _reviewEventCleanupCoordinator;
    private readonly ReviewerWorkspaceCleanupService _workspaceCleanupService;
    private readonly ReviewCycleCoordinator _reviewCycleCoordinator;
    private readonly ReviewLauncherService _launcherService;
    private readonly IAutoStartService _autoStartService = AutoStartServiceFactory.Create();
    private readonly ReviewRegistrationService _reviewRegistrationService;
    private readonly RateLimitReminderService _rateLimitReminderService;
    private readonly RateLimitFileService _rateLimitFileService;
    private readonly StatuslineSummaryService _statuslineSummaryService;
    private readonly ReviewStatusService _reviewStatusService;
    private readonly ExitDiagnostics _exitDiagnostics;

    public App(ExtendedActivationKind activationKind)
    {
        _activationKind = activationKind;
        InitializeComponent();

        UnhandledException += OnApplicationUnhandledException;

        // トレイの右クリックメニューはネイティブメニューとして描画されるため、
        // XAML のテーマとは別に、プロセス単位でシステムテーマ追従を有効にする（#202）。
        NativeMenuTheme.EnableSystemThemeForPopupMenus();

        try
        {
            _cacheService = new CacheService();
        }
        catch (Exception ex)
        {
            _ = _loggingService.WriteAsync($"[WARN] CacheService の初期化に失敗。キャッシュなしで起動します: {ex.Message}");
        }

        _subscriptionService = new McpSubscriptionService(_settingsService, _notificationService, _loggingService, cacheService: _cacheService);
        _launcherService = new ReviewLauncherService(_settingsService, _loggingService, notificationService: _notificationService);
        _autoUpdateService = new AutoUpdateService(_loggingService);
        _pullRequestStatusClient = new GitHubPullRequestStatusClient();
        _reviewEventCleanupCoordinator = new ReviewEventCleanupCoordinator(
            _pullRequestStatusClient,
            _loggingService);
        _workspaceCleanupService = ReviewerWorkspaceCleanupService.Attach(_settingsService.SettingsDirectory, _launcherService, _reviewEventCleanupCoordinator, _loggingService);
        _reviewCycleCoordinator = new ReviewCycleCoordinator(
            new ReviewCycleStore(_settingsService.SettingsDirectory),
            _loggingService);
        _statuslineSummaryService = new StatuslineSummaryService(
            _settingsService.SettingsDirectory,
            _reviewCycleCoordinator,
            _reviewEventCleanupCoordinator,
            _loggingService);
        _reviewStatusService = new ReviewStatusService(
            _settingsService.SettingsDirectory,
            _reviewCycleCoordinator,
            _reviewEventCleanupCoordinator,
            _loggingService,
            typeof(App).Assembly.GetName().Version?.ToString(3) ?? "unknown",
            () => _settingsService.Settings.AutoReviewStartEnabled,
            () => _subscriptionService.State,
            () => _subscriptionService.IsAuthenticationRequired);
        _subscriptionService.StateChanged += (_, _) => _ = _reviewStatusService.NotifySubscriptionChangedAsync();
        var enqueueReviewService = new EnqueueReviewService(_settingsService, _loggingService);
        _reviewRegistrationService = new ReviewRegistrationService(_subscriptionService, enqueueReviewService);
        _rateLimitReminderService = new RateLimitReminderService(_notificationService);
        _rateLimitFileService = new RateLimitFileService(_settingsService.SettingsDirectory);
        _exitDiagnostics = new ExitDiagnostics(_loggingService.WriteAsync, TimeProvider.System, ProcessStateDescriber.Describe, new ExitDumpService(_loggingService.LogDirectory).Capture);
    }

    internal Task RecordMessageLoopExitedAsync() => _exitDiagnostics.RecordMessageLoopExitedAsync();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        bool showWindow = LaunchWindowPolicy.ShouldShowWindow(Environment.GetCommandLineArgs(), _activationKind);
        _ = _loggingService.WriteAsync(LaunchWindowPolicy.DescribeLaunch(_activationKind, showWindow));

        _window = new MainWindow(_subscriptionService, _loggingService, _settingsService, _autoUpdateService, _notificationService, _launcherService, new UrlOpener(), new FileOpener(), new ClipboardService(), new WindowIconService(), _autoStartService, _reviewRegistrationService, _rateLimitReminderService, _rateLimitFileService, _reviewEventCleanupCoordinator, _reviewCycleCoordinator, _workspaceCleanupService, _exitDiagnostics, showWindow);
        _window.Closed += OnWindowClosed;

        _window.Activate();

        if (!showWindow)
        {
            _window.HideWindowToTray();
        }

        Program.Reactivated += OnReactivated;

        _ = _statuslineSummaryService.StartAsync();
        _ = _reviewStatusService.StartAsync();
        _subscriptionService.Start();
    }

    private async void OnWindowClosed(object sender, WindowEventArgs args)
    {
        Program.Reactivated -= OnReactivated;
        await new AppShutdownSequence(
            _exitDiagnostics,
            [
                ("statusline のサマリ", _statuslineSummaryService.ShutdownAsync),
                ("レビュー状態の公開", _reviewStatusService.ShutdownAsync),
                ("購読", () => _subscriptionService.DisposeAsync().AsTask()),
                ("レビューイベントの掃除", () => _reviewEventCleanupCoordinator.DisposeAsync().AsTask()),
                ("reviewer の作業領域の掃除", () => _workspaceCleanupService.DisposeAsync().AsTask()),
                ("自動更新", AppShutdownSequence.Synchronous(_autoUpdateService.Dispose)),
                ("レート制限の通知", AppShutdownSequence.Synchronous(_rateLimitReminderService.Dispose)),
            ]).RunAsync().ConfigureAwait(false);
    }

    private void OnReactivated(object? sender, AppActivationArguments e)
    {
        if (!LaunchWindowPolicy.ShouldBringToFront(e.Kind))
        {
            return;
        }

        // 二重起動を検知した別プロセスからリダイレクトされた場合、既存インスタンスのウィンドウを前面化する
        _ = _loggingService.WriteAsync("[INFO] 二重起動を検知。既存インスタンスのウィンドウを前面化します。");
        if (_window != null)
        {
            _window.DispatcherQueue.TryEnqueue(() => _window.ShowWindowFromTray());
        }
    }

    private void OnApplicationUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        // クラッシュ直前のため、原因特定用の証跡を確実に残すべく同期的にログ書き込みを待つ（#174）
        _loggingService.WriteAsync($"[FATAL] UIスレッドで未処理例外が発生しました: {e.Exception.GetType().FullName}: {e.Message}{Environment.NewLine}{e.Exception.StackTrace}").GetAwaiter().GetResult();
    }
}
