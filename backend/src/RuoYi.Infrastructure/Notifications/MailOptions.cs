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
