using System.Net;
using System.Text.Json;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.Infrastructure.Abstractions.Http;
using MudAdmin.Platform.Notifications.Push;
using MudAdmin.SharedKernel.Options;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Platform.Notifications.Push;

public class FcmPushSenderTests
{
    [Fact]
    public async Task 请求应符合FCM契约且并发发送只获取一次访问令牌()
    {
        var (privateKey, key) = NativePushTestData.CreateKey();
        using (key)
        {
            var tokenRequestEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseTokenRequest = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var tokenRequests = 0;
            var handler = new StubHandler(async (request, ct) =>
            {
                if (request.RequestUri!.Host == "oauth2.googleapis.com")
                {
                    Interlocked.Increment(ref tokenRequests);
                    tokenRequestEntered.TrySetResult();
                    await releaseTokenRequest.Task.WaitAsync(ct);
                    return NativePushTestData.Json(HttpStatusCode.OK,
                        """{"access_token":"fcm-access-token","token_type":"Bearer","expires_in":3600}""");
                }

                return NativePushTestData.Json(HttpStatusCode.OK,
                    """{"name":"projects/demo-project/messages/message-1"}""");
            });
            var timeProvider = new MutableTimeProvider(DateTimeOffset.UnixEpoch);
            using var sender = CreateSender(handler, NativePushTestData.Options(privateKey), timeProvider);

            var sends = Enumerable.Range(0, 8)
                .Select(index => sender.SendAsync(
                    NativePushTestData.Target(pushToken: $"fcm-device-token-{index}"),
                    NativePushTestData.Message(),
                    CancellationToken.None))
                .ToArray();
            await tokenRequestEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            releaseTokenRequest.TrySetResult();
            var results = await Task.WhenAll(sends);

            Assert.All(results, result => Assert.Empty(result));
            Assert.Equal(1, tokenRequests);
            var requests = handler.Requests;
            Assert.Equal(9, requests.Count);

            var tokenRequest = Assert.Single(requests, request =>
                request.Uri.Host == "oauth2.googleapis.com");
            Assert.Equal(HttpMethod.Post, tokenRequest.Method);
            Assert.Equal("https://oauth2.googleapis.com/token", tokenRequest.Uri.AbsoluteUri);
            var form = ParseForm(tokenRequest.Body!);
            Assert.Equal("urn:ietf:params:oauth:grant-type:jwt-bearer", form["grant_type"]);
            Assert.False(string.IsNullOrWhiteSpace(form["assertion"]));
            Assert.DoesNotContain("fcm-device-token", tokenRequest.Body, StringComparison.Ordinal);

            var deliveries = requests.Where(request => request.Uri.Host == "fcm.googleapis.com").ToArray();
            Assert.Equal(8, deliveries.Length);
            var expectedTokens = Enumerable.Range(0, 8).Select(index => $"fcm-device-token-{index}").ToHashSet();
            foreach (var request in deliveries)
            {
                Assert.Equal(HttpMethod.Post, request.Method);
                Assert.Equal("https://fcm.googleapis.com/v1/projects/demo-project/messages:send",
                    request.Uri.AbsoluteUri);
                Assert.Equal("Bearer fcm-access-token", request.Headers["Authorization"]);
                Assert.StartsWith("application/json", request.Headers["Content-Type"], StringComparison.Ordinal);
                Assert.DoesNotContain("fcm-device-token", request.Uri.AbsoluteUri, StringComparison.Ordinal);
                Assert.DoesNotContain("fcm-device-token", string.Join(';', request.Headers),
                    StringComparison.Ordinal);

                using var body = JsonDocument.Parse(request.Body!);
                var message = body.RootElement.GetProperty("message");
                var deviceToken = message.GetProperty("token").GetString();
                Assert.True(expectedTokens.Remove(deviceToken!), "每个并发请求应携带唯一的设备令牌");
                Assert.Equal("标题", message.GetProperty("notification").GetProperty("title").GetString());
                Assert.Equal("内容", message.GetProperty("notification").GetProperty("body").GetString());
                Assert.Equal("notice", message.GetProperty("data").GetProperty("kind").GetString());
                Assert.Equal("1001", message.GetProperty("data").GetProperty("id").GetString());
                Assert.Equal("high", message.GetProperty("android").GetProperty("priority").GetString());
            }

            Assert.Empty(expectedTokens);
        }
    }

