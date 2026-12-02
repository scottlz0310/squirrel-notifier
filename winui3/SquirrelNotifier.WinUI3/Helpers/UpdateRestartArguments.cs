// <copyright file="UpdateRestartArguments.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

namespace SquirrelNotifier.WinUI3.Helpers;

/// <summary>
/// 更新の適用で終了させられた後に、Windows が再起動するプロセスへ渡す引数（#623）.
/// 引数は再起動したプロセスだけに届くため、更新後の起動かどうかを、状態のファイルなしで区別できる.
/// </summary>
internal static class UpdateRestartArguments
{
    private const string _updatedFromPrefix = "--updated-from=";

    /// <summary>再起動するプロセスに渡す引数を組み立てる.</summary>
    /// <param name="wasWindowVisible">適用の前にウィンドウが表示されていたか。表示されていなければトレイに常駐させる.</param>
    /// <param name="currentVersion">更新の前の版（実行中の版）.</param>
    /// <returns>引数。空白で区切る.</returns>
    public static string Build(bool wasWindowVisible, string currentVersion)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(currentVersion);
        string updatedFrom = _updatedFromPrefix + currentVersion;
        return wasWindowVisible ? updatedFrom : $"--tray {updatedFrom}";
    }

    /// <summary>更新の前の版を、起動引数から取り出す.</summary>
    /// <param name="commandLineArgs">プロセスのコマンドライン引数.</param>
    /// <returns>更新の前の版。更新後の再起動ではない場合は <see langword="null"/>.</returns>
    public static string? GetUpdatedFrom(IReadOnlyCollection<string> commandLineArgs)
    {
        ArgumentNullException.ThrowIfNull(commandLineArgs);
        string? argument = commandLineArgs.FirstOrDefault(arg => arg.StartsWith(_updatedFromPrefix, StringComparison.Ordinal));
        string? version = argument?[_updatedFromPrefix.Length..];
        return string.IsNullOrEmpty(version) ? null : version;
    }
}
