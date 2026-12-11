// <copyright file="MainWindow.xaml.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using SquirrelNotifier.WinUI3.Helpers;
using SquirrelNotifier.WinUI3.Models;
using SquirrelNotifier.WinUI3.Services;
using SquirrelNotifier.WinUI3.ViewModels;
using Windows.Foundation;
using Windows.Graphics;
using WinRT;

namespace SquirrelNotifier.WinUI3;

[ExcludeFromCodeCoverage]
internal sealed partial class MainWindow : Window
{
    private readonly McpSubscriptionService _service;
    private readonly LoggingService _loggingService;
    private readonly SettingsService _settingsService;
    private readonly AppUpdate _appUpdate;
    private readonly TrayAppearanceCoordinator _trayAppearance;
    private readonly LogEntryCollectionCoordinator _logEntryCoordinator = new();
    private readonly ReviewEventCollectionCoordinator _reviewEventCollectionCoordinator = new();
    private readonly TrayIconService _trayIconService;
    private readonly nint _hwnd;
    private readonly INotificationService _notificationService;
    private readonly IReviewLauncherService _launcherService;
    private readonly IUrlOpener _urlOpener;
    private readonly IFileOpener _fileOpener;
    private readonly IClipboardService _clipboardService;
    private readonly CopyFeedbackCoordinator _copyFeedbackCoordinator;
    private readonly IWindowIconService _windowIconService;
    private readonly IAutoStartService _autoStartService;
    private readonly ReviewRegistrationCoordinator _reviewRegistrationCoordinator;
    private readonly ReviewEventCleanupCoordinator _reviewEventCleanupCoordinator;
    private readonly ReviewCycleCoordinator _reviewCycleCoordinator;
    private readonly ReviewerWorkspaceCleanupService _workspaceCleanupService;
    private readonly IRateLimitReminderService _rateLimitReminderService;
    private readonly RateLimitReminderCoordinator _rateLimitReminderCoordinator;
    private readonly RateLimitAgentMonitoringCoordinator _rateLimitAgentMonitoringCoordinator;
    private readonly RateLimitSnapshotService _rateLimitSnapshotService;
    private readonly AutoPauseGate _autoPauseGate = new();
    private readonly SubscriptionStateCoordinator _subscriptionStateCoordinator = new();
    private readonly PendingReviewStartQueue _pendingReviewStartQueue = new();
    private readonly AutoPauseResumeScheduler _autoPauseResumeScheduler = new();
    private readonly ReviewCiSettleGate _ciSettleGate = new(new CiSettleWaiter(new GhCiSettleSource(new GhApiClient())));
    private readonly ReviewStartCoordinator _reviewStartCoordinator;
    private readonly TrayCommandCoordinator _trayCommandCoordinator;
    private readonly WindowLifecycleCoordinator _windowLifecycleCoordinator;
    private readonly SessionEndSubscription _sessionEndSubscription;
    private readonly RateLimitRefreshCoordinator _rateLimitRefreshCoordinator;
    private readonly SettingsCoordinator _settingsCoordinator;
    private readonly SettingsInputCoordinator _settingsInputCoordinator;
    private readonly LauncherPresetCoordinator _launcherPresetCoordinator;
    private readonly AutoStartCoordinator _autoStartCoordinator;
    private readonly GatewayLoginCoordinator _gatewayLoginCoordinator = new();
    private readonly GatewayLoginWorkflowCoordinator _gatewayLoginWorkflowCoordinator;
    private readonly ReviewEventProcessingCoordinator _reviewEventProcessingCoordinator;
    private readonly ObservableCollection<Models.RateLimitInfo> _rateLimits = new();
    private readonly ObservableCollection<Models.RateLimitAgentOption> _rateLimitAgentOptions = new();
    private ScrollViewer? _logListScrollViewer;

    private LogTailViewModel LogTail => (LogTailViewModel)MainWindowRoot.Resources["LogTail"];

    // トレイポップアップのコンテンツ。XAML ではなくコードで生成し TaskbarIcon へ後から代入する（#229）
    private readonly ReviewNotificationPopup _reviewNotificationContent;
    private readonly ReviewNotificationCoordinator _reviewNotificationCoordinator;

