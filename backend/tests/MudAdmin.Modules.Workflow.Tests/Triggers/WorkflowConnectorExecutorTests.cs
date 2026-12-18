using System.Net;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Modules.Workflow.Application.Integration;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 连接器配置门禁：仅 https、禁回环/私网/用户信息、域名白名单、
/// Header 白名单与 CRLF、凭据枚举、超时与重试边界。只测保存期校验，不发真实网络请求。
/// </summary>
public sealed class WorkflowConnectorExecutorTests
{
    private sealed class NoopHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }

    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public int Hits { get; private set; }

        public string? LastAuthorization { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Hits++;
            LastAuthorization = request.Headers.TryGetValues("Authorization", out var values)
                ? string.Join(',', values)
                : null;
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
        }
    }

    private sealed class StubFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private static WorkflowConnectorExecutor Executor(params string[] allowedHosts)
        => Executor(new NoopHttpClientFactory(), allowedHosts);

    private static WorkflowConnectorExecutor Executor(IHttpClientFactory factory, params string[] allowedHosts)
    {
        var monitor = new FixedOutboundMonitor(new OutboundPolicyOptions
        {
            Workflow = new OutboundTargetOptions
            {
                Mode = allowedHosts.Length > 0 ? OutboundMode.AllowList : OutboundMode.PublicOnly,
                AllowedHosts = allowedHosts
            }
        });
        var outbound = new WorkflowConnectorOutboundPolicy(monitor);
        return new WorkflowConnectorExecutor(
            new WorkflowConnectorConfigValidator(outbound),
            new WorkflowConnectorRequestFactory(),
            new WorkflowConnectorHttpSender(factory, outbound, NullLogger<WorkflowConnectorHttpSender>.Instance));
    }

    private sealed class FixedOutboundMonitor(OutboundPolicyOptions value) : IOptionsMonitor<OutboundPolicyOptions>
    {
        public OutboundPolicyOptions CurrentValue => value;

        public OutboundPolicyOptions Get(string? name) => value;

        public IDisposable? OnChange(Action<OutboundPolicyOptions, string?> listener) => null;
    }

    private static FlowConnector Connector(Action<FlowConnector>? mutate = null)
    {
        var connector = new FlowConnector
        {
            Code = "order_sync",
            Name = "订单同步",
            BaseUrl = "https://api.example.com/hooks",
            Method = "POST",
            TimeoutMs = 10_000,
            RetryCount = 2
        };
        mutate?.Invoke(connector);
        return connector;
    }

    private static void AssertError(IReadOnlyList<string> errors, string fragment)
        => Assert.Contains(errors, error => error.Contains(fragment, StringComparison.Ordinal));

    [Fact]
    public void 合法配置应通过()
        => Assert.Empty(Executor().Validate(Connector()));

    [Theory]
    [InlineData("http://api.example.com", "https")]
    [InlineData("https://127.0.0.1/hook", "回环")]
    [InlineData("https://192.168.1.10/hook", "内网")]
    [InlineData("https://user:pass@api.example.com", "用户信息")]
    [InlineData("not-a-url", "https")]
    public void 基础地址不安全应拒绝(string baseUrl, string fragment)
        => AssertError(Executor().Validate(Connector(connector => connector.BaseUrl = baseUrl)), fragment);

    [Fact]
    public void 域名白名单_通配后缀内放行_名单外拒绝()
    {
        var executor = Executor("*.example.com", "api.other.com");
        Assert.Empty(executor.Validate(Connector(connector => connector.BaseUrl = "https://a.example.com/x")));
        Assert.Empty(executor.Validate(Connector(connector => connector.BaseUrl = "https://api.other.com/x")));
        AssertError(executor.Validate(Connector(connector => connector.BaseUrl = "https://example.cn/x")), "不在白名单");
    }

    [Fact]
    public void 自定义Header必须受控()
    {
        var headers = "[\n" +
                      "{\"name\":\"X-Tenant\",\"value\":\"t1\"},\n" +
                      "{\"name\":\"Authorization\",\"value\":\"Bearer x\"}\n" +
                      "]";
        AssertError(Executor().Validate(Connector(connector => connector.Headers = headers)), "不允许自定义");

        var crlf = "[{\"name\":\"X-A\",\"value\":\"a\\r\\nb\"}]";
        AssertError(Executor().Validate(Connector(connector => connector.Headers = crlf)), "控制字符或换行");

        AssertError(Executor().Validate(Connector(connector => connector.Headers = "[{\"name\":\"X A\",\"value\":\"v\"}]")),
            "不合法");
        AssertError(Executor().Validate(Connector(connector => connector.Headers = "{\"name\":\"X-A\"}")), "JSON 数组");
    }

    [Fact]
    public void 凭据类型必须内置枚举且配套密钥()
    {
        AssertError(Executor().Validate(Connector(connector => connector.CredentialType = "CUSTOM")), "不支持");
        AssertError(Executor().Validate(Connector(connector => connector.CredentialType = WorkflowConnectorCredentialType.Bearer)),
            "必须配置密钥");
        AssertError(
            Executor().Validate(Connector(connector => connector.CredentialType = WorkflowConnectorCredentialType.OAuth2Client)),
            "暂未开放");
        Assert.Empty(Executor().Validate(Connector(connector =>
        {
            connector.CredentialType = WorkflowConnectorCredentialType.Hmac;
            connector.CredentialSecret = "hmac-secret";
        })));
    }

    [Fact]
    public void 方法与超时重试边界()
    {
        AssertError(Executor().Validate(Connector(connector => connector.Method = "DELETE")), "不支持");
        AssertError(Executor().Validate(Connector(connector => connector.TimeoutMs = 500)), "超时");
        AssertError(Executor().Validate(Connector(connector => connector.TimeoutMs = 90_000)), "超时");
        AssertError(Executor().Validate(Connector(connector => connector.RetryCount = 6)), "重试次数");
        AssertError(Executor().Validate(Connector(connector => connector.RetryCount = -1)), "重试次数");
    }

    [Fact]
    public void 签名Header同样禁止禁名单和控制字符()
    {
        AssertError(Executor().Validate(Connector(connector => connector.Signature =
            "{\"algorithm\":\"HMAC-SHA256\",\"header\":\"Host\"}")), "不允许自定义");
        AssertError(Executor().Validate(Connector(connector => connector.Signature =
            "{\"algorithm\":\"HMAC-SHA256\",\"header\":\"X-Signature\\r\\nInjected\"}")), "不合法");
    }

    [Theory]
    [InlineData(HttpStatusCode.RequestTimeout)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task 瞬时状态码应重试(HttpStatusCode status)
    {
        var handler = new StubHandler(status, "{}");
        var connector = Connector(connector =>
        {
            connector.BaseUrl = "https://93.184.215.14/hooks";
            connector.Method = "GET";
            connector.RetryCount = 1;
        });
        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            Executor(new StubFactory(handler)).CallAsync(connector, null, null,
                new Dictionary<string, object?>(), null, default));
        Assert.Contains($"HTTP {(int)status}", ex.Message);
        Assert.Equal(2, handler.Hits);
    }

    [Fact]
    public async Task 非瞬时错误不应重试()
    {
        var handler = new StubHandler(HttpStatusCode.BadRequest, "{}");
        var connector = Connector(connector =>
        {
            connector.BaseUrl = "https://93.184.215.14/hooks";
            connector.Method = "GET";
            connector.RetryCount = 3;
        });
        await Assert.ThrowsAsync<DomainException>(() =>
            Executor(new StubFactory(handler)).CallAsync(connector, null, null,
                new Dictionary<string, object?>(), null, default));
        Assert.Equal(1, handler.Hits);
    }

    [Fact]
    public async Task POST无幂等键不得自动重试()
    {
        var handler = new StubHandler(HttpStatusCode.ServiceUnavailable, "{}");
        var connector = Connector(connector =>
        {
            connector.BaseUrl = "https://93.184.215.14/hooks";
            connector.Method = "POST";
            connector.RetryCount = 2;
        });
        await Assert.ThrowsAsync<DomainException>(() =>
            Executor(new StubFactory(handler)).CallAsync(connector, null, "{}",
                new Dictionary<string, object?>(), null, default));
        Assert.Equal(1, handler.Hits);
    }

    [Fact]
    public async Task POST配置幂等键后可重试()
    {
        var handler = new StubHandler(HttpStatusCode.ServiceUnavailable, "{}");
        var connector = Connector(connector =>
        {
            connector.BaseUrl = "https://93.184.215.14/hooks";
            connector.Method = "POST";
            connector.RetryCount = 1;
            connector.Headers = "[{\"name\":\"Idempotency-Key\",\"value\":\"order-1\"}]";
        });
        await Assert.ThrowsAsync<DomainException>(() =>
            Executor(new StubFactory(handler)).CallAsync(connector, null, "{}",
                new Dictionary<string, object?>(), null, default));
        Assert.Equal(2, handler.Hits);
    }

    [Fact]
    public async Task 响应超过64KB应失败且不重试()
    {
        var handler = new StubHandler(HttpStatusCode.OK, new string('x', WorkflowConnectorExecutor.MaxResponseBytes + 1));
        var connector = Connector(connector =>
        {
            connector.BaseUrl = "https://93.184.215.14/hooks";
            connector.Method = "GET";
            connector.RetryCount = 3;
        });
        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            Executor(new StubFactory(handler)).CallAsync(connector, null, null,
                new Dictionary<string, object?>(), null, default));
        Assert.Contains("超过 65536 字节上限", ex.Message);
        Assert.Equal(1, handler.Hits);
    }

    [Fact]
    public async Task 变量替换后的Header仍须校验且不得发出请求()
    {
        var handler = new StubHandler(HttpStatusCode.OK, "{}");
        var connector = Connector(connector =>
        {
            connector.BaseUrl = "https://93.184.215.14/hooks";
            connector.Headers = "[{\"name\":\"X-Test\",\"value\":\"${value}\"}]";
        });
        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            Executor(new StubFactory(handler)).CallAsync(connector, null, null,
                new Dictionary<string, object?> { ["value"] = "ok\r\nInjected: true" }, null, default));
        Assert.Contains("不允许包含控制字符或换行", ex.Message);
        Assert.Equal(0, handler.Hits);
    }

    [Fact]
    public async Task 绝对路径携带用户信息应拒绝()
    {
        var handler = new StubHandler(HttpStatusCode.OK, "{}");
        var connector = Connector(connector => connector.BaseUrl = "https://93.184.215.14/hooks");
        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            Executor(new StubFactory(handler)).CallAsync(connector, "https://user:pass@93.184.215.14/x",
                null, new Dictionary<string, object?>(), null, default));
        Assert.Contains("用户信息", ex.Message);
        Assert.Equal(0, handler.Hits);
    }

    [Fact]
    public async Task 内置Bearer凭据应保留且非法密钥不得发出请求()
    {
        var handler = new StubHandler(HttpStatusCode.OK, "{}");
        var connector = Connector(connector =>
        {
            connector.BaseUrl = "https://93.184.215.14/hooks";
            connector.Method = "GET";
            connector.CredentialType = WorkflowConnectorCredentialType.Bearer;
            connector.CredentialSecret = "token";
        });
        await Executor(new StubFactory(handler)).CallAsync(connector, null, null,
            new Dictionary<string, object?>(), null, default);
        Assert.Equal("Bearer token", handler.LastAuthorization);

        connector.CredentialSecret = "bad\r\nInjected: true";
        await Assert.ThrowsAsync<DomainException>(() =>
            Executor(new StubFactory(handler)).CallAsync(connector, null, null,
                new Dictionary<string, object?>(), null, default));
        Assert.Equal(1, handler.Hits);
    }
}
