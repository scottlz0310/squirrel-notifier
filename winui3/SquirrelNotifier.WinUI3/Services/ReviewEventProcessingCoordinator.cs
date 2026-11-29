// <copyright file="ReviewEventProcessingCoordinator.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using SquirrelNotifier.WinUI3.Models;

namespace SquirrelNotifier.WinUI3.Services;

/// <summary>
/// 受信したレビューイベントの保持、終了確認、自動起動の順序を管理する.
/// </summary>
internal sealed class ReviewEventProcessingCoordinator
{
    private readonly ReviewEventCollectionCoordinator _collectionCoordinator;
    private readonly ReviewEventCleanupCoordinator _cleanupCoordinator;
    private readonly PendingReviewStartQueue _pendingQueue;
    private readonly LoggingService _loggingService;
    private readonly Func<ReviewEvent, Task<ReviewStartResult>> _tryStartAutomaticallyAsync;
    private readonly ReviewCycleCoordinator? _reviewCycleCoordinator;
    private readonly Func<ReviewEvent, bool> _isWaitingForCiSettle;
    private readonly Func<ReviewEvent, int> _getReviewerStartGeneration;
    private readonly List<(ReviewEvent Event, int StartGeneration)> _processing = [];
    private bool _isProcessingPending;
    private bool _isReprocessRequested;

    public ReviewEventProcessingCoordinator(
        ReviewEventCollectionCoordinator collectionCoordinator,
        ReviewEventCleanupCoordinator cleanupCoordinator,
        PendingReviewStartQueue pendingQueue,
        LoggingService loggingService,
        Func<ReviewEvent, Task<ReviewStartResult>> tryStartAutomaticallyAsync,
        ReviewCycleCoordinator? reviewCycleCoordinator = null,
        Func<ReviewEvent, bool>? isWaitingForCiSettle = null,
        Func<ReviewEvent, int>? getReviewerStartGeneration = null)
    {
        _collectionCoordinator = collectionCoordinator ?? throw new ArgumentNullException(nameof(collectionCoordinator));
        _cleanupCoordinator = cleanupCoordinator ?? throw new ArgumentNullException(nameof(cleanupCoordinator));
        _pendingQueue = pendingQueue ?? throw new ArgumentNullException(nameof(pendingQueue));
        _loggingService = loggingService ?? throw new ArgumentNullException(nameof(loggingService));
        _tryStartAutomaticallyAsync = tryStartAutomaticallyAsync ?? throw new ArgumentNullException(nameof(tryStartAutomaticallyAsync));
        _reviewCycleCoordinator = reviewCycleCoordinator;
        _isWaitingForCiSettle = isWaitingForCiSettle ?? (_ => false);
        _getReviewerStartGeneration = getReviewerStartGeneration ?? (_ => 0);
    }

    /// <summary>
    /// <see cref="ProcessAsync"/> の途中のイベントを受信順に返す。この間のイベントは、まだ保留にも起動にも
    /// 至っていないため、更新の再起動で引き継ぐ対象になる（#569）。受信後に同じ PR の reviewer を起動した
    /// イベントは含めない。起動の回数は再起動で失われ、引き継ぐと同じ PR を再び起動するため.
    /// </summary>
    /// <returns>処理中のイベント.</returns>
    public IReadOnlyList<ReviewEvent> ProcessingSnapshot()
    {
        IEnumerable<ReviewEvent> unhandled = _processing
            .Where(entry => _getReviewerStartGeneration(entry.Event) == entry.StartGeneration)
            .Select(entry => entry.Event);
        return [.. unhandled];
    }

    /// <summary>
    /// イベントを一覧へ追加し、終了済み PR を除外したうえで自動起動を試みる.
    /// </summary>
    /// <param name="reviewEvent">受信したレビューイベント.</param>
    /// <returns>自動起動結果。終了済み PR の場合は <see langword="null"/>.</returns>
    public async Task<ReviewEventProcessingResult> ProcessAsync(ReviewEvent reviewEvent)
    {
        ArgumentNullException.ThrowIfNull(reviewEvent);

        int startGeneration = _getReviewerStartGeneration(reviewEvent);
        (ReviewEvent, int) entry = (reviewEvent, startGeneration);
        _processing.Add(entry);
        try
        {
            return await ProcessCoreAsync(reviewEvent, startGeneration);
        }
        finally
        {
            _processing.Remove(entry);
        }
    }

    private async Task<ReviewEventProcessingResult> ProcessCoreAsync(ReviewEvent reviewEvent, int startGeneration)
    {
        ReviewEvent? evictedEvent = _collectionCoordinator.Add(reviewEvent);
        _cleanupCoordinator.Track(reviewEvent);
        if (evictedEvent != null)
        {
            _cleanupCoordinator.Untrack(evictedEvent.EventId);
        }

        if (!await _cleanupCoordinator.IsActionAllowedAsync(reviewEvent, CancellationToken.None))
        {
            return new ReviewEventProcessingResult(null);
        }

        if (_reviewCycleCoordinator is not null)
        {
            await _reviewCycleCoordinator.ObserveEventAsync(reviewEvent);
        }

        // 照会と記録を待つ間に同じ PR が起動された場合は、自動起動へ進まない。進むと、起動中なら保留に入り、
        // 終了していればそのまま、同じ PR を再び起動する
        if (_getReviewerStartGeneration(reviewEvent) != startGeneration)
        {
            await LogSupersededAsync(reviewEvent);
            return new ReviewEventProcessingResult(ReviewStartResult.Skipped(ReviewStartStatus.SkippedSuperseded));
        }

        ReviewStartResult startResult = await _tryStartAutomaticallyAsync(reviewEvent);
        return new ReviewEventProcessingResult(startResult);
    }

