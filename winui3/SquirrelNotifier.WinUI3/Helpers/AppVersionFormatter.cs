// <copyright file="AppVersionFormatter.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

namespace SquirrelNotifier.WinUI3.Helpers;

/// <summary>画面・通知・記録に出す版の表記を決める.</summary>
internal static class AppVersionFormatter
{
    /// <summary>
    /// GitHub のリリースタグと同じ 3 桁にする。4 桁目が 0 でない版は省略しない.
    /// </summary>
    /// <param name="version">パッケージ、アセンブリ、またはリリースの版.</param>
    /// <returns>表示に使う版.</returns>
    public static Version ToDisplayVersion(Version version)
    {
        ArgumentNullException.ThrowIfNull(version);
        return version.Revision == 0 ? new Version(version.Major, version.Minor, version.Build) : version;
    }

    /// <summary>表示に使う版の文字列を返す.</summary>
    /// <param name="version">パッケージ、アセンブリ、またはリリースの版.</param>
    /// <returns>版の文字列.</returns>
    public static string Format(Version version) => ToDisplayVersion(version).ToString();
}
