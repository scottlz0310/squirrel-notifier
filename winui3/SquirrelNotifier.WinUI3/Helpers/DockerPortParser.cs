// <copyright file="DockerPortParser.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace SquirrelNotifier.WinUI3.Helpers;

internal static class DockerPortParser
{
    // address は公開先の待受アドレス。IPv6 はコロンを含むため、ポート番号の直前のコロンまでを取る
    private static readonly Regex _portMappingRegex = new(
        @"(?<address>[^\s,]*):(?<port>\d+)->\d+/tcp",
        RegexOptions.Compiled);

    // docker ps のポートマッピングから route を含まない base URL（http://<ループバックアドレス>:PORT）の一覧を返す。
    // route は呼び出し側で CombineRoute を用いて付与する。
    internal static IReadOnlyList<string> ParseGatewayBaseUrls(string dockerPsOutput)
    {
        var candidates = new List<string>();
        foreach (string line in dockerPsOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            // 候補はコンテナごとに 1 件（ループバックで届く最初の公開ポート）
            foreach (IGrouping<string, Match> port in _portMappingRegex.Matches(line)
                .GroupBy(mapping => mapping.Groups["port"].Value))
            {
                string? host = SelectLoopbackHost(port.Select(mapping => mapping.Groups["address"].Value).ToList());
                if (host is not null)
                {
                    candidates.Add($"http://{host}:{port.Key}");
                    break;
                }
            }
        }

        return candidates;
    }

    // ループバックで届くかにかかわらず、公開されたポートがあるかを返す
    internal static bool HasPublishedPorts(string dockerPsOutput) => _portMappingRegex.IsMatch(dockerPsOutput);

    // この PC 内で届くホストを返す（IPv4 を優先）。ループバックで届かない公開先は候補にしない。
    // 自動設定の URL は http のため、外へ向けると認証トークンが平文でネットワークを流れる
    private static string? SelectLoopbackHost(List<string> addresses)
    {
        if (addresses.Any(address => address is "" or "0.0.0.0" or GatewayDefaults.Host))
        {
            return GatewayDefaults.Host;
        }

        if (addresses.Any(address => address is "::" or "[::]" or "::1" or GatewayDefaults.Ipv6Host))
        {
            return GatewayDefaults.Ipv6Host;
        }

        // 127.0.0.2 などの、ほかの IPv4 ループバック
        return addresses.FirstOrDefault(address => IPAddress.TryParse(address, out IPAddress? parsed)
            && parsed.AddressFamily == AddressFamily.InterNetwork
            && IPAddress.IsLoopback(parsed));
    }

    // base URL に MCP route パスを正規化して結合する。
    // route が空の場合は base をそのまま返す。先頭スラッシュの補完・余分なスラッシュの除去を行う。
    internal static string CombineRoute(string baseUrl, string? route)
    {
        string trimmedBase = baseUrl.TrimEnd('/');
        string trimmedRoute = (route ?? string.Empty).Trim();
        if (trimmedRoute.Length == 0)
        {
            return trimmedBase;
        }

        if (!trimmedRoute.StartsWith('/', StringComparison.Ordinal))
        {
            trimmedRoute = "/" + trimmedRoute;
        }

        trimmedRoute = trimmedRoute.TrimEnd('/');
        return trimmedRoute.Length == 0 ? trimmedBase : trimmedBase + trimmedRoute;
    }

    // docker ps のポートマッピングから route を付与した Gateway URL の一覧を返す。
    internal static IReadOnlyList<string> ParseGatewayUrls(string dockerPsOutput, string mcpRoute = GatewayDefaults.McpRoute)
    {
        var result = new List<string>();
        foreach (string baseUrl in ParseGatewayBaseUrls(dockerPsOutput))
        {
            result.Add(CombineRoute(baseUrl, mcpRoute));
        }

        return result;
    }
}
