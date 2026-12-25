using System.Net;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.AI.Information;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Infrastructure.Abstractions.Http;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Ai.Information;

/// <summary>
/// HTTP Web 搜索/抓取端口：双闸门、解析兼容、topN 收敛、抓取截断与错误信封。
/// 全部使用假 <see cref="HttpMessageHandler"/>，不触真实网络；公网校验用例用公网 IPv4 字面量。
/// </summary>
public sealed class HttpAiWebSearchProviderTests
{
    private const string PublicHost = "93.184.216.34";

    [Fact]
    public async Task 能力未启用时不发出任何请求()
    {
        var handler = new FakeHandler((_, _) => throw new InvalidOperationException("不应发请求"));
        var provider = CreateProvider(handler,
            new AiWebSearchOptions { Enabled = false, Endpoint = $"https://{PublicHost}/search" },
            Outbound(OutboundMode.PublicOnly));

        var response = await provider.SearchAsync("q", 5);

        Assert.Equal("Web 搜索未启用（Ai:WebSearch:Enabled=false）", response.Error);
        Assert.Empty(response.Hits);
        Assert.Equal(0, handler.Count);
    }

    [Fact]
    public async Task 端点为空时返回可读错误且不出站()
    {
        var handler = new FakeHandler((_, _) => throw new InvalidOperationException("不应发请求"));
        var provider = CreateProvider(handler,
            new AiWebSearchOptions { Enabled = true, Endpoint = "" },
            Outbound(OutboundMode.PublicOnly));

        var response = await provider.SearchAsync("q", 5);

        Assert.Contains("未配置端点", response.Error);
        Assert.Equal(0, handler.Count);
    }

    [Theory]
    [InlineData(OutboundMode.Disabled)]
    [InlineData(OutboundMode.AllowList)]
    public async Task 出站策略拒绝时不发出请求(OutboundMode mode)
    {
        var handler = new FakeHandler((_, _) => throw new InvalidOperationException("不应发请求"));
        var policy = Outbound(mode, mode == OutboundMode.AllowList ? ["api.example.com"] : []);
        var provider = CreateProvider(handler,
            new AiWebSearchOptions { Enabled = true, Endpoint = $"https://{PublicHost}/search" },
            policy);

        var response = await provider.SearchAsync("q", 5);

        Assert.NotNull(response.Error);
        Assert.Empty(response.Hits);
        Assert.Equal(0, handler.Count);
        if (mode == OutboundMode.Disabled)
        {
            Assert.Contains("出站已禁用", response.Error);
        }
        else
        {
            Assert.Contains("不在白名单内", response.Error);
        }
    }

    [Fact]
    public async Task 公网模式拒绝回环地址防SSRF()
    {
        var handler = new FakeHandler((_, _) => throw new InvalidOperationException("不应发请求"));
        var provider = CreateProvider(handler,
            new AiWebSearchOptions { Enabled = true, Endpoint = "http://127.0.0.1:5000/search" },
            Outbound(OutboundMode.PublicOnly));

        var response = await provider.SearchAsync("q", 5);

        Assert.Contains("禁止访问本机", response.Error);
        Assert.Equal(0, handler.Count);
    }

    [Fact]
    public async Task 白名单命中时按别名解析并收敛topN()
    {
        var handler = new FakeHandler((_, _) => Response("""
            {"hits":[{"name":"标题甲","link":"https://a.test/1","content":"摘要一"},{"title":"乙","url":"https://b.test/2","snippet":"摘要二"}]}
            """));
        var options = new AiWebSearchOptions
        {
            Enabled = true,
            Endpoint = $"https://{PublicHost}:8443/search",
            MaxResults = 3
        };
        var provider = CreateProvider(handler, options, Outbound(OutboundMode.AllowList, [PublicHost]));

        var response = await provider.SearchAsync("问题", 99);

        Assert.Null(response.Error);
        Assert.Equal(2, response.Hits.Count);
        Assert.Equal("标题甲", response.Hits[0].Title);
        Assert.Equal("https://a.test/1", response.Hits[0].Url);
        Assert.Equal("摘要一", response.Hits[0].Snippet);
        Assert.Equal("乙", response.Hits[1].Title);

        Assert.NotNull(handler.LastUri);
        Assert.StartsWith($"https://{PublicHost}:8443/search?", handler.LastUri!.AbsoluteUri);
        Assert.Contains("query=%E9%97%AE%E9%A2%98", handler.LastUri.AbsoluteUri);
        Assert.Contains("topN=3", handler.LastUri.AbsoluteUri);
    }

