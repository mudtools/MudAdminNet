using System.Text.Json;

using MudAdmin.Api.Contracts.Notifications;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Platform.Notifications.Sms;

/// <summary>
/// 阿里云短信发送实现（对应源 sms4j 的 aliyun blend）：
/// 走 Dysmsapi RPC 签名请求；返回码非 OK 时抛业务异常（调用方据此提示用户，验证码不写缓存）。
/// 失败重试由外层决定（短信非幂等，这里不做自动重试，避免重复扣费/重复发送）。
/// </summary>
public sealed class AliyunSmsSender(HttpClient client, SmsProviderConfig config) : ISmsSender
{
    public async Task SendCodeAsync(string phoneNumber, string templateId, string code,
        CancellationToken ct = default)
    {
        var uri = AliyunSmsSigner.BuildSendSmsUri(config, phoneNumber, templateId, code,
            Guid.NewGuid().ToString("N"), DateTimeOffset.UtcNow);

        using var response = await client.GetAsync(uri, ct);
        var body = await response.Content.ReadAsStringAsync(ct);

        if (!response.IsSuccessStatusCode)
        {
            throw new ServiceException($"短信发送失败（HTTP {(int)response.StatusCode}）：{Trim(body)}");
        }

        var (resultCode, message) = ParseResult(body);
        if (!string.Equals(resultCode, "OK", StringComparison.OrdinalIgnoreCase))
        {
            throw new ServiceException($"短信发送失败：{message ?? Trim(body)}");
        }
    }

    private static (string? Code, string? Message) ParseResult(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            var code = root.TryGetProperty("Code", out var codeElement) ? codeElement.GetString() : null;
            var message = root.TryGetProperty("Message", out var messageElement) ? messageElement.GetString() : null;
            return (code, message);
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }

    private static string Trim(string body)
        => body.Length <= 300 ? body : body[..300] + "…";
}
