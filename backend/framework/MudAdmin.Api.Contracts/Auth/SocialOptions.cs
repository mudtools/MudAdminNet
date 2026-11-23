namespace MudAdmin.Api.Contracts.Auth;

/// <summary>
/// 第三方平台登录配置（对应源 SocialLoginConfigProperties，justauth.type.{source}）。
/// 承载授权码（OAuth2）流程所需核心字段；各平台专属参数（unionId/tenantId/agentId 等）
/// 在平台接入时按需扩展。Source → 内置平台目录（Infrastructure/Social/OAuth2/PlatformCatalog）
/// 提供各平台令牌/用户信息端点与字段映射；TokenUrl/UserInfoUrl/ServerUrl 可在配置中覆盖，
/// 未收录平台配置完整端点后走通用 OAuth2 流程。
/// </summary>
public sealed class SocialLoginConfig
{
    /// <summary>应用ID（OAuth2 client_id；微信系平台即 appid）</summary>
    public string? ClientId { get; set; }

    /// <summary>应用密钥（OAuth2 client_secret；微信系平台即 appsecret）</summary>
    public string? ClientSecret { get; set; }

    /// <summary>回调地址</summary>
    public string? RedirectUri { get; set; }

    /// <summary>请求范围（逗号分隔，如 openid,userinfo；微信网页授权固定 snsapi_login）</summary>
    public string? Scope { get; set; }

    /// <summary>
    /// 授权端点地址（如 https://gitee.com/oauth/authorize）。
    /// 骨架默认按通用 OAuth2 authorize 拼接：{AuthorizationUrl}?response_type=code&amp;client_id=..&amp;redirect_uri=..&amp;state=..&amp;scope=..
    /// </summary>
    public string? AuthorizationUrl { get; set; }

    /// <summary>
    /// 自托管授权服务器地址（仅 gitea/gitlab/coding 等自托管平台使用，支持 {serverUrl} 占位符；
    /// 对应源 SocialLoginConfigProperties.serverUrl）。
    /// </summary>
    public string? ServerUrl { get; set; }

    /// <summary>
    /// 令牌交换端点（授权码换 access_token）。缺省时使用内置平台目录的默认端点；
    /// 未收录平台必须配置（含 UserInfoUrl）才可完成 OAuth 握手。
    /// </summary>
    public string? TokenUrl { get; set; }

    /// <summary>
    /// 用户信息端点（access_token 拉取平台用户资料）。缺省时使用内置平台目录的默认端点。
    /// </summary>
    public string? UserInfoUrl { get; set; }
}

/// <summary>
/// 第三方登录配置聚合（对应源 SocialProperties，前缀 justauth）。
/// </summary>
public sealed class SocialOptions
{
    /// <summary>授权类型键值：key=平台来源（gitee/github/...），value=该平台配置</summary>
    public IDictionary<string, SocialLoginConfig> Type { get; set; } = new Dictionary<string, SocialLoginConfig>(
        StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 微信小程序密钥映射（appid → appsecret；对应源 XcxAuthStrategy 中"可根据不同appid填入不同密钥"；
    /// 配置路径 justauth.xcxSecrets.{appid}）。登录体携带的 appid 在此查找密钥，缺失即拒绝。
    /// </summary>
    public IDictionary<string, string> XcxSecrets { get; set; } = new Dictionary<string, string>(
        StringComparer.OrdinalIgnoreCase);
}