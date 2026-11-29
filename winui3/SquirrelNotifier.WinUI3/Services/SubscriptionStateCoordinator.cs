// <copyright file="SubscriptionStateCoordinator.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using H.NotifyIcon.Core;

namespace SquirrelNotifier.WinUI3.Services;

/// <summary>トレイ通知の表示内容.</summary>
internal sealed record TrayNotificationPresentation(
    string Title,
    string Message,
    NotificationIcon Icon,
    Action? OnClick = null);

/// <summary>購読状態を画面とトレイへ反映するための値.</summary>
internal sealed record SubscriptionStatePresentation(
    string IconFileName,
    string Tooltip,
    string? StatusText,
    bool IsAuthenticationRequired,
    TrayNotificationPresentation? Notification,
    string StateLogMessage,
    string? NotificationLogMessage,
    SubscriptionState State);

/// <summary>
/// 購読状態からトレイとエラー表示の内容を決める。エラー通知の一回制御も UI から分離する。
/// トレイアイコンや InfoBar の実体は保持せず、呼び出し側が表示を反映する.
/// </summary>
/// <remarks>状態を持つため、UI スレッドからの利用を前提とする.</remarks>
internal sealed class SubscriptionStateCoordinator
{
    private const string _normalIconFileName = "squirrel-notifier.ico";
    private const string _errorIconFileName = "squirrel-notifier-error.ico";
    private const string _applicationTitle = "Squirrel Notifier";
    private const string _stoppedStatusText = "Stopped";

    private bool _hasShownErrorBalloon;
    private bool _hasShownAuthErrorBalloon;

    /// <summary>購読状態の変化を画面・トレイへ反映する値へ変換する.</summary>
    /// <param name="state">現在の購読状態.</param>
    /// <param name="lastError">購読Serviceが保持する直近のエラー.</param>
    /// <param name="isAuthenticationRequired">認証が必要なエラーか.</param>
    /// <returns>UI へ反映する値.</returns>
    public SubscriptionStatePresentation Update(
        SubscriptionState state,
        string lastError,
        bool isAuthenticationRequired)
    {
        if (state != SubscriptionState.Error)
        {
            _hasShownErrorBalloon = false;
            _hasShownAuthErrorBalloon = false;

            // 状態表示は購読ループの ReportStatus が更新するだけで、停止しても Subscribed. のまま残るため、停止は状態から示す
            string? statusText = state == SubscriptionState.Stopped ? _stoppedStatusText : null;
            return new SubscriptionStatePresentation(
                _normalIconFileName,
                _applicationTitle,
                statusText,
                false,
                null,
                $"[UI] Updating tray icon to normal state. State: {state}",
                null,
                state);
        }

        // 接続エラー等から自動回復中に認証必須エラー（[AUTH_REQUIRED]）へ変化した場合は、
        // 自動回復が停止して手動の --login が必要になるため、再度バルーン通知を出す
        bool shouldShowErrorBalloon = !_hasShownErrorBalloon || (isAuthenticationRequired && !_hasShownAuthErrorBalloon);
        _hasShownErrorBalloon = true;
        if (isAuthenticationRequired)
        {
            _hasShownAuthErrorBalloon = true;
        }

        TrayNotificationPresentation? notification = null;
        string? notificationLogMessage = null;
        if (shouldShowErrorBalloon)
        {
            string notificationMessage = isAuthenticationRequired
                ? lastError
                : $"接続エラー: {lastError}";
            notification = new TrayNotificationPresentation(
                _applicationTitle,
                notificationMessage,
                NotificationIcon.Error);
            notificationLogMessage = isAuthenticationRequired
                ? "[UI] Showing authentication required balloon notification."
                : "[UI] Showing connection error balloon notification.";
        }

        return new SubscriptionStatePresentation(
            _errorIconFileName,
            $"{_applicationTitle} - Error: {lastError}",
            string.IsNullOrEmpty(lastError) ? null : $"Error: {lastError}",
            isAuthenticationRequired,
            notification,
            $"[UI] Updating tray icon to error state. Error: {lastError}",
            notificationLogMessage,
            state);
    }
}