    /// <summary>
    /// 実行中（#339）、Auto-Pause 中（#340）、または CI の確定待ち（暫定、#456）のため保留したイベントを、
    /// 保留した順に再評価し、最初に起動できた 1 件を返す.
    /// </summary>
    /// <remarks>
    /// 一覧から消えたイベント（手動削除・保持上限による押し出し・終了済み PR の自動削除）と、
    /// 終了済みと判明した PR は起動せずに保留から外す。再評価でも通常の自動起動と同じ判定を通すため、
    /// 設定 off で見送ったイベントは保留から外れる。再び実行中・Auto-Pause 中と判定された場合は、
    /// 保留を残したまま次の契機（実行終了・Auto-Pause の解除・リセット時刻の通過）を待つ。
    /// 再評価の await 中に呼ばれた場合は重ねて評価せず（同じイベントを二重に起動し得るため）、
    /// 進行中の再評価が終わった後に評価し直す.
    /// </remarks>
    /// <returns>起動したイベントと結果。起動しなかった場合は <see langword="null"/>.</returns>
    public async Task<PendingReviewStartResult?> ProcessPendingAsync()
    {
        if (_isProcessingPending)
        {
            _isReprocessRequested = true;
            return null;
        }

        _isProcessingPending = true;
        try
        {
            PendingReviewStartResult? started;
            do
            {
                _isReprocessRequested = false;
                started = await StartFirstPendingAsync();
            }
            while (started is null && _isReprocessRequested);

            return started;
        }
        finally
        {
            _isProcessingPending = false;
        }
    }

    private Task LogSupersededAsync(ReviewEvent reviewEvent)
        => _loggingService.WriteAsync(
            $"[Auto] {reviewEvent.PrCaption}: 同じ PR のレビューが起動されたため、自動起動を取りやめます。");

    private async Task<PendingReviewStartResult?> StartFirstPendingAsync()
    {
        foreach (ReviewEvent pendingEvent in _pendingQueue.Snapshot())
        {
            // 評価の await 中に、手動起動などで保留から外れたイベントは評価しない（再び保留に戻してしまうため）
            if (!_pendingQueue.Contains(pendingEvent))
            {
                continue;
            }

            if (!_collectionCoordinator.Events.Contains(pendingEvent))
            {
                _pendingQueue.Remove(pendingEvent);
                await _loggingService.WriteAsync(
                    $"[Auto] 保留していた {pendingEvent.PrCaption} は一覧から削除されたため、自動起動しません。");
                continue;
            }

            // CI の確定待ちは確認の間隔（30 秒）ごとに再評価される。
            // - PR の状態は判定の側（gh）が毎回確認し、閉じていれば起動しない。終了確認をここで重ねると、
            //   巡回予算（初期5回＋毎時25回補充）を使い切るため省く
            // - 毎回残すと Recent activity が埋まるため、再評価の行も残さない。待機の開始・head の移動・終了は判定の側が残す
            bool isWaitingForCiSettle = _isWaitingForCiSettle(pendingEvent);
            int startGeneration = _getReviewerStartGeneration(pendingEvent);
            if (!isWaitingForCiSettle)
            {
                if (!await _cleanupCoordinator.IsActionAllowedAsync(pendingEvent, CancellationToken.None))
                {
                    _pendingQueue.Remove(pendingEvent);
                    continue;
                }

                await _loggingService.WriteAsync(
                    $"[Auto] 保留していた {pendingEvent.PrCaption} の自動起動を再評価します（reason: {pendingEvent.Reason}）。");
            }

            // 待つ間の起動は、このイベントを保留から外している。評価すると保留へ戻る
            if (_getReviewerStartGeneration(pendingEvent) != startGeneration)
            {
                await LogSupersededAsync(pendingEvent);
                continue;
            }

            ReviewStartResult startResult = await _tryStartAutomaticallyAsync(pendingEvent);
            if (startResult.Status is ReviewStartStatus.SkippedBusy or ReviewStartStatus.SkippedAutoPaused)
            {
                // 保留したまま。後続の保留も同じ判定になるため、次の契機を待つ
                return null;
            }

            if (startResult.Status == ReviewStartStatus.SkippedCiPending)
            {
                // 保留したまま。CI の確定は PR ごとに決まるため、後続の PR は評価を続ける
                continue;
            }

            _pendingQueue.Remove(pendingEvent);
            if (startResult.IsStarted)
            {
                return new PendingReviewStartResult(pendingEvent, startResult);
            }
        }

        return null;
    }
}

/// <summary>
/// レビューイベント処理後に UI が反映する自動起動結果.
/// </summary>
internal sealed record ReviewEventProcessingResult(ReviewStartResult? StartResult)
{
    // 評価中に同じ PR が起動された場合は、起動済みのレビューに任せる。「レビューする」を促す通知は出さない
    public bool ShouldNotify => StartResult is not null && StartResult.Status != ReviewStartStatus.SkippedSuperseded;
}

/// <summary>
/// 保留から自動起動したイベントと、その起動結果（#339）.
/// </summary>
internal sealed record PendingReviewStartResult(ReviewEvent ReviewEvent, ReviewStartResult StartResult);
