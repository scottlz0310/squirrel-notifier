// <copyright file="UpdateApplyingText.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using SquirrelNotifier.WinUI3.Models;

namespace SquirrelNotifier.WinUI3.Helpers;

/// <summary>更新を適用していることを示す文言（#569）.</summary>
internal static class UpdateApplyingText
{
    public const string NotificationTitle = "更新を適用しています";

    public const string NotificationMessage = "完了すると自動で再起動します。適用中は、レビューの購読を止めます。";

    /// <summary>ツールチップと見出しに使う、適用の段階の表示を返す.</summary>
    /// <param name="stage">適用の段階.</param>
    /// <returns>表示。適用中ではない場合は <see langword="null"/>.</returns>
    public static string? FormatStatus(UpdateApplyStage stage) => stage switch
    {
        UpdateApplyStage.Downloading => "更新をダウンロード中",
        UpdateApplyStage.Registering => "更新を登録中",
        _ => null,
    };

    /// <summary>ウィンドウの見出しの、版の表示を返す.</summary>
    /// <param name="version">実行中の版.</param>
    /// <param name="stage">適用の段階.</param>
    /// <returns>版。適用中は、段階を添える.</returns>
    public static string FormatHeader(string version, UpdateApplyStage stage)
        => FormatStatus(stage) is { } status ? $"{version} - {status}" : version;
}
