namespace RuoYi.Api.Contracts.Models;

/// <summary>
/// 通用登录请求对象（对应源 LoginBody：clientId/grantType/code/uuid）
/// </summary>
public class LoginBody
{
    /// <summary>客户端id</summary>
    public string? ClientId { get; set; }

    /// <summary>授权类型（password/sms/email/social/xcx）</summary>
    public string? GrantType { get; set; }

    /// <summary>验证码</summary>
    public string? Code { get; set; }

    /// <summary>验证码唯一标识</summary>
    public string? Uuid { get; set; }

    // —— 以下为各登录策略扩展字段 ——

    /// <summary>用户名（password 策略）</summary>
    public string? Username { get; set; }

    /// <summary>密码（password 策略）</summary>
    public string? Password { get; set; }

    /// <summary>手机号（sms 策略）</summary>
    public string? Phone { get; set; }

    /// <summary>邮箱（email 策略）</summary>
    public string? Email { get; set; }

    /// <summary>租户标识/xcx code（xcx 策略）</summary>
    public string? TenantId { get; set; }

    /// <summary>第三方登录来源（social 策略，gitee/github/...）</summary>
    public string? Source { get; set; }

    /// <summary>第三方授权 code（social 策略）</summary>
    public string? SocialCode { get; set; }

    /// <summary>第三方授权 state（social 策略）</summary>
    public string? SocialState { get; set; }
}

/// <summary>手机号短信注册/登录请求（对应 RegisterBody 短信字段）</summary>
public sealed record SmsLoginBody(string? Phone, string? SmsCode);