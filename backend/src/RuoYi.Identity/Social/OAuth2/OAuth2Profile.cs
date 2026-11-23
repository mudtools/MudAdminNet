using System.Net.Http;

namespace RuoYi.Infrastructure.Social.OAuth2;

/// <summary>用户信息端点访问令牌的携带方式</summary>
internal enum UserInfoAuthStyle
{
    /// <summary>查询参数（?access_token=..，gitee/oschina/baidu/wechat/qq 等）</summary>
    QueryAccessToken,

    /// <summary>Authorization: Bearer 头（github/gitea/gitlab 等）</summary>
    BearerHeader
}

/// <summary>令牌响应解析方式</summary>
internal enum TokenResponseStyle
{
    /// <summary>JSON（绝大多数平台）</summary>
    Json,

    /// <summary>URL 编码键值对（QQ：access_token=..&amp;expires_in=..）</summary>
    FormEncoded
}

/// <summary>
/// 平台 OAuth2 声明式配置：描述"授权码换令牌 + 拉取用户信息"两步的平台差异
/// （对应源 JustAuth 各 AuthRequest 实现中差异点的声明式收敛）。
/// 端点 URL 支持 {serverUrl} 占位符（自托管平台）；用户信息查询/表单值支持
/// {token}/{openid}/{uid}/{clientId} 占位符；字段值为 JSON 点路径（如 "id"、"data.user.id"）。
/// 未收录平台由配置提供 TokenUrl/UserInfoUrl 后复用标准流程（见 PlatformCatalog.FromConfig）。
/// </summary>
internal sealed record OAuth2Profile
{
    /// <summary>平台来源（gitee/github/...，OrdinalIgnoreCase 匹配）</summary>
    public required string Source { get; init; }

    /// <summary>自托管平台缺省服务器地址（gitea/gitlab 等；配置 ServerUrl 优先于它）</summary>
    public string? DefaultServerUrl { get; init; }

    /// <summary>授权参数名（默认 client_id；微信系平台为 appid）</summary>
    public string AuthorizeClientIdParam { get; init; } = "client_id";

    // —— 令牌交换 ——

    /// <summary>令牌端点（支持 {serverUrl} 占位符）</summary>
    public required string TokenUrlTemplate { get; init; }

    /// <summary>令牌请求方法（默认 POST 表单；微信系为 GET+Query）</summary>
    public HttpMethod TokenMethod { get; init; } = HttpMethod.Post;

    /// <summary>令牌响应解析方式（默认 JSON；QQ 为表单键值对）</summary>
    public TokenResponseStyle TokenResponseStyle { get; init; } = TokenResponseStyle.Json;

    /// <summary>令牌请求是否带 Accept: application/json（github 不带头则返回表单格式）</summary>
    public bool TokenAcceptJson { get; init; }

    /// <summary>access_token 字段名（默认 access_token）</summary>
    public string AccessTokenField { get; init; } = "access_token";

    /// <summary>令牌请求参数名：client_id（默认 client_id；微信系为 appid）</summary>
    public string TokenClientIdParam { get; init; } = "client_id";

    /// <summary>令牌请求参数名：client_secret（默认 client_secret；微信系为 secret）</summary>
    public string TokenClientSecretParam { get; init; } = "client_secret";

    /// <summary>令牌请求是否携带 redirect_uri（默认带；微信·小程序网页授权不带）</summary>
    public bool IncludeRedirectUriInToken { get; init; } = true;

    /// <summary>令牌请求静态表单/查询参数（如 grant_type=authorization_code）</summary>
    public Dictionary<string, string> TokenExtraParams { get; init; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["grant_type"] = "authorization_code"
    };

    /// <summary>令牌响应中的 openid 字段（微信网页授权；用于回填用户信息 {openid}）</summary>
    public string? OpenIdFieldInToken { get; init; }

    /// <summary>令牌响应中的 unionid 字段（微信网页授权）</summary>
    public string? UnionIdFieldInToken { get; init; }

    /// <summary>令牌响应中的 uid 字段（微博；用于回填用户信息 {uid}）</summary>
    public string? UidFieldInToken { get; init; }

    /// <summary>openid 拉取端点（QQ：返回 JSONP 包裹的 callback(...)），仅在令牌响应无 openid 时请求</summary>
    public string? OpenIdJsonpUrlTemplate { get; init; }

    // —— 用户信息 ——

    /// <summary>用户信息端点（支持 {serverUrl} 占位符）</summary>
    public string? UserInfoUrlTemplate { get; init; }

    /// <summary>用户信息请求访问令牌携带方式</summary>
    public UserInfoAuthStyle UserInfoAuthStyle { get; init; } = UserInfoAuthStyle.QueryAccessToken;

    /// <summary>用户信息请求静态/占位查询参数（值支持 {token}/{openid}/{uid}/{clientId}）</summary>
    public Dictionary<string, string> UserInfoExtraQuery { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>用户信息请求固定头（github 需 User-Agent）</summary>
    public Dictionary<string, string> UserInfoHeaders { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    // —— 用户信息字段映射（JSON 点路径；缺失/无值自动取 null）——

    /// <summary>平台唯一 ID（源 AuthUser.uuid）</summary>
    public required string UuidField { get; init; }

    /// <summary>登录账号（可为 null，部分平台无此概念）</summary>
    public string? UserNameField { get; init; }

    /// <summary>用户昵称</summary>
    public required string NickNameField { get; init; }

    /// <summary>头像字段候选（按序取第一个非空值）</summary>
    public IReadOnlyList<string> AvatarFields { get; init; } = Array.Empty<string>();

    /// <summary>邮箱</summary>
    public string? EmailField { get; init; }

    /// <summary>用户信息中的 openid 字段（微信 openid / QQ 用户信息无，回退令牌/JSONP openid）</summary>
    public string? OpenIdFieldInUserInfo { get; init; }

    /// <summary>用户信息中的 unionid 字段（微信）</summary>
    public string? UnionIdFieldInUserInfo { get; init; }

    /// <summary>头像格式化（百度 portrait → https://himg.bdimg.com/sys/portraitn/item/{0}）</summary>
    public string? AvatarUrlFormat { get; init; }
}

/// <summary>OAuth2 令牌交换结果（各平台响应字段的收敛投影；可空字段表示该平台缺失）</summary>
internal sealed record OAuth2Token(
    string AccessToken,
    string? RefreshToken,
    int? ExpireIn,
    string? TokenType,
    string? Scope,
    string? OpenId,
    string? UnionId,
    string? Uid);