    [Fact]
    public async Task 访问令牌应提前过期并重新获取()
    {
        var (privateKey, key) = NativePushTestData.CreateKey();
        using (key)
        {
            var tokenRequests = 0;
            var handler = new StubHandler((request, _) =>
            {
                if (request.RequestUri!.Host == "oauth2.googleapis.com")
                {
                    Interlocked.Increment(ref tokenRequests);
                    return Task.FromResult(NativePushTestData.Json(HttpStatusCode.OK,
                        """{"access_token":"fcm-access-token","expires_in":3600}"""));
                }

                return Task.FromResult(NativePushTestData.Json(HttpStatusCode.OK, "{}"));
            });
            var timeProvider = new MutableTimeProvider(DateTimeOffset.UnixEpoch);
            using var sender = CreateSender(handler, NativePushTestData.Options(privateKey), timeProvider);

            await sender.SendAsync(NativePushTestData.Target(), NativePushTestData.Message());
            timeProvider.Advance(TimeSpan.FromMinutes(58));
            await sender.SendAsync(NativePushTestData.Target(), NativePushTestData.Message());
            Assert.Equal(1, tokenRequests);

            timeProvider.Advance(TimeSpan.FromMinutes(2));
            await sender.SendAsync(NativePushTestData.Target(), NativePushTestData.Message());
            Assert.Equal(2, tokenRequests);
            Assert.Equal(5, handler.Requests.Count);
        }
    }

    [Theory]
    [InlineData(HttpStatusCode.Gone, "")]
    [InlineData(HttpStatusCode.BadRequest, """{"error":{"status":"UNREGISTERED"}}""")]
    [InlineData(HttpStatusCode.BadRequest,
        """{"error":{"details":[{"@type":"type.googleapis.com/google.firebase.fcm.v1.FcmError","errorCode":"UNREGISTERED"}]}}""")]
    public async Task 供应商明确失效时应返回目标(HttpStatusCode status, string body)
    {
        var (privateKey, key) = NativePushTestData.CreateKey();
        using (key)
        {
            var handler = TokenThenHandler(status, body);
            using var sender = CreateSender(handler, NativePushTestData.Options(privateKey));
            var target = NativePushTestData.Target();

            var result = await sender.SendAsync(target, NativePushTestData.Message());

            Assert.Same(target, Assert.Single(result));
        }
    }

    [Fact]
    public async Task 项目不存在响应不得误判为设备令牌失效()
    {
        var (privateKey, key) = NativePushTestData.CreateKey();
        using (key)
        {
            var handler = TokenThenHandler(HttpStatusCode.NotFound,
                """{"error":{"status":"NOT_FOUND","message":"project not found"}}""");
            using var sender = CreateSender(handler, NativePushTestData.Options(privateKey));

            var result = await sender.SendAsync(NativePushTestData.Target(), NativePushTestData.Message());

            Assert.Empty(result);
        }
    }

