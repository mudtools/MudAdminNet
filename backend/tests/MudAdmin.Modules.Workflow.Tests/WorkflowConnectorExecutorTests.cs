using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.Modules.Workflow.Application.Integration;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 连接器配置门禁（ADR-08）：仅 https、禁回环/私网/用户信息、域名白名单、
/// Header 白名单与 CRLF、凭据枚举、超时与重试边界。只测保存期校验，不发真实网络请求。
/// </summary>
public sealed class WorkflowConnectorExecutorTests
{
    private sealed class NoopHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }

    private static WorkflowConnectorExecutor Executor(params string[] allowedHosts)
    {
        var settings = new Dictionary<string, string?>();
        for (var index = 0; index < allowedHosts.Length; index++)
        {
            settings[$"Workflow:Integration:AllowedHosts:{index}"] = allowedHosts[index];
        }
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return new WorkflowConnectorExecutor(new NoopHttpClientFactory(), configuration,
            NullLogger<WorkflowConnectorExecutor>.Instance);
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
        AssertError(Executor().Validate(Connector(connector => connector.Headers = crlf)), "不允许包含换行");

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
    public void 签名参数只允许HMAC与完整头名()
    {
        AssertError(Executor().Validate(Connector(connector => connector.Signature = "{\"algorithm\":\"RSA\"}")),
            "仅允许 HMAC-SHA256");
        AssertError(
            Executor().Validate(Connector(connector =>
                connector.Signature = "{\"algorithm\":\"HMAC-SHA256\",\"header\":\"X-Signature\"}")),
            "签名 Header 名称不能为空");
        Assert.Empty(Executor().Validate(Connector(connector =>
            connector.Signature =
                "{\"algorithm\":\"HMAC-SHA256\",\"header\":\"X-Signature\",\"timestampHeader\":\"X-Timestamp\",\"nonceHeader\":\"X-Nonce\"}")));
    }
}
