// <copyright file="UpdateCheckCoordinator.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using SquirrelNotifier.WinUI3.Helpers;

namespace SquirrelNotifier.WinUI3.Services;

internal enum UpdateDialogAction
{
    /// <summary>ダイアログを閉じる.</summary>
    Close,

    /// <summary>主ボタンの操作を実行する（ダウンロードページを開く、更新して再起動する、適用を取りやめる）.</summary>
    Accept,

    /// <summary>起動時の通知からこのバージョンを除外する.</summary>
    Skip,
}

internal sealed record UpdateDialogPresentation(
    string Title,
    string Message,
    string PrimaryButtonText = "",
    string SecondaryButtonText = "",
    string CloseButtonText = "閉じる",
    bool IsWaitingNotice = false)
{
    public bool IsUpdateAvailable => PrimaryButtonText.Length > 0 && !IsWaitingNotice;
}

/// <summary>定期確認で見つけた更新を知らせる通知の文言.</summary>
internal sealed record UpdateNotice(string Title, string Message);

/// <summary>更新チェックの結果解釈、スキップ設定、ダイアログ表示中を含む再入抑止を担当する.</summary>
/// <remarks>UI スレッドから呼び出す。表示のため await 後も呼び出し元のコンテキストを維持する.</remarks>
/// <param name="checkAsync">更新確認を実行する非同期デリゲート.</param>
/// <param name="settingsService">スキップ設定等を保持する設定サービス.</param>
/// <param name="loggingService">診断ログ出力サービス.</param>
/// <param name="urlOpener">リリースページを開く URL オープナー.</param>
/// <param name="timeout">更新確認のタイムアウト時間（省略時は既定値）.</param>
/// <param name="applier">アプリ内で更新を適用できる配布方式の場合の適用先。無ければリリースページを開く.</param>
/// <param name="showAvailableVersion">利用者に示す新しい版が変わったときの反映先。無くなった場合は null を渡す.</param>
internal sealed class UpdateCheckCoordinator(
    Func<CancellationToken, Task<AutoUpdateResult>> checkAsync,
    SettingsService settingsService,
    LoggingService loggingService,
    IUrlOpener urlOpener,
    TimeSpan? timeout = null,
    IUpdateApplier? applier = null,
    Action<string?>? showAvailableVersion = null)
{
    private const string _availableTitle = "新しいバージョンがあります";
    private const string _applyingTitle = "更新を適用しています";

    // このプロセスで利用者に知らせた版。定期確認は同じ版を繰り返し知らせない
    private readonly HashSet<string> _announcedVersions = [];
    private bool _isChecking;
    private bool _isBackgroundChecking;

    // 確認を始めた順の番号と、結果を反映した確認の番号。定期確認と利用者の確認は重なる
    private int _startedFetches;
    private int _appliedFetch;

    /// <summary>Gets スキップしていない新しい版。無い場合と、まだ確認していない場合は null.</summary>
    public string? AvailableVersion { get; private set; }

    public async Task CheckAsync(bool isManual, Func<UpdateDialogPresentation, Task<UpdateDialogAction>> showDialogAsync)
    {
        if (_isChecking)
        {
            return;
        }

        _isChecking = true;
        try
        {
            string? errorMessage;
            try
            {
                errorMessage = await CheckCoreAsync(isManual, showDialogAsync);
            }
            catch (Exception ex)
            {
                errorMessage = ex is OperationCanceledException ? "更新チェックがタイムアウトしました。" : ex.Message;
                await loggingService.WriteAsync($"自動更新チェック中にエラーが発生しました: {errorMessage}");
            }

            if (isManual && errorMessage is not null)
            {
                await showDialogAsync(new UpdateDialogPresentation("更新チェックに失敗しました", errorMessage));
            }
        }
        finally
        {
            _isChecking = false;
        }
    }

    /// <summary>
    /// 利用者の操作なしに更新を確認し、まだ知らせていない版だけを通知する（#569）。
    /// 失敗はログに残し、利用者には知らせない.
    /// </summary>
    /// <param name="notify">通知の表示先.</param>
    /// <returns>確認の完了を表す Task.</returns>
    public async Task CheckInBackgroundAsync(Action<UpdateNotice> notify)
    {
        if (_isChecking || _isBackgroundChecking || applier is { IsPending: true })
        {
            return;
        }

        _isBackgroundChecking = true;
        try
        {
            (AutoUpdateResult result, bool isSuperseded) = await FetchAsync();

            // 確認の間に利用者の確認が始まった場合は、そちらのダイアログに任せる。終わっていた場合も古い結果は使わない
            if (isSuperseded || _isChecking || applier is { IsPending: true }
                || result.ErrorMessage is not null || !result.HasUpdate || IsSkipped(result)
                || !_announcedVersions.Add(GetVersionKey(result)))
            {
                return;
            }

            // 判定から通知までは await を挟まない。待つ間に利用者の確認が進むと、同じ版やスキップした版を通知する
            notify(new UpdateNotice(
                _availableTitle,
                $"最新バージョン {result.LatestVersion} がリリースされています。クリックすると更新の画面を開きます。"));
            await loggingService.WriteAsync($"[Update] 新しいバージョン {result.LatestVersion} を通知しました。");
        }
        catch (Exception ex)
        {
            string message = ex is OperationCanceledException ? "更新チェックがタイムアウトしました。" : ex.Message;
            await loggingService.WriteAsync($"定期の更新チェック中にエラーが発生しました: {message}");
        }
        finally
        {
            _isBackgroundChecking = false;
        }
    }

    private static string GetVersionKey(AutoUpdateResult result)
        => string.IsNullOrEmpty(result.Tag) ? result.LatestVersion.ToString() : result.Tag;

    private static async Task ShowWaitingAsync(
        IUpdateApplier waiting, Func<UpdateDialogPresentation, Task<UpdateDialogAction>> showDialogAsync)
    {
        UpdateWaitStatus status = waiting.GetWaitStatus();
        UpdateDialogAction action = await showDialogAsync(new UpdateDialogPresentation(
            UpdateWaitingText.Title,
            UpdateWaitingText.Format(status.IsReviewActive, status.UptimeRemaining, UpdateApplyCoordinator.MinimumUptime),
            "適用を取りやめる",
            IsWaitingNotice: true));
        if (action != UpdateDialogAction.Accept)
        {
            return;
        }

        if (waiting.IsWaiting)
        {
            waiting.Cancel();
        }
        else if (waiting.IsPending)
        {
            // 表示している間に適用が始まった場合は取りやめられないため、黙って閉じずに知らせる
            await showDialogAsync(new UpdateDialogPresentation(
                _applyingTitle, "適用を始めたため、取りやめられません。ダウンロードと適用が終わると、自動で再起動します。"));
        }
    }

    private async Task<string?> CheckCoreAsync(
        bool isManual, Func<UpdateDialogPresentation, Task<UpdateDialogAction>> showDialogAsync)
    {
        if (applier is { IsPending: true })
        {
            if (isManual && applier.IsWaiting)
            {
                await ShowWaitingAsync(applier, showDialogAsync);
            }
            else if (isManual)
            {
                await showDialogAsync(new UpdateDialogPresentation(
                    _applyingTitle, "ダウンロードと適用が終わると、自動で再起動します。"));
            }

            return null;
        }

        (AutoUpdateResult result, _) = await FetchAsync();

        if (result.ErrorMessage is not null)
        {
            return result.ErrorMessage;
        }

        if (!result.HasUpdate)
        {
            if (isManual)
            {
                await showDialogAsync(new UpdateDialogPresentation(
                    "最新バージョンを利用中です",
                    $"最新バージョン {AppVersionFormatter.Format(result.CurrentVersion)} を利用中です。"));
            }

            return null;
        }

        if (!isManual && IsSkipped(result))
        {
            return null;
        }

        string question = applier is null
            ? "ダウンロードページを開きますか？"
            : "更新して再起動しますか？実行中のレビューがある場合は、終了を待って適用します。";
        UpdateDialogAction action = await showDialogAsync(new UpdateDialogPresentation(
            _availableTitle,
            $"現在 {AppVersionFormatter.Format(result.CurrentVersion)} → 最新 {AppVersionFormatter.Format(result.LatestVersion)}\n{question}",
            applier is null ? "ダウンロード" : "更新して再起動",
            "このバージョンをスキップ",
            "後で"));
        _announcedVersions.Add(GetVersionKey(result));
        if (action == UpdateDialogAction.Accept)
        {
            if (applier is not null)
            {
                await applier.RequestAsync();
                if (applier.IsWaiting)
                {
                    await ShowWaitingAsync(applier, showDialogAsync);
                }
            }
            else if (!urlOpener.TryOpen(result.ReleaseUrl))
            {
                throw new InvalidOperationException("ダウンロードページを開けませんでした。");
            }
        }
        else if (action == UpdateDialogAction.Skip)
        {
            settingsService.UpdateLastSkippedVersion(result.Tag ?? result.LatestVersion.ToString());
            SetAvailableVersion(null);
        }

        return null;
    }

    // IsSuperseded は、後から始めた確認の結果が先に反映されたことを表す
    private async Task<(AutoUpdateResult Result, bool IsSuperseded)> FetchAsync()
    {
        int fetch = ++_startedFetches;
        using var cts = new CancellationTokenSource(timeout ?? TimeSpan.FromSeconds(10));
        AutoUpdateResult result = await checkAsync(cts.Token);

        bool isSuperseded = fetch < _appliedFetch;

        // 確認に失敗した場合は、直前に分かった状態を残す
        if (!isSuperseded && result.ErrorMessage is null)
        {
            _appliedFetch = fetch;
            SetAvailableVersion(result.HasUpdate && !IsSkipped(result) ? AppVersionFormatter.Format(result.LatestVersion) : null);
        }

        return (result, isSuperseded);
    }

    private void SetAvailableVersion(string? version)
    {
        if (version == AvailableVersion)
        {
            return;
        }

        AvailableVersion = version;
        showAvailableVersion?.Invoke(version);
    }

    private bool IsSkipped(AutoUpdateResult result)
        => !string.IsNullOrEmpty(result.Tag) && result.Tag == settingsService.Settings.LastSkippedVersion;
}
