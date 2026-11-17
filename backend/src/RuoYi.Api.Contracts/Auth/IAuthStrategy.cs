using RuoYi.Api.Contracts.Dtos;
using RuoYi.Api.Contracts.Models;

namespace RuoYi.Api.Contracts.Auth;

/// <summary>
/// 登录策略抽象（对应源 IAuthStrategy；实现在 Infrastructure，Application 按 grantType 路由）。
/// </summary>
public interface IAuthStrategy
{
    /// <summary>授权类型（小写，对应 LoginBody.grantType）</summary>
    string GrantType { get; }

    /// <summary>执行登录，返回令牌信息（LoginVo，snake_case 契约）</summary>
    Task<LoginVo> LoginAsync(LoginBody body, CancellationToken ct = default);
}

/// <summary>refresh_token 兑换记录（单次使用；登出/续期据此定位会话）</summary>
public sealed record RefreshTokenInfo(long UserId, string AccessToken, string ClientId);

/// <summary>
/// 令牌服务抽象（对应 sa-token + JWT 会话层 §5.1）：
/// 签发 JWT（claims 对齐 sa-token），LoginUser 存会话，会话存在性是踢人/顶线/续期/登出即时失效的唯一依据。
/// 职责边界：签发只签名，会话写入由调用方在补齐 Token/RefreshToken/ExpireTime 之后显式保存。
/// </summary>
public interface ITokenService
{
    /// <summary>创建 access token（仅签名，不写会话）</summary>
    Task<string> CreateAccessTokenAsync(LoginUser user, string clientId, long expiresSeconds, CancellationToken ct = default);

    /// <summary>创建 refresh token（随机 256bit，单次使用）</summary>
    string CreateRefreshToken();

    /// <summary>保存会话（token → LoginUser）</summary>
    Task SaveSessionAsync(string token, LoginUser user, TimeSpan expiry, CancellationToken ct = default);

    /// <summary>登记 refresh_token → 兑换记录（TTL 与 refresh 有效期一致）</summary>
    Task StoreRefreshTokenAsync(string refreshToken, RefreshTokenInfo info, TimeSpan expiry, CancellationToken ct = default);

    /// <summary>取出并立即删除 refresh 记录（单次使用，防重放）；不存在返回 null</summary>
    Task<RefreshTokenInfo?> RedeemRefreshTokenAsync(string refreshToken, CancellationToken ct = default);

    /// <summary>按 token 加载会话（JwtBearer OnTokenValidated 调用；不存在即 401）</summary>
    Task<LoginUser?> LoadSessionAsync(string token, CancellationToken ct = default);

    /// <summary>删除会话（登出/踢人即时失效）</summary>
    Task RemoveSessionAsync(string token, CancellationToken ct = default);

    /// <summary>吊销登录态：删除会话 + 对应的 refresh 记录（登出统一入口）</summary>
    Task RevokeAsync(string accessToken, CancellationToken ct = default);

    /// <summary>会话 key（Authorization:login:token:{token}）</summary>
    string SessionKey(string token);
}
