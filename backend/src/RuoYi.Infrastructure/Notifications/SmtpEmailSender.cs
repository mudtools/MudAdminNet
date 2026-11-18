using System.Net;
using System.Net.Mail;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RuoYi.Api.Contracts.Excel;
using RuoYi.Api.Contracts.Notifications;
using RuoYi.Api.Contracts.Persistence;
using RuoYi.SharedKernel.Exceptions;

namespace RuoYi.Infrastructure.Notifications;

/// <summary>邮件配置（对应源 spring.mail.*）</summary>
public sealed class MailOptions
{
    /// <summary>是否启用（关闭时 /resource/email/code 直接拒绝）</summary>
    public bool Enabled { get; set; }

    /// <summary>SMTP 主机</summary>
    public string Host { get; set; } = "localhost";

    /// <summary>SMTP 端口</summary>
    public int Port { get; set; } = 25;

    /// <summary>是否启用 SSL</summary>
    public bool EnableSsl { get; set; }

    /// <summary>发件人地址</summary>
    public string From { get; set; } = "noreply@localhost";

    /// <summary>发件人显示名</summary>
    public string? FromName { get; set; }

    /// <summary>账号（可空，匿名中继时不填）</summary>
    public string? UserName { get; set; }

    /// <summary>密码</summary>
    public string? Password { get; set; }

    /// <summary>超时（毫秒）</summary>
    public int TimeoutMilliseconds { get; set; } = 10000;
}

/// <summary>
/// SMTP 邮件实现（System.Net.Mail；对应源 MailBuilder）。
/// 生产建议替换为 MailKit 以支持 OAuth2/连接复用，端口语义不变。
/// </summary>
public sealed class SmtpEmailSender(IOptions<MailOptions> options, ILogger<SmtpEmailSender> logger) : IEmailSender
{
    private readonly MailOptions _options = options.Value;

    public bool Enabled => _options.Enabled;

    public async Task SendAsync(string to, string subject, string body, CancellationToken ct = default)
    {
        if (!_options.Enabled)
        {
            throw new ServiceException("当前系统没有开启邮箱功能！");
        }

        try
        {
            using var message = new MailMessage
            {
                From = new MailAddress(_options.From, _options.FromName),
                Subject = subject,
                Body = body,
                IsBodyHtml = false
            };
            message.To.Add(to);

            using var client = new SmtpClient(_options.Host, _options.Port)
            {
                EnableSsl = _options.EnableSsl,
                Timeout = _options.TimeoutMilliseconds
            };
            if (!string.IsNullOrEmpty(_options.UserName))
            {
                client.Credentials = new NetworkCredential(_options.UserName, _options.Password);
            }

            await client.SendMailAsync(message, ct);
        }
        catch (Exception ex) when (ex is SmtpException or InvalidOperationException or FormatException)
        {
            logger.LogError(ex, "验证码邮件发送异常 => {Email}", to);
            throw new ServiceException(ex.Message);
        }
    }
}

/// <summary>
/// 短信发送默认实现：仅记录日志并视为成功（开发/未接入厂商时可用）。
/// 生产接入厂商（阿里云/腾讯云等）时替换 ISmsSender 实现，调用方不变。
/// </summary>
public sealed class LoggingSmsSender(ILogger<LoggingSmsSender> logger) : ISmsSender
{
    public Task SendCodeAsync(string phoneNumber, string templateId, string code, CancellationToken ct = default)
    {
        logger.LogInformation("短信验证码已生成（未接入厂商，仅日志）：phone={Phone}, template={Template}, code={Code}",
            MaskPhone(phoneNumber), templateId, code);
        return Task.CompletedTask;
    }

    private static string MaskPhone(string phoneNumber)
        => phoneNumber.Length >= 7 ? phoneNumber[..3] + "****" + phoneNumber[^4..] : phoneNumber;
}
