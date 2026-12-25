using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Push;
using MudAdmin.Infrastructure.Abstractions.Http;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Platform.Notifications.Push;

/// <summary>Apple Push Notification service HTTP/2 发送器，使用 ES256 Provider Token。</summary>
public sealed partial class ApnsPushSender(
    IOutboundHttpClient outboundHttp,
    IOptionsMonitor<NativePushOptions> options,
    TimeProvider timeProvider,
    ILogger<ApnsPushSender> logger) : INativePushSender
{
    private readonly IOutboundHttpClient _outboundHttp = outboundHttp;
    private const int MaxResponseBodyBytes = 64 * 1024;

    public async Task<IReadOnlyList<NativePushTarget>> SendAsync(
        NativePushTarget target,
        NativePushMessage message,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(message.Data);

        var settings = options.CurrentValue;
        var apns = settings.Apns;
        if (!settings.Enabled || apns is null || !apns.IsUsable
                                   || !NativePushValidation.IsValidProviderIdentifier(apns.TeamId)
                                   || !NativePushValidation.IsValidProviderIdentifier(apns.KeyId)
                                   || !NativePushValidation.IsValidBundleId(apns.BundleId)
                                   || !NativePushValidation.IsValidHost(apns.Host))
        {
            return [];
        }

        if (!NativePushValidation.IsValidDeviceToken(target.PushToken))
        {
            Log.LogInvalidTarget(logger);
            return [];
        }

        try
        {
            var client = _outboundHttp.CreateClient(OutboundClientKeys.Apns);
            var now = timeProvider.GetUtcNow();
            var lifetime = TimeSpan.FromMinutes(55);
            var providerToken = NativePushJwt.CreateEs256Jwt(
                apns.PrivateKey!,
                new Dictionary<string, object?>
                {
                    ["iss"] = apns.TeamId,
                    ["iat"] = now.ToUnixTimeSeconds(),
                    ["exp"] = now.Add(lifetime).ToUnixTimeSeconds()
                },
                apns.KeyId,
                now,
                lifetime);

            var payload = new
            {
                aps = new
                {
                    alert = new
                    {
                        title = message.Title,
                        body = message.Body
                    },
                    sound = "default"
                },
                data = message.Data
            };

            var deviceToken = target.PushToken.ToLowerInvariant();
            using var request = new HttpRequestMessage(
                HttpMethod.Post,
                $"https://{apns.ResolveHost()}/3/device/{deviceToken}")
            {
                Content = JsonContent.Create(payload)
            };
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
                "Bearer", providerToken);
            request.Headers.TryAddWithoutValidation("apns-topic", apns.BundleId);
            request.Headers.TryAddWithoutValidation("apns-priority", "10");
            request.Headers.TryAddWithoutValidation("apns-push-type", "alert");

            // 成功响应不读正文；仅 400 时有界读取 reason 以识别 BadDeviceToken，且不记录正文。
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.IsSuccessStatusCode)
            {
                return [];
            }

            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone
                || (response.StatusCode == HttpStatusCode.BadRequest
                    && await IsInvalidDeviceTokenAsync(response, ct)))
            {
                return [target];
            }

            Log.LogDeliveryHttpFailure(logger, (int)response.StatusCode);
            return [];
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException exception)
        {
            Log.LogDeliveryTransportFailure(logger, exception.GetType().Name);
            return [];
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or CryptographicException
                                             or JsonException or ArgumentException or InvalidOperationException)
        {
            Log.LogDeliveryTransportFailure(logger, exception.GetType().Name);
            return [];
        }
    }

    private static async Task<bool> IsInvalidDeviceTokenAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            await response.Content.LoadIntoBufferAsync(MaxResponseBodyBytes, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            using var document = JsonDocument.Parse(body);
            return document.RootElement.ValueKind == JsonValueKind.Object
                   && document.RootElement.TryGetProperty("reason", out var reason)
                   && reason.ValueKind == JsonValueKind.String
                   && reason.GetString() is "BadDeviceToken" or "Unregistered";
        }
        catch (Exception exception) when (exception is JsonException or IOException)
        {
            return false;
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "APNs 推送目标或主题格式无效，已跳过")]
        public static partial void LogInvalidTarget(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "APNs 推送请求失败（HTTP {StatusCode}），本次推送跳过")]
        public static partial void LogDeliveryHttpFailure(ILogger logger, int statusCode);

        [LoggerMessage(Level = LogLevel.Warning, Message = "APNs 推送传输失败（{Reason}），本次推送跳过")]
        public static partial void LogDeliveryTransportFailure(ILogger logger, string reason);
    }
}