using Microsoft.Extensions.Logging;

using RuoYi.Api.Contracts.Notifications;

namespace RuoYi.Infrastructure.Notifications;

/// <summary>
/// 短信发送默认实现：仅记录日志并视为成功（开发/未接入厂商时可用）。
/// 生产接入厂商（阿里云/腾讯云等）时替换 ISmsSender 实现，调用方不变。
/// </summary>
public sealed partial class LoggingSmsSender(ILogger<LoggingSmsSender> logger) : ISmsSender
{
    [LoggerMessage(Level = LogLevel.Information, Message = "短信验证码已生成（未接入厂商，仅日志）：phone={Phone}, template={Template}, code={Code}")]
    private partial void LogSmsSent(string phone, string template, string code);

    public Task SendCodeAsync(string phoneNumber, string templateId, string code, CancellationToken ct = default)
    {
        phoneNumber = MaskPhone(phoneNumber);
        LogSmsSent(phoneNumber, templateId, code);
        return Task.CompletedTask;
    }

    private static string MaskPhone(string phoneNumber)
        => phoneNumber.Length >= 7 ? phoneNumber[..3] + "****" + phoneNumber[^4..] : phoneNumber;
}
