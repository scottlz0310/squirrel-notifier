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

            // 候補はコンテナごとに 1 件（先頭の公開ポート）
            string port = mappings[0].Groups["port"].Value;
            string host = SelectReachableHost(mappings
                .Where(mapping => mapping.Groups["port"].Value == port)
                .Select(mapping => mapping.Groups["address"].Value)
                .ToList());
            candidates.Add($"http://{host}:{port}");
        }

        return candidates;
    }

    // 公開先の待受アドレスから、この PC で実際に到達できるホストを選ぶ。ループバックで届く
    // 割り当てがあればそれを使い（IPv4 を優先）、無ければ公開先のアドレスそのものを使う
    private static string SelectReachableHost(List<string> addresses)
    {
        if (addresses.Any(address => address is "" or "0.0.0.0" or GatewayDefaults.Host))
        {
            return GatewayDefaults.Host;
        }

        if (addresses.Any(address => address is "::" or "[::]" or "::1" or GatewayDefaults.Ipv6Host))
        {
            return GatewayDefaults.Ipv6Host;
        }

        string published = addresses[0];
        bool needsBrackets = published.Contains(':', StringComparison.Ordinal)
            && !published.StartsWith('[', StringComparison.Ordinal);
        return needsBrackets ? $"[{published}]" : published;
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
