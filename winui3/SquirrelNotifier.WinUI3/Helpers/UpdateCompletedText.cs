// <copyright file="UpdateCompletedText.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

namespace SquirrelNotifier.WinUI3.Helpers;

/// <summary>更新が終わって再起動したことを示す文言（#623）.</summary>
internal static class UpdateCompletedText
{
    public const string NotificationTitle = "更新が完了しました";

    /// <summary>通知の本文を返す.</summary>
    /// <param name="updatedFrom">更新の前の版。更新後の再起動ではない場合は <see langword="null"/>.</param>
    /// <param name="currentVersion">実行中の版.</param>
    /// <returns>本文。更新後の再起動ではない場合と、版が変わっていない場合（更新が適用されていない）は <see langword="null"/>.</returns>
    public static string? FormatMessage(string? updatedFrom, string currentVersion)
        => updatedFrom is null || updatedFrom == currentVersion
            ? null
            : $"バージョン {updatedFrom} から {currentVersion} に更新しました。";
}
