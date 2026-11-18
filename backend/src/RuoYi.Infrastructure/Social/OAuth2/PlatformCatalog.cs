using System.Net.Http;

using RuoYi.Api.Contracts.Auth;

namespace RuoYi.Infrastructure.Social.OAuth2;

/// <summary>
/// 内置平台 OAuth2 目录（对应源 JustAuth AuthRequest 工厂"标准授权码"子集的声明式收敛）。
/// 端点与字段取自各平台公开 OAuth2 文档（2026-11 核对）；字段值为用户信息 JSON 的点路径。
/// 未收录平台（dingtalk/alipay_lifecode/microsoft/...）需在配置补齐 token-url + user-info-url，
/// 由 <see cref="FromConfig"/> 兜底为通用标准流程（默认字段映射见其注释）。
/// </summary>
internal static class PlatformCatalog
{
    /// <summary>按平台来源解析内置目录；未收录返回 null（走配置兜底）</summary>
    public static OAuth2Profile? Resolve(string source) =>
        BySource.TryGetValue(source, out var profile) ? profile : null;

    /// <summary>
    /// 配置兜底：未收录平台（或内置端点被 TokenUrl/UserInfoUrl 覆盖）构建通用标准流程。
    /// 默认字段映射按各平台公开惯例取值（uuid/id、username、nickname、avatar 系列、email），
    /// 命中不了时由 OAuth2Flow 回退 openid/uid。
    /// </summary>
    public static OAuth2Profile FromConfig(string source, SocialLoginConfig config)
    {
        if (string.IsNullOrEmpty(config.TokenUrl) || string.IsNullOrEmpty(config.UserInfoUrl))
        {
            throw new ServiceException($"第三方平台 {source} 的 OAuth 授权回调尚未接入（需配置 token-url / user-info-url）");
        }
        return new OAuth2Profile
        {
            Source = source,
            TokenUrlTemplate = config.TokenUrl,
            UserInfoUrlTemplate = config.UserInfoUrl,
            UuidField = "uuid",
            UserNameField = "username",
            NickNameField = "nickname",
            AvatarFields = ["avatar_url", "avatar", "headimgurl", "icon"],
            EmailField = "email"
        };
    }

