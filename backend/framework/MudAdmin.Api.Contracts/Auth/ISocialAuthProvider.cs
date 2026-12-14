namespace MudAdmin.Api.Contracts.Auth;

/// <summary>
/// 第三方登录提供端口（实现位于 Infrastructure，供
/// 登录策略与 /auth/binding、/auth/social/callback 用例共享）。
/// 能力：
/// - state 签发/校验（SOCIAL_STATE_KEY 一次性缓存）+ 配置驱动授权地址（微信系平台参数名 appid 自动覆盖）；
/// - OAuth2 授权码握手（令牌交换 → 用户信息拉取 → 字段映射）：内置 gitee/oschina/baidu/github/gitea/
///   gitlab/wechat_open/wechat_mp/qq/weibo 平台目录（Infrastructure.Social.OAuth2.PlatformCatalog），
///   未收录平台配置 token-url + user-info-url 后走通用标准流程；
/// - 微信小程序登录凭证校验（jscode2session，密钥 at justauth:xcxSecrets:{appid}）。
/// 握手失败（state 失效/平台错误码/HTTP 非 2xx/字段缺失）一律抛 ServiceException，不静默降级。
/// </summary>
public interface ISocialAuthProvider
{
    /// <summary>生成第三方绑定跳转地址（GET /auth/binding/{source}；state 由调用方签发并缓存）</summary>
    string GetAuthorizeUrl(string source, string state);

    /// <summary>
    /// 企业身份授权地址（同步源凭据）：命中企业认证实现且同步源已配置/启用时返回授权 URL，
    /// 否则返回 null，由调用方回退内置平台目录与 justauth.type.{source} 配置。
    /// </summary>
    Task<string?> GetEnterpriseAuthorizeUrlAsync(string source, string state, CancellationToken ct = default);

    /// <summary>社交平台授权码回调交换：执行 OAuth 握手并返回授权用户</summary>
    Task<SocialAuthUser> AuthenticateAsync(string source, string code, string state, CancellationToken ct = default);

    /// <summary>微信小程序登录凭证校验：xcxCode 换 openid（+ 可能 unionId）</summary>
    Task<SocialAuthUser> AuthenticateWechatMiniProgramAsync(string appid, string xcxCode, CancellationToken ct = default);
}