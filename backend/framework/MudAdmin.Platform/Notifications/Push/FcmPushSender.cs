using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Push;
using MudAdmin.Infrastructure.Abstractions.Http;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Platform.Notifications.Push;

/// <summary>Firebase Cloud Messaging HTTP v1 发送器；访问令牌在内存中缓存并复用。</summary>
public sealed partial class FcmPushSender(
    IOutboundHttpClient outboundHttp,
    IOptionsMonitor<NativePushOptions> options,
    TimeProvider timeProvider,
    ILogger<FcmPushSender> logger) : INativePushSender, IDisposable
{
    private readonly IOutboundHttpClient _outboundHttp = outboundHttp;
    private const string FirebaseMessagingScope = "https://www.googleapis.com/auth/firebase.messaging";
    private const int MaxResponseBodyBytes = 64 * 1024;

    private readonly SemaphoreSlim _accessTokenGate = new(1, 1);
    private readonly object _cacheSync = new();
    private string? _accessToken;
    private string? _credentialHash;
    private long _accessTokenExpiresAtTicks;

    public async Task<IReadOnlyList<NativePushTarget>> SendAsync(
        NativePushTarget target,
        NativePushMessage message,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(message.Data);

        var settings = options.CurrentValue;
        var fcm = settings.Fcm;
        if (!settings.Enabled || fcm is null || !fcm.IsUsable
                                   || !NativePushValidation.IsValidProjectId(fcm.ProjectId)
                                   || !NativePushValidation.IsValidClientEmail(fcm.ClientEmail)
                                   || !NativePushValidation.IsValidHttpsUri(fcm.TokenUri))
        {
            return [];
        }

        if (!IsValidDeviceToken(target.PushToken))
        {
            Log.LogInvalidTarget(logger);
            return [];
        }

        try
        {
            var client = _outboundHttp.CreateClient(OutboundClientKeys.Fcm);
            var accessToken = await GetAccessTokenAsync(fcm, client, ct);
            if (accessToken is null)
            {
                return [];
            }

            var payload = new
            {
                message = new
                {
                    token = target.PushToken,
                    notification = new
                    {
                        title = message.Title,
                        body = message.Body
                    },
                    data = message.Data,
                    android = new
                    {
                        priority = "high"
                    }
                }
            };

            using var request = new HttpRequestMessage(
                HttpMethod.Post,
                $"https://fcm.googleapis.com/v1/projects/{fcm.ProjectId}/messages:send")
            {
                Content = JsonContent.Create(payload)
            };
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
                "Bearer", accessToken);

            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.IsSuccessStatusCode)
            {
                return [];
            }

            var statusCode = (int)response.StatusCode;
            if (response.StatusCode == HttpStatusCode.Gone)
            {
                return [target];
            }

            await response.Content.LoadIntoBufferAsync(MaxResponseBodyBytes, ct);
            var responseBody = await response.Content.ReadAsStringAsync(ct);
            if (IsUnregistered(responseBody))
            {
                return [target];
            }

            Log.LogDeliveryHttpFailure(logger, statusCode);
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
        catch (Exception exception) when (exception is HttpRequestException or IOException or JsonException
                                             or ArgumentException or InvalidOperationException)
        {
            Log.LogDeliveryTransportFailure(logger, exception.GetType().Name);
            return [];
        }
    }

    private async Task<string?> GetAccessTokenAsync(NativePushFcmOptions fcm, HttpClient client, CancellationToken ct)
    {
        var credentialHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{fcm.ProjectId}\u0000{fcm.ClientEmail}\u0000{fcm.PrivateKey}\u0000{fcm.TokenUri}")));

        if (TryGetCachedToken(credentialHash, timeProvider.GetUtcNow(), out var cachedToken))
        {
            return cachedToken;
        }

        await _accessTokenGate.WaitAsync(ct);
        try
        {
            var now = timeProvider.GetUtcNow();
            if (TryGetCachedToken(credentialHash, now, out cachedToken))
            {
                return cachedToken;
            }

            var assertion = NativePushJwt.CreateEs256Jwt(
                fcm.PrivateKey!,
                new Dictionary<string, object?>
                {
                    ["iss"] = fcm.ClientEmail,
                    ["scope"] = FirebaseMessagingScope,
                    ["aud"] = fcm.TokenUri,
                    ["iat"] = now.ToUnixTimeSeconds(),
                    ["exp"] = now.AddHours(1).ToUnixTimeSeconds()
                },
                null,
                now,
                TimeSpan.FromHours(1));

            using var tokenRequest = new HttpRequestMessage(HttpMethod.Post, fcm.TokenUri)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer",
                    ["assertion"] = assertion
                })
            };
            using var tokenResponse = await client.SendAsync(
                tokenRequest, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!tokenResponse.IsSuccessStatusCode)
            {
                Log.LogTokenHttpFailure(logger, (int)tokenResponse.StatusCode);
                return null;
            }

            await tokenResponse.Content.LoadIntoBufferAsync(MaxResponseBodyBytes, ct);
            var tokenBody = await tokenResponse.Content.ReadAsStringAsync(ct);
            var (accessToken, expiresIn) = ParseTokenResponse(tokenBody);
            var expiresAt = now.AddSeconds(expiresIn).AddMinutes(-1);
            lock (_cacheSync)
            {
                _accessToken = accessToken;
                _credentialHash = credentialHash;
                _accessTokenExpiresAtTicks = expiresAt.UtcTicks;
            }

            return accessToken;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException exception)
        {
            Log.LogTokenTransportFailure(logger, exception.GetType().Name);
            return null;
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or CryptographicException
                                             or JsonException or ArgumentException or InvalidOperationException)
        {
            Log.LogTokenTransportFailure(logger, exception.GetType().Name);
            return null;
        }
        finally
        {
            _accessTokenGate.Release();
        }
    }

    private bool TryGetCachedToken(string credentialHash, DateTimeOffset now, out string? accessToken)
    {
        lock (_cacheSync)
        {
            accessToken = _credentialHash == credentialHash
                          && now.UtcTicks < _accessTokenExpiresAtTicks
                ? _accessToken
                : null;
            return accessToken is not null;
        }
    }

    private static (string AccessToken, int ExpiresIn) ParseTokenResponse(string body)
    {
        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("access_token", out var tokenElement)
            || tokenElement.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(tokenElement.GetString())
            || !root.TryGetProperty("expires_in", out var expiresElement)
            || expiresElement.ValueKind != JsonValueKind.Number
            || !expiresElement.TryGetInt32(out var expiresIn)
            || expiresIn <= 0)
        {
            throw new InvalidOperationException("FCM 访问令牌响应格式无效");
        }

        return (tokenElement.GetString()!, expiresIn);
    }

    private static bool IsUnregistered(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("error", out var error)
                || error.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            if (TryGetString(error, "status") == "UNREGISTERED")
            {
                return true;
            }

            return error.TryGetProperty("details", out var details)
                   && details.ValueKind == JsonValueKind.Array
                   && details.EnumerateArray().Any(detail =>
                       detail.ValueKind == JsonValueKind.Object
                       && TryGetString(detail, "errorCode") == "UNREGISTERED");
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string? TryGetString(JsonElement element, string propertyName)
        => element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static bool IsValidDeviceToken(string? token)
        => !string.IsNullOrWhiteSpace(token) && token.Length <= 4096 && !token.Any(char.IsControl);

    public void Dispose() => _accessTokenGate.Dispose();

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "FCM 推送目标格式无效，已跳过")]
        public static partial void LogInvalidTarget(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "FCM 访问令牌请求失败（HTTP {StatusCode}），本次推送跳过")]
        public static partial void LogTokenHttpFailure(ILogger logger, int statusCode);

        [LoggerMessage(Level = LogLevel.Warning, Message = "FCM 访问令牌获取失败（{Reason}），本次推送跳过")]
        public static partial void LogTokenTransportFailure(ILogger logger, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "FCM 推送请求失败（HTTP {StatusCode}），本次推送跳过")]
        public static partial void LogDeliveryHttpFailure(ILogger logger, int statusCode);

        [LoggerMessage(Level = LogLevel.Warning, Message = "FCM 推送传输失败（{Reason}），本次推送跳过")]
        public static partial void LogDeliveryTransportFailure(ILogger logger, string reason);
    }
}