    private static readonly Dictionary<string, OAuth2Profile> BySource = new(StringComparer.OrdinalIgnoreCase)
    {
        // ── 标准授权码：POST 表单换令牌（JSON 响应）+ Query access_token 拉用户 ──
        ["gitee"] = new()
        {
            Source = "gitee",
            TokenUrlTemplate = "https://gitee.com/oauth/token",
            UserInfoUrlTemplate = "https://gitee.com/api/v5/user",
            UuidField = "id",
            UserNameField = "login",
            NickNameField = "name",
            AvatarFields = ["avatar_url"],
            EmailField = "email"
        },
        ["oschina"] = new()
        {
            Source = "oschina",
            TokenUrlTemplate = "https://www.oschina.net/action/openapi/token",
            UserInfoUrlTemplate = "https://www.oschina.net/action/openapi/user",
            UuidField = "id",
            UserNameField = "name",
            NickNameField = "name",
            AvatarFields = ["avatar"],
            EmailField = "email"
        },
        ["baidu"] = new()
        {
            Source = "baidu",
            TokenUrlTemplate = "https://openapi.baidu.com/oauth/2.0/token",
            UserInfoUrlTemplate = "https://openapi.baidu.com/rest/2.0/passport/users/getLoggedInUser",
            UuidField = "userid",
            UserNameField = "uname",
            NickNameField = "uname",
            AvatarFields = ["portrait"],
            // portrait 仅为文件名，需拼完整头像地址（源 JustAuth 同规则）
            AvatarUrlFormat = "https://himg.bdimg.com/sys/portraitn/item/{0}",
            EmailField = null
        },

        // ── Bearer 头携带令牌 ──
        ["github"] = new()
        {
            Source = "github",
            TokenUrlTemplate = "https://github.com/login/oauth/access_token",
            // GitHub 令牌端点默认返回表单格式，必须带 Accept: application/json 才返回 JSON
            TokenAcceptJson = true,
            TokenExtraParams = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["grant_type"] = "authorization_code"
            },
            UserInfoUrlTemplate = "https://api.github.com/user",
            UserInfoAuthStyle = UserInfoAuthStyle.BearerHeader,
            // GitHub API 强制要求 User-Agent，缺失返回 403
            UserInfoHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["User-Agent"] = "RuoYi.Net"
            },
            UuidField = "id",
            UserNameField = "login",
            NickNameField = "name",
            AvatarFields = ["avatar_url"],
            EmailField = "email"
        },
        ["gitea"] = new()
        {
            Source = "gitea",
            DefaultServerUrl = "https://gitea.com",
            TokenUrlTemplate = "{serverUrl}/login/oauth/access_token",
            UserInfoUrlTemplate = "{serverUrl}/api/v1/user",
            UserInfoAuthStyle = UserInfoAuthStyle.BearerHeader,
            UuidField = "id",
            UserNameField = "login",
            NickNameField = "full_name",
            AvatarFields = ["avatar_url"],
            EmailField = "email"
        },
        ["gitlab"] = new()
        {
            Source = "gitlab",
            DefaultServerUrl = "https://gitlab.com",
            TokenUrlTemplate = "{serverUrl}/oauth/token",
            UserInfoUrlTemplate = "{serverUrl}/api/v1/user",
            UserInfoAuthStyle = UserInfoAuthStyle.BearerHeader,
            UuidField = "id",
            UserNameField = "username",
            NickNameField = "name",
            AvatarFields = ["avatar_url"],
            EmailField = "email"
        },

        // ── 微信网页授权：GET 换令牌（令牌内含 openid/unionid）+ 附加 openid 拉用户 ──
        ["wechat_open"] = WeChatProfile("wechat_open"),
        ["wechat_mp"] = WeChatProfile("wechat_mp"),

        // ── QQ：令牌为表单键值对 + JSONP 拉 openid ──
        ["qq"] = new()
        {
            Source = "qq",
            TokenUrlTemplate = "https://graph.qq.com/oauth2.0/token",
            TokenResponseStyle = TokenResponseStyle.FormEncoded,
            OpenIdJsonpUrlTemplate = "https://graph.qq.com/oauth2.0/me",
            UserInfoUrlTemplate = "https://graph.qq.com/user/get_user_info",
            UserInfoExtraQuery = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["oauth_consumer_key"] = "{clientId}",
                ["openid"] = "{openid}"
            },
            UuidField = "openid",
            UserNameField = null,
            NickNameField = "nickname",
            AvatarFields = ["figureurl_qq_2", "figureurl_qq_1"],
            EmailField = null
        },

        // ── 微博：令牌含 uid，用户信息需 uid 参数 ──
        ["weibo"] = new()
        {
            Source = "weibo",
            TokenUrlTemplate = "https://api.weibo.com/oauth2/access_token",
            UidFieldInToken = "uid",
            UserInfoUrlTemplate = "https://api.weibo.com/2/users/show.json",
            UserInfoExtraQuery = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["uid"] = "{uid}"
            },
            UuidField = "id",
            UserNameField = "screen_name",
            NickNameField = "screen_name",
            AvatarFields = ["avatar_hd", "avatar_large", "avatar"],
            EmailField = "email"
        }
    };

    /// <summary>微信系平台声明（网页授权共用令牌/用户信息端点；授权地址走配置 AuthorizationUrl）</summary>
    private static OAuth2Profile WeChatProfile(string source) => new()
    {
            Source = source,
            AuthorizeClientIdParam = "appid",
            TokenClientIdParam = "appid",
            TokenClientSecretParam = "secret",
            IncludeRedirectUriInToken = false,
            TokenMethod = HttpMethod.Get,
            TokenUrlTemplate = "https://api.weixin.qq.com/sns/oauth2/access_token",
            OpenIdFieldInToken = "openid",
            UnionIdFieldInToken = "unionid",
            UserInfoUrlTemplate = "https://api.weixin.qq.com/sns/userinfo",
            UserInfoExtraQuery = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["openid"] = "{openid}",
                ["lang"] = "zh_CN"
            },
            UuidField = "openid",
            UserNameField = null,
            NickNameField = "nickname",
            AvatarFields = ["headimgurl"],
            OpenIdFieldInUserInfo = "openid",
            UnionIdFieldInUserInfo = "unionid",
            EmailField = null
    };
}