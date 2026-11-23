using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Notifications;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Platform.Notifications.Sms;

/// <summary>
/// 短信聚合层（对应源 SmsFactory / SmsBlend 多配置选择）：
/// 按 <see cref="SmsOptions.DefaultConfigKey"/> 或第一套有效配置选厂商，
/// 未启用 / 未配置 / provider=logging 时退化为日志实现（开发环境零依赖，不阻断登录流程）。
/// 厂商扩展点：新增 provider 分支即可，调用方（验证码用例）不感知。
/// </summary>
public sealed class SmsSenderRouter(
    IOptionsMonitor<SmsOptions> options,
    IHttpClientFactory httpClientFactory,
    LoggingSmsSender loggingSender) : ISmsSender
{
    /// <summary>命名 HttpClient（超时/连接池统一管理）</summary>
    public const string HttpClientName = "sms";

    /// <summary>厂商标识：日志</summary>
    public const string LoggingProvider = "logging";

    /// <summary>厂商标识：阿里云</summary>
    public const string AliyunProvider = "aliyun";

    public Task SendCodeAsync(string phoneNumber, string templateId, string code, CancellationToken ct = default)
    {
        var settings = options.CurrentValue;
        var config = settings.ResolveDefaultConfig();

        // 未启用 / 无可用配置 → 日志兜底（开发环境零依赖，不阻断登录流程）
        if (config is null)
        {
            return loggingSender.SendCodeAsync(phoneNumber, templateId, code, ct);
        }

        var provider = config.Provider;
        if (string.Equals(provider, LoggingProvider, StringComparison.OrdinalIgnoreCase))
        {
            return loggingSender.SendCodeAsync(phoneNumber, templateId, code, ct);
        }

        if (string.Equals(provider, AliyunProvider, StringComparison.OrdinalIgnoreCase))
        {
            var sender = new AliyunSmsSender(httpClientFactory.CreateClient(HttpClientName), config);
            return sender.SendCodeAsync(phoneNumber, templateId, code, ct);
        }

        throw new ServiceException($"不支持的短信服务商：{provider}");
    }
}
