using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.Infrastructure.Abstractions.Http;
using MudAdmin.Platform.Notifications.Push;
using MudAdmin.SharedKernel.Options;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Platform.Notifications.Push;

public class ApnsPushSenderTests
{
    [Fact]
    public async Task 请求应符合APNs契约且不读取响应体()
    {
        var (privateKey, key) = NativePushTestData.CreateKey();
        using (key)
        {
            var handler = new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ThrowOnReadContent()
            }));
            var options = NativePushTestData.Options(privateKey, fcm: false);
            options.Apns.UseSandbox = true;
            var now = new DateTimeOffset(2026, 11, 27, 8, 0, 0, TimeSpan.Zero);
            var sender = CreateSender(handler, options, new MutableTimeProvider(now));
            var token = NativePushTestData.DeviceToken.ToUpperInvariant();

            var result = await sender.SendAsync(
                NativePushTestData.Target("ios", token),
                NativePushTestData.Message());

            Assert.Empty(result);
            var request = Assert.Single(handler.Requests);
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal($"https://api.sandbox.push.apple.com/3/device/{NativePushTestData.DeviceToken}",
                request.Uri.AbsoluteUri);
            Assert.Equal("com.example.mudadmin", request.Headers["apns-topic"]);
            Assert.Equal("10", request.Headers["apns-priority"]);
            Assert.Equal("alert", request.Headers["apns-push-type"]);
            Assert.StartsWith("application/json", request.Headers["Content-Type"], StringComparison.Ordinal);

            var authorization = request.Headers["Authorization"];
            Assert.StartsWith("Bearer ", authorization, StringComparison.Ordinal);
            var providerToken = authorization["Bearer ".Length..];
            var segments = providerToken.Split('.');
            Assert.Equal(3, segments.Length);
            using var header = JsonDocument.Parse(Decode(segments[0]));
            using var payload = JsonDocument.Parse(Decode(segments[1]));
            Assert.Equal("ES256", header.RootElement.GetProperty("alg").GetString());
            Assert.Equal("KEY1234567", header.RootElement.GetProperty("kid").GetString());
            Assert.Equal("TEAM123456", payload.RootElement.GetProperty("iss").GetString());
            var issuedAt = payload.RootElement.GetProperty("iat").GetInt64();
            var expiresAt = payload.RootElement.GetProperty("exp").GetInt64();
            Assert.Equal(now.ToUnixTimeSeconds(), issuedAt);
            Assert.Equal(TimeSpan.FromMinutes(55).TotalSeconds, expiresAt - issuedAt);
            Assert.True(key.VerifyData(
                Encoding.ASCII.GetBytes($"{segments[0]}.{segments[1]}"),
                Decode(segments[2]),
                HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation));

            using var body = JsonDocument.Parse(request.Body!);
            var aps = body.RootElement.GetProperty("aps");
            Assert.Equal("标题", aps.GetProperty("alert").GetProperty("title").GetString());
            Assert.Equal("内容", aps.GetProperty("alert").GetProperty("body").GetString());
            Assert.Equal("default", aps.GetProperty("sound").GetString());
            Assert.Equal("notice", body.RootElement.GetProperty("data").GetProperty("kind").GetString());
            Assert.DoesNotContain(token, request.Body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(token, string.Join(';', request.Headers), StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task 自定义APNs主机应保持不变()
    {
        var (privateKey, key) = NativePushTestData.CreateKey();
        using (key)
        {
            var options = NativePushTestData.Options(privateKey, fcm: false);
            options.Apns.Host = "push.example.com";
            options.Apns.UseSandbox = true;
            var handler = new StubHandler((_, _) => Task.FromResult(
                new HttpResponseMessage(HttpStatusCode.OK)));
            var sender = CreateSender(handler, options);

            await sender.SendAsync(NativePushTestData.Target("ios"), NativePushTestData.Message());

            Assert.Equal("push.example.com", Assert.Single(handler.Requests).Uri.Host);
        }
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Gone)]
    public async Task 供应商明确失效时应返回目标(HttpStatusCode status)
    {
        var (privateKey, key) = NativePushTestData.CreateKey();
        using (key)
        {
            var handler = new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new ThrowOnReadContent()
            }));
            var sender = CreateSender(handler, NativePushTestData.Options(privateKey, fcm: false));
            var target = NativePushTestData.Target("ios");

            var result = await sender.SendAsync(target, NativePushTestData.Message());

            Assert.Same(target, Assert.Single(result));
        }
    }

    [Theory]
    [InlineData("BadDeviceToken", true)]
    [InlineData("Unregistered", true)]
    [InlineData("BadMessageId", false)]
    [InlineData("MissingTopic", false)]
    public async Task 错误原因应区分设备失效与请求配置错误(string reason, bool invalid)
    {
        var (privateKey, key) = NativePushTestData.CreateKey();
        using (key)
        {
            var handler = new StubHandler((_, _) => Task.FromResult(NativePushTestData.Json(
                HttpStatusCode.BadRequest, $$"""{"reason":"{{reason}}"}""")));
            var sender = CreateSender(handler, NativePushTestData.Options(privateKey, fcm: false));
            var target = NativePushTestData.Target("ios");

            var result = await sender.SendAsync(target, NativePushTestData.Message());

            Assert.Equal(invalid ? [target] : [], result);
        }
    }

    [Fact]
    public async Task 限流或传输故障不得误删目标且日志不得含敏感内容()
    {
        var (privateKey, key) = NativePushTestData.CreateKey();
        using (key)
        {
            var rateLimitHandler = new StubHandler((_, _) => Task.FromResult(
                new HttpResponseMessage(HttpStatusCode.TooManyRequests)
                {
                    Content = new ThrowOnReadContent()
                }));
            var rateLimitLogger = new RecordingLogger<ApnsPushSender>();
            var rateLimitSender = CreateSender(rateLimitHandler,
                NativePushTestData.Options(privateKey, fcm: false), logger: rateLimitLogger);

            Assert.Empty(await rateLimitSender.SendAsync(
                NativePushTestData.Target("ios"), NativePushTestData.Message()));
            Assert.Contains(rateLimitLogger.Messages, message =>
                message.Contains("429", StringComparison.Ordinal));

            var transportHandler = new StubHandler((_, _) => throw new HttpRequestException("transport failed"));
            var transportLogger = new RecordingLogger<ApnsPushSender>();
            var transportSender = CreateSender(transportHandler,
                NativePushTestData.Options(privateKey, fcm: false), logger: transportLogger);

            Assert.Empty(await transportSender.SendAsync(
                NativePushTestData.Target("ios"), NativePushTestData.Message()));
            var logs = string.Join('\n', transportLogger.Messages);
            Assert.Contains("Warning", logs, StringComparison.Ordinal);
            Assert.DoesNotContain(NativePushTestData.DeviceToken, logs, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(privateKey, logs, StringComparison.Ordinal);
            Assert.DoesNotContain("Authorization", logs, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("not-hex-token")]
    [InlineData("abc")]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdeg")]
    public async Task 非十六进制设备令牌应在发送前跳过(string token)
    {
        var (privateKey, key) = NativePushTestData.CreateKey();
        using (key)
        {
            var handler = new StubHandler((_, _) => throw new InvalidOperationException("不应发送请求"));
            var sender = CreateSender(handler, NativePushTestData.Options(privateKey, fcm: false));

            var result = await sender.SendAsync(
                NativePushTestData.Target("ios", token), NativePushTestData.Message());

            Assert.Empty(result);
            Assert.Empty(handler.Requests);
        }
    }

    [Fact]
    public async Task 非法主题或主机应在发送前跳过()
    {
        var (privateKey, key) = NativePushTestData.CreateKey();
        using (key)
        {
            var options = NativePushTestData.Options(privateKey, fcm: false);
            options.Apns.BundleId = "com.example.bad topic";
            var handler = new StubHandler((_, _) => throw new InvalidOperationException("不应发送请求"));
            var invalidTopic = CreateSender(handler, options);

            Assert.Empty(await invalidTopic.SendAsync(
                NativePushTestData.Target("ios"), NativePushTestData.Message()));

            options.Apns.BundleId = "com.example.mudadmin";
            options.Apns.Host = "api.push.apple.com/path";
            var invalidHost = CreateSender(handler, options);
            Assert.Empty(await invalidHost.SendAsync(
                NativePushTestData.Target("ios"), NativePushTestData.Message()));
            Assert.Empty(handler.Requests);
        }
    }

    [Fact]
    public async Task 禁用或未配置APNs时不得发出网络请求()
    {
        var (privateKey, key) = NativePushTestData.CreateKey();
        using (key)
        {
            var handler = new StubHandler((_, _) => throw new InvalidOperationException("不应发送请求"));
            var disabled = CreateSender(handler,
                NativePushTestData.Options(privateKey, enabled: false));
            var missing = CreateSender(handler,
                NativePushTestData.Options(privateKey, fcm: false, apns: false));

            Assert.Empty(await disabled.SendAsync(
                NativePushTestData.Target("ios"), NativePushTestData.Message()));
            Assert.Empty(await missing.SendAsync(
                NativePushTestData.Target("ios"), NativePushTestData.Message()));
            Assert.Empty(handler.Requests);
        }
    }

    private static ApnsPushSender CreateSender(
        StubHandler handler,
        NativePushOptions options,
        TimeProvider? timeProvider = null,
        ILogger<ApnsPushSender>? logger = null)
        => new(
            new StubOutboundHttp(handler),
            new StubOptionsMonitor<NativePushOptions>(options),
            timeProvider ?? TimeProvider.System,
            logger ?? NullLogger<ApnsPushSender>.Instance);

    private static byte[] Decode(string value)
    {
        var normalized = value.Replace('-', '+').Replace('_', '/');
        var padding = (4 - normalized.Length % 4) % 4;
        return Convert.FromBase64String(normalized + new string('=', padding));
    }

    private sealed class ThrowOnReadContent : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
            => throw new InvalidOperationException("不得读取 APNs 响应体");

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}