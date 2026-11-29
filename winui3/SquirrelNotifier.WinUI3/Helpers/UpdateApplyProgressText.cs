// <copyright file="UpdateApplyProgressText.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

namespace SquirrelNotifier.WinUI3.Helpers;

/// <summary>更新を適用していることを示す文言（#569）.</summary>
internal static class UpdateApplyProgressText
{
    public const string NotificationTitle = "更新を適用しています";

    public const string NotificationMessage = "完了すると自動で再起動します。適用中は、レビューの購読を止めます。";

    /// <summary>ツールチップと見出しに使う、進捗の文言を返す.</summary>
    /// <param name="percent">Windows が返す進捗（0 から 100）.</param>
    /// <returns>文言.</returns>
    public static string Format(int percent) => $"更新を適用中（{percent}%）";

    /// <summary>ウィンドウの見出しの、版の表示を返す.</summary>
    /// <param name="version">実行中の版.</param>
    /// <param name="percent">適用中の進捗。適用していない場合は <see langword="null"/>.</param>
    /// <returns>版。適用中は進捗を添える.</returns>
    public static string FormatHeader(string version, int? percent)
        => percent is int value ? $"{version} - {Format(value)}" : version;
}
