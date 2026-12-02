// <copyright file="TrayAppearanceCoordinator.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using SquirrelNotifier.WinUI3.Helpers;
using SquirrelNotifier.WinUI3.Models;

namespace SquirrelNotifier.WinUI3.Services;

/// <summary>
/// 購読状態と更新の有無から、トレイアイコンとツールチップを決める（#569）。
/// トレイ通知は数秒で消えて通知センターに残らないため、新しい版がある間は印を付ける.
/// </summary>
/// <remarks>状態を持つため、UI スレッドからの利用を前提とする.</remarks>
/// <param name="updateIcon">アイコンのファイル名の反映先.</param>
/// <param name="updateTooltip">ツールチップの反映先.</param>
internal sealed class TrayAppearanceCoordinator(Action<string> updateIcon, Action<string> updateTooltip)
{
    private string _iconFileName = SubscriptionStateCoordinator.NormalIconFileName;
    private string _tooltip = SubscriptionStateCoordinator.ApplicationTitle;
    private string? _availableVersion;
    private UpdateApplyStage _applyStage;

    public void ApplySubscription(string iconFileName, string tooltip)
    {
        _iconFileName = iconFileName;
        _tooltip = tooltip;
        Render();
    }

    public void ApplyAvailableVersion(string? version)
    {
        _availableVersion = version;
        Render();
    }

    /// <summary>更新の適用の段階を反映する.</summary>
    /// <param name="stage">適用の段階。適用中ではない場合は <see cref="UpdateApplyStage.Idle"/>.</param>
    public void ApplyUpdateInProgress(UpdateApplyStage stage)
    {
        _applyStage = stage;
        Render();
    }

    private void Render()
    {
        updateIcon(_availableVersion is null
            ? _iconFileName
            : $"{Path.GetFileNameWithoutExtension(_iconFileName)}-update.ico");

        string? update = UpdateApplyingText.FormatStatus(_applyStage)
            ?? (_availableVersion is null ? null : UpdateAvailabilityText.Format(_availableVersion));

        // ツールチップは長いと末尾が切れるため、エラーの内容より前に置く
        string title = SubscriptionStateCoordinator.ApplicationTitle;
        updateTooltip(update is null ? _tooltip : $"{title} - {update}{_tooltip[title.Length..]}");
    }
}
