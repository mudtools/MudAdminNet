using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using RuoYi.SharedKernel.Options;

namespace RuoYi.Infrastructure.Notifications.Sms;

/// <summary>
/// 阿里云短信 OpenAPI（Dysmsapi 2017-05-25，RPC 风格）签名器。
/// 纯函数实现：给定 nonce 与时间戳即产出确定性 URL，便于单测与回放；
/// 签名算法与官方文档一致——HMAC-SHA1(AccessKeySecret + "&") 对
/// 「GET&amp;%2F&amp;规范化查询串」做 Base64。
/// </summary>
public static class AliyunSmsSigner
{
    /// <summary>默认端点</summary>
    public const string DefaultEndpoint = "https://dysmsapi.aliyuncs.com";

    /// <summary>API 版本</summary>
    public const string ApiVersion = "2017-05-25";

    /// <summary>
    /// 构造 SendSms 请求 URL（含签名）。
    /// <paramref name="templateCode"/> 为空时回落到配置的默认模板。
    /// </summary>
    public static Uri BuildSendSmsUri(SmsProviderConfig config, string phoneNumber, string templateCode,
        string code, string signatureNonce, DateTimeOffset timestamp)
    {
        if (!config.IsUsable)
        {
            throw new InvalidOperationException("短信配置不完整：需要 AccessKeyId/AccessKeySecret/SignName");
        }

        var template = string.IsNullOrWhiteSpace(templateCode) ? config.TemplateCode : templateCode;
        if (string.IsNullOrWhiteSpace(template))
        {
            throw new InvalidOperationException("短信模板编码为空：请在配置或调用方指定 TemplateCode");
        }

        var parameters = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["AccessKeyId"] = config.AccessKeyId!,
            ["Action"] = "SendSms",
            ["Format"] = "JSON",
            ["PhoneNumbers"] = phoneNumber,
            ["RegionId"] = string.IsNullOrWhiteSpace(config.RegionId) ? "cn-hangzhou" : config.RegionId!,
            ["SignName"] = config.SignName!,
            ["SignatureMethod"] = "HMAC-SHA1",
            ["SignatureNonce"] = signatureNonce,
            ["SignatureVersion"] = "1.0",
            ["TemplateCode"] = template,
            ["TemplateParam"] = JsonSerializer.Serialize(new Dictionary<string, string> { ["code"] = code }),
            ["Timestamp"] = timestamp.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
            ["Version"] = ApiVersion,
        };

        var canonicalized = string.Join("&", parameters.Select(pair =>
            $"{PercentEncode(pair.Key)}={PercentEncode(pair.Value)}"));
        var stringToSign = "GET&%2F&" + PercentEncode(canonicalized);

        using var hmac = new HMACSHA1(Encoding.UTF8.GetBytes(config.AccessKeySecret + "&"));
        var signature = Convert.ToBase64String(
            hmac.ComputeHash(Encoding.UTF8.GetBytes(stringToSign)));

        var endpoint = string.IsNullOrWhiteSpace(config.Endpoint) ? DefaultEndpoint : config.Endpoint!;
        return new Uri($"{endpoint.TrimEnd('/')}?{canonicalized}&Signature={PercentEncode(signature)}");
    }

    /// <summary>RFC 3986 百分号编码（空格 %20、* %2A、~ 保留，与服务端签名规则一致）</summary>
    public static string PercentEncode(string value)
        => Uri.EscapeDataString(value)
            .Replace("+", "%20", StringComparison.Ordinal)
            .Replace("*", "%2A", StringComparison.Ordinal)
            .Replace("%7E", "~", StringComparison.OrdinalIgnoreCase);
}