    [Fact]
    public async Task 限流响应应记录状态码但不得误删目标()
    {
        var (privateKey, key) = NativePushTestData.CreateKey();
        using (key)
        {
            var handler = TokenThenHandler(HttpStatusCode.TooManyRequests, "rate limited");
            var logger = new RecordingLogger<FcmPushSender>();
            using var sender = CreateSender(handler, NativePushTestData.Options(privateKey), logger: logger);

            var result = await sender.SendAsync(NativePushTestData.Target(), NativePushTestData.Message());

            Assert.Empty(result);
            Assert.Contains(logger.Messages, message =>
                message.Contains("Warning", StringComparison.Ordinal)
                && message.Contains("429", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task 传输故障应返回空集合并避免记录令牌与私钥()
    {
        var (privateKey, key) = NativePushTestData.CreateKey();
        using (key)
        {
            var handler = new StubHandler((request, _) =>
            {
                if (request.RequestUri!.Host == "oauth2.googleapis.com")
                {
                    return Task.FromResult(NativePushTestData.Json(HttpStatusCode.OK,
                        """{"access_token":"fcm-access-token-secret","expires_in":3600}"""));
                }

                throw new HttpRequestException("transport failed");
            });
            var logger = new RecordingLogger<FcmPushSender>();
            using var sender = CreateSender(handler, NativePushTestData.Options(privateKey), logger: logger);

            var result = await sender.SendAsync(NativePushTestData.Target(), NativePushTestData.Message());

            Assert.Empty(result);
            var logs = string.Join('\n', logger.Messages);
            Assert.Contains("Warning", logs, StringComparison.Ordinal);
            Assert.DoesNotContain(NativePushTestData.DeviceToken, logs, StringComparison.Ordinal);
            Assert.DoesNotContain(privateKey, logs, StringComparison.Ordinal);
            Assert.DoesNotContain("fcm-access-token-secret", logs, StringComparison.Ordinal);
            Assert.DoesNotContain("Authorization", logs, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task 凭证请求失败应停止投递且不把目标标记失效()
    {
        var (privateKey, key) = NativePushTestData.CreateKey();
        using (key)
        {
            var handler = new StubHandler((_, _) => Task.FromResult(
                NativePushTestData.Json(HttpStatusCode.Unauthorized,
                    """{"error":"invalid_grant","access_token":"must-not-log"}""")));
            var logger = new RecordingLogger<FcmPushSender>();
            using var sender = CreateSender(handler, NativePushTestData.Options(privateKey), logger: logger);

            var result = await sender.SendAsync(NativePushTestData.Target(), NativePushTestData.Message());

            Assert.Empty(result);
            Assert.Single(handler.Requests);
            Assert.Contains(logger.Messages, message =>
                message.Contains("401", StringComparison.Ordinal));
            Assert.DoesNotContain("must-not-log", string.Join('\n', logger.Messages), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task 禁用或未配置FCM时不得发出网络请求()
    {
        var (privateKey, key) = NativePushTestData.CreateKey();
        using (key)
        {
            var handler = new StubHandler((_, _) => throw new InvalidOperationException("不应发送请求"));
            using var disabled = CreateSender(handler,
                NativePushTestData.Options(privateKey, enabled: false));
            using var missing = CreateSender(handler,
                NativePushTestData.Options(privateKey, fcm: false, apns: false));

            Assert.Empty(await disabled.SendAsync(NativePushTestData.Target(), NativePushTestData.Message()));
            Assert.Empty(await missing.SendAsync(NativePushTestData.Target(), NativePushTestData.Message()));
            Assert.Empty(handler.Requests);
        }
    }

    [Fact]
    public async Task 非法项目编号应在构造URL前安全跳过()
    {
        var (privateKey, key) = NativePushTestData.CreateKey();
        using (key)
        {
            var options = NativePushTestData.Options(privateKey);
            options.Fcm.ProjectId = "demo/project";
            var handler = new StubHandler((_, _) => throw new InvalidOperationException("不应发送请求"));
            using var sender = CreateSender(handler, options);

            var result = await sender.SendAsync(NativePushTestData.Target(), NativePushTestData.Message());

            Assert.Empty(result);
            Assert.Empty(handler.Requests);
        }
    }

    private static StubHandler TokenThenHandler(HttpStatusCode status, string body)
    {
        var tokenSent = false;
        return new StubHandler((_, _) =>
        {
            if (!tokenSent)
            {
                tokenSent = true;
                return Task.FromResult(NativePushTestData.Json(HttpStatusCode.OK,
                    """{"access_token":"fcm-access-token","expires_in":3600}"""));
            }

            return Task.FromResult(NativePushTestData.Json(status, body));
        });
    }

    private static FcmPushSender CreateSender(
        StubHandler handler,
        NativePushOptions options,
        MutableTimeProvider? timeProvider = null,
        ILogger<FcmPushSender>? logger = null)
        => new(
            new StubOutboundHttp(handler),
            new StubOptionsMonitor<NativePushOptions>(options),
            timeProvider ?? TimeProvider.System,
            logger ?? NullLogger<FcmPushSender>.Instance);

    private static Dictionary<string, string> ParseForm(string body)
        => body.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => part.Split('=', 2))
            .ToDictionary(parts => Uri.UnescapeDataString(parts[0]),
                parts => Uri.UnescapeDataString(parts[1]));
}