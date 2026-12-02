// <copyright file="AppUpdate.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using System.Diagnostics;
using SquirrelNotifier.WinUI3.Helpers;
using SquirrelNotifier.WinUI3.Models;

namespace SquirrelNotifier.WinUI3.Services;

/// <summary>更新の適用が、アプリの他の部分に求める操作.</summary>
internal sealed record AppUpdateHost(
    Func<bool> IsReviewActive,
    PendingReviewStartQueue PendingReviews,
    UpdateCarryOverStore CarryOver,
    Func<SubscriptionState> GetSubscriptionState,
    Func<Task> SuspendSubscriptionAsync,
    Action ResumeSubscription,
    Action StartSubscription,
    Func<bool> IsWindowVisible,
    Action<string> ReportFailure,
    Action RequestReevaluation,
    Action RequestBackgroundCheck,
    Action<UpdateNotice> NotifyUpdate,
    Action<string?> ShowAvailableVersion,
    Func<IReadOnlyList<ReviewEvent>> GetProcessingReviews,
    Action NotifyApplying,
    Action<UpdateApplyStage> ShowApplying,
    Action<UpdateNotice> NotifyUpdated);

/// <summary>
/// 配布方式に合う更新の確認と適用を組み立てて保持する（#569）。
/// .appinstaller から導入したパッケージだけがアプリ内で適用でき、それ以外はリリースページを開く.
/// </summary>
internal sealed class AppUpdate : IDisposable
{
    private readonly LoggingService _loggingService;
    private readonly UpdateCarryOverStore _carryOver;
    private readonly UpdateApplyCoordinator? _apply;
    private readonly HttpClient? _appInstallerClient;
    private readonly Action<UpdateNotice> _notifyUpdate;
    private readonly Action<UpdateNotice> _notifyUpdated;
    private readonly UpdateCheckSchedule _schedule;

    public AppUpdate(
        IPackageUpdateAccessor? accessor,
        AutoUpdateService gitHubUpdates,
        SettingsService settingsService,
        LoggingService loggingService,
        IUrlOpener urlOpener,
        AppUpdateHost host,
        HttpClient? httpClient = null,
        Func<TimeSpan>? getProcessUptime = null,
        TimeProvider? timeProvider = null)
    {
        TimeProvider clock = timeProvider ?? TimeProvider.System;
        _loggingService = loggingService;
        _carryOver = host.CarryOver;
        _notifyUpdate = host.NotifyUpdate;
        _notifyUpdated = host.NotifyUpdated;
        _schedule = new UpdateCheckSchedule(host.RequestBackgroundCheck, clock);

        // パッケージ版はパッケージの版、それ以外は実行ファイルの版。表示と更新の判定で同じ版を使う
        Version currentVersion = accessor?.CurrentVersion ?? gitHubUpdates.CurrentVersion;
        CurrentVersionText = AppVersionFormatter.Format(currentVersion);

        if (accessor?.AppInstallerUri is not Uri appInstallerUri)
        {
            Check = new UpdateCheckCoordinator(
                token => gitHubUpdates.CheckForUpdatesAsync(currentVersion, token),
                settingsService,
                loggingService,
                urlOpener,
                showAvailableVersion: host.ShowAvailableVersion);
            return;
        }

        if (httpClient is null)
        {
            _appInstallerClient = new HttpClient();
            ApplicationUserAgent.AddDefaultIfMissing(_appInstallerClient);
        }

        var updates = new AppInstallerUpdateService(
            appInstallerUri, currentVersion, loggingService, httpClient ?? _appInstallerClient!);
        _apply = new UpdateApplyCoordinator(
            accessor,
            host.IsReviewActive,
            getProcessUptime ?? GetCurrentProcessUptime,
            new UpdateRestartPreparation(host, CurrentVersionText),
            loggingService,
            host.ReportFailure,
            host.RequestReevaluation,
            clock,
            host.NotifyApplying,
            host.ShowApplying);
        Check = new UpdateCheckCoordinator(
            updates.CheckForUpdatesAsync,
            settingsService,
            loggingService,
            urlOpener,
            applier: _apply,
            showAvailableVersion: host.ShowAvailableVersion);
    }

    public UpdateCheckCoordinator Check { get; }

    /// <summary>Gets 画面に表示する現在の版.</summary>
    public string CurrentVersionText { get; }

    public bool IsApplyPending => _apply?.IsPending ?? false;

    public static IPackageUpdateAccessor? CreateAccessor()
        => PackageIdentity.Exists() ? new WindowsPackageUpdateAccessor() : null;

    public Task TryApplyAsync() => _apply?.TryApplyAsync() ?? Task.CompletedTask;

    /// <summary>定期確認を行う。<see cref="AppUpdateHost.RequestBackgroundCheck"/> の依頼を受けて UI スレッドで呼ぶ.</summary>
    /// <returns>確認の完了を表す Task.</returns>
    public Task CheckInBackgroundAsync() => Check.CheckInBackgroundAsync(_notifyUpdate);

    /// <summary>更新の適用で再起動した場合に、更新が終わったことを通知する。起動ごとに 1 回、通知を出せる状態になってから呼ぶ.</summary>
    /// <param name="commandLineArgs">プロセスのコマンドライン引数.</param>
    public void NotifyIfUpdated(IReadOnlyCollection<string> commandLineArgs)
    {
        string? updatedFrom = UpdateRestartArguments.GetUpdatedFrom(commandLineArgs);
        if (updatedFrom is null)
        {
            return;
        }

        string? message = UpdateCompletedText.FormatMessage(updatedFrom, CurrentVersionText);
        if (message is null)
        {
            _ = _loggingService.WriteAsync($"[Update] 更新後の再起動として起動しましたが、版が変わっていません（{CurrentVersionText}）。更新は適用されていません。");
            return;
        }

        _ = _loggingService.WriteAsync($"[Update] 更新後の再起動として起動しました（{updatedFrom} → {CurrentVersionText}）。");
        _notifyUpdated(new UpdateNotice(UpdateCompletedText.NotificationTitle, message));
    }

    /// <summary>更新の再起動の前に保留していたレビューイベントを取り出す.</summary>
    /// <returns>保留した順のイベント。読めない場合は記録して空.</returns>
    public IReadOnlyList<ReviewEvent> TakeCarriedReviews()
    {
        try
        {
            return _carryOver.Take();
        }
        catch (Exception ex)
        {
            _ = _loggingService.WriteAsync($"[Update] 引き継いだ保留中のレビューを読めませんでした: {ex.Message}");
            return [];
        }
    }

    public void Dispose()
    {
        _schedule.Dispose();
        _apply?.Dispose();
        _appInstallerClient?.Dispose();
    }

    private static TimeSpan GetCurrentProcessUptime()
    {
        using var process = Process.GetCurrentProcess();
        return DateTime.Now - process.StartTime;
    }
}
