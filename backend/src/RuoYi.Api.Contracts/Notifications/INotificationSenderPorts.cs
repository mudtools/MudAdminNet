namespace RuoYi.Api.Contracts.Notifications;

/// <summary>
/// 邮件发送端口（对应源 MailBuilder / MailUtil）：实现见 Infrastructure.Notifications.SmtpEmailSender。
/// 发送失败应抛业务异常，由调用方决定是否降级。
/// </summary>
public interface IEmailSender
{
    /// <summary>是否启用（源 spring.mail.enabled；未启用时端点直接拒绝）</summary>
    bool Enabled { get; }

    /// <summary>发送纯文本邮件</summary>
    Task SendAsync(string to, string subject, string body, CancellationToken ct = default);
}

/// <summary>
/// 短信发送端口（对应源 SmsBlend/SmsFactory 的聚合能力）。
/// 默认实现仅记录日志（开发环境可用）；生产接入厂商 SDK 时替换实现，不改调用方。
/// </summary>
public interface ISmsSender
{
    /// <summary>发送验证码短信（模板 + 变量）</summary>
    Task SendCodeAsync(string phoneNumber, string templateId, string code, CancellationToken ct = default);
}

/// <summary>
/// 限流端口（对应源 @RateLimiter(key, time, count)）：
/// Redis 计数器 + 固定窗口，超限返回 false，由调用方转为业务错误。
/// </summary>
public interface IRateLimiter
{
    /// <summary>在 <paramref name="window"/> 内最多允许 <paramref name="limit"/> 次</summary>
    Task<bool> TryAcquireAsync(string key, TimeSpan window, int limit, CancellationToken ct = default);
}