// <copyright file="UpdateAvailabilityText.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

namespace SquirrelNotifier.WinUI3.Helpers;

/// <summary>新しい版があることをトレイで示す文言（#569）.</summary>
internal static class UpdateAvailabilityText
{
    /// <summary>ツールチップとメニュー項目に使う文言を返す.</summary>
    /// <param name="version">新しい版.</param>
    /// <returns>文言.</returns>
    public static string Format(string version) => $"更新があります（{version}）";
}