    [Fact]
    public async Task 裸数组响应同样可解析()
    {
        var handler = new FakeHandler((_, _) => Response("""[{"title":"裸","url":"https://c.test","snippet":"内容"}]"""));
        var provider = CreateProvider(handler,
            new AiWebSearchOptions { Enabled = true, Endpoint = $"https://{PublicHost}/search" },
            Outbound(OutboundMode.PublicOnly));

        var response = await provider.SearchAsync("q", 1);

        Assert.Null(response.Error);
        var hit = Assert.Single(response.Hits);
        Assert.Equal("裸", hit.Title);
        Assert.Equal("https://c.test", hit.Url);
        Assert.Equal("内容", hit.Snippet);
    }

    [Fact]
    public async Task 上游404视为无结果而非错误()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)));
        var provider = CreateProvider(handler,
            new AiWebSearchOptions { Enabled = true, Endpoint = $"https://{PublicHost}/search" },
            Outbound(OutboundMode.PublicOnly));

        var response = await provider.SearchAsync("q", 1);

        Assert.Null(response.Error);
        Assert.Empty(response.Hits);
    }

    [Fact]
    public async Task 上游5xx回错误信封且不泄露上游细节()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)));
        var provider = CreateProvider(handler,
            new AiWebSearchOptions { Enabled = true, Endpoint = $"https://{PublicHost}/search" },
            Outbound(OutboundMode.PublicOnly));

        var response = await provider.SearchAsync("q", 1);

        Assert.Equal("Web 搜索调用失败，请稍后重试或改用其他检索方式", response.Error);
        Assert.Empty(response.Hits);
    }

    [Fact]
    public async Task 非法抓取地址直接拒绝()
    {
        var handler = new FakeHandler((_, _) => throw new InvalidOperationException("不应发请求"));
        var provider = CreateProvider(handler,
            new AiWebSearchOptions { Enabled = true, Endpoint = $"https://{PublicHost}/search" },
            Outbound(OutboundMode.PublicOnly));

        var response = await provider.FetchAsync("ftp://example.com/a");

        Assert.Equal("抓取地址必须是绝对 http/https URL", response.Error);
        Assert.Equal(0, handler.Count);
    }

    [Fact]
    public async Task 抓取成功返回标题与正文()
    {
        var handler = new FakeHandler((_, _) => Response("<html><body>正文</body></html>"));
        var provider = CreateProvider(handler,
            new AiWebSearchOptions { Enabled = true, Endpoint = $"https://{PublicHost}/search" },
            Outbound(OutboundMode.PublicOnly));

        var response = await provider.FetchAsync($"https://{PublicHost}/page?q=1");

        Assert.Null(response.Error);
        var hit = Assert.Single(response.Hits);
        Assert.Equal($"{PublicHost}/page", hit.Title);
        Assert.Equal($"https://{PublicHost}/page?q=1", hit.Url);
        Assert.Contains("正文", hit.Snippet);
    }

    [Fact]
    public async Task 抓取正文超过上限按字符截断()
    {
        var body = new string('字', HttpAiWebSearchProvider.MaxFetchChars + 500);
        var handler = new FakeHandler((_, _) => Response(body));
        var provider = CreateProvider(handler,
            new AiWebSearchOptions { Enabled = true, Endpoint = $"https://{PublicHost}/search" },
            Outbound(OutboundMode.PublicOnly));

        var response = await provider.FetchAsync($"https://{PublicHost}/long");

        var hit = Assert.Single(response.Hits);
        Assert.Equal(HttpAiWebSearchProvider.MaxFetchChars, hit.Snippet.Length);
    }

    // 构造与辅助

    private static HttpAiWebSearchProvider CreateProvider(FakeHandler handler,
        AiWebSearchOptions search, OutboundTargetOptions outboundTarget)
    {
        var outbound = Substitute.For<IOutboundHttpClient>();
        outbound.CreateClient(OutboundClientKeys.AiWebSearch)
            .Returns(_ => new HttpClient(handler));

        return new HttpAiWebSearchProvider(outbound, Monitor(search),
            Monitor(new OutboundPolicyOptions { AiWebSearch = outboundTarget }),
            NullLogger<HttpAiWebSearchProvider>.Instance);
    }

    private static OutboundTargetOptions Outbound(OutboundMode mode, params string[] hosts)
        => new() { Mode = mode, AllowedHosts = hosts };

    private static IOptionsMonitor<T> Monitor<T>(T value)
    {
        var monitor = Substitute.For<IOptionsMonitor<T>>();
        monitor.CurrentValue.Returns(value);
        return monitor;
    }

    private static Task<HttpResponseMessage> Response(string body)
        => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        });

    private sealed class FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder)
        : HttpMessageHandler
    {
        public int Count { get; private set; }

        public Uri? LastUri { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Count++;
            LastUri = request.RequestUri;
            return await responder(request, cancellationToken);
        }
    }
}
