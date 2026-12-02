// <copyright file="ProcessStateDescriberTests.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using SquirrelNotifier.WinUI3.Helpers;
using Xunit;

namespace SquirrelNotifier.WinUI3.Tests.Helpers;

// 実際のウィンドウを作って、プロセスの状態に現れることを確かめる
public sealed class ProcessStateDescriberTests : IDisposable
{
    private nint _window;

    [Fact]
    public void Describe_ShouldListTopLevelWindowsOfThisProcessAndThreadCount()
    {
        _window = CreateWindowEx(0, "STATIC", "診断用ウィンドウ", 0, 0, 0, 0, 0, nint.Zero, nint.Zero, nint.Zero, nint.Zero);
        _window.Should().NotBe(nint.Zero);

        string state = ProcessStateDescriber.Describe();

        // 登録されたクラス名の大文字と小文字は、Windows が決める（STATIC を渡しても Static と返る）
        state.Should().MatchRegex("(?i)static「診断用ウィンドウ」非表示")
            .And.MatchRegex(@"ウィンドウ \d+ 件: ")
            .And.MatchRegex(@"スレッド \d+ 件。$");
    }

    // GetWindowText は、同じプロセスのウィンドウへ WM_GETTEXT を同期で送るため、ウィンドウを持つスレッドが止まっていると戻らない。
    // 終了が遅れている原因が UI スレッドの停止でも、状態を記録できなければならない（#621）
    [Fact]
    public async Task Describe_ShouldReturnEvenWhenTheThreadOwningAWindowIsNotProcessingMessages()
    {
        using ManualResetEventSlim created = new(false);
        using ManualResetEventSlim release = new(false);
        Thread owner = new(() =>
        {
            nint window = CreateWindowEx(0, "STATIC", "停止したウィンドウ", 0, 0, 0, 0, 0, nint.Zero, nint.Zero, nint.Zero, nint.Zero);
            created.Set();

            // メッセージを処理しないまま止まる
            release.Wait();
            _ = DestroyWindow(window);
        });
        owner.Start();
        created.Wait(TimeSpan.FromSeconds(5)).Should().BeTrue();

        try
        {
            Task<string> describe = Task.Run(ProcessStateDescriber.Describe);
            Task finished = await Task.WhenAny(describe, Task.Delay(TimeSpan.FromSeconds(5)));

            finished.Should().BeSameAs(describe, "止まったウィンドウがあっても、状態を取得できるはずである");
            (await describe).Should().Contain("「停止したウィンドウ」");
        }
        finally
        {
            release.Set();
            owner.Join(TimeSpan.FromSeconds(5));
        }
    }

    [Fact]
    public void Describe_ShouldTruncateLongWindowTitles()
    {
        string title = new('あ', 100);
        _window = CreateWindowEx(0, "STATIC", title, 0, 0, 0, 0, 0, nint.Zero, nint.Zero, nint.Zero, nint.Zero);

        string state = ProcessStateDescriber.Describe();

        state.Should().Contain(new string('あ', 60) + "…」").And.NotContain(new string('あ', 61));
    }

    public void Dispose()
    {
        if (_window != nint.Zero)
        {
            _ = DestroyWindow(_window);
        }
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

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(nint window);
}
