namespace MudAdmin.Api.Contracts.Auth;

/// <summary>
/// 第三方授权用户（对应源 JustAuth AuthUser + AuthToken 的合并投影）。
/// 供 Social/Xcx 登录策略与 /auth/social/callback 绑定用例消费；字段与 sys_social 落库一一对应。
/// </summary>
public sealed class SocialAuthUser
{
    /// <summary>用户来源（gitee/github/wechat_open/...）</summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>平台唯一ID（源 AuthUser.uuid；与 Source 拼接为 AuthId）</summary>
    public string Uuid { get; set; } = string.Empty;

    /// <summary>登录账号（源 username）</summary>
    public string? UserName { get; set; }

    /// <summary>用户昵称（源 nickname）</summary>
    public string? NickName { get; set; }

    /// <summary>用户邮箱</summary>
    public string? Email { get; set; }

    /// <summary>头像地址</summary>
    public string? Avatar { get; set; }

    // —— 令牌段（源 AuthToken；部分平台可能缺失）——

    /// <summary>用户的授权令牌</summary>
    public string? AccessToken { get; set; }

    /// <summary>授权令牌有效期（秒）</summary>
    public int? ExpireIn { get; set; }

    /// <summary>刷新令牌</summary>
    public string? RefreshToken { get; set; }

    /// <summary>平台编号唯一id（部分平台=Uuid）</summary>
    public string? OpenId { get; set; }

    /// <summary>用户 unionid</summary>
    public string? UnionId { get; set; }

    /// <summary>授予的权限</summary>
    public string? Scope { get; set; }

    /// <summary>令牌类型</summary>
    public string? TokenType { get; set; }

    /// <summary>id token（OIDC 平台）</summary>
    public string? IdToken { get; set; }

    /// <summary>授权code</summary>
    public string? Code { get; set; }
}