using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Ai.Tools;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

namespace MudAdmin.UnitTests.Ai.Tools;

/// <summary>
/// 远程文件解析安全边界（docs/需求说明-05-AI.md FR-5）：
/// 开关关闭、仅 HTTPS、域名白名单、内网/回环地址拦截；这些分支不发起真实网络请求。
/// </summary>
public sealed class AiRemoteFileParserTests
{
    private static readonly string[] SupportedExtensions = [".txt", ".md", ".pdf"];

    private static AiRemoteFileParser Build(AiRemoteFileOptions options,
        IDocumentTextExtractor? extractor = null)
    {
        var monitor = Substitute.For<IOptionsMonitor<AiOptions>>();
        monitor.CurrentValue.Returns(new AiOptions { RemoteFile = options });
        var textExtractor = extractor ?? Substitute.For<IDocumentTextExtractor>();
        textExtractor.SupportedExtensions.Returns(SupportedExtensions);
        return new AiRemoteFileParser(textExtractor, monitor, NullLogger<AiRemoteFileParser>.Instance);
    }

    [Fact]
    public async Task 关闭时返回未启用且Enabled为false()
    {
        var parser = Build(new AiRemoteFileOptions { Enabled = false });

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
        var parser = Build(new AiRemoteFileOptions
        {
            Enabled = true,
            AllowedDomains = ["example.com"]
        });

        var result = await parser.ParseAsync(new AiRemoteFileParseRequest(url));

        Assert.False(result.Success);
        Assert.Contains("https", result.Error);
    }

    [Fact]
    public async Task 未配置白名单时任何域名都应拒绝()
    {
        var parser = Build(new AiRemoteFileOptions { Enabled = true, AllowedDomains = [] });

        var result = await parser.ParseAsync(new AiRemoteFileParseRequest("https://example.com/a.txt"));

        Assert.False(result.Success);
        Assert.Contains("白名单", result.Error);
    }

    [Fact]
    public async Task 白名单外域名应拒绝()
    {
        var parser = Build(new AiRemoteFileOptions
        {
            Enabled = true,
            AllowedDomains = ["trusted.example"]
        });

        var result = await parser.ParseAsync(new AiRemoteFileParseRequest("https://evil.example/a.txt"));

        Assert.False(result.Success);
        Assert.Contains("白名单", result.Error);
    }

    [Fact]
    public async Task 命中白名单但解析到回环地址应拒绝()
    {
        var parser = Build(new AiRemoteFileOptions
        {
            Enabled = true,
            AllowedDomains = ["127.0.0.1"]
        });

        var result = await parser.ParseAsync(new AiRemoteFileParseRequest("https://127.0.0.1/a.txt"));

        Assert.False(result.Success);
        Assert.Contains("内网", result.Error);
    }

    [Fact]
    public async Task 失败JSON只包含用户可读错误()
    {
        var parser = Build(new AiRemoteFileOptions { Enabled = false });

        var json = await parser.ParseJsonAsync("https://example.com/a.txt", null);

        Assert.Contains("\"error\"", json);
        Assert.DoesNotContain("\"text\"", json);
    }
}
