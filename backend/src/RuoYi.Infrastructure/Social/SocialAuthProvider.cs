using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.Extensions.Options;

using RuoYi.Api.Contracts.Auth;
using RuoYi.Api.Contracts.Caching;
using RuoYi.Infrastructure.Social.OAuth2;
using RuoYi.SharedKernel.Constants;
using RuoYi.SharedKernel.Exceptions;

namespace RuoYi.Infrastructure.Social;

/// <summary>
/// 第三方登录提供方（对应源 ruoyi-common-social SocialUtils，ISocialAuthProvider 默认实现）。
/// 已落地：
/// - 平台存在性校验（justauth.type.{source} 缺失即"暂不支持"）；
/// - state 一次性校验（social_state:{state}，防 CSRF，源 JustAuth 默认语义）；
/// - 通用 OAuth2 授权地址拼接（AuthorizationUrl 配置驱动 + 平台目录参数名覆盖，gitee/github 等开箱可用）；
/// - 授权码 → 令牌交换 → 用户信息拉取 → 字段映射（内置 gitee/oschina/baidu/github/gitea/gitlab/
///   wechat_open/wechat_mp/qq/weibo 平台目录，声明式收敛，见 PlatformCatalog；未收录平台配置
///   token-url/user-info-url 后走通用标准流程）；
/// - 微信小程序登录凭证校验（jscode2session，密钥 at justauth:xcxSecrets:{appid}）。
/// </summary>
public sealed class SocialAuthProvider : ISocialAuthProvider
{
    /// <summary>命名 HttpClient：第三方平台出站调用（令牌交换/用户信息），超时与弹性经 DI 配置</summary>
    public const string HttpClientName = "social";

    private const string UnknownPlatform = "{0}平台账号暂不支持";

    private readonly IOptions<SocialOptions> _options;
    private readonly ICacheStore _cache;
    private readonly IHttpClientFactory _httpClientFactory;

    public SocialAuthProvider(
        IOptions<SocialOptions> options,
        ICacheStore cache,
        IHttpClientFactory httpClientFactory)
    {
        _options = options;
        _cache = cache;
        _httpClientFactory = httpClientFactory;
    }

