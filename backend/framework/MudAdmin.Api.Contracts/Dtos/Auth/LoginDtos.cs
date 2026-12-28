using System.Text.Json.Serialization;

namespace MudAdmin.Api.Contracts.Dtos.Auth;

/// <summary>
/// 登录成功后的令牌信息返回对象（snake_case 契约）。
/// </summary>
public class LoginVo
{
    /// <summary>授权令牌</summary>
    [JsonPropertyName("access_token")]
    public string? AccessToken { get; set; }

    /// <summary>刷新令牌</summary>
    [JsonPropertyName("refresh_token")]
    public string? RefreshToken { get; set; }

    /// <summary>授权令牌 access_token 的有效期（秒）</summary>
    [JsonPropertyName("expire_in")]
    public long? ExpireIn { get; set; }

    /// <summary>刷新令牌 refresh_token 的有效期（秒）</summary>
    [JsonPropertyName("refresh_expire_in")]
    public long? RefreshExpireIn { get; set; }

    /// <summary>应用id</summary>
    [JsonPropertyName("client_id")]
    public string? ClientId { get; set; }

    /// <summary>令牌权限</summary>
    public string? Scope { get; set; }

    /// <summary>用户 openid</summary>
    public string? Openid { get; set; }
}

/// <summary>刷新令牌入参（POST /auth/refresh）</summary>
public class RefreshTokenBody
{
    /// <summary>刷新令牌</summary>
    [JsonPropertyName("refresh_token")]
    public string? RefreshToken { get; set; }

    /// <summary>当前客户端版本</summary>
    public string? ClientVersion { get; set; }
}

/// <summary>用户信息返回（getInfo 响应 data：user/roles/permissions）</summary>
public class UserInfoVo
{
    /// <summary>用户信息</summary>
    public object? User { get; set; }

    /// <summary>角色权限（roleKey 集合）</summary>
    public ICollection<string> Roles { get; set; } = [];

    /// <summary>菜单权限（perms 集合）</summary>
    public ICollection<string> Permissions { get; set; } = [];
}

// 说明：客户端配置 DTO 统一使用 MudAdmin.Api.Contracts.Dtos.System.SysClientVo（管理端 VO，含规则串列表），
// 登录链路直接注入 Domain.System.SysClient，不再保留重复的契约类型。

/// <summary>
/// 通用登录请求对象
/// 前端加密体解密后同样落到该结构，grantType 路由策略。
/// 字段名与源端 JSON 契约一致（phoneNumber/smsCode/email/emailCode/appid/xcxCode）。
/// </summary>
public class LoginBody
{
    /// <summary>客户端id</summary>
    public string? ClientId { get; set; }

    /// <summary>设备类型（pc/app/xcx）</summary>
    public string? DeviceType { get; set; }

    /// <summary>设备实例标识</summary>
    public string? DeviceId { get; set; }

    /// <summary>客户端版本</summary>
    public string? ClientVersion { get; set; }

    /// <summary>授权类型（password/sms/email/social/xcx）</summary>
    public string? GrantType { get; set; }

    /// <summary>验证码</summary>
    public string? Code { get; set; }

    /// <summary>验证码唯一标识</summary>
    public string? Uuid { get; set; }

    // 以下为各登录策略扩展字段（源 Password/Sms/Email/Social/Xcx/Register 子类）

    /// <summary>用户名（password 策略 / 注册）</summary>
    public string? Username { get; set; }

    /// <summary>密码（password 策略 / 注册）</summary>
    public string? Password { get; set; }

    /// <summary>用户类型（注册；sys_user 系统用户）</summary>
    public string? UserType { get; set; }

    /// <summary>手机号（sms 策略）</summary>
    [JsonPropertyName("phoneNumber")]
    public string? PhoneNumber { get; set; }

    /// <summary>短信验证码（sms 策略）</summary>
    [JsonPropertyName("smsCode")]
    public string? SmsCode { get; set; }

    /// <summary>邮箱（email 策略）</summary>
    public string? Email { get; set; }

    /// <summary>邮箱验证码（email 策略）</summary>
    [JsonPropertyName("emailCode")]
    public string? EmailCode { get; set; }

    /// <summary>第三方登录来源（social 策略，gitee/github/...）</summary>
    public string? Source { get; set; }

    /// <summary>第三方授权 code（social 策略）</summary>
    [JsonPropertyName("socialCode")]
    public string? SocialCode { get; set; }

    /// <summary>第三方授权 state（social 策略）</summary>
    [JsonPropertyName("socialState")]
    public string? SocialState { get; set; }

    /// <summary>小程序 appid（xcx 策略，多小程序识别使用）</summary>
    public string? Appid { get; set; }

    /// <summary>小程序 code（xcx 策略，wx.login 授权后获取）</summary>
    [JsonPropertyName("xcxCode")]
    public string? XcxCode { get; set; }
}
