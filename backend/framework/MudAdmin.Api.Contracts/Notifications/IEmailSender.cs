namespace MudAdmin.Api.Contracts.Notifications;

/// <summary>
/// 邮件发送端口（对应源 MailBuilder / MailUtil）：实现见 Infrastructure.Notifications.SmtpEmailSender。
/// 发送失败应抛业务异常，由调用方决定是否降级。
/// </summary>
public interface IEmailSender
{
    /// <summary>是否启用（源 spring.mail.enabled；未启用时端点直接拒绝）</summary>
    bool Enabled { get; }

    /// <summary>发送纯文本邮件</summary>
    Task SendAsync(string recipientAddress, string subject, string body,
        CancellationToken cancellationToken = default);
}
