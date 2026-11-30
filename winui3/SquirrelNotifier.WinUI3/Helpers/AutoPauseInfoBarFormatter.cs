// <copyright file="AutoPauseInfoBarFormatter.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SquirrelNotifier.WinUI3.Models;
using SquirrelNotifier.WinUI3.Services;

namespace SquirrelNotifier.WinUI3.Helpers;

/// <summary>
/// Auto-Pause に関する文言（メイン画面と実行ウィンドウの InfoBar、起動を強行する確認ダイアログ。
/// #147 / #233）と表示要否を組み立てる。画面への代入は呼び出し側（code-behind）の責務とし、
/// ここでは表示すべき文言のみを返す.
/// </summary>
internal static class AutoPauseInfoBarFormatter
{
    // 判定と同じ閾値から組み立て、表示する解除条件が gate の動作とずれないようにする（#588）
    private static string ReleaseConditionText => string.Format(
        CultureInfo.CurrentCulture,
        "fresh なレートリミット情報で使用率 {0:0.#}% 未満を確認すると自動解除されます。",
        AutoPauseGate.PauseThresholdPercentage);

    /// <summary>
    /// Paused な agent がある間に表示する文言を返す.
    /// </summary>
    /// <param name="pausedLimits">Paused の根拠となった limit 一覧.</param>
    /// <returns>表示する文言。表示不要な場合は <see langword="null"/>.</returns>
    public static string? BuildPausedMessage(IReadOnlyList<AutoPausedLimit> pausedLimits)
    {
        ArgumentNullException.ThrowIfNull(pausedLimits);
        if (pausedLimits.Count == 0)
        {
            return null;
        }

        return string.Join(Environment.NewLine, pausedLimits.Select(paused => paused.BuildReasonText()))
            + Environment.NewLine
            + ReleaseConditionText;
    }

    /// <summary>
    /// 実行ウィンドウで、実行中の agent が Paused の間に表示する文言を返す.
    /// </summary>
    /// <param name="pausedLimits">Paused の根拠となった limit 一覧.</param>
    /// <param name="agentId">実行中の agent の rateLimitAgentId。解決できない場合は null.</param>
    /// <returns>表示する文言。表示不要な場合は <see langword="null"/>.</returns>
    public static string? BuildAgentPausedMessage(IReadOnlyList<AutoPausedLimit> pausedLimits, string? agentId)
    {
        ArgumentNullException.ThrowIfNull(pausedLimits);
        AutoPausedLimit? paused = pausedLimits.FirstOrDefault(limit => limit.AgentId == agentId);
        return paused is null ? null : $"{paused.BuildReasonText()}。{ReleaseConditionText}";
    }

    /// <summary>
    /// Paused 中の起動を 1 回だけ強行するかを確認するダイアログの本文を返す.
    /// </summary>
    /// <param name="pausedLimit">Paused の根拠となった limit.</param>
    /// <returns>ダイアログの本文.</returns>
    public static string BuildOverrideConfirmationMessage(AutoPausedLimit pausedLimit)
    {
        ArgumentNullException.ThrowIfNull(pausedLimit);
        return $"{pausedLimit.BuildReasonText()}\n\n"
            + $"新規エージェント起動を停止しています。{ReleaseConditionText}\n"
            + "「今回だけ起動を強行」を選ぶと Paused 状態を維持したままこの 1 回のみ起動します。";
    }

    /// <summary>
    /// rateLimitAgentId を解決できないスロットを知らせる文言を返す。該当スロットは Auto-Pause gate が
    /// NotApplicable を返し、危険水域でも新規起動を止めない。以前はこれが UI に一切出ず、
    /// 保護が外れたことに気づけなかった（#233）.
    /// </summary>
    /// <param name="reviewerRateLimitAgentId">reviewer スロットの rateLimitAgentId。解決できない場合は null.</param>
    /// <param name="reviewedRateLimitAgentId">reviewed スロットの rateLimitAgentId。解決できない場合は null.</param>
    /// <returns>表示する文言。両スロットとも対象内の場合は <see langword="null"/>.</returns>
    public static string? BuildNotApplicableMessage(string? reviewerRateLimitAgentId, string? reviewedRateLimitAgentId)
    {
        List<string> slotNames = [];
        if (reviewerRateLimitAgentId is null)
        {
            slotNames.Add("reviewer");
        }

        if (reviewedRateLimitAgentId is null)
        {
            slotNames.Add("reviewed");
        }

        if (slotNames.Count == 0)
        {
            return null;
        }

        // 対象外になるのは、プリセット ID でもコマンド名でも監視対象を解決できない場合である
        // （SettingsService.ResolveLauncherRateLimitAgentId）。列挙はカタログから作り、プリセットの追加に追従させる
        string presetCommands = string.Join(
            " / ",
            LauncherAgentCatalog.All
                .Where(preset => preset.RateLimitAgentId is not null)
                .Select(preset => preset.Command));

        return $"{string.Join("、", slotNames)} ランチャーは Auto-Pause の対象外です。"
            + "レートリミットが危険水域でも新規起動は停止されません。"
            + $"「カスタム」設定のコマンドが、プリセットのコマンド名（{presetCommands}）と一致しないためです。";
    }
}