    private readonly AgentExecutionWindowCoordinator _agentExecutionWindowCoordinator;

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint hWnd, int nCmdShow);

    private const int _swHide = 0;
    private const int _swShow = 5;

    internal MainWindow(
        McpSubscriptionService service,
        LoggingService loggingService,
        SettingsService settingsService,
        AutoUpdateService autoUpdateService,
        INotificationService notificationService,
        IReviewLauncherService launcherService,
        IUrlOpener urlOpener,
        IFileOpener fileOpener,
        IClipboardService clipboardService,
        IWindowIconService windowIconService,
        IAutoStartService autoStartService,
        ReviewRegistrationService reviewRegistrationService,
        IRateLimitReminderService rateLimitReminderService,
        RateLimitFileService rateLimitFileService,
        ReviewEventCleanupCoordinator reviewEventCleanupCoordinator,
        ReviewCycleCoordinator reviewCycleCoordinator,
        ReviewerWorkspaceCleanupService workspaceCleanupService,
        ExitDiagnostics exitDiagnostics,
        bool showWindow = true)
    {
        InitializeComponent();

        // Auto-Pause（#147）の状態はセッション終了時（ライブログウィンドウ側の評価）にも
        // 変わるため、イベント経由でメイン UI の表示へ反映する
        _autoPauseGate.StateChanged += OnAutoPauseStateChanged;

        // Set window size (WinUI3 requires this in code)
        _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        Microsoft.UI.WindowId windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(_hwnd);
        var appWindow = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(windowId);
        appWindow.Resize(new SizeInt32(520, 580));
        appWindow.Closing += OnAppWindowClosing;

        // ウィンドウアイコンを設定
        _windowIconService = windowIconService;
        _ = _windowIconService.TrySetIcon(_hwnd);

        _service = service;
        _loggingService = loggingService;
        _settingsService = settingsService;
        _rateLimitAgentMonitoringCoordinator = new(_settingsService);
        _urlOpener = urlOpener;
        _fileOpener = fileOpener;
        _clipboardService = clipboardService;
        _copyFeedbackCoordinator = new CopyFeedbackCoordinator();
        _copyFeedbackCoordinator.Expired += OnCopyFeedbackExpired;
        _copyFeedbackCoordinator.ExpirationFailed += OnCopyFeedbackExpirationFailed;
        _notificationService = notificationService;
        _launcherService = launcherService;
        _autoStartService = autoStartService;
        _reviewRegistrationCoordinator = new(reviewRegistrationService);
        _reviewEventCleanupCoordinator = reviewEventCleanupCoordinator;
        _reviewCycleCoordinator = reviewCycleCoordinator;
        _workspaceCleanupService = workspaceCleanupService;
        _rateLimitReminderService = rateLimitReminderService;
        _rateLimitReminderCoordinator = new(_rateLimitReminderService);
        _rateLimitSnapshotService = new RateLimitSnapshotService(rateLimitFileService);
        _rateLimitRefreshCoordinator = new RateLimitRefreshCoordinator(
            rateLimitFileService,
            _rateLimitSnapshotService,
            new RateLimitSnapshotResolver(_rateLimitSnapshotService),
            _settingsService,
            _autoPauseGate,
            _rateLimitReminderService);
        _settingsCoordinator = new SettingsCoordinator(_settingsService);
        _settingsInputCoordinator = new SettingsInputCoordinator(_settingsService, _settingsCoordinator);
        _launcherPresetCoordinator = new LauncherPresetCoordinator();
        _autoStartCoordinator = new AutoStartCoordinator(_autoStartService);
        _gatewayLoginWorkflowCoordinator = new GatewayLoginWorkflowCoordinator(
            _gatewayLoginCoordinator,
            () => new McpLoginService(_settingsService, _loggingService),
            _loggingService);
        _reviewStartCoordinator = new ReviewStartCoordinator(
            _launcherService,
            _settingsService,
            _rateLimitSnapshotService,
            _autoPauseGate,
            _pendingReviewStartQueue,
            _autoPauseResumeScheduler,
            _loggingService,
            _reviewCycleCoordinator,
            _ciSettleGate,
            isUpdatePending: () => _appUpdate!.IsApplyPending);
        _appUpdate = new AppUpdate(AppUpdate.CreateAccessor(), autoUpdateService, settingsService, loggingService, _urlOpener, new AppUpdateHost(
            () => _reviewStartCoordinator.IsReviewActive,
            _pendingReviewStartQueue,
            new UpdateCarryOverStore(settingsService.SettingsDirectory),
            () => _service.State,
            _service.SuspendForRestartAsync,
            _service.ResumeAfterRestartFailure,
            _service.Start,
            () => appWindow.IsVisible,
            message => _trayIconService!.ShowNotification("更新を適用できませんでした", message),
            () => OnPendingReviewReevaluationRequested(this, EventArgs.Empty),
            () => DispatcherQueue.TryEnqueue(() => _ = _appUpdate!.CheckInBackgroundAsync()),
            notice => _trayIconService!.ShowNotification(
                notice.Title,
                notice.Message,
                onClick: () => _ = _trayCommandCoordinator!.ExecuteAsync(TrayMenuCommand.CheckForUpdates)),
            version => _trayAppearance!.ApplyAvailableVersion(version),
            () => _reviewEventProcessingCoordinator!.ProcessingSnapshot(),
            () => _trayIconService!.ShowNotification(UpdateApplyingText.NotificationTitle, UpdateApplyingText.NotificationMessage),
            stage =>
            {
                AppVersionText.Text = UpdateApplyingText.FormatHeader(_appUpdate!.CurrentVersionText, stage);
                _trayAppearance!.ApplyUpdateInProgress(stage);
            },
            notice => _trayIconService!.ShowNotification(notice.Title, notice.Message)));
        AppVersionText.Text = _appUpdate.CurrentVersionText;
        _agentExecutionWindowCoordinator = new AgentExecutionWindowCoordinator(
            launch => new AgentExecutionWindowAdapter(
                new AgentExecutionWindow(
                    launch.Session,
                    launch.ViewModel,
                    launch.RateLimitGaugeViewModel,
                    launch.RateLimitSessionMonitor,
                    _autoPauseGate,
                    _launcherService.Cancel)));
        _reviewEventProcessingCoordinator = new ReviewEventProcessingCoordinator(
            _reviewEventCollectionCoordinator,
            _reviewEventCleanupCoordinator,
            _pendingReviewStartQueue,
            _loggingService,
            _reviewStartCoordinator.TryStartAutomaticallyAsync,
            _reviewCycleCoordinator,
            _reviewStartCoordinator.IsWaitingForCiSettle,
            _reviewStartCoordinator.GetReviewerStartGeneration);
        _launcherService.RunCompleted += OnPendingReviewReevaluationRequested;
        _reviewStartCoordinator.StartAbandoned += OnPendingReviewReevaluationRequested;

        // Auto-Pause で保留した分は、解除の確認とリセット時刻の通過を契機に再評価する（#340）
        _autoPauseGate.Released += OnPendingReviewReevaluationRequested;
        _autoPauseResumeScheduler.RetryDue += OnPendingReviewReevaluationRequested;

        // CI の確定待ちで保留した分は、確認の間隔ごとに再評価する（暫定、#456）
        _ciSettleGate.RetryDue += OnPendingReviewReevaluationRequested;
        _service.StatusTextChanged += OnStatusTextChanged;
        _service.StateChanged += OnStateChanged;
        _loggingService.LogAppended += OnLogAppended;
        _reviewEventCleanupCoordinator.EventsRemoved += OnReviewEventsRemoved;
        _reviewCycleCoordinator.StateChanged += OnReviewCycleStateChanged;
        _notificationService.NotificationRequested += OnNotificationRequested;
        _rateLimitReminderService.ReminderFired += OnRateLimitReminderFired;
        _reviewNotificationContent = new ReviewNotificationPopup();
        _reviewNotificationContent.OpenPrRequested += OnTrayPopupOpenPrRequested;
        _reviewNotificationContent.LaunchReviewRequested += OnTrayPopupLaunchReviewRequested;
        _reviewNotificationContent.OpenAppRequested += OnTrayPopupOpenAppRequested;
        _reviewNotificationContent.DismissRequested += OnTrayPopupDismissRequested;
        LogList.ItemsSource = _logEntryCoordinator.Entries;
        LogList.Loaded += OnLogListLoaded;
        LogList.LayoutUpdated += OnLogLayoutUpdated;
        LogList.SizeChanged += OnLogSizeChanged;
        LogList.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(OnLogPointerWheelChanged), true);
        LogList.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnLogPointerPressed), true);
        LogList.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(OnLogPointerReleased), true);
        LogList.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler(OnLogPointerReleased), true);
        LogList.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(OnLogKeyDown), true);
        ReviewEventList.ItemsSource = _reviewEventCollectionCoordinator.Events;
        RateLimitList.ItemsSource = _rateLimits;
        RateLimitAgentList.ItemsSource = _rateLimitAgentOptions;
        _reviewEventCleanupCoordinator.Start();

        // Load settings
        AppSettings settings = _settingsService.Settings;
        CommandPathBox.Text = settings.SubscriberCommandPath;
        ArgumentsBox.Text = settings.SubscriberArguments;
        GatewayUrlBox.Text = settings.GatewayUrl;
        ResourceUrisBox.Text = settings.ResourceUris.Count > 0
            ? string.Join("\n", settings.ResourceUris)
            : settings.ResourceUri;
        TimeoutBox.Value = settings.NotificationTimeoutMs;
        ReviewerPathBox.Text = settings.ReviewerLauncherCommandPath;
        ReviewerArgumentsBox.Text = settings.ReviewerLauncherArguments;
        ReviewerResumeArgumentsBox.Text = settings.ReviewerLauncherResumeArguments;
        ReviewedPathBox.Text = settings.ReviewedLauncherCommandPath;
        ReviewedArgumentsBox.Text = settings.ReviewedLauncherArguments;
        ReviewedResumeArgumentsBox.Text = settings.ReviewedLauncherResumeArguments;
        RepositoryCheckoutMappingsBox.Text = Helpers.RepositoryCheckoutMappingParser.Format(settings.RepositoryCheckoutMappings);
        LauncherTimeoutBox.Value = settings.LauncherTimeoutMs;
        LiveLogAutoCloseToggle.IsOn = settings.LiveLogAutoCloseEnabled;
        LiveLogAlwaysOnTopToggle.IsOn = settings.LiveLogAlwaysOnTopEnabled;
        AutoReviewStartToggle.IsOn = settings.AutoReviewStartEnabled;
        SessionResumeToggle.IsOn = settings.SessionResumeEnabled;
        ReviewedActionVisibleToggle.IsOn = settings.ReviewedActionVisible;
        ReviewEventActions.IsReviewedActionVisible = settings.ReviewedActionVisible;

        ReviewerPresetComboBox.ItemsSource = Models.LauncherAgentCatalog.AllWithCustomOption;
        ReviewedPresetComboBox.ItemsSource = Models.LauncherAgentCatalog.AllWithCustomOption;
        UpdateLauncherPresetComboBoxSelection(ReviewerPresetComboBox, settings.ReviewerLauncherPresetId);
        UpdateLauncherPresetComboBoxSelection(ReviewedPresetComboBox, settings.ReviewedLauncherPresetId);
        UpdateSessionResumeSupportText(settings.ReviewerLauncherPresetId, settings.ReviewedLauncherPresetId);

        ReasonComboBox.ItemsSource = ReviewRegistrationCoordinator.Reasons;
        ReasonComboBox.SelectedIndex = 0;

        foreach (Models.RateLimitAgentDefinition definition in Models.RateLimitAgentCatalog.All)
        {
            var option = new Models.RateLimitAgentOption(definition.Id, definition.DisplayName, definition.IsAvailable)
            {
                IsMonitored = definition.IsAvailable && settings.RateLimitMonitoredAgentIds.Contains(definition.Id),
            };
            option.PropertyChanged += OnRateLimitAgentOptionChanged;
            _rateLimitAgentOptions.Add(option);
        }

        _rateLimitAgentMonitoringCoordinator.CompleteInitialization();
        _settingsInputCoordinator.CompleteInitialization();

        UpdateAutoPauseNotApplicableInfoBar();

        // Check auto-start registration status
        _ = RefreshAutoStartStatusAsync();

        // 終了の通知はウィンドウの処理の中で受け取るため、処理を抜けてから終了する（#607）
        _sessionEndSubscription = new(() => DispatcherQueue.TryEnqueue(() => _windowLifecycleCoordinator!.RequestExit()), _loggingService.WriteAsync);
        _sessionEndSubscription.Watch(_hwnd);
        _trayIconService = new TrayIconService(TrayIcon, _loggingService.WriteAsync, _sessionEndSubscription.Watch);
        _trayAppearance = new TrayAppearanceCoordinator(_trayIconService.UpdateIcon, _trayIconService.UpdateTooltip);
        _reviewNotificationCoordinator = new ReviewNotificationCoordinator(
            ShowReviewPopup,
            ShowReviewBalloon,
            _loggingService.WriteAsync);
        _notificationService.ReviewEventReceived += OnReviewEventReceived;
        TrayIcon.Visibility = Visibility.Visible;

        // TaskbarIcon は自身の Loaded ハンドラでトレイアイコンを生成し、そこで初めて
        // TrayIcon.WindowHandle が確定する。このハンドラは TaskbarIcon のコンストラクタで
        // 登録済みのため後から登録するこちらが後に走る（#229）
        TrayIcon.Loaded += OnTrayIconLoaded;

        _windowLifecycleCoordinator = new(
            exitDiagnostics,
            UnsubscribeEventHandlers,
            [
                ("コピー完了の表示", () => _copyFeedbackCoordinator.Dispose()),
                ("Auto-Pause の再開の予約", () => _autoPauseResumeScheduler.Dispose()),
                ("CI の確定待ち", () => _ciSettleGate.Dispose()),
                ("アプリの更新", () => _appUpdate.Dispose()),

                // 監視を先にやめると、破棄の途中の WM_CLOSE でウィンドウが閉じ、プロセスが残る（#621）
                ("トレイアイコン", () => _trayIconService.Dispose()),
                ("終了の通知の監視", () => _sessionEndSubscription.Dispose()),
            ],
            Close,
            _windowIconService.ReleaseIcons);
        _trayCommandCoordinator = new TrayCommandCoordinator(
            ShowWindowFromTray,
            _service.Start,
            _service.StopAsync,
            () => CheckForUpdatesAsync(showNoUpdateDialog: true),
            _windowLifecycleCoordinator.RequestExit);

        // Update control states
        UpdateControls(service.State);

        // Hide window if requested
        if (!showWindow)
        {
            ShowWindow(_hwnd, _swHide);
        }
        else
        {
            // 内容の読み込み前は XamlRoot が無く、確認が先に終わるとダイアログを出せない（#569）
            ((FrameworkElement)Content).Loaded += OnContentLoaded;
        }
    }

    private void OnContentLoaded(object sender, RoutedEventArgs e)
    {
        ((FrameworkElement)sender).Loaded -= OnContentLoaded;
        _ = CheckForUpdatesAsync(showNoUpdateDialog: false);
    }

    private void OnPaneViewportSizeChanged(object sender, SizeChangedEventArgs e)
    {
        PaneGrid.Height = e.NewSize.Height;
        SettingsScrollViewer.MaxHeight = MainWindowLayout.GetSettingsMaxHeight(e.NewSize.Height);
    }

    private void OnGoToSettingsClick(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        SettingsExpander.IsExpanded = true;
        _ = DispatcherQueue.TryEnqueue(() => AutoStartToggle.Focus(FocusState.Programmatic));
    }

    public void ShowWindowFromTray()
    {
        ShowWindow(_hwnd, _swShow);
        Activate();
        _ = DispatcherQueue.TryEnqueue(ScrollLogTail);
        _ = _reviewEventCleanupCoordinator.RefreshAsync();
    }

    public void HideWindowToTray()
    {
        ShowWindow(_hwnd, _swHide);
    }

    private void OnStartClick(object sender, RoutedEventArgs e)
    {
        _service.Start();
    }

    private async void OnStopClick(object sender, RoutedEventArgs e)
    {
        await _service.StopAsync();
    }

    private void OnRetryClick(object sender, RoutedEventArgs e)
    {
        _service.Start();
    }

    private void OnExit(object sender, RoutedEventArgs e)
    {
        HideWindowToTray();
    }

    private void OnTrayIconLoaded(object sender, RoutedEventArgs e)
    {
        TrayIcon.Loaded -= OnTrayIconLoaded;
        AttachTrayPopup();
        _trayIconService.MarkReady();
        _appUpdate.NotifyIfUpdated(Environment.GetCommandLineArgs());

        // 更新の再起動の前に保留していたレビューは受信し直されないため、通知を出せる状態になってから処理する（#569）
        foreach (Models.ReviewEvent carried in _appUpdate.TakeCarriedReviews())
        {
            HandleReviewEvent(carried);
        }
    }

    /// <summary>
    /// トレイポップアップのコンテンツを <see cref="TrayIcon"/> へ割り当てる（#229）.
    /// </summary>
    /// <remarks>
    /// H.NotifyIcon 2.5.0 の TrayPopup セッターは同期的に専用 Window（HWND + AppWindow）を生成する。
    /// XAML で代入すると MainWindow の InitializeComponent 内で別 Window を作ることになり、
    /// cold start では E_UNEXPECTED を返して XamlParseException でプロセスが落ちる。XAML ロードの
    /// 外へ出すことで失敗を捕捉でき、トレイアイコン生成後に呼ぶことでポップアップ Window へ
    /// owner window も設定される。
    /// 代入するのは Popup で包まないコンテンツそのものであること。Popup を包むと TrayPopupResolved が
    /// それを採用し、XamlRoot 未設定の Popup を開いて E_UNEXPECTED で落ちる（#199）.
    /// </remarks>
    private void AttachTrayPopup()
    {
        _reviewNotificationCoordinator.AttachPopup(() => TrayIcon.TrayPopup = _reviewNotificationContent);
    }

    private void OnTrayOpenCommandExecuteRequested(object sender, ExecuteRequestedEventArgs args)
    {
        ShowWindowFromTray();
    }

    private async void OnTrayRightClickCommandExecuteRequested(object sender, ExecuteRequestedEventArgs args)
    {
        // 表示のたびに現在の購読状態でメニューを組み直す（#202）
        TrayMenuCommand? selected = TrayContextMenu.Show(_hwnd, TrayMenuLayout.Build(_service.State, _appUpdate.Check.AvailableVersion));

        await _trayCommandCoordinator.ExecuteAsync(selected);
    }

    private void OnAutoPauseStateChanged(object? sender, EventArgs e) => UpdateAutoPauseInfoBar();

    private void UnsubscribeEventHandlers()
    {
        _service.StatusTextChanged -= OnStatusTextChanged;
        _service.StateChanged -= OnStateChanged;
        _loggingService.LogAppended -= OnLogAppended;
        _notificationService.ReviewEventReceived -= OnReviewEventReceived;
        _launcherService.RunCompleted -= OnPendingReviewReevaluationRequested;
        _reviewStartCoordinator.StartAbandoned -= OnPendingReviewReevaluationRequested;
        _autoPauseGate.Released -= OnPendingReviewReevaluationRequested;
        _autoPauseResumeScheduler.RetryDue -= OnPendingReviewReevaluationRequested;
        _ciSettleGate.RetryDue -= OnPendingReviewReevaluationRequested;
        _reviewEventCleanupCoordinator.EventsRemoved -= OnReviewEventsRemoved;
        _reviewCycleCoordinator.StateChanged -= OnReviewCycleStateChanged;
        _notificationService.NotificationRequested -= OnNotificationRequested;
        _rateLimitReminderService.ReminderFired -= OnRateLimitReminderFired;
        _reviewNotificationContent.OpenPrRequested -= OnTrayPopupOpenPrRequested;
        _reviewNotificationContent.LaunchReviewRequested -= OnTrayPopupLaunchReviewRequested;
        _reviewNotificationContent.OpenAppRequested -= OnTrayPopupOpenAppRequested;
        _reviewNotificationContent.DismissRequested -= OnTrayPopupDismissRequested;
        _copyFeedbackCoordinator.Expired -= OnCopyFeedbackExpired;
        _copyFeedbackCoordinator.ExpirationFailed -= OnCopyFeedbackExpirationFailed;
        _autoPauseGate.StateChanged -= OnAutoPauseStateChanged;
        TrayIcon.Loaded -= OnTrayIconLoaded;
        ((FrameworkElement)Content).Loaded -= OnContentLoaded;
    }

    private void OnStatusTextChanged(object? sender, string message)
    {
        _ = DispatcherQueue.TryEnqueue(() => StatusText.Text = message);
    }

    private void OnStateChanged(object? sender, SubscriptionState state)
    {
        UpdateControls(state);
        _ = DispatcherQueue.TryEnqueue(() =>
        {
            ApplySubscriptionStatePresentation(_subscriptionStateCoordinator.Update(
                state,
                _service.LastError,
                _service.IsAuthenticationRequired));
        });
    }

    private void ApplySubscriptionStatePresentation(SubscriptionStatePresentation presentation)
    {
        _ = _loggingService.WriteAsync(presentation.StateLogMessage);

        _trayAppearance.ApplySubscription(presentation.IconFileName, presentation.Tooltip);
        _trayIconService.ApplyNotification(
            presentation.State,
            presentation.Notification,
            presentation.NotificationLogMessage);

        if (presentation.StatusText is not null)
        {
            StatusText.Text = presentation.StatusText;
        }

        AuthRequiredInfoBar.IsOpen = presentation.IsAuthenticationRequired;
    }

    private void UpdateControls(SubscriptionState state)
    {
        SubscriptionControlAvailability availability = SubscriptionControlAvailability.For(state);

        _ = DispatcherQueue.TryEnqueue(() =>
        {
            StartButton.IsEnabled = availability.CanStart;
            StopButton.IsEnabled = availability.CanStop;
            RetryButton.IsEnabled = availability.CanRetry;
        });
    }

    private void OnLogAppended(object? sender, string line)
    {
        _ = DispatcherQueue.TryEnqueue(() =>
        {
            _logEntryCoordinator.Add(line);
            LogTail.OnLogAdded();
            _ = DispatcherQueue.TryEnqueue(ScrollLogTail);
        });
    }

    private void OnLogListLoaded(object sender, RoutedEventArgs e)
    {
        _logListScrollViewer = LogScrollInput.FindScrollViewer(LogList);
        if (_logListScrollViewer is not null)
        {
            _logListScrollViewer.ViewChanged -= OnLogViewChanged;
            _logListScrollViewer.ViewChanged += OnLogViewChanged;
        }

        ScrollLogTail();
    }

    private void OnLogLayoutUpdated(object? sender, object e) => _ = DispatcherQueue.TryEnqueue(ScrollLogTail);

    private void OnLogSizeChanged(object sender, SizeChangedEventArgs e) => LogTail.OnLayoutChanged();

    private void ScrollLogTail()
    {
        if (_logListScrollViewer is not null)
        {
            LogDisplayEntry? target = LogTail.GetScrollTarget(
                _logEntryCoordinator.Entries,
                _logListScrollViewer.ViewportHeight);
            if (target is not null)
            {
                LogList.ScrollIntoView(target);
                _ = DispatcherQueue.TryEnqueue(
                    Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                    () => LogTail.ScrollIfFollowing(() => _ = _logListScrollViewer.ChangeView(null, _logListScrollViewer.ScrollableHeight, null, true)));
            }
        }
    }

    private void OnLogViewChanged(object? sender, ScrollViewerViewChangedEventArgs e) => ObserveLogViewport(e.IsIntermediate);

    private void ObserveLogViewport(bool isIntermediate)
    {
        if (_logListScrollViewer is not null)
        {
            LogTail.ObserveViewport(
                _logListScrollViewer.VerticalOffset,
                _logListScrollViewer.ScrollableHeight,
                _logListScrollViewer.ViewportHeight,
                isIntermediate);
        }
    }

    private void OnLogPointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        LogTail.OnWheelInput(e.GetCurrentPoint(LogList).Properties.MouseWheelDelta);
        _ = DispatcherQueue.TryEnqueue(() => ObserveLogViewport(false));
    }

    private void OnLogPointerPressed(object sender, PointerRoutedEventArgs e)
        => LogTail.BeginPointerScroll(LogScrollInput.IsScrollBarSource(e.OriginalSource));

    private void OnLogPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        LogTail.EndPointerScroll();
        _ = DispatcherQueue.TryEnqueue(() => ObserveLogViewport(false));
    }

    private void OnLogKeyDown(object sender, KeyRoutedEventArgs e)
    {
        LogTail.OnKeyInput(e.Key);
        _ = DispatcherQueue.TryEnqueue(() => ObserveLogViewport(false));
    }

    private void OnResumeLogTailClick(object sender, RoutedEventArgs e)
    {
        LogTail.Resume();
        ScrollLogTail();
    }

    private void OnOpenLogFolder(object sender, RoutedEventArgs e)
    {
        _ = _fileOpener.TryOpen(_loggingService.LogDirectory);
    }

    private void OnSettingChanged(object sender, TextChangedEventArgs e) => SaveCurrentSettings();

    private void OnLiveLogAutoCloseToggled(object sender, RoutedEventArgs e)
        => _settingsInputCoordinator.UpdateLiveLogAutoCloseEnabled(LiveLogAutoCloseToggle.IsOn);

    private void OnLiveLogAlwaysOnTopToggled(object sender, RoutedEventArgs e)
        => _settingsInputCoordinator.UpdateLiveLogAlwaysOnTopEnabled(LiveLogAlwaysOnTopToggle.IsOn);

    private void OnAutoReviewStartToggled(object sender, RoutedEventArgs e)
        => _settingsInputCoordinator.UpdateAutoReviewStartEnabled(AutoReviewStartToggle.IsOn);

    // 表示状態は共有リソースの ViewModel 経由で各行へ伝わるため、リストの作り直しは要らない（#256）
    private void OnReviewedActionVisibleToggled(object sender, RoutedEventArgs e)
    {
        ReviewEventActions.IsReviewedActionVisible = ReviewedActionVisibleToggle.IsOn;
        _settingsInputCoordinator.UpdateReviewedActionVisible(ReviewedActionVisibleToggle.IsOn);
    }

    private ViewModels.ReviewEventActionsViewModel ReviewEventActions
        => (ViewModels.ReviewEventActionsViewModel)((FrameworkElement)Content).Resources["ReviewEventActions"];

    private void OnSessionResumeToggled(object sender, RoutedEventArgs e) => SaveCurrentSettings();

    // プリセット選択（#149）: ComboBox で選んだプリセットの command / arguments を
    // テキストボックスへ反映する。反映後の TextChanged から SaveCurrentSettings が呼ばれ、
    // 実際に永続化されるプリセット ID は（選択操作ではなく）その時点のテキスト内容から
    // LauncherAgentCatalog.ResolvePresetId で再判定する。自由編集でプリセットと乖離した場合に
    // 「カスタム」表示へ自然に戻すため.
    private void OnReviewerPresetSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_settingsInputCoordinator.IsInitializing || _launcherPresetCoordinator.IsSynchronizing)
        {
            return;
        }

        ApplyLauncherPreset(
            LauncherRole.Reviewer,
            ReviewerPresetComboBox,
            ReviewerPathBox,
            ReviewerArgumentsBox,
            ReviewerResumeArgumentsBox);
    }

    private void OnReviewedPresetSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_settingsInputCoordinator.IsInitializing || _launcherPresetCoordinator.IsSynchronizing)
        {
            return;
        }

        ApplyLauncherPreset(
            LauncherRole.Reviewed,
            ReviewedPresetComboBox,
            ReviewedPathBox,
            ReviewedArgumentsBox,
            ReviewedResumeArgumentsBox);
    }

    private void ApplyLauncherPreset(
        LauncherRole role,
        ComboBox comboBox,
        TextBox pathBox,
        TextBox argumentsBox,
        TextBox resumeArgumentsBox)
    {
        bool applied = _launcherPresetCoordinator.TryApply(
            comboBox.SelectedItem as Models.LauncherAgentDefinition,
            role,
            values =>
            {
                pathBox.Text = values.Command;
                argumentsBox.Text = values.Arguments;
                resumeArgumentsBox.Text = values.ResumeArguments;
            });
        if (!applied)
        {
            return;
        }

        SaveCurrentSettings();
    }

    // combo box の選択を command / arguments の実値から再判定した presetId へ同期する。
    // SelectionChanged のフィルイン処理を再帰させないよう coordinator の状態で防護する.
    private void UpdateLauncherPresetComboBoxSelection(ComboBox comboBox, string presetId)
    {
        _launcherPresetCoordinator.TrySynchronizeSelection(
            presetId,
            () => comboBox.SelectedItem as Models.LauncherAgentDefinition,
            match => comboBox.SelectedItem = match);
    }

    private async void OnAutoDetectGatewayUrlClick(object sender, RoutedEventArgs e)
    {
        SettingsInputPresentation presentation = await _settingsCoordinator.AutoDetectGatewayUrlAsync(
            SelectGatewayUrlAsync,
            CancellationToken.None);
        await ApplySettingsInputPresentationAsync(presentation);
    }

    private async Task<GatewayUrlSelectionResult> SelectGatewayUrlAsync(GatewayUrlSelectionRequest request)
    {
        var portCombo = new ComboBox
        {
            ItemsSource = request.BaseUrls,
            SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        var routeBox = new TextBox
        {
            Text = request.DefaultRoute,
            PlaceholderText = request.DefaultRoute,
        };
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(new TextBlock { Text = "ポート（コンテナ）:" });
        panel.Children.Add(portCombo);
        panel.Children.Add(new TextBlock { Text = "MCP route パス:" });
        panel.Children.Add(routeBox);

        var selectDialog = new ContentDialog
        {
            Title = "Gateway URL を設定",
            Content = panel,
            PrimaryButtonText = "設定",
            CloseButtonText = "キャンセル",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = Content.XamlRoot,
        };
        ContentDialogResult result = await selectDialog.ShowAsync(ContentDialogPlacement.Popup);
        return new GatewayUrlSelectionResult(
            result == ContentDialogResult.Primary,
            portCombo.SelectedItem as string,
            routeBox.Text);
    }

    private async Task ShowAlertDialogAsync(string title, string message)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = message,
            CloseButtonText = "OK",
            XamlRoot = Content.XamlRoot,
        };
        await dialog.ShowAsync(ContentDialogPlacement.Popup);
    }

    private async void OnSelectResourceUriClick(object sender, RoutedEventArgs e)
    {
        SettingsInputPresentation presentation = await _settingsCoordinator.AddKnownResourceUrisAsync(
            ResourceUrisBox.Text,
            SelectResourceUrisAsync);
        await ApplySettingsInputPresentationAsync(presentation);
    }

    private async void OnFetchResourceUriFromMcpClick(object sender, RoutedEventArgs e)
    {
        SettingsInputPresentation presentation = await _settingsCoordinator.FetchAndAddResourceUrisAsync(
            ResourceUrisBox.Text,
            GatewayUrlBox.Text,
            SelectResourceUrisAsync,
            CancellationToken.None);
        await ApplySettingsInputPresentationAsync(presentation);
    }

    private async Task<ResourceUriSelectionResult> SelectResourceUrisAsync(ResourceUriSelectionRequest request)
    {
        var listView = new ListView
        {
            ItemsSource = request.ResourceUris,
            SelectionMode = ListViewSelectionMode.Multiple,
            MaxHeight = 160,
        };
        var selectDialog = new ContentDialog
        {
            Title = request.Title,
            Content = listView,
            PrimaryButtonText = "追加",
            CloseButtonText = "キャンセル",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = Content.XamlRoot,
        };
        ContentDialogResult result = await selectDialog.ShowAsync(ContentDialogPlacement.Popup);
        return new ResourceUriSelectionResult(
            result == ContentDialogResult.Primary,
            listView.SelectedItems.OfType<string>().ToList());
    }

    private async Task ApplySettingsInputPresentationAsync(SettingsInputPresentation presentation)
    {
        if (presentation.HasError)
        {
            await ShowAlertDialogAsync(presentation.ErrorTitle!, presentation.ErrorMessage!);
            return;
        }

        if (presentation.GatewayUrl is not null)
        {
            GatewayUrlBox.Text = presentation.GatewayUrl;
        }

        if (presentation.ResourceUrisText is not null)
        {
            ResourceUrisBox.Text = presentation.ResourceUrisText;
        }
    }

    private async void OnRefreshRateLimitClick(object sender, RoutedEventArgs e)
    {
        RateLimitRefreshResult result = await _rateLimitRefreshCoordinator.RefreshAsync(
            new RateLimitRefreshRequest(_rateLimitAgentOptions, ResourceUrisBox.Text, GatewayUrlBox.Text),
            CancellationToken.None).ConfigureAwait(true);

        foreach (RateLimitRefreshAlert alert in result.Alerts)
        {
            await ShowAlertDialogAsync(alert.Title, alert.Message);
        }

        if (result.Status == RateLimitRefreshStatus.NoTargets)
        {
            return;
        }

        _rateLimits.Clear();
        foreach (Models.RateLimitInfo info in result.Limits)
        {
            _rateLimits.Add(info);
        }

        if (result.LegacySchemaMessage is string legacySchemaMessage)
        {
            LegacySchemaInfoBar.Message = legacySchemaMessage;
        }

        LegacySchemaInfoBar.IsOpen = result.LegacySchemaMessage is not null;
        UpdateAutoPauseInfoBar();
    }

    private void OnRateLimitAgentOptionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        => _rateLimitAgentMonitoringCoordinator.Handle(_rateLimitAgentOptions, e);

    private void OnRateLimitReminderFired(object? sender, string reminderKey)
    {
        _ = DispatcherQueue.TryEnqueue(() =>
        {
            foreach (Models.RateLimitInfo info in _rateLimits)
            {
                if (info.ReminderKey == reminderKey)
                {
                    info.IsReminderScheduled = false;
                    break;
                }
            }
        });
    }

    private void OnToggleRateLimitReminderClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.CommandParameter is not Models.RateLimitInfo info)
        {
            return;
        }

        _rateLimitReminderCoordinator.Toggle(info);
    }

    private void OnTimeoutChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
        => SaveCurrentSettings();

    private void SaveCurrentSettings()
    {
        SettingsSaveResult? result = _settingsInputCoordinator.SaveIfReady(
            new SettingsInput(
                CommandPathBox.Text,
                ArgumentsBox.Text,
                GatewayUrlBox.Text,
                ResourceUrisBox.Text,
                TimeoutBox.Value,
                ReviewerPathBox.Text,
                ReviewerArgumentsBox.Text,
                ReviewerResumeArgumentsBox.Text,
                ReviewedPathBox.Text,
                ReviewedArgumentsBox.Text,
                ReviewedResumeArgumentsBox.Text,
                LauncherTimeoutBox.Value,
                SessionResumeToggle.IsOn,
                RepositoryCheckoutMappingsBox.Text),
            _launcherPresetCoordinator.IsApplying);
        if (result?.IsSaved != true)
        {
            return;
        }

        UpdateLauncherPresetComboBoxSelection(ReviewerPresetComboBox, result.ReviewerPresetId!);
        UpdateLauncherPresetComboBoxSelection(ReviewedPresetComboBox, result.ReviewedPresetId!);
        UpdateSessionResumeSupportText(result.ReviewerPresetId!, result.ReviewedPresetId!);
        UpdateAutoPauseNotApplicableInfoBar();
    }

    private void UpdateSessionResumeSupportText(string reviewerPresetId, string reviewedPresetId)
    {
        ReviewerSessionResumeSupportText.Text = SessionResumeMessageFormatter.BuildCapabilityLabel(
            LauncherSessionResumePolicy.Evaluate(
                ReviewerPathBox.Text,
                ReviewerArgumentsBox.Text,
                ReviewerResumeArgumentsBox.Text,
                reviewerPresetId,
                LauncherRole.Reviewer));
        ReviewedSessionResumeSupportText.Text = SessionResumeMessageFormatter.BuildCapabilityLabel(
            LauncherSessionResumePolicy.Evaluate(
                ReviewedPathBox.Text,
                ReviewedArgumentsBox.Text,
                ReviewedResumeArgumentsBox.Text,
                reviewedPresetId,
                LauncherRole.Reviewed));
    }

    private void OnAppWindowClosing(object? sender, Microsoft.UI.Windowing.AppWindowClosingEventArgs e)
    {
        if (_windowLifecycleCoordinator.IsExitRequested)
        {
            return;
        }

        e.Cancel = true;
        HideWindowToTray();
    }

    private Task CheckForUpdatesAsync(bool showNoUpdateDialog)
        => _appUpdate.Check.CheckAsync(showNoUpdateDialog, ShowUpdateDialogAsync);

    private async Task<UpdateDialogAction> ShowUpdateDialogAsync(UpdateDialogPresentation presentation)
    {
        var dialog = new ContentDialog
        {
            Title = presentation.Title,
            Content = presentation.Message,
            PrimaryButtonText = presentation.PrimaryButtonText,
            SecondaryButtonText = presentation.SecondaryButtonText,
            CloseButtonText = presentation.CloseButtonText,
            DefaultButton = presentation.IsUpdateAvailable ? ContentDialogButton.Primary : ContentDialogButton.Close,
            XamlRoot = Content.XamlRoot,
        };
        return await dialog.ShowAsync(ContentDialogPlacement.Popup) switch
        {
            ContentDialogResult.Primary => UpdateDialogAction.Accept,
            ContentDialogResult.Secondary => UpdateDialogAction.Skip,
            _ => UpdateDialogAction.Close,
        };
    }

    private void OnOpenStatuslineDocsClick(object sender, RoutedEventArgs e)
    {
        _ = _urlOpener.TryOpen("https://github.com/scottlz0310/squirrel-notifier/blob/main/docs/statusline-integration.md");
    }

    private void OnReviewEventReceived(object? sender, Models.ReviewEvent e)
    {
        bool enqueued = DispatcherQueue.TryEnqueue(() => HandleReviewEvent(e));

        if (!enqueued)
        {
            throw new InvalidOperationException("レビューイベントを UI スレッドへ配送できませんでした。");
        }
    }

    // UI スレッド上で処理結果を表示へ反映する。保持・終了確認・自動起動の順序は
    // ReviewEventProcessingCoordinator が管理する
    private async void HandleReviewEvent(Models.ReviewEvent reviewEvent)
    {
        try
        {
            ReviewEventProcessingResult processingResult =
                await _reviewEventProcessingCoordinator.ProcessAsync(reviewEvent);
            if (!processingResult.ShouldNotify)
            {
                return;
            }

            ReviewStartResult result = processingResult.StartResult!;
            _agentExecutionWindowCoordinator.Show(result);
            _reviewNotificationCoordinator.Show(reviewEvent, result.IsStarted, result.HoldReason ?? result.StartNote);
        }
        catch (Exception ex)
        {
            // async void のため例外はここで確実に捕捉する。イベントは一覧に残っているため、
            // 原因を記録したうえでバルーン通知へフォールバックする
            await _loggingService.WriteAsync($"[UI] Failed to handle review event: {ex.Message}");
            _reviewNotificationCoordinator.ShowFallback(reviewEvent, isAutoStarted: false);
        }
    }

    // 実行終了・起動せずに終わった起動処理・Auto-Pause の解除・リセット時刻の通過のいずれでも
    // 保留を再評価する（#339/#340）
    private void OnPendingReviewReevaluationRequested(object? sender, EventArgs e)
    {
        if (!DispatcherQueue.TryEnqueue(StartPendingReview))
        {
            _ = _loggingService.WriteAsync("保留中のレビューの再評価を UI へ配送できませんでした。");
        }
    }

    // 実行中のため保留したレビューを再評価する（#339）。判断は ReviewEventProcessingCoordinator が持つ
    private async void StartPendingReview()
    {
        try
        {
            await _appUpdate.TryApplyAsync();
            PendingReviewStartResult? pending = await _reviewEventProcessingCoordinator.ProcessPendingAsync();
            if (pending is not null)
            {
                _agentExecutionWindowCoordinator.Show(pending.StartResult);
                _reviewNotificationCoordinator.Show(pending.ReviewEvent, isAutoStarted: true, pending.StartResult.StartNote);
            }
        }
        catch (Exception ex)
        {
            // async void のため例外はここで確実に捕捉する。保留中のイベントは一覧に残っている
            await _loggingService.WriteAsync($"[UI] Failed to start pending review: {ex.Message}");
        }
    }

    private void ShowReviewPopup(Models.ReviewEvent reviewEvent, bool isAutoStarted, string? statusNote)
    {
        _reviewNotificationContent.SetReviewEvent(reviewEvent, isAutoStarted, statusNote);
        _trayIconService.ShowReviewPopup();
    }

    private void ShowReviewBalloon(Models.ReviewEvent reviewEvent, bool isAutoStarted, string? statusNote)
    {
        string message = ReviewNotificationFormatter.BuildSummary(reviewEvent, isAutoStarted, statusNote);
        _trayIconService.ShowNotification(
            "レビュー通知",
            message,
            H.NotifyIcon.Core.NotificationIcon.Info);
    }

    private void OnNotificationRequested(object? sender, Models.NotificationMessage message)
    {
        _ = DispatcherQueue.TryEnqueue(() =>
            _trayIconService.ShowNotification(message.Title, message.Message));
    }

    private void OnDismissEventClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button button && button.CommandParameter is Models.ReviewEvent reviewEvent)
        {
            if (_reviewEventCollectionCoordinator.Remove(reviewEvent))
            {
                _reviewEventCleanupCoordinator.Untrack(reviewEvent.EventId);
            }
        }
    }

    private void OnReviewEventsRemoved(object? sender, ReviewEventsRemovedEventArgs e)
    {
        if (!DispatcherQueue.TryEnqueue(() =>
            {
                foreach (string eventId in e.EventIds)
                {
                    _reviewEventCollectionCoordinator.RemoveByEventId(eventId);
                }
            }))
        {
            _ = _loggingService.WriteAsync("レビューイベントの自動削除結果を UI へ反映できませんでした。");
        }
    }

    private void OnReviewCycleStateChanged(object? sender, ReviewCycleStateChangedEventArgs e)
    {
        if (!DispatcherQueue.TryEnqueue(() => e.ReviewEvent.ApplyCycleState(e.State)))
        {
            _ = _loggingService.WriteAsync($"レビューサイクルの表示状態を UI へ反映できませんでした: {e.ReviewEvent.PrCaption}");
        }
    }

    private void OnOpenPrClick(object sender, RoutedEventArgs e)
    {
        if (sender is Microsoft.UI.Xaml.Controls.Primitives.ButtonBase button && button.CommandParameter is string url)
        {
            if (Helpers.UrlValidator.IsSafeGitHubUrl(url))
            {
                _ = _urlOpener.TryOpen(url);
            }
        }
    }

    private void OnTrayPopupOpenPrRequested(object? sender, Models.ReviewEvent reviewEvent)
    {
        _trayIconService.CloseReviewPopup();
        if (Helpers.UrlValidator.IsSafeGitHubUrl(
            reviewEvent.PrUrl,
            reviewEvent.Repository,
            reviewEvent.PrNumber))
        {
            _ = _urlOpener.TryOpen(reviewEvent.PrUrl);
        }
    }

    private async void OnTrayPopupLaunchReviewRequested(object? sender, Models.ReviewEvent reviewEvent)
    {
        _trayIconService.CloseReviewPopup();
        ShowWindowFromTray();
        await ExecuteReviewAsync(reviewEvent, Models.LauncherRole.Reviewer);
    }

    private void OnTrayPopupOpenAppRequested(object? sender, EventArgs e)
    {
        _trayIconService.CloseReviewPopup();
        ShowWindowFromTray();
    }

    private void OnTrayPopupDismissRequested(object? sender, EventArgs e)
    {
        _trayIconService.CloseReviewPopup();
    }

    private async void OnLaunchReviewerClick(SplitButton sender, SplitButtonClickEventArgs args)
    {
        if (sender.CommandParameter is Models.ReviewEvent reviewEvent)
        {
            await ExecuteReviewAsync(reviewEvent, Models.LauncherRole.Reviewer).ConfigureAwait(false);
        }
    }

    private async void OnLaunchReviewedClick(SplitButton sender, SplitButtonClickEventArgs args)
    {
        if (sender.CommandParameter is Models.ReviewEvent reviewEvent)
        {
            await ExecuteReviewAsync(reviewEvent, Models.LauncherRole.Reviewed).ConfigureAwait(false);
        }
    }

    private void OnCopyReviewerCommandClick(object sender, RoutedEventArgs e)
    {
        if (sender is MenuFlyoutItem item && item.CommandParameter is Models.ReviewEvent reviewEvent)
        {
            CopyLaunchCommand(reviewEvent, Models.LauncherRole.Reviewer);
        }
    }

    private void OnCopyReviewedCommandClick(object sender, RoutedEventArgs e)
    {
        if (sender is MenuFlyoutItem item && item.CommandParameter is Models.ReviewEvent reviewEvent)
        {
            CopyLaunchCommand(reviewEvent, Models.LauncherRole.Reviewed);
        }
    }

    private async void CopyLaunchCommand(Models.ReviewEvent reviewEvent, Models.LauncherRole role)
    {
        try
        {
            string commandLine = await _launcherService.BuildCommandLineAsync(reviewEvent, role).ConfigureAwait(true);

            _clipboardService.SetText(commandLine);

            ShowCopyFeedback(_copyFeedbackCoordinator.ShowLaunchCommandCopied());
        }
        catch (Exception ex)
        {
            ShowCopyFeedback(_copyFeedbackCoordinator.ShowFailure(ex));
        }
    }

    private void ShowCopyFeedback(CopyFeedbackPresentation presentation)
    {
        CopyFeedbackInfoBar.Severity = presentation.Severity == CopyFeedbackSeverity.Error
            ? InfoBarSeverity.Error
            : InfoBarSeverity.Success;
        CopyFeedbackInfoBar.Message = presentation.Message;
        CopyFeedbackInfoBar.IsOpen = true;
    }

    private void OnCopyFeedbackExpired(object? sender, EventArgs e)
    {
        if (!DispatcherQueue.TryEnqueue(() => CopyFeedbackInfoBar.IsOpen = false))
        {
            _ = _loggingService.WriteAsync("コピー通知の自動クローズを UI へ配送できませんでした。");
        }
    }

    private void OnCopyFeedbackExpirationFailed(object? sender, CopyFeedbackExpirationFailure failure)
    {
        _ = _loggingService.WriteAsync(failure.Message);
    }

    /// <summary>
    /// 手動操作によるレビューを起動し、ライブログウィンドウを開く。
    /// 起動可否の判断は <see cref="ReviewStartCoordinator"/> が持ち、ここは結果の提示だけを行う（#264）.
    /// </summary>
    /// <param name="reviewEvent">起動対象のレビューイベント.</param>
    /// <param name="role">使用する launcher スロット.</param>
    /// <returns>実際に起動した場合は <see langword="true"/>.</returns>
    private async Task<bool> ExecuteReviewAsync(Models.ReviewEvent reviewEvent, Models.LauncherRole role)
    {
        if (!await _reviewEventCleanupCoordinator.IsActionAllowedAsync(reviewEvent, CancellationToken.None))
        {
            return false;
        }

        ReviewStartResult result = await _reviewStartCoordinator.StartAsync(
            reviewEvent,
            role,
            ReviewStartTrigger.Manual,
            ConfirmAutoPauseOverrideAsync,
            CancellationToken.None);

        switch (result.Status)
        {
            case ReviewStartStatus.Started:
                _agentExecutionWindowCoordinator.Show(result);
                return true;
            case ReviewStartStatus.SkippedBusy:
                await ShowReviewStartErrorDialogAsync(
                    "レビュー実行エラー",
                    "別のレビューアクションが既に実行中です。");
                return false;
            case ReviewStartStatus.SkippedUpdatePending:
                await ShowReviewStartErrorDialogAsync(
                    "更新の適用待ち",
                    "更新して再起動するまで、レビューを開始できません。取りやめる場合は、トレイメニューの「アプリの更新を確認」から操作してください。");
                return false;
            case ReviewStartStatus.Failed:
                await ShowReviewStartErrorDialogAsync(
                    "エラー",
                    $"レビューの実行中に予期しないエラーが発生しました:\n{result.FailureMessage}");
                return false;
            default:
                // 再入・Auto-Pause 見送り・override のキャンセルはいずれも通知不要。
                // 特に再入でダイアログを出すこと自体が多重表示例外の原因になる（#147 レビュー指摘）
                return false;
        }
    }

    private async Task ShowReviewStartErrorDialogAsync(string title, string message)
    {
        ContentDialog dialog = new ContentDialog
        {
            Title = title,
            Content = message,
            CloseButtonText = "閉じる",
            XamlRoot = Content.XamlRoot,
        };
        await dialog.ShowAsync(ContentDialogPlacement.Popup);
    }

    // 誤操作で常用されないよう既定ボタンはキャンセル側にする（#147 手動 override の設計論点）
    private async Task<bool> ConfirmAutoPauseOverrideAsync(AutoPausedLimit pausedLimit)
    {
        ContentDialog dialog = new ContentDialog
        {
            Title = "レートリミット Auto-Pause 中",
            Content = AutoPauseInfoBarFormatter.BuildOverrideConfirmationMessage(pausedLimit),
            SecondaryButtonText = "今回だけ起動を強行",
            CloseButtonText = "キャンセル",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = Content.XamlRoot,
        };
        ContentDialogResult result = await dialog.ShowAsync(ContentDialogPlacement.Popup);
        return result == ContentDialogResult.Secondary;
    }

    private void UpdateAutoPauseInfoBar()
    {
        string? message = AutoPauseInfoBarFormatter.BuildPausedMessage(_autoPauseGate.PausedLimits);
        if (message is not null)
        {
            AutoPauseInfoBar.Message = message;
        }

        AutoPauseInfoBar.IsOpen = message is not null;
    }

    private void UpdateAutoPauseNotApplicableInfoBar()
    {
        string? message = AutoPauseInfoBarFormatter.BuildNotApplicableMessage(
            _settingsService.ResolveLauncherRateLimitAgentId(Models.LauncherRole.Reviewer),
            _settingsService.ResolveLauncherRateLimitAgentId(Models.LauncherRole.Reviewed));
        if (message is not null)
        {
            AutoPauseNotApplicableInfoBar.Message = message;
        }

        AutoPauseNotApplicableInfoBar.IsOpen = message is not null;
    }

    private async void OnEnqueueReviewClick(object sender, RoutedEventArgs e)
    {
        EnqueueReviewButton.IsEnabled = false;
        try
        {
            ReviewRegistrationPresentation presentation = await _reviewRegistrationCoordinator.RegisterAsync(
                PrReferenceBox.Text,
                ReasonComboBox.SelectedItem as string,
                ConfirmSubscriptionStartAsync,
                CancellationToken.None).ConfigureAwait(true);

            if (presentation.IsAuthenticationRequired is bool authenticationRequired)
            {
                // 認証エラーはログイン導線（#183）へ誘導する。ダイアログを閉じた後、
                // 認証 InfoBar の「mcp-gateway にログイン」から復旧できる。
                AuthRequiredInfoBar.IsOpen = authenticationRequired;
            }

            if (presentation.DialogTitle is string title)
            {
                await ShowAlertDialogAsync(title, presentation.DialogMessage!).ConfigureAwait(true);
            }

            if (presentation.ClearInput)
            {
                PrReferenceBox.Text = string.Empty;
            }
        }
        finally
        {
            EnqueueReviewButton.IsEnabled = true;
        }
    }

    private async Task<bool> ConfirmSubscriptionStartAsync(CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return false;
        }

        var dialog = new ContentDialog
        {
            Title = "購読が停止しています",
            Content = "レビューを登録する前に購読を開始します。",
            PrimaryButtonText = "購読を開始して登録",
            CloseButtonText = "キャンセル",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = Content.XamlRoot,
        };

        ContentDialogResult result = await dialog.ShowAsync(ContentDialogPlacement.Popup);
        return result == ContentDialogResult.Primary;
    }

    private async void OnLoginToGatewayClick(object sender, RoutedEventArgs e)
    {
        await StartGatewayLoginAsync();
    }

    private async Task StartGatewayLoginAsync()
    {
        await _gatewayLoginWorkflowCoordinator.StartAsync(
            GatewayUrlBox.Text,
            () => _service.State,
            CreateGatewayLoginDialog,
            new GatewayLoginUiActions(
                isEnabled => GatewayLoginButton.IsEnabled = isEnabled,
                () => AuthRequiredInfoBar.IsOpen = false,
                _service.Start,
                ShowAlertDialogAsync));
    }

    private GatewayLoginDialogPort CreateGatewayLoginDialog(GatewayLoginDialogSession session)
    {
        var statusText = new TextBlock { Text = "認証を開始しています...", TextWrapping = TextWrapping.Wrap };
        var urlValue = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        var urlCopyButton = new Button { Content = "URL をコピー", Visibility = Visibility.Collapsed };
        var codeValue = new TextBox { IsReadOnly = true, FontSize = 18, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Visibility = Visibility.Collapsed };
        var codeCopyButton = new Button { Content = "コードをコピー", Visibility = Visibility.Collapsed };

        // 値が届く前にラベルだけが並ぶと何を待っているのか分からないため、値と同時に表示する
        var urlLabel = new TextBlock { Text = "承認 URL:", FontSize = 12, Visibility = Visibility.Collapsed };
        var codeLabel = new TextBlock { Text = "認証コード:", FontSize = 12, Visibility = Visibility.Collapsed };

        var panel = new StackPanel { Spacing = 8, MinWidth = 360 };
        panel.Children.Add(statusText);
        panel.Children.Add(urlLabel);
        panel.Children.Add(urlValue);
        panel.Children.Add(urlCopyButton);
        panel.Children.Add(codeLabel);
        panel.Children.Add(codeValue);
        panel.Children.Add(codeCopyButton);

        urlCopyButton.Click += (_, _) => session.CopyVerificationUrl(CopyToClipboard);
        codeCopyButton.Click += (_, _) => session.CopyUserCode(CopyToClipboard);

        var dialog = new ContentDialog
        {
            Title = "mcp-gateway にログイン",
            Content = panel,
            CloseButtonText = "キャンセル",
            XamlRoot = Content.XamlRoot,
        };

        GatewayLoginDialogPort port = new(
            async () => { await dialog.ShowAsync(ContentDialogPlacement.Popup); },
            dialog.Hide,
            session.OnDialogClosed,
            action => DispatcherQueue.TryEnqueue(() => action()),
            status => statusText.Text = status,
            view => ApplyDeviceVerification(view, urlLabel, urlValue, urlCopyButton, codeLabel, codeValue, codeCopyButton));
        dialog.Opened += (_, _) => session.OnDialogOpened();
        dialog.Closed += (_, _) => port.NotifyClosed();
        return port;
    }

    private static void ApplyDeviceVerification(
        DeviceVerificationView view,
        TextBlock urlLabel,
        TextBox urlValue,
        Button urlCopyButton,
        TextBlock codeLabel,
        TextBox codeValue,
        Button codeCopyButton)
    {
        urlValue.Text = view.Url;
        urlLabel.Visibility = Visibility.Visible;
        urlValue.Visibility = Visibility.Visible;
        urlCopyButton.Visibility = Visibility.Visible;

        Visibility codeVisibility = view.HasUserCode ? Visibility.Visible : Visibility.Collapsed;
        codeValue.Text = view.UserCode ?? string.Empty;
        codeLabel.Visibility = codeVisibility;
        codeValue.Visibility = codeVisibility;
        codeCopyButton.Visibility = codeVisibility;
    }

    private void CopyToClipboard(string text)
    {
        try
        {
            _clipboardService.SetText(text);
            ShowCopyFeedback(_copyFeedbackCoordinator.ShowTextCopied());
        }
        catch (Exception ex)
        {
            ShowCopyFeedback(_copyFeedbackCoordinator.ShowFailure(ex));
        }
    }

    private async void OnAutoStartToggled(object sender, RoutedEventArgs e)
    {
        if (_autoStartCoordinator.IsToggleSuppressed)
        {
            return;
        }

        AutoStartOperationResult result = await _autoStartCoordinator.ToggleAsync(
            AutoStartToggle.IsOn,
            ShowAutoStartConfirmationAsync);
        if (result.ToggleIsOn is bool toggleIsOn)
        {
            _autoStartCoordinator.ApplyUiState(() => AutoStartToggle.IsOn = toggleIsOn);
        }

        if (result.ErrorTitle is string errorTitle)
        {
            await ShowAlertDialogAsync(errorTitle, result.ErrorMessage!);
        }

        if (result.ShouldRefresh)
        {
            await RefreshAutoStartStatusAsync();
        }
    }

    private async Task<bool> ShowAutoStartConfirmationAsync(AutoStartConfirmation confirmation)
    {
        var dialog = new ContentDialog
        {
            Title = confirmation.Title,
            Content = confirmation.Message,
            PrimaryButtonText = "はい",
            CloseButtonText = "いいえ",
            XamlRoot = Content.XamlRoot,
        };
        ContentDialogResult result = await dialog.ShowAsync(ContentDialogPlacement.Popup);
        return result == ContentDialogResult.Primary;
    }

    private async void OnDeleteReviewerWorkspacesClick(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            Title = "reviewer 作業領域の削除",
            Content = "reviewer が PR ごとに作った clone と一時ファイルをすべて削除します。実行中の PR の領域は残します。次のレビューでは作り直されます。",
            PrimaryButtonText = "削除",
            CloseButtonText = "キャンセル",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = Content.XamlRoot,
        };
        if (await dialog.ShowAsync(ContentDialogPlacement.Popup) != ContentDialogResult.Primary)
        {
            return;
        }

        ReviewerWorkspaceBulkCleanupResult result = await _workspaceCleanupService.DeleteAllAsync();
        await ShowAlertDialogAsync("reviewer 作業領域の削除", result.Message);
    }

    private async void OnRepairAutoStartClick(object sender, RoutedEventArgs e)
    {
        if (_autoStartCoordinator.IsToggleSuppressed)
        {
            return;
        }

        AutoStartOperationResult result = await _autoStartCoordinator.RepairAsync();
        if (result.ErrorTitle is string errorTitle)
        {
            await ShowAlertDialogAsync(errorTitle, result.ErrorMessage!);
        }

        if (result.ShouldRefresh)
        {
            await RefreshAutoStartStatusAsync();
        }
    }

    private Task RefreshAutoStartStatusAsync()
        => _autoStartCoordinator.RefreshStatusAsync(ApplyAutoStartStatus);

    private void ApplyAutoStartStatus(AutoStartStatusPresentation presentation)
    {
        if (presentation.ToggleIsOn is bool toggleIsOn)
        {
            AutoStartToggle.IsOn = toggleIsOn;
        }

        AutoStartStatusText.Text = presentation.StatusText;
        RepairAutoStartButton.IsEnabled = presentation.IsRepairEnabled;
        OnboardingInfoBar.IsOpen = presentation.IsOnboardingOpen;
    }

    private sealed class AgentExecutionWindowAdapter : IAgentExecutionWindow
    {
        private readonly AgentExecutionWindow _window;

        public AgentExecutionWindowAdapter(AgentExecutionWindow window)
        {
            ArgumentNullException.ThrowIfNull(window);
            _window = window;
            _window.Closed += OnWindowClosed;
        }

        public event EventHandler? Closed;

        public void Activate() => _window.Activate();

        private void OnWindowClosed(object sender, WindowEventArgs args)
            => Closed?.Invoke(this, EventArgs.Empty);
    }
}
