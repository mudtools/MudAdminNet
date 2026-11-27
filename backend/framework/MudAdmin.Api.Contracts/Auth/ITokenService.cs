using MudAdmin.Api.Contracts.Models;

namespace MudAdmin.Api.Contracts.Auth;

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

    /// <summary>
    /// 吊销单个 refresh 记录（GETDEL 原子删除 + 连带清理 access 反向键与 user 索引成员），幂等；
    /// 会话撤销与按用户批量清理孤儿 refresh 的统一入口。
    /// </summary>
    Task RevokeRefreshTokenAsync(string refreshToken, CancellationToken ct = default);

    /// <summary>按 token 加载会话（JwtBearer OnTokenValidated 调用；不存在即 401）</summary>
    Task<LoginUser?> LoadSessionAsync(string token, CancellationToken ct = default);

    /// <summary>撤销指定设备的全部会话与刷新令牌，并返回被撤销的访问令牌用于 SSE 广播。</summary>
    Task<IReadOnlyList<string>> RevokeByDeviceAsync(long userId, string deviceId, TimeSpan revokedMarkerTtl, CancellationToken ct = default);

    /// <summary>设备是否已被撤销；入口兑换与刷新不得重新开放该设备。</summary>
    Task<bool> IsDeviceRevokedAsync(long userId, string? deviceId, CancellationToken ct = default);

    /// <summary>新登录允许复用设备标识，清除既有设备撤销标记。</summary>
    Task ClearDeviceRevocationAsync(long userId, string deviceId, CancellationToken ct = default);

    /// <summary>删除会话（登出/踢人即时失效）</summary>
    Task RemoveSessionAsync(string token, CancellationToken ct = default);

    /// <summary>吊销登录态：删除会话 + 对应的 refresh 记录（登出统一入口）</summary>
    Task RevokeAsync(string accessToken, CancellationToken ct = default);

    /// <summary>会话 key（Authorization:login:token:{token}）</summary>
    string SessionKey(string token);
}
