namespace MudAdmin.Api.Contracts.OrgSync;

/// <summary>
/// 企业身份（三方扫码登录换取到的用户身份）。
/// Source 为带源标识的完整串（provider 或 provider:sourceId），ExternalUserId 为同步同源外部键。
/// </summary>
public sealed record EnterpriseIdentity(
    string Source,
    string ExternalUserId,
    string? UnionId,
    string? UserName,
    string? NickName,
    string? Email,
    string? Mobile,
    string? Avatar);

/// <summary>
/// 企业身份认证端口（Contracts）：模块实现，Identity 的 SocialAuthProvider 委派调用。
/// 只负责授权地址构建与 code 换身份；state 一次性校验仍由 SocialAuthProvider 统一负责。
/// 授权地址需读取同步源凭据（解密自 org_sync_source），故为异步签名。
/// </summary>
public interface IEnterpriseIdentityAuthenticator
{
    /// <summary>
    /// 是否处理该 provider。入参为 provider 前缀（source 按 ':' 拆分的首段），
    /// 保证多企业 source（如 feishu:12）也能命中。
    /// </summary>
    bool CanHandle(string provider);

    /// <summary>构建授权地址（含 agentid 等平台专有参数）。</summary>
    Task<string> BuildAuthorizeUrl(string source, string state, CancellationToken ct = default);

    /// <summary>用授权码交换企业身份。</summary>
    Task<EnterpriseIdentity> ExchangeAsync(string source, string code, CancellationToken ct = default);
}
