// <copyright file="GatewayDefaults.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

namespace SquirrelNotifier.WinUI3.Helpers;

/// <summary>
/// mcp-gateway の接続先の既定値。設定の既定値、入力欄の例、コンテナからの自動設定で共有する（#589）.
/// </summary>
internal static class GatewayDefaults
{
    // localhost は ::1 に先に解決され、gateway が IPv4 だけで待ち受ける構成では .NET の接続が
    // 遅れるため、IPv4 のループバックアドレスを指定する
    public const string Host = "127.0.0.1";

    /// <summary>IPv6 だけで公開された gateway へ接続する場合のホスト.</summary>
    public const string Ipv6Host = "[::1]";

    /// <summary>購読する MCP の route パス.</summary>
    public const string McpRoute = "/mcp/thread-owl";

    /// <summary>mcp-gateway の既定構成（Mcp-Docker）に接続する URL.</summary>
    public const string Url = "http://" + Host + ":8080" + McpRoute;
}
