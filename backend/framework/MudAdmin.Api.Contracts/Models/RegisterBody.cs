namespace MudAdmin.Api.Contracts.Models;

/// <summary>
/// 用户注册请求对象（对应源 RegisterBody extends LoginBody：username/password/userType + 验证码）。
/// </summary>
public sealed class RegisterBody
{
    /// <summary>用户名（2–30 位）</summary>
    public string? Username { get; set; }

    /// <summary>密码（5–30 位）</summary>
    public string? Password { get; set; }

    /// <summary>用户类型（sys_user 系统用户；可空沿用默认）</summary>
    public string? UserType { get; set; }

    /// <summary>验证码</summary>
    public string? Code { get; set; }

    /// <summary>验证码唯一标识</summary>
    public string? Uuid { get; set; }
}

/// <summary>
/// 第三方平台登录/绑定请求对象（对应源 SocialLoginBody：source/socialCode/socialState）。
/// </summary>
public sealed class SocialLoginBody
{
    /// <summary>第三方登录平台</summary>
    public string? Source { get; set; }

    /// <summary>第三方登录 code</summary>
    public string? SocialCode { get; set; }

    /// <summary>第三方登录 state</summary>
    public string? SocialState { get; set; }
}