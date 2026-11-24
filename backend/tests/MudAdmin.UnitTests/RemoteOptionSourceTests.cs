using System.Net;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Platform.Integration.RemoteOptions;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests;

/// <summary>
/// 表单远程数据源（C2）：只认登记键、禁回环/私网、https、域名白名单、响应体积与条数上限、缓存。
/// </summary>
public sealed class RemoteOptionSourceTests
{
    private sealed class FakeOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue { get; } = value;

        public T Get(string? name) => CurrentValue;

        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }

    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public int Hits { get; private set; }

        public Uri? LastRequestUri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Hits++;
            LastRequestUri = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(body)
            });
        }
    }

    private sealed class StubFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private static RemoteOptionSourceOptions Options(string url, string[]? allowedHosts = null,
        int cacheSeconds = 60, int timeoutMs = 5000)
        => new()
        {
            AllowedHosts = allowedHosts ?? [],
            OptionSources =
            {
                ["orders"] = new RemoteOptionSourceConfig
                {
                    Url = url,
                    CacheSeconds = cacheSeconds,
                    TimeoutMs = timeoutMs
                }
            }
        };

    private static HttpRemoteOptionSource Source(RemoteOptionSourceOptions options, StubHandler handler)
        => new(new StubFactory(handler), new FakeOptionsMonitor<RemoteOptionSourceOptions>(options),
            new MemoryCacheStore());

    [Fact]
    public async Task 已登记数据源按登记地址拉取并按参数缓存()
    {
        var handler = new StubHandler(HttpStatusCode.OK,
            "[{\"label\":\"一\",\"value\":1},{\"label\":\"二\",\"value\":\"2\"},{\"value\":true}]");
        var source = Source(Options("https://8.8.8.8/options"), handler);

        Assert.True(source.IsRegistered("orders"));
        Assert.False(source.IsRegistered("unknown"));
        Assert.Equal(["orders"], source.Sources.Select(item => item.SourceKey));

        var parameters = new Dictionary<string, string> { ["keyword"] = "北京" };
        var items = await source.FetchAsync("orders", parameters);

        Assert.Equal(3, items.Count);
        Assert.Equal(new RemoteOptionItem("一", "1"), items[0]);
        Assert.Equal(new RemoteOptionItem("二", "2"), items[1]);
        Assert.Equal(new RemoteOptionItem("true", "true"), items[2]);
        Assert.Contains("keyword=%E5%8C%97%E4%BA%AC", handler.LastRequestUri!.Query, StringComparison.Ordinal);

        // 命中缓存：同参数不再出网
        var cached = await source.FetchAsync("orders", parameters);
        Assert.Equal(3, cached.Count);
        Assert.Equal(1, handler.Hits);
    }

    [Fact]
    public async Task 未登记键与非https地址直接拒绝()
    {
        var source = Source(Options("http://8.8.8.8/options"), new StubHandler(HttpStatusCode.OK, "[]"));

        await Assert.ThrowsAsync<DomainException>(() => source.FetchAsync("missing"));
        var error = await Assert.ThrowsAsync<DomainException>(() => source.FetchAsync("orders"));
        Assert.Contains("https", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 回环地址与白名单外域名拒绝出网()
    {
        var loopback = Source(Options("https://127.0.0.1/options"), new StubHandler(HttpStatusCode.OK, "[]"));
        await Assert.ThrowsAsync<DomainException>(() => loopback.FetchAsync("orders"));

        var whitelisted = Source(Options("https://8.8.8.8/options", ["api.example.com"]),
            new StubHandler(HttpStatusCode.OK, "[]"));
        var error = await Assert.ThrowsAsync<DomainException>(() => whitelisted.FetchAsync("orders"));
        Assert.Contains("白名单", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 响应结构非法与选项超限拒绝()
    {
        var notArray = Source(Options("https://8.8.8.8/options"),
            new StubHandler(HttpStatusCode.OK, "{\"label\":\"x\",\"value\":1}"));
        await Assert.ThrowsAsync<DomainException>(() => notArray.FetchAsync("orders"));

        var missingValue = Source(Options("https://8.8.8.8/options"),
            new StubHandler(HttpStatusCode.OK, "[{\"label\":\"x\"}]"));
        await Assert.ThrowsAsync<DomainException>(() => missingValue.FetchAsync("orders"));

        var tooMany = string.Join(',', Enumerable.Range(0, HttpRemoteOptionSource.MaxOptions + 1)
            .Select(index => $"{{\"label\":\"项{index}\",\"value\":{index}}}"));
        var overflow = Source(Options("https://8.8.8.8/options", cacheSeconds: 0),
            new StubHandler(HttpStatusCode.OK, $"[{tooMany}]"));
        var error = await Assert.ThrowsAsync<DomainException>(() => overflow.FetchAsync("orders"));
        Assert.Contains("上限", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 缓存关闭时每次请求都出网()
    {
        var handler = new StubHandler(HttpStatusCode.OK, "[{\"label\":\"a\",\"value\":\"a\"}]");
        var source = Source(Options("https://8.8.8.8/options", cacheSeconds: 0), handler);

        await source.FetchAsync("orders");
        await source.FetchAsync("orders");
        Assert.Equal(2, handler.Hits);
    }
}
