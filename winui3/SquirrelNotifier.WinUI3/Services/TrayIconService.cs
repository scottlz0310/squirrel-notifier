// <copyright file="TrayIconService.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using System.Diagnostics.CodeAnalysis;
using H.NotifyIcon;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media.Imaging;

namespace SquirrelNotifier.WinUI3.Services;

[ExcludeFromCodeCoverage]
internal sealed class TrayIconService : IDisposable
{
    private readonly TaskbarIcon _taskbarIcon;
    private readonly TrayNotificationCoordinator _notificationCoordinator;
    private readonly long _iconChangedCallbackToken;
    private readonly Func<string, Task> _writeLogAsync;
    private readonly Action<nint> _onMessageWindowCreated;

    public TrayIconService(TaskbarIcon taskbarIcon, Func<string, Task> writeLogAsync, Action<nint> onMessageWindowCreated)
    {
        _taskbarIcon = taskbarIcon ?? throw new ArgumentNullException(nameof(taskbarIcon));
        ArgumentNullException.ThrowIfNull(writeLogAsync);
        _writeLogAsync = writeLogAsync;
        _onMessageWindowCreated = onMessageWindowCreated ?? throw new ArgumentNullException(nameof(onMessageWindowCreated));
        _taskbarIcon.PopupPlacement = PlacementMode.Bottom;
        _iconChangedCallbackToken = _taskbarIcon.RegisterPropertyChangedCallback(
            TaskbarIcon.IconProperty,
            OnIconChanged);
        _taskbarIcon.TrayIcon.Created += OnTrayIconCreated;
        _taskbarIcon.TrayIcon.MessageWindow.MouseEventReceived += OnTrayMouseEventReceived;
        _notificationCoordinator = new TrayNotificationCoordinator(
            notification => _taskbarIcon.ShowNotification(
                notification.Title,
                notification.Message,
                notification.Icon,
                sound: true,
                respectQuietTime: true),
            writeLogAsync);
        EnsureCreated();
    }

    public void UpdateIcon(string iconFileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(iconFileName);
        _taskbarIcon.IconSource = new BitmapImage(new Uri($"ms-appx:///Assets/{iconFileName}"));
    }

    public void UpdateTooltip(string tooltip)
    {
        _taskbarIcon.ToolTipText = tooltip;
    }

    public void ApplyNotification(
        SubscriptionState state,
        TrayNotificationPresentation? notification,
        string? notificationLogMessage)
    {
        _notificationCoordinator.Apply(state, notification, notificationLogMessage);
    }

    public void MarkReady()
    {
        if (_taskbarIcon.IsCreated)
        {
            _notificationCoordinator.MarkReady();
        }
    }

    public void ShowNotification(
        string title,
        string message,
        H.NotifyIcon.Core.NotificationIcon icon = H.NotifyIcon.Core.NotificationIcon.None,
        Action? onClick = null)
    {
        _notificationCoordinator.Show(new TrayNotificationPresentation(title, message, icon, onClick));
    }

    public void ShowReviewPopup()
    {
        // PopupPlacement.Bottom では H.NotifyIcon がシステムトレイの位置を解決するため、引数の座標は使用されない。
        _taskbarIcon.ShowTrayPopup(System.Drawing.Point.Empty);
    }

    public void CloseReviewPopup()
    {
        _taskbarIcon.CloseTrayPopup();
    }

    public void Dispose()
    {
        _taskbarIcon.UnregisterPropertyChangedCallback(TaskbarIcon.IconProperty, _iconChangedCallbackToken);
        _taskbarIcon.TrayIcon.Created -= OnTrayIconCreated;
        _taskbarIcon.TrayIcon.MessageWindow.MouseEventReceived -= OnTrayMouseEventReceived;
        _taskbarIcon.Dispose();
    }

    private void OnIconChanged(DependencyObject sender, DependencyProperty property)
    {
        EnsureCreated();
    }

    private void OnTrayIconCreated(object? sender, EventArgs args)
    {
        _onMessageWindowCreated(_taskbarIcon.TrayIcon.WindowHandle);
        MarkReady();
    }

    private void OnTrayMouseEventReceived(object? sender, H.NotifyIcon.Core.MessageWindow.MouseEventReceivedEventArgs args)
    {
        if (args.MouseEvent != H.NotifyIcon.Core.MouseEvent.BalloonToolTipClicked)
        {
            return;
        }

        if (!_taskbarIcon.DispatcherQueue.TryEnqueue(_notificationCoordinator.HandleClick))
        {
            _ = _writeLogAsync("[UI] 通知のクリックを UI へ配送できませんでした。");
        }
    }

    private void EnsureCreated()
    {
        if (_taskbarIcon.Icon is null || _taskbarIcon.IsCreated)
        {
            return;
        }

        try
        {
            _taskbarIcon.ForceCreate(enablesEfficiencyMode: false);
        }
        catch (Exception ex)
        {
            _ = _writeLogAsync($"[UI] Failed to create tray icon: {ex.Message}");
        }
    }
}
