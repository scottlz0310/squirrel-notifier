// <copyright file="SessionEndSubscriptionTests.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using FluentAssertions;
using SquirrelNotifier.WinUI3.Services;
using Xunit;

namespace SquirrelNotifier.WinUI3.Tests.Services;

// 実際のウィンドウへメッセージを送る。SendMessage は、同じスレッドのウィンドウの処理を同期で呼ぶ
public sealed class SessionEndSubscriptionTests : IDisposable
{
    private const uint _wmClose = 0x0010;
    private const uint _wmQueryEndSession = 0x0011;
    private const uint _wmEndSession = 0x0016;
    private const int _endSessionCloseApp = 0x0001;

    private readonly List<nint> _windows = [];
    private readonly List<string> _logs = [];
    private int _notified;

    [Theory]
    [InlineData(_wmEndSession, 1, _endSessionCloseApp, 1)]
    [InlineData(_wmEndSession, 1, 0, 1)]
    [InlineData(_wmEndSession, 0, _endSessionCloseApp, 0)]
    [InlineData(_wmQueryEndSession, 0, _endSessionCloseApp, 0)]
    public void WindowMessage_ShouldNotifyOnlyWhenSessionIsEnding(uint message, int wParam, int lParam, int expected)
    {
        nint window = CreateMessageWindow();
        using SessionEndSubscription subscription = Subscribe();
        subscription.Watch(window);

        _ = SendMessage(window, message, wParam, lParam);

        _notified.Should().Be(expected);
        _logs.Should().HaveCount(expected);
    }

    [Fact]
    public void WindowMessage_ShouldNotifyOnceForAllWatchedWindows()
    {
        nint first = CreateMessageWindow();
        nint second = CreateMessageWindow();
        using SessionEndSubscription subscription = Subscribe();
        subscription.Watch(first);
        subscription.Watch(second);
        subscription.Watch(second);

        _ = SendMessage(first, _wmEndSession, 1, _endSessionCloseApp);
        _ = SendMessage(second, _wmEndSession, 1, _endSessionCloseApp);

        _notified.Should().Be(1);
    }

    // 閉じる要求を処理すると、ウィンドウは破棄される（DefWindowProc の既定の動作）
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void CloseRequest_ShouldKeepWatchedWindowsOnlyAfterSessionEndNotice(bool sessionEnding, bool expectedAlive)
    {
        nint notified = CreateMessageWindow();
        nint other = CreateMessageWindow();
        using SessionEndSubscription subscription = Subscribe();
        subscription.Watch(notified);
        subscription.Watch(other);
        if (sessionEnding)
        {
            _ = SendMessage(notified, _wmEndSession, 1, _endSessionCloseApp);
        }

        _ = SendMessage(notified, _wmClose, 0, 0);
        _ = SendMessage(other, _wmClose, 0, 0);

        IsWindow(notified).Should().Be(expectedAlive);
        IsWindow(other).Should().Be(expectedAlive);
    }

    [Fact]
    public void Dispose_ShouldStopWatching()
    {
        nint window = CreateMessageWindow();
        SessionEndSubscription subscription = Subscribe();
        subscription.Watch(window);

        subscription.Dispose();
        subscription.Dispose();
        _ = SendMessage(window, _wmEndSession, 1, _endSessionCloseApp);
        _ = SendMessage(window, _wmClose, 0, 0);

        _notified.Should().Be(0);
        IsWindow(window).Should().BeFalse();
    }

    [Fact]
    public void DestroyedWindow_ShouldBeRemovedFromWatch()
    {
        nint destroyed = CreateMessageWindow();
        nint remaining = CreateMessageWindow();
        using SessionEndSubscription subscription = Subscribe();
        subscription.Watch(destroyed);
        subscription.Watch(remaining);

        _ = DestroyWindow(destroyed);

        subscription.WatchedWindowCount.Should().Be(1);
        _ = SendMessage(remaining, _wmEndSession, 1, _endSessionCloseApp);
        _notified.Should().Be(1);
    }

    [Fact]
    public void Watch_ShouldLogWarningWhenWindowDoesNotExist()
    {
        using SessionEndSubscription subscription = Subscribe();

        subscription.Watch(nint.Zero);

        _logs.Should().ContainSingle().Which.Should().StartWith("[WARN]");
    }

    public void Dispose()
    {
        foreach (nint window in _windows)
        {
            _ = DestroyWindow(window);
        }
    }

    private SessionEndSubscription Subscribe()
    {
        return new SessionEndSubscription(
            () => _notified++,
            message =>
            {
                _logs.Add(message);
                return Task.CompletedTask;
            });
    }

    // 画面に表示しないメッセージ専用のウィンドウ（HWND_MESSAGE）
    private nint CreateMessageWindow()
    {
        nint window = CreateWindowEx(0, "STATIC", string.Empty, 0, 0, 0, 0, 0, -3, 0, 0, 0);
        window.Should().NotBe(nint.Zero);
        _windows.Add(window);
        return window;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowEx(
        int extendedStyle,
        string className,
        string windowName,
        int style,
        int x,
        int y,
        int width,
        int height,
        nint parent,
        nint menu,
        nint instance,
        nint parameter);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessage(nint windowHandle, uint message, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(nint windowHandle);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(nint windowHandle);
}
