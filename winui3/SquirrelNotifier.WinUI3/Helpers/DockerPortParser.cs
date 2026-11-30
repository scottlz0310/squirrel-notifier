// <copyright file="DockerPortParser.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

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
            MatchCollection mappings = _portMappingRegex.Matches(line);
            if (mappings.Count == 0)
            {
                continue;
            }

            // 候補はコンテナごとに 1 件（先頭の公開ポート）。そのポートが IPv4 でも公開されていれば
            // IPv4 を使い、IPv6 だけの場合は IPv4 では接続できないため IPv6 を使う
            string port = mappings[0].Groups["port"].Value;
            bool publishedOnIpv4 = mappings.Any(mapping =>
                mapping.Groups["port"].Value == port
                && !mapping.Groups["address"].Value.Contains(':', StringComparison.Ordinal));
            string host = publishedOnIpv4 ? GatewayDefaults.Host : GatewayDefaults.Ipv6Host;
            candidates.Add($"http://{host}:{port}");
        }

        return candidates;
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
