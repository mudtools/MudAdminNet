using System.Net;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Infrastructure.Abstractions.Http;
using MudAdmin.Platform.Notifications;
using MudAdmin.Platform.Notifications.Sms;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Platform.Notifications.Sms;

/// <summary>
/// 短信聚合层测试（docs/需求说明-01-系统基础设施.md：sms4j → 自研 ISmsSender 聚合 + 厂商实现）：
/// 签名器确定性、RFC3986 编码、router 的 logging/aliyun 分支与失败传播。
/// </summary>
public class SmsTests
{
    private sealed class FakeOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue { get; } = value;

        public T Get(string? name) => CurrentValue;

        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }

    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public Uri? LastRequestUri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            LastRequestUri = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(body),
            });
        }
    }

    private sealed class StubFactory(HttpMessageHandler handler) : IOutboundHttpClient
    {
        public HttpClient CreateClient(string clientKey) => new(handler, disposeHandler: false);
    }

    private static SmsProviderConfig AliyunConfig() => new()
    {
        Provider = "aliyun",
        AccessKeyId = "ak",
        AccessKeySecret = "sk",
        SignName = "MudAdmin科技",
        TemplateCode = "SMS_000001",
    };

    private static SmsSenderRouter Router(StubHandler handler, bool enabled = true,
        string provider = "aliyun")
    {
        // 服务商只由厂商配置决定（根级不再有 Provider 兜底键）
        var config = AliyunConfig();
        config.Provider = provider;
        var options = new SmsOptions
        {
            Enabled = enabled,
            DefaultConfigKey = "aliyun",
            Configs = { ["aliyun"] = config },
        };
        return new SmsSenderRouter(new FakeOptionsMonitor<SmsOptions>(options), new StubFactory(handler),
            new LoggingSmsSender(NullLogger<LoggingSmsSender>.Instance));
    }

    [Fact]
    public void 签名URL应包含规范参数与签名()
    {
        var uri = AliyunSmsSigner.BuildSendSmsUri(AliyunConfig(), "13800138000", string.Empty, "1234", "nonce-1",
            new DateTimeOffset(2026, 11, 19, 0, 0, 0, TimeSpan.Zero));
        var query = uri.Query;

        Assert.StartsWith("https://dysmsapi.aliyuncs.com/?", uri.ToString(), StringComparison.Ordinal);
        Assert.Contains("Action=SendSms", query, StringComparison.Ordinal);
        Assert.Contains("PhoneNumbers=13800138000", query, StringComparison.Ordinal);
        Assert.Contains("SignatureNonce=nonce-1", query, StringComparison.Ordinal);
        Assert.Contains("Timestamp=2026-11-19T00%3A00%3A00Z", query, StringComparison.Ordinal);
        // 默认模板回落 + JSON 模板参数按 RFC3986 编码
        Assert.Contains("TemplateCode=SMS_000001", query, StringComparison.Ordinal);
        Assert.Contains("TemplateParam=%7B%22code%22%3A%221234%22%7D", query, StringComparison.Ordinal);
        Assert.Contains("Signature=Y4YUXjScvEZ%2Fj3pl4j%2Bik4kWb1g%3D", query, StringComparison.Ordinal);
    }

    [Fact]
    public void 相同输入应产生相同签名()
    {
        var timestamp = new DateTimeOffset(2026, 11, 19, 8, 30, 0, TimeSpan.Zero);
        var first = AliyunSmsSigner.BuildSendSmsUri(AliyunConfig(), "13800138000", "SMS_1", "9999", "n", timestamp);
        var second = AliyunSmsSigner.BuildSendSmsUri(AliyunConfig(), "13800138000", "SMS_1", "9999", "n", timestamp);

        Assert.Equal(first.ToString(), second.ToString());
    }

    [Fact]
    public void 百分号编码应符合RFC3986()
    {
        Assert.Equal("a%20b%2Ac~", AliyunSmsSigner.PercentEncode("a b*c~"));
        Assert.Equal("%E6%B5%8B%E8%AF%95", AliyunSmsSigner.PercentEncode("测试"));
    }

    [Fact]
    public void 配置不完整应拒绝签名()
    {
        var config = new SmsProviderConfig { Provider = "aliyun" };
        Assert.Throws<InvalidOperationException>(() =>
            AliyunSmsSigner.BuildSendSmsUri(config, "13800138000", "SMS_1", "1234", "n",
                DateTimeOffset.UtcNow));
    }

    [Fact]
    public async Task 未启用时应退化为日志实现而不发请求()
    {
        var handler = new StubHandler(HttpStatusCode.OK, "{\"Code\":\"OK\"}");
        await Router(handler, enabled: false).SendCodeAsync("13800138000", string.Empty, "1234");
        Assert.Null(handler.LastRequestUri);
    }

    [Fact]
    public async Task provider为logging时不应发请求()
    {
        var handler = new StubHandler(HttpStatusCode.OK, "{\"Code\":\"OK\"}");
        await Router(handler, enabled: true, provider: "logging").SendCodeAsync("13800138000", string.Empty, "1234");
        Assert.Null(handler.LastRequestUri);
    }

    [Fact]
    public async Task 阿里云成功响应应视为发送成功()
    {
        var handler = new StubHandler(HttpStatusCode.OK, "{\"Code\":\"OK\",\"Message\":\"OK\"}");
        await Router(handler).SendCodeAsync("13800138000", string.Empty, "1234");

        Assert.NotNull(handler.LastRequestUri);
        Assert.Contains("dysmsapi.aliyuncs.com", handler.LastRequestUri!.Host, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 阿里云错误码应抛业务异常()
    {
        var handler = new StubHandler(HttpStatusCode.OK,
            "{\"Code\":\"isv.BUSINESS_LIMIT_CONTROL\",\"Message\":\"触发分钟级流控\"}");

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await Router(handler).SendCodeAsync("13800138000", string.Empty, "1234"));
        Assert.Contains("触发分钟级流控", ex.Message);
    }

    [Fact]
    public async Task 无可用配置时应退化为日志实现()
    {
        var handler = new StubHandler(HttpStatusCode.OK, "{\"Code\":\"OK\"}");
        var options = new SmsOptions { Enabled = true, DefaultConfigKey = "missing" };
        var router = new SmsSenderRouter(new FakeOptionsMonitor<SmsOptions>(options), new StubFactory(handler),
            new LoggingSmsSender(NullLogger<LoggingSmsSender>.Instance));

        await router.SendCodeAsync("13800138000", string.Empty, "1234");

        Assert.Null(handler.LastRequestUri);
    }

    [Fact]
    public async Task 未知服务商应明确拒绝()
    {
        var handler = new StubHandler(HttpStatusCode.OK, "{\"Code\":\"OK\"}");
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await Router(handler, enabled: true, provider: "unknown").SendCodeAsync("13800138000", string.Empty, "1"));
        Assert.Contains("不支持的短信服务商", ex.Message);
    }
}
