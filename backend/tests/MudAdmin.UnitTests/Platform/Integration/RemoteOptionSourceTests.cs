using System.Net;
using System.Net.Http;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Infrastructure.Abstractions.Http;
using MudAdmin.Platform.Integration.RemoteOptions;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Security;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Platform.Integration;

/// <summary>
/// 表单远程数据源：只认登记键、禁回环/私网、https、域名白名单、响应体积与条数上限、缓存。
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

        public Uri? Location { get; init; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Hits++;
            LastRequestUri = request.RequestUri;
            var response = new HttpResponseMessage(status)
            {
                Content = new StringContent(body)
            };
            if (Location is not null)
            {
                response.Headers.Location = Location;
            }
            return Task.FromResult(response);
        }
    }

    private sealed class DelayedBodyHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(new DelayedBodyStream())
            });
    }

    private sealed class DelayedBodyStream : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => 0;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }

        public override void Flush() => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class StubFactory(HttpMessageHandler handler) : IOutboundHttpClient
    {
        public HttpClient CreateClient(string clientKey) => new(handler, disposeHandler: false);
    }

    private static RemoteOptionSourceOptions Options(string url,
        int cacheSeconds = 60, int timeoutMs = 5000)
        => new()
        {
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

    private static HttpRemoteOptionSource Source(RemoteOptionSourceOptions options, HttpMessageHandler handler,
        OutboundTargetOptions? formOptions = null)
        => new(new StubFactory(handler), new FakeOptionsMonitor<RemoteOptionSourceOptions>(options),
            new FakeOptionsMonitor<OutboundPolicyOptions>(new OutboundPolicyOptions
            {
                FormOptions = formOptions ?? new OutboundTargetOptions { Mode = OutboundMode.PublicOnly }
            }),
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

    [Theory]
    [InlineData("http://8.8.8.8/options")]
    [InlineData("file:///etc/passwd")]
    [InlineData("ftp://8.8.8.8/options")]
    [InlineData("data:text/plain,[]")]
    public async Task 非https及本地文件协议拒绝出网(string url)
    {
        var handler = new StubHandler(HttpStatusCode.OK, "[]");
        var source = Source(Options(url), handler);

        var error = await Assert.ThrowsAsync<DomainException>(() => source.FetchAsync("orders"));
        Assert.Contains("https", error.Message, StringComparison.Ordinal);
        Assert.Equal(0, handler.Hits);
    }

    [Fact]
    public async Task 登记地址超长拒绝出网()
    {
        var handler = new StubHandler(HttpStatusCode.OK, "[]");
        var source = Source(Options($"https://8.8.8.8/{new string('a', HttpRemoteOptionSource.MaxConfiguredUrlLength)}"),
            handler);

        var error = await Assert.ThrowsAsync<DomainException>(() => source.FetchAsync("orders"));
        Assert.Contains("https", error.Message, StringComparison.Ordinal);
        Assert.Equal(0, handler.Hits);
    }

    [Fact]
    public async Task 重定向响应拒绝且不跟随目标()
    {
        var handler = new StubHandler(HttpStatusCode.Redirect, "[]")
        {
            Location = new Uri("http://127.0.0.1/internal")
        };
        var source = Source(Options("https://8.8.8.8/options", cacheSeconds: 0), handler);

        var error = await Assert.ThrowsAsync<DomainException>(() => source.FetchAsync("orders"));
        Assert.Contains("禁止重定向", error.Message, StringComparison.Ordinal);
        Assert.Equal(1, handler.Hits);
    }

    [Fact]
    public async Task 响应体读取超时转换为业务异常()
    {
        var source = Source(Options("https://8.8.8.8/options", cacheSeconds: 0, timeoutMs: 1),
            new DelayedBodyHandler());

        var error = await Assert.ThrowsAsync<DomainException>(() => source.FetchAsync("orders"));
        Assert.Contains("读取响应超时", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 调用方取消不会被转换为超时业务异常()
    {
        var source = Source(Options("https://8.8.8.8/options", cacheSeconds: 0), new DelayedBodyHandler());
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => source.FetchAsync("orders", null, cancellation.Token));
    }

    [Fact]
    public async Task 生产出网处理器禁用重定向Cookie代理且连接层再次拒绝私网()
    {
        using var handler = PublicAddressGuard.CreateHandler("测试 ");
        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseCookies);
        Assert.False(handler.UseProxy);
        Assert.NotNull(handler.ConnectCallback);

        using var client = new HttpClient(handler);
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync("https://127.0.0.1:1"));
        Assert.IsType<DomainException>(error.InnerException);
    }

    [Fact]
    public async Task 回环地址与白名单外域名拒绝出网()
    {
        var loopback = Source(Options("https://127.0.0.1/options"), new StubHandler(HttpStatusCode.OK, "[]"));
        await Assert.ThrowsAsync<DomainException>(() => loopback.FetchAsync("orders"));

        var whitelisted = Source(Options("https://8.8.8.8/options"),
            new StubHandler(HttpStatusCode.OK, "[]"),
            new OutboundTargetOptions { Mode = OutboundMode.AllowList, AllowedHosts = ["api.example.com"] });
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
    public async Task 查询参数数量总长与单值长度超限时拒绝出网()
    {
        var handler = new StubHandler(HttpStatusCode.OK, "[]");
        var source = Source(Options("https://8.8.8.8/options"), handler);

        var tooMany = Enumerable.Range(0, HttpRemoteOptionSource.MaxParameters + 1)
            .ToDictionary(index => $"p{index}", _ => "1");
        var countError = await Assert.ThrowsAsync<DomainException>(() =>
            source.FetchAsync("orders", tooMany));
        Assert.Contains("参数超过", countError.Message, StringComparison.Ordinal);

        var longValues = Enumerable.Range(0, 5)
            .ToDictionary(index => $"p{index}", _ => new string('x', HttpRemoteOptionSource.MaxParameterValueLength));
        var lengthError = await Assert.ThrowsAsync<DomainException>(() =>
            source.FetchAsync("orders", longValues));
        Assert.Contains("查询串超过", lengthError.Message, StringComparison.Ordinal);

        var valueError = await Assert.ThrowsAsync<DomainException>(() => source.FetchAsync("orders",
            new Dictionary<string, string> { ["p"] = new string('x', HttpRemoteOptionSource.MaxParameterValueLength + 1) }));
        Assert.Contains("单个查询参数值超过", valueError.Message, StringComparison.Ordinal);
        Assert.Equal(0, handler.Hits);
    }

    [Fact]
    public async Task 登记地址原始查询串与参数名长度超限时拒绝出网()
    {
        var handler = new StubHandler(HttpStatusCode.OK, "[]");
        var rawQuery = Source(Options($"https://8.8.8.8/options?{new string('q', HttpRemoteOptionSource.MaxQueryLength + 1)}"),
            handler);
        var queryError = await Assert.ThrowsAsync<DomainException>(() => rawQuery.FetchAsync("orders"));
        Assert.Contains("查询串超过", queryError.Message, StringComparison.Ordinal);

        var dynamic = Source(Options("https://8.8.8.8/options"), handler);
        var nameError = await Assert.ThrowsAsync<DomainException>(() => dynamic.FetchAsync("orders",
            new Dictionary<string, string>
            {
                [new string('n', HttpRemoteOptionSource.MaxParameterNameLength + 1)] = "1"
            }));
        Assert.Contains("参数名超过", nameError.Message, StringComparison.Ordinal);

        var configuredName = Source(Options(
            $"https://8.8.8.8/options?{new string('n', HttpRemoteOptionSource.MaxParameterNameLength + 1)}=1"), handler);
        var configuredError = await Assert.ThrowsAsync<DomainException>(() => configuredName.FetchAsync("orders"));
        Assert.Contains("参数名超过", configuredError.Message, StringComparison.Ordinal);
        Assert.Equal(0, handler.Hits);
    }

    [Fact]
    public async Task 响应字节数超限拒绝且不写缓存()
    {
        var handler = new StubHandler(HttpStatusCode.OK, new string('x', HttpRemoteOptionSource.MaxResponseBytes + 1));
        var source = Source(Options("https://8.8.8.8/options"), handler);

        var error = await Assert.ThrowsAsync<DomainException>(() => source.FetchAsync("orders"));
        Assert.Contains("响应超过", error.Message, StringComparison.Ordinal);
        Assert.Equal(1, handler.Hits);
    }

    [Fact]
    public async Task 参数顺序与名称空白规范化后共用缓存且请求串有序()
    {
        var handler = new StubHandler(HttpStatusCode.OK, "[{\"value\":\"ok\"}]");
        var source = Source(Options("https://8.8.8.8/options?z=2&a=1#ignored"), handler);

        await source.FetchAsync("orders", new Dictionary<string, string>
        {
            [" b "] = "2",
            ["m"] = "3",
            ["empty"] = string.Empty
        });
        await source.FetchAsync("orders", new Dictionary<string, string>
        {
            ["m"] = "3",
            ["b"] = "2"
        });

        Assert.Equal(1, handler.Hits);
        Assert.Equal("?a=1&b=2&m=3&z=2", handler.LastRequestUri!.Query);
        Assert.Equal(string.Empty, handler.LastRequestUri.Fragment);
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
