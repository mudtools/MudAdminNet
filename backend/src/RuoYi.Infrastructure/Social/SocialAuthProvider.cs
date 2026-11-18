using Microsoft.Extensions.Options;

using RuoYi.Api.Contracts.Auth;
using RuoYi.Api.Contracts.Caching;
using RuoYi.SharedKernel.Constants;
using RuoYi.SharedKernel.Exceptions;

namespace RuoYi.Infrastructure.Social;

/// <summary>
/// 第三方登录提供方（对应源 ruoyi-common-social SocialUtils；ISocialAuthProvider 默认实现）。
/// 已落地：平台存在性校验（justauth.type.{source} 缺失即"暂不支持"）、state 一次性校验（social_state:{state}）、
/// 通用 OAuth2 授权地址拼接（AuthorizationUrl 配置驱动，gitee/github 等标准 OAuth2 平台开箱可用）。
/// 待接入（迁移排期 P1）：授权码 → 令牌交换 → 拉取用户信息（按平台协议自研，docs §4 替代清单）。
/// </summary>
public sealed class SocialAuthProvider(IOptions<SocialOptions> options, ICacheStore cache) : ISocialAuthProvider
{
    private const string UnknownPlatform = "{0}平台账号暂不支持";
    private const string HandshakePending = "第三方平台 {0} 的 OAuth 授权回调尚未接入（迁移排期 P1 交付）";

    public string GetAuthorizeUrl(string source, string state)
    {
        var config = ResolveConfig(source);
        var url = config.AuthorizationUrl;
        if (string.IsNullOrEmpty(url))
        {
            throw new ServiceException($"第三方平台 {source} 未配置授权地址（justauth.type.{source}.authorization-url）");
        }

        var query = new List<KeyValuePair<string, string>>
        {
            new("response_type", "code"),
            new("client_id", config.ClientId ?? string.Empty),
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
        var cached = await cache.GetAsync<string>(stateKey, ct);
        await cache.RemoveAsync(stateKey, ct);
        if (cached is null || !string.Equals(cached, source, StringComparison.OrdinalIgnoreCase))
        {
            throw new ServiceException("第三方登录状态校验失败，请重新发起授权");
        }

        var config = ResolveConfig(source);
        ValidateSecret(config, source);

        // ── 骨架缺口（迁移排期 P1）──────────────────────────────
        // 1) POST tokenUrl（client_secret 换 access_token）
        // 2) GET userInfoUrl（access_token 拉取 uuid/username/nickname/avatar/email）
        // 3) 组装 SocialAuthUser（Uuid 必填，AuthId = source + uuid）
        throw new ServiceException(string.Format(HandshakePending, source));
    }

    public async Task<SocialAuthUser> AuthenticateWechatMiniProgramAsync(string appid, string xcxCode,
        CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(appid) || string.IsNullOrEmpty(xcxCode))
        {
            throw new ServiceException("小程序登录参数缺失");
        }

        // ── 骨架缺口（迁移排期 P1）──────────────────────────────
        // GET https://api.weixin.qq.com/sns/jscode2session
        //   ?appid={appid}&secret={SecretByAppid(appid)}&js_code={xcxCode}&grant_type=authorization_code
        // → { openid, unionid?, session_key } 组装 SocialAuthUser{ Source="xcx", Uuid=openid, OpenId=openid, UnionId=unionid }
        throw new ServiceException("微信小程序登录尚未接入（迁移排期 P1 交付）");
    }

    private SocialLoginConfig ResolveConfig(string source)
    {
        if (!options.Value.Type.TryGetValue(source, out var config) || config is null || string.IsNullOrEmpty(config.ClientId))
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
}