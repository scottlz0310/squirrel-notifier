// <copyright file="UpdateRestartPreparation.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using SquirrelNotifier.WinUI3.Helpers;
using SquirrelNotifier.WinUI3.Models;

namespace SquirrelNotifier.WinUI3.Services;

/// <summary>
/// 更新の適用の前に、受信を止めて保留中のレビューを保存する（#569）.
/// </summary>
/// <param name="host">アプリの他の部分への操作.</param>
/// <param name="currentVersionText">実行中の版。再起動した新版が、更新後の起動だと分かるように引数へ渡す.</param>
internal sealed class UpdateRestartPreparation(AppUpdateHost host, string currentVersionText) : IUpdateRestartPreparation
{
    private bool _wasSubscribing;

    public async Task<string> PrepareAsync()
    {
        _wasSubscribing = host.GetSubscriptionState() is SubscriptionState.Starting or SubscriptionState.Running or SubscriptionState.Error;
        bool wasWindowVisible = host.IsWindowVisible();

        // 受信を先に止め、適用が終わるまで開始させない。購読の子プロセスを残さず、保存の後に保留が増えないようにする
        await host.SuspendSubscriptionAsync();

        // PR の状態確認などの処理中のイベントは、まだ保留に入っていないため、合わせて引き継ぐ
        IReadOnlyList<ReviewEvent> pending = host.PendingReviews.Snapshot();
        host.CarryOver.Save([.. pending, .. host.GetProcessingReviews().Where(reviewEvent => !pending.Contains(reviewEvent))]);
        return UpdateRestartArguments.Build(wasWindowVisible, currentVersionText);
    }

    public Task RecoverAsync()
    {
        // 受信の復旧を先に行う。保存した分の削除に失敗しても、購読を止めたままにしない
        host.ResumeSubscription();
        if (_wasSubscribing)
        {
            host.StartSubscription();
        }

        // 保留と処理中のイベントはメモリに残っているため、保存した分は破棄する
        host.CarryOver.Discard();
        return Task.CompletedTask;
    }
}
