// <copyright file="DockerPortParserTests.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using FluentAssertions;
using SquirrelNotifier.WinUI3.Helpers;
using Xunit;

namespace SquirrelNotifier.WinUI3.Tests.Helpers;

public class DockerPortParserTests
{
    [Theory]
    [InlineData("0.0.0.0:8080->8080/tcp", "http://127.0.0.1:8080/mcp/thread-owl")]
    [InlineData("0.0.0.0:3000->3000/tcp", "http://127.0.0.1:3000/mcp/thread-owl")]
    [InlineData("127.0.0.1:8080->8080/tcp", "http://127.0.0.1:8080/mcp/thread-owl")]
    [InlineData("0.0.0.0:8080->8080/tcp, :::8080->8080/tcp", "http://127.0.0.1:8080/mcp/thread-owl")]
    [InlineData("[::]:8080->8080/tcp, 0.0.0.0:8080->8080/tcp", "http://127.0.0.1:8080/mcp/thread-owl")]
    [InlineData(":::8080->8080/tcp", "http://[::1]:8080/mcp/thread-owl")]
    [InlineData("[::]:8080->8080/tcp", "http://[::1]:8080/mcp/thread-owl")]
    [InlineData("::1:8080->8080/tcp", "http://[::1]:8080/mcp/thread-owl")]
    [InlineData("[::1]:8080->8080/tcp", "http://[::1]:8080/mcp/thread-owl")]
    [InlineData("0.0.0.0:9000->9000/tcp, :::8080->8080/tcp", "http://127.0.0.1:9000/mcp/thread-owl")]
    [InlineData(":::8080->8080/tcp, 0.0.0.0:9000->9000/tcp", "http://[::1]:8080/mcp/thread-owl")]
    [InlineData("127.0.0.2:8080->8080/tcp, [::1]:8080->8080/tcp", "http://[::1]:8080/mcp/thread-owl")]
    [InlineData("[::1]:8080->8080/tcp, 127.0.0.2:8080->8080/tcp", "http://[::1]:8080/mcp/thread-owl")]
    [InlineData("192.168.1.10:8080->8080/tcp, :::8080->8080/tcp", "http://[::1]:8080/mcp/thread-owl")]
    [InlineData("127.0.0.2:8080->8080/tcp, 127.0.0.1:8080->8080/tcp", "http://127.0.0.1:8080/mcp/thread-owl")]
    [InlineData("127.0.0.2:8080->8080/tcp", "http://127.0.0.2:8080/mcp/thread-owl")]
    [InlineData("192.168.1.10:9000->9000/tcp, 127.0.0.1:8080->8080/tcp", "http://127.0.0.1:8080/mcp/thread-owl")]
    public void ParseGatewayUrls_SinglePort_ReturnsCorrectUrl(string dockerPsOutput, string expectedUrl)
    {
        IReadOnlyList<string> result = DockerPortParser.ParseGatewayUrls(dockerPsOutput);

        result.Should().ContainSingle().Which.Should().Be(expectedUrl);
    }

    // ループバック以外への http の候補は、認証トークンが平文でネットワークを流れる経路になる
    [Theory]
    [InlineData("192.168.1.10:8080->8080/tcp")]
    [InlineData("10.0.0.5:8080->8080/tcp")]
    [InlineData("[fd00::5]:8080->8080/tcp")]
    [InlineData("fd00::5:8080->8080/tcp")]
    [InlineData("192.168.1.10:8080->8080/tcp, [fd00::5]:8080->8080/tcp")]
    [InlineData("gateway.example:8080->8080/tcp")]
    public void ParseGatewayUrls_NonLoopbackOnly_ReturnsNoCandidate(string dockerPsOutput)
    {
        DockerPortParser.ParseGatewayUrls(dockerPsOutput).Should().BeEmpty();
        DockerPortParser.HasPublishedPorts(dockerPsOutput).Should().BeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("8080/tcp")]
    public void HasPublishedPorts_ShouldBeFalse_WhenNothingIsPublished(string dockerPsOutput)
    {
        DockerPortParser.HasPublishedPorts(dockerPsOutput).Should().BeFalse();
    }

