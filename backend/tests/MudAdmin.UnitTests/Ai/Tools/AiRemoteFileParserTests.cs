using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.AI.Tools;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Infrastructure.Abstractions.Http;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

namespace MudAdmin.UnitTests.Ai.Tools;

/// <summary>
/// 远程文件解析安全边界（docs/需求说明-05-AI.md）：
/// 出站策略关闭（Disabled 即能力关闭）、仅 HTTPS、域名白名单、内网/回环地址拦截；
/// 这些分支不发起真实网络请求。
/// </summary>
public sealed class AiRemoteFileParserTests
{
    private static readonly string[] SupportedExtensions = [".txt", ".md", ".pdf"];

    private static AiRemoteFileParser Build(OutboundTargetOptions policy,
        IDocumentTextExtractor? extractor = null)
    {
        var options = Substitute.For<IOptionsMonitor<AiOptions>>();
        options.CurrentValue.Returns(new AiOptions());
        var outbound = Substitute.For<IOptionsMonitor<OutboundPolicyOptions>>();
        outbound.CurrentValue.Returns(new OutboundPolicyOptions { AiRemoteFile = policy });
        var textExtractor = extractor ?? Substitute.For<IDocumentTextExtractor>();
        textExtractor.SupportedExtensions.Returns(SupportedExtensions);
        return new AiRemoteFileParser(textExtractor, options,
            Substitute.For<IOutboundHttpClient>(), outbound, NullLogger<AiRemoteFileParser>.Instance);
    }

    [Fact]
    public async Task 关闭时返回未启用且Enabled为false()
    {
        var parser = Build(new OutboundTargetOptions { Mode = OutboundMode.Disabled });

        Assert.False(parser.Enabled);
        var result = await parser.ParseAsync(new AiRemoteFileParseRequest("https://example.com/a.txt"));
        Assert.False(result.Success);
        Assert.Contains("未启用", result.Error);
    }

    [Theory]
    [InlineData("http://example.com/a.txt")]
    [InlineData("ftp://example.com/a.txt")]
    [InlineData("not-a-url")]
    public async Task 非HTTPS地址应拒绝(string url)
    {
        var parser = Build(new OutboundTargetOptions
        {
            Mode = OutboundMode.AllowList,
            AllowedHosts = ["example.com"]
        });

        var result = await parser.ParseAsync(new AiRemoteFileParseRequest(url));

        Assert.False(result.Success);
        Assert.Contains("https", result.Error);
    }

    [Fact]
    public async Task 白名单模式未配置白名单时任何域名都应拒绝()
    {
        var parser = Build(new OutboundTargetOptions { Mode = OutboundMode.AllowList, AllowedHosts = [] });

        var result = await parser.ParseAsync(new AiRemoteFileParseRequest("https://example.com/a.txt"));

        Assert.False(result.Success);
        Assert.Contains("白名单", result.Error);
    }

    [Fact]
    public async Task 白名单外域名应拒绝()
    {
        var parser = Build(new OutboundTargetOptions
        {
            Mode = OutboundMode.AllowList,
            AllowedHosts = ["trusted.example"]
        });

        var result = await parser.ParseAsync(new AiRemoteFileParseRequest("https://evil.example/a.txt"));

        Assert.False(result.Success);
        Assert.Contains("白名单", result.Error);
    }

    [Fact]
    public async Task 命中白名单但解析到内网地址应拒绝()
    {
        var parser = Build(new OutboundTargetOptions
        {
            Mode = OutboundMode.AllowList,
            AllowedHosts = ["10.0.0.1"]
        });

        var result = await parser.ParseAsync(new AiRemoteFileParseRequest("https://10.0.0.1/a.txt"));

        Assert.False(result.Success);
        Assert.Contains("内网", result.Error);
    }

    [Fact]
    public async Task 失败JSON只包含用户可读错误()
    {
        var parser = Build(new OutboundTargetOptions { Mode = OutboundMode.Disabled });

        var json = await parser.ParseJsonAsync("https://example.com/a.txt", null);

        Assert.Contains("\"error\"", json);
        Assert.DoesNotContain("\"text\"", json);
    }
}
