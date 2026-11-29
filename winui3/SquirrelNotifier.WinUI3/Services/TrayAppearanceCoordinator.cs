// <copyright file="TrayAppearanceCoordinator.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using SquirrelNotifier.WinUI3.Helpers;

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

    private void Render()
    {
        if (_availableVersion is null)
        {
            updateIcon(_iconFileName);
            updateTooltip(_tooltip);
            return;
        }

        updateIcon($"{Path.GetFileNameWithoutExtension(_iconFileName)}-update.ico");

        // ツールチップは長いと末尾が切れるため、エラーの内容より前に置く
        string title = SubscriptionStateCoordinator.ApplicationTitle;
        updateTooltip($"{title} - {UpdateAvailabilityText.Format(_availableVersion)}{_tooltip[title.Length..]}");
    }
}
