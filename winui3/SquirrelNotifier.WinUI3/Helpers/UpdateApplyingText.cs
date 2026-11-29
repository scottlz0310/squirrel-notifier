// <copyright file="UpdateApplyingText.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

namespace SquirrelNotifier.WinUI3.Helpers;

/// <summary>更新を適用していることを示す文言（#569）.</summary>
internal static class UpdateApplyingText
{
    public const string NotificationTitle = "更新を適用しています";

    public const string NotificationMessage = "完了すると自動で再起動します。適用中は、レビューの購読を止めます。";

    /// <summary>ツールチップと見出しに使う、適用中の表示.</summary>
    public const string Status = "更新を適用中";

    /// <summary>ウィンドウの見出しの、版の表示を返す.</summary>
    /// <param name="version">実行中の版.</param>
    /// <param name="isApplying">更新を適用中か.</param>
    /// <returns>版。適用中は、適用中であることを添える.</returns>
    public static string FormatHeader(string version, bool isApplying)
        => isApplying ? $"{version} - {Status}" : version;
}