    [Fact]
    public void ParseGatewayUrls_StandardContainer_MatchesTheDefaultGatewayUrl()
    {
        IReadOnlyList<string> result = DockerPortParser.ParseGatewayUrls("0.0.0.0:8080->8080/tcp");

        // 既定の構成では、自動設定の結果が設定の既定値と一致する
        result.Should().ContainSingle().Which.Should().Be(GatewayDefaults.Url);
    }

    [Fact]
    public void ParseGatewayUrls_MultipleContainerLines_ReturnsAllUrls()
    {
        string dockerPsOutput = "0.0.0.0:8080->8080/tcp\n0.0.0.0:8081->8080/tcp";

        IReadOnlyList<string> result = DockerPortParser.ParseGatewayUrls(dockerPsOutput);

        result.Should().HaveCount(2);
        result.Should().Contain("http://127.0.0.1:8080/mcp/thread-owl");
        result.Should().Contain("http://127.0.0.1:8081/mcp/thread-owl");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("no port mapping here")]
    [InlineData("8080/tcp")]
    public void ParseGatewayUrls_NoMatchingPorts_ReturnsEmpty(string dockerPsOutput)
    {
        IReadOnlyList<string> result = DockerPortParser.ParseGatewayUrls(dockerPsOutput);

        result.Should().BeEmpty();
    }

    [Fact]
    public void ParseGatewayUrls_DefaultRoute_IsThreadOwlMcpRoute()
    {
        GatewayDefaults.McpRoute.Should().Be("/mcp/thread-owl");
    }

    [Fact]
    public void ParseGatewayUrls_CustomRoute_AppendsCorrectly()
    {
        string dockerPsOutput = "0.0.0.0:8080->8080/tcp";

        IReadOnlyList<string> result = DockerPortParser.ParseGatewayUrls(dockerPsOutput, "/mcp/custom-service");

        result.Should().ContainSingle().Which.Should().Be("http://127.0.0.1:8080/mcp/custom-service");
    }

    [Theory]
    [InlineData("0.0.0.0:8080->8080/tcp", "http://127.0.0.1:8080")]
    [InlineData(":::3000->3000/tcp", "http://[::1]:3000")]
    public void ParseGatewayBaseUrls_SinglePort_ReturnsBaseWithoutRoute(string dockerPsOutput, string expected)
    {
        IReadOnlyList<string> result = DockerPortParser.ParseGatewayBaseUrls(dockerPsOutput);

        result.Should().ContainSingle().Which.Should().Be(expected);
    }

    [Fact]
    public void ParseGatewayBaseUrls_MultipleContainerLines_ReturnsAllBaseUrls()
    {
        string dockerPsOutput = "0.0.0.0:8080->8080/tcp\n0.0.0.0:8081->8080/tcp";

        IReadOnlyList<string> result = DockerPortParser.ParseGatewayBaseUrls(dockerPsOutput);

        result.Should().HaveCount(2);
        result.Should().Contain("http://127.0.0.1:8080");
        result.Should().Contain("http://127.0.0.1:8081");
    }

    [Theory]
    [InlineData("http://localhost:8080", "/mcp/thread-owl", "http://localhost:8080/mcp/thread-owl")]
    [InlineData("http://localhost:8080", "mcp/thread-owl", "http://localhost:8080/mcp/thread-owl")] // 先頭スラッシュ補完
    [InlineData("http://localhost:8080", "/mcp/thread-owl/", "http://localhost:8080/mcp/thread-owl")] // 末尾スラッシュ除去
    [InlineData("http://localhost:8080/", "/mcp/thread-owl", "http://localhost:8080/mcp/thread-owl")] // base 末尾スラッシュ除去
    [InlineData("http://localhost:8080", "  /mcp/thread-owl  ", "http://localhost:8080/mcp/thread-owl")] // 前後空白除去
    [InlineData("http://localhost:8080", "", "http://localhost:8080")] // 空 route は base のみ
    [InlineData("http://localhost:8080", "   ", "http://localhost:8080")] // 空白のみ route は base のみ
    [InlineData("http://localhost:8080", "/", "http://localhost:8080")] // ルートのみ route は base のみ
    [InlineData("http://localhost:8080", null, "http://localhost:8080")] // null route は base のみ
    public void CombineRoute_NormalizesAndCombines(string baseUrl, string? route, string expected)
    {
        DockerPortParser.CombineRoute(baseUrl, route).Should().Be(expected);
    }
}
