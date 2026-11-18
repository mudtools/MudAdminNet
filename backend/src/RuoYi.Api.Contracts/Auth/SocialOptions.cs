namespace RuoYi.Api.Contracts.Auth;

/// <summary>
/// 第三方平台登录配置（对应源 SocialLoginConfigProperties，justauth.type.{source}）。
/// 仅承载骨架所需核心字段；各平台专属参数（unionId/tenantId/agentId 等）在平台接入时按需扩展。
/// </summary>
public sealed class SocialLoginConfig
{
    /// <summary>应用ID</summary>
    public string? ClientId { get; set; }

    /// <summary>应用密钥</summary>
    public string? ClientSecret { get; set; }

    /// <summary>回调地址</summary>
    public string? RedirectUri { get; set; }

    /// <summary>请求范围（逗号分隔，如 openid,userinfo）</summary>
    public string? Scope { get; set; }

    /// <summary>
    /// 授权端点地址（如 https://gitee.com/oauth/authorize）。
    /// 骨架默认按通用 OAuth2 authorize 拼接：{AuthorizationUrl}?response_type=code&amp;client_id=..&amp;redirect_uri=..&amp;state=..&amp;scope=..
    /// </summary>
    public string? AuthorizationUrl { get; set; }
}

/// <summary>
/// 第三方登录配置聚合（对应源 SocialProperties，前缀 justauth）。
/// </summary>
public sealed class SocialOptions
{
    /// <summary>授权类型键值：key=平台来源（gitee/github/...），value=该平台配置</summary>
    public IDictionary<string, SocialLoginConfig> Type { get; set; } = new Dictionary<string, SocialLoginConfig>(
        StringComparer.OrdinalIgnoreCase);
}