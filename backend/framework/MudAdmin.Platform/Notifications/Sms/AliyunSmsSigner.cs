using System.Globalization;
using System.Text.Json;

using AlibabaCloud.OpenApiUtil;

using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Platform.Notifications.Sms;

/// <summary>阿里云短信 OpenAPI（Dysmsapi 2017-05-25，RPC 风格）签名器，RPC 签名委托官方 OpenApiUtil。</summary>
public static class AliyunSmsSigner
{
    /// <summary>默认端点</summary>
    public const string DefaultEndpoint = "https://dysmsapi.aliyuncs.com";

    /// <summary>API 版本</summary>
    public const string ApiVersion = "2017-05-25";

    /// <summary>模板参数序列化选项（camelCase + 忽略 null）</summary>
    private static readonly JsonSerializerOptions JsonOptions = JsonDefaults.Web;

    /// <summary>
    /// 构造 SendSms 请求 URL（含签名）。
    /// <paramref name="templateCode"/> 为空时回落到配置的默认模板。
    /// </summary>
    public static Uri BuildSendSmsUri(SmsProviderConfig config, string phoneNumber, string templateCode,
        string code, string signatureNonce, DateTimeOffset timestamp)
    {
        var accessKeySecret = config.AccessKeySecret;
        if (!config.IsUsable || accessKeySecret is null)
        {
            throw new InvalidOperationException("短信配置不完整：需要 AccessKeyId/AccessKeySecret/SignName");
        }

        var template = string.IsNullOrWhiteSpace(templateCode) ? config.TemplateCode : templateCode;
        if (string.IsNullOrWhiteSpace(template))
        {
            throw new InvalidOperationException("短信模板编码为空：请在配置或调用方指定 TemplateCode");
        }

        var parameters = new Dictionary<string, string>(StringComparer.Ordinal)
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
            ["TemplateParam"] = JsonSerializer.Serialize(new Dictionary<string, string> { ["code"] = code }, JsonOptions),
            ["Timestamp"] = timestamp.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
            ["Version"] = ApiVersion,
        };

        var canonicalized = string.Join("&", parameters
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => $"{PercentEncode(pair.Key)}={PercentEncode(pair.Value)}"));
        var signature = Client.GetRPCSignature(parameters, "GET", accessKeySecret);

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
