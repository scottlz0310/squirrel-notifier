// <copyright file="Program.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using System.Diagnostics.CodeAnalysis;
using System.Threading;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using SquirrelNotifier.WinUI3.Helpers;
using SquirrelNotifier.WinUI3.Services;

namespace SquirrelNotifier.WinUI3;

[ExcludeFromCodeCoverage]
internal static class Program
{
    // アプリの二重起動判定に使う固定キー。値そのものに意味はなく、他アプリと衝突しなければよい。
    private const string _singleInstanceKey = "SquirrelNotifier-SingleInstance-4F1B8C2E";

    private static readonly object _reactivationLock = new();
    private static EventHandler<AppActivationArguments>? _reactivated;
    private static AppActivationArguments? _pendingActivation;

    internal static event EventHandler<AppActivationArguments>? Reactivated
    {
        add
        {
            AppActivationArguments? pending;
            lock (_reactivationLock)
            {
                _reactivated += value;
                pending = _pendingActivation;
                _pendingActivation = null;
            }

            // 購読開始前に届いていたリダイレクトを取りこぼさず再送する
            if (pending != null)
            {
                value?.Invoke(null, pending);
            }
        }

        remove
        {
            lock (_reactivationLock)
            {
                _reactivated -= value;
            }
        }
    }

    [STAThread]
    private static void Main(string[] args)
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();

        AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        // MSI 版と MSIX 版は併用できない。後から入れた MSIX 版は、設定・購読・自動起動に触れる前に終了する（#569）。
        if (InstallConflictGuard.ShouldExit(
            PackageIdentity.Exists(),
            MsiProductQuery.IsInstalled,
            InstallConflictDialog.AskToOpenInstalledApps,
            InstallConflictDialog.OpenUri,
            message => new LoggingService().WriteAsync(message).GetAwaiter().GetResult()))
        {
            return;
        }

        // パッケージ版の起動引数は、プロセスの最初の呼び出しでだけ取得できる。2 回目以降は起動種別が
        // Launch になりうるため、ここで 1 回だけ取得して引き継ぐ（#569）。
        AppActivationArguments activationArgs = AppInstance.GetCurrent().GetActivatedEventArgs();
        ExtendedActivationKind activationKind = activationArgs.Kind;

        if (DecideRedirection(activationArgs))
        {
            return;
        }

        App? app = null;
        Application.Start(p =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            app = new App(activationKind);
        });

        // 終了が遅れた場合に、メッセージループを抜けたかどうかを分けられるようにする（#621）
        app?.RecordMessageLoopExitedAsync().GetAwaiter().GetResult();
    }

    private static bool DecideRedirection(AppActivationArguments activationArgs)
    {
        AppInstance mainInstance = AppInstance.FindOrRegisterForKey(AppDataPaths.SingleInstanceKey(_singleInstanceKey));

        if (mainInstance.IsCurrent)
        {
            mainInstance.Activated += OnActivatedByRedirection;
            return false;
        }

        // 既に起動済みのインスタンスへアクティブ化イベントをリダイレクトし、自身は起動せず終了する
        RedirectActivationTo(activationArgs, mainInstance);
        return true;
    }

    private static void OnActivatedByRedirection(object? sender, AppActivationArguments args)
    {
        lock (_reactivationLock)
        {
            if (_reactivated == null)
            {
                // まだ購読者がいない（起動シーケンス完了前）場合は保持し、購読開始時に再送する
                _pendingActivation = args;
                return;
            }
        }

        _reactivated?.Invoke(sender, args);
    }

    // STA スレッドで RedirectActivationToAsync を直接ブロック待機すると、公式ガイダンス
    // (Redirecting but not blocking) の通りリダイレクトが失敗しうるため、実際の呼び出しは
    // 別スレッドで実行し、STA スレッドは COM を伴わない Semaphore でのみ完了を待つ。
    // https://learn.microsoft.com/en-us/windows/apps/windows-app-sdk/applifecycle/applifecycle-instancing#redirecting-but-not-blocking
    private static void RedirectActivationTo(AppActivationArguments activationArgs, AppInstance mainInstance)
    {
        using var redirectCompleted = new Semaphore(0, 1);

        _ = Task.Run(() =>
        {
            try
            {
                mainInstance.RedirectActivationToAsync(activationArgs).AsTask().Wait();
            }
            catch (Exception ex)
            {
                // リダイレクト失敗時も未処理例外で 2 個目のプロセスをクラッシュさせず終了させる
                _ = new LoggingService().WriteAsync($"[WARN] 既存インスタンスへのリダイレクトに失敗しました: {ex.Message}");
            }
            finally
            {
                redirectCompleted.Release();
            }
        });

        redirectCompleted.WaitOne();
    }

    private static void OnAppDomainUnhandledException(object sender, System.UnhandledExceptionEventArgs e)
    {
        // IsTerminating の場合プロセスは直後に終了するため、原因特定用の証跡を確実に残すべく同期的に待つ（#174）
        var ex = e.ExceptionObject as Exception;
        string detail = ex != null
            ? $"{ex.GetType().FullName}: {ex.Message}{Environment.NewLine}{ex.StackTrace}"
            : e.ExceptionObject?.ToString() ?? "unknown";
        new LoggingService().WriteAsync($"[FATAL] AppDomain で未処理例外が発生しました（IsTerminating={e.IsTerminating}）: {detail}").GetAwaiter().GetResult();
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        _ = new LoggingService().WriteAsync($"[ERROR] 未observeなTask例外が発生しました: {e.Exception.GetType().FullName}: {e.Exception.Message}{Environment.NewLine}{e.Exception.StackTrace}");
        e.SetObserved();
    }
}
