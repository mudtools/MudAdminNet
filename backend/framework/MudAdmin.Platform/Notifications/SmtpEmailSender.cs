using System.Net;
using System.Net.Mail;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Notifications;

namespace MudAdmin.Platform.Notifications;

/// <summary>
/// SMTP 邮件实现（System.Net.Mail；对应源 MailBuilder）。
/// 生产建议替换为 MailKit 以支持 OAuth2/连接复用，端口语义不变。
/// </summary>
public sealed partial class SmtpEmailSender(IOptions<MailOptions> options, ILogger<SmtpEmailSender> logger) : IEmailSender
{
    private readonly MailOptions _options = options.Value;

    public bool Enabled => _options.Enabled;

    public async Task SendAsync(string recipientAddress, string subject, string body,
        CancellationToken cancellationToken = default)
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
            message.To.Add(recipientAddress);

            using var client = new SmtpClient(_options.Host, _options.Port)
            {
                EnableSsl = _options.EnableSsl,
                Timeout = _options.TimeoutMilliseconds
            };
            if (!string.IsNullOrEmpty(_options.UserName))
            {
                client.Credentials = new NetworkCredential(_options.UserName, _options.Password);
            }

            await client.SendMailAsync(message, cancellationToken);
        }
        catch (Exception ex) when (ex is SmtpException or InvalidOperationException or FormatException)
        {
            Log.LogError1(logger, ex, recipientAddress);
            throw new ServiceException(ex.Message);
        }
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "验证码邮件发送异常 => {Email}")]
        public static partial void LogError1(ILogger logger, Exception exception, string email);

    }
}
