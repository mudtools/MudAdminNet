namespace RuoYi.Api.Contracts.Auth;

/// <summary>
/// 第三方登录提供端口（对应源 ruoyi-common-social 的 SocialUtils；实现位于 Infrastructure，供
/// 登录策略与 /auth/binding、/auth/social/callback 用例共享）。
/// 注意：真实 OAuth 握手（授权码换令牌 → 拉取用户信息）依赖具体平台协议，迁移排期 P1 交付；
/// 当前骨架已落地：state 签发/校验（SOCIAL_STATE_KEY 一次性缓存）+ 配置驱动授权地址 + 平台存在性校验，
/// 握手处由实现抛"尚未接入"明确错误，避免静默降级。
/// </summary>
public interface ISocialAuthProvider
{
    /// <summary>生成第三方绑定跳转地址（GET /auth/binding/{source}；state 由调用方签发并缓存）</summary>
    string GetAuthorizeUrl(string source, string state);

    /// <summary>社交平台授权码回调交换：执行 OAuth 握手并返回授权用户</summary>
    Task<SocialAuthUser> AuthenticateAsync(string source, string code, string state, CancellationToken ct = default);

    /// <summary>微信小程序登录凭证校验：xcxCode 换 openid（+ 可能 unionId）</summary>
    Task<SocialAuthUser> AuthenticateWechatMiniProgramAsync(string appid, string xcxCode, CancellationToken ct = default);
}