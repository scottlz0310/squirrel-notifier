// <copyright file="InstallConflictGuard.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

namespace SquirrelNotifier.WinUI3.Services;

/// <summary>
/// MSI 版と MSIX 版の併用を防ぐ（#569）。MSIX 版の導入は防げないため、起動時に MSI 版を見つけたら
/// 案内して終了する。MSI 版の導入は、MSIX 版があればインストーラーが中止する（Package.wxs）.
/// </summary>
internal static class InstallConflictGuard
{
    /// <summary>MSIX 版の表示名。MSI 版（Squirrel Notifier）と見分けるため、マニフェストと一致させる.</summary>
    internal const string MsixDisplayName = "Squirrel Notifier (MSIX)";

    /// <summary>Windows の「インストールされているアプリ」を開く URI.</summary>
    internal const string InstalledAppsUri = "ms-settings:appsfeatures";

    /// <summary>併用になる場合は案内して <see langword="true"/> を返す。呼び出し元は何も開始せずに終了する.</summary>
    /// <param name="hasPackageIdentity">実行中のプロセスが MSIX 版か.</param>
    /// <param name="isMsiInstalled">MSI 版が登録されているか。MSIX 版の場合だけ呼ぶ.</param>
    /// <param name="askToOpenInstalledApps">案内を表示し、アプリの一覧を開くことが選ばれたら <see langword="true"/>.</param>
    /// <param name="openUri">URI を開く.</param>
    /// <param name="log">ログに残す.</param>
    /// <returns>起動をやめる場合は <see langword="true"/>.</returns>
    public static bool ShouldExit(
        bool hasPackageIdentity,
        Func<bool> isMsiInstalled,
        Func<bool> askToOpenInstalledApps,
        Action<string> openUri,
        Action<string> log)
    {
        if (!hasPackageIdentity || !isMsiInstalled())
        {
            return false;
        }

        log("[WARN] MSI 版がインストールされているため、MSIX 版は起動せずに終了します。");
        if (askToOpenInstalledApps())
        {
            openUri(InstalledAppsUri);
        }

        return true;
    }
}
