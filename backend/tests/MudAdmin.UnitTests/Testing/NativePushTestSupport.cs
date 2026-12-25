using System.Net;
using System.Net.Http;
using System.Security.Cryptography;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Infrastructure.Abstractions.Http;
using MudAdmin.Api.Contracts.Push;
using MudAdmin.Platform.Notifications.Push;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Testing;

internal sealed class MutableTimeProvider : TimeProvider
{
    private readonly object _sync = new();
    private DateTimeOffset _utcNow;

    public MutableTimeProvider(DateTimeOffset utcNow)
    {
        _utcNow = utcNow;
    }

    public override DateTimeOffset GetUtcNow()
    {
        lock (_sync)
        {
            return _utcNow;
        }
    }

    public void Advance(TimeSpan value)
    {
        lock (_sync)
        {
            _utcNow += value;
        }
    }
}

internal sealed class StubOptionsMonitor<T>(T value) : IOptionsMonitor<T>
{
    public T CurrentValue { get; } = value;

    public T Get(string? name) => CurrentValue;

    public IDisposable? OnChange(Action<T, string?> listener) => null;
}

internal sealed record CapturedRequest(
    HttpMethod Method,
    Uri Uri,
    IReadOnlyDictionary<string, string> Headers,
    string? Body);

internal sealed class StubHandler(
    Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
{
    private readonly List<CapturedRequest> _requests = [];
    private readonly object _sync = new();

    public IReadOnlyList<CapturedRequest> Requests
    {
        get
        {
            lock (_sync)
            {
                return _requests.ToArray();
            }
        }
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        var headers = request.Headers.ToDictionary(header => header.Key, header => string.Join(',', header.Value),
            StringComparer.OrdinalIgnoreCase);
        if (request.Content is not null)
        {
            foreach (var header in request.Content.Headers)
            {
                headers[header.Key] = string.Join(',', header.Value);
            }
        }

        lock (_sync)
        {
            _requests.Add(new CapturedRequest(request.Method, request.RequestUri!, headers, body));
        }

        return await responder(request, cancellationToken);
    }
}

internal sealed class RecordingLogger<T> : ILogger<T>
{
    public List<string> Messages { get; } = [];

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        Messages.Add($"{logLevel}:{formatter(state, exception)}");
    }
}

internal static class NativePushTestData
{
    public const string DeviceToken = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    public static (string PrivateKey, ECDsa Key) CreateKey()
    {
        var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (key.ExportPkcs8PrivateKeyPem(), key);
    }

    public static NativePushOptions Options(string privateKey, bool fcm = true, bool apns = true,
        bool enabled = true)
    {
        var options = new NativePushOptions { Enabled = enabled };
        if (fcm)
        {
            options.Fcm = new NativePushFcmOptions
            {
                ProjectId = "demo-project",
                ClientEmail = "push@demo-project.iam.gserviceaccount.com",
                PrivateKey = privateKey
            };
        }

        if (apns)
        {
            options.Apns = new NativePushApnsOptions
            {
                TeamId = "TEAM123456",
                KeyId = "KEY1234567",
                PrivateKey = privateKey,
                BundleId = "com.example.mudadmin"
            };
        }

        return options;
    }

    public static NativePushTarget Target(string platform = "android", string? pushToken = null)
        => new(42, "device-1", platform, pushToken ?? DeviceToken);

    public static NativePushMessage Message()
        => new("标题", "内容", new Dictionary<string, string>
        {
            ["kind"] = "notice",
            ["id"] = "1001"
        });

    public static HttpClient Client(HttpMessageHandler handler) => new(handler, disposeHandler: false);

    public static HttpResponseMessage Json(HttpStatusCode status, string body)
        => new(status) { Content = new StringContent(body) };
}

/// <summary>统一出站端口的测试替身：把指定 Handler 包成已登记客户端。</summary>
internal sealed class StubOutboundHttp(HttpMessageHandler handler) : IOutboundHttpClient
{
    public HttpClient CreateClient(string clientKey) => NativePushTestData.Client(handler);
}