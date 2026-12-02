// <copyright file="UpdateWaitingText.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

namespace SquirrelNotifier.WinUI3.Helpers;

/// <summary>更新の適用を待っている理由を示す文言（#623）.</summary>
internal static class UpdateWaitingText
{
    public const string Title = "更新の適用を待っています";

    /// <summary>待つ理由に応じた本文を返す.</summary>
    /// <param name="isReviewActive">レビューの起動処理中または実行中か.</param>
    /// <param name="uptimeRemaining">起動からの待機の残り時間。待機が済んでいる場合は 0.</param>
    /// <param name="minimumUptime">適用に必要な、起動からの経過時間.</param>
    /// <returns>本文.</returns>
    public static string Format(bool isReviewActive, TimeSpan uptimeRemaining, TimeSpan minimumUptime)
    {
        bool waitsForUptime = uptimeRemaining > TimeSpan.Zero;
        int minimumSeconds = (int)Math.Ceiling(minimumUptime.TotalSeconds);
        int remainingSeconds = (int)Math.Ceiling(uptimeRemaining.TotalSeconds);

        // 起動からの待機は、Windows が起動して間もないアプリを再起動しないために設けている
        string reason = (isReviewActive, waitsForUptime) switch
        {
            (true, true) => $"実行中のレビューがなくなり、かつ、アプリの起動から {minimumSeconds} 秒がたったら（あと約 {remainingSeconds} 秒）、更新して再起動します。起動して間もないアプリは、Windows が再起動しないためです。",
            (false, true) => $"アプリの起動から {minimumSeconds} 秒がたつまで（あと約 {remainingSeconds} 秒）待ってから、更新して再起動します。起動して間もないアプリは、Windows が再起動しないためです。",
            _ => "実行中のレビューがなくなったら、更新して再起動します。",
        };
        return $"{reason}それまで新しいレビューは開始しません。";
    }
}
