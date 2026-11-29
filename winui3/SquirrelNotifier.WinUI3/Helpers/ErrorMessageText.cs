// <copyright file="ErrorMessageText.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

namespace SquirrelNotifier.WinUI3.Helpers;

/// <summary>利用者へ示すエラー文の整形.</summary>
internal static class ErrorMessageText
{
    /// <summary>
    /// 複数行のエラー文を 1 行にまとめ、同じ行の繰り返しを除く。
    /// Windows のパッケージ操作のエラーは、同じ文が空行を挟んで 2 回現れることがある（#569）.
    /// </summary>
    /// <param name="message">例外などから得たエラー文.</param>
    /// <returns>1 行の文.</returns>
    public static string Collapse(string message)
        => string.Join(
            " ",
            message.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.Ordinal));
}