    public string GetAuthorizeUrl(string source, string state)
    {
        var config = ResolveConfig(source);
        var url = config.AuthorizationUrl;
        if (string.IsNullOrEmpty(url))
        {
            throw new ServiceException($"第三方平台 {source} 未配置授权地址（justauth.type.{source}.authorization-url）");
        }

        // 平台目录覆盖授权参数名：微信系为 appid，其余默认 client_id
        var clientIdParam = PlatformCatalog.Resolve(source)?.AuthorizeClientIdParam ?? "client_id";
        var query = new List<KeyValuePair<string, string>>
        {
            new("response_type", "code"),
            new(clientIdParam, config.ClientId ?? string.Empty),
            new("redirect_uri", config.RedirectUri ?? string.Empty),
            new("state", state)
        };
        if (!string.IsNullOrEmpty(config.Scope))
        {
            query.Add(new KeyValuePair<string, string>("scope", config.Scope));
        }

        return url + (url.Contains('?') ? "&" : "?") +
               string.Join("&", query.Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value)}"));
    }

    public async Task<SocialAuthUser> AuthenticateAsync(string source, string code, string state,
        CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(code) || string.IsNullOrEmpty(state))
        {
            throw new ServiceException("第三方登录参数缺失");
        }

        // state 防 CSRF：一次性消费（源 JustAuth 默认校验；失败即过期/篡改）
        var stateKey = CacheConstants.SOCIAL_STATE_KEY + state;
        var cached = await _cache.GetAsync<string>(stateKey, ct);
        await _cache.RemoveAsync(stateKey, ct);
        if (cached is null || !string.Equals(cached, source, StringComparison.OrdinalIgnoreCase))
        {
            throw new ServiceException("第三方登录状态校验失败，请重新发起授权");
        }

        var config = ResolveConfig(source);
        ValidateSecret(config, source);

        // 平台目录解析；未收录但配置了端点 → 通用标准流程；内置端点可被配置覆盖
        var profile = PlatformCatalog.Resolve(source);
        if (profile is null)
        {
            profile = PlatformCatalog.FromConfig(source, config);
        }
        else if (!string.IsNullOrEmpty(config.TokenUrl) || !string.IsNullOrEmpty(config.UserInfoUrl))
        {
            profile = profile with
            {
                TokenUrlTemplate = config.TokenUrl ?? profile.TokenUrlTemplate,
                UserInfoUrlTemplate = config.UserInfoUrl ?? profile.UserInfoUrlTemplate
            };
        }

        var http = _httpClientFactory.CreateClient(HttpClientName);
        return await OAuth2Flow.AuthenticateAsync(profile, config, code, http, ct);
    }

    public async Task<SocialAuthUser> AuthenticateWechatMiniProgramAsync(string appid, string xcxCode,
        CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(appid) || string.IsNullOrEmpty(xcxCode))
        {
            throw new ServiceException("小程序登录参数缺失");
        }

        // 密钥映射：justauth:xcxSecrets:{appid}（源 XcxAuthStrategy 按不同 appid 填入不同密钥）
        if (!_options.Value.XcxSecrets.TryGetValue(appid, out var secret) || string.IsNullOrEmpty(secret))
        {
            throw new ServiceException($"小程序 {appid} 未配置密钥（justauth.xcxSecrets.{appid}）");
        }

        var query = string.Join("&", new[]
        {
            $"appid={Uri.EscapeDataString(appid)}",
            $"secret={Uri.EscapeDataString(secret)}",
            $"js_code={Uri.EscapeDataString(xcxCode)}",
            "grant_type=authorization_code"
        });
        var url = "https://api.weixin.qq.com/sns/jscode2session?" + query;

        var http = _httpClientFactory.CreateClient(HttpClientName);
        var body = await http.GetStringAsync(url, ct);
        var node = JsonNode.Parse(body);
        if (node is not JsonObject obj)
        {
            throw new ServiceException("小程序登录失败：凭证校验响应解析失败");
        }

        // errcode 非 0 即平台拒绝（40029 code 无效/45011 频率限制等）；微信返回为数字，兼容字符串态
        var errCode = ReadRawValue(obj, "errcode");
        if (errCode is not null && errCode != "0")
        {
            var errMsg = ReadString(obj, "errmsg");
            throw new ServiceException($"小程序登录失败（errcode={errCode}）：{errMsg}");
        }

        var openid = ReadString(obj, "openid");
        if (string.IsNullOrEmpty(openid))
        {
            throw new ServiceException("小程序登录失败：响应缺少 openid");
        }

        return new SocialAuthUser
        {
            Source = "xcx",
            Uuid = openid,
            OpenId = openid,
            UnionId = ReadString(obj, "unionid"),
            UserName = null,
            NickName = null
        };
    }

    private SocialLoginConfig ResolveConfig(string source)
    {
        if (!_options.Value.Type.TryGetValue(source, out var config) || config is null || string.IsNullOrEmpty(config.ClientId))
        {
            throw new ServiceException(string.Format(UnknownPlatform, source));
        }
        return config;
    }

    private static void ValidateSecret(SocialLoginConfig config, string source)
    {
        if (string.IsNullOrEmpty(config.ClientSecret) || string.IsNullOrEmpty(config.RedirectUri))
        {
            throw new ServiceException($"第三方平台 {source} 配置不完整（client-secret / redirect-uri 必填）");
        }
    }

    private static string? ReadString(JsonObject obj, string property) =>
        obj.TryGetPropertyValue(property, out var node) && node is JsonValue value &&
        value.TryGetValue<string>(out var s)
            ? s
            : null;

    /// <summary>读取节点原始文本：兼容字符串/数字/布尔（errcode 等错误码微信返回数字态）</summary>
    private static string? ReadRawValue(JsonObject obj, string property)
    {
        if (!obj.TryGetPropertyValue(property, out var node) || node is not JsonValue value)
        {
            return null;
        }

        if (value.TryGetValue<string>(out var s))
        {
            return s;
        }

        var el = value.GetValue<JsonElement>();
        return el.ValueKind is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False
            ? el.GetRawText()
            : null;
    }
}