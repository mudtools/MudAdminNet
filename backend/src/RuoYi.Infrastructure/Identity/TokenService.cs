using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;

using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

using RuoYi.Api.Contracts.Caching;
using RuoYi.SharedKernel.Constants;

namespace RuoYi.Infrastructure.Identity;

/// <summary>
/// 令牌服务（对应 sa-token + JWT 会话层 §5.1）：
/// 签发 JWT（claims 对齐 sa-token）、维护会话与 refresh 记录的 Redis 生命周期。
/// 职责分离：签发只签名（不写会话），调用方补齐 Token/RefreshToken/ExpireTime 后显式 SaveSession，
/// 避免"会话快照早于字段赋值"导致 refresh 无法清理。
/// </summary>
public sealed class TokenService : ITokenService
{
    private const string RefreshKeyPrefix = "refresh_token:";

    /// <summary>反向索引：accessToken → refreshToken（TTL 与 refresh 记录一致），会话过期后 Revoke 仍能清到 refresh</summary>
    private const string ReverseKeyPrefix = "access_refresh:";

    private readonly JwtOptions _jwt;
    private readonly ICacheStore _cache;

    public TokenService(IOptions<JwtOptions> jwt, ICacheStore cache)
    {
        _jwt = jwt.Value;
        _cache = cache;
    }

    public Task<string> CreateAccessTokenAsync(LoginUser user, string clientId, long expiresSeconds,
        CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var claims = new List<Claim>
        {
            // sa-token jwt 语义：loginId = userType-userId
            new(JwtRegisteredClaimNames.Sub, user.GetLoginId()),
            new(TokenConstants.UserIdClaim, user.UserId?.ToString(CultureInfo.CurrentCulture)!, ClaimValueTypes.Integer64),
            new(TokenConstants.DeptIdClaim, (user.DeptId ?? 0).ToString(CultureInfo.CurrentCulture), ClaimValueTypes.Integer64),
            new(TokenConstants.ClientIdClaim, clientId),
            new(TokenConstants.DeviceClaim, user.DeviceType ?? string.Empty),
            new(TokenConstants.LoginUserKey, user.UserId?.ToString(CultureInfo.CurrentCulture)!),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            new(JwtRegisteredClaimNames.Iat, new DateTimeOffset(now).ToUnixTimeSeconds().ToString(CultureInfo.CurrentCulture), ClaimValueTypes.Integer64)
        };

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_jwt.IssuerSigningKey));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: _jwt.Issuer,
            audience: _jwt.Audience,
            claims: claims,
            notBefore: now,
            expires: now.AddSeconds(expiresSeconds),
            signingCredentials: credentials);

        return Task.FromResult(new JwtSecurityTokenHandler().WriteToken(token));
    }

    public string CreateRefreshToken()
    {
        // 自研 refresh 语义：随机 256bit，仅存 Redis 且单次使用（防重放）
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public async Task SaveSessionAsync(string token, LoginUser user, TimeSpan expiry, CancellationToken ct = default)
    {
        await _cache.SetAsync(SessionKey(token), user, expiry, ct);
        if (user.UserId is { } userId)
        {
            // 用户令牌索引：撤销/刷新按用户定位全部会话；TTL 与会话同步续期
            await _cache.SetAddAsync(UserIndexKey(userId), token, expiry, ct);
        }
    }

    public async Task StoreRefreshTokenAsync(string refreshToken, RefreshTokenInfo info, TimeSpan expiry,
        CancellationToken ct = default)
    {
        await _cache.SetAsync(RefreshKey(refreshToken), info, expiry, ct);
        // 全部签发路径的唯一汇点：反向键与 user 索引和 refresh 记录同 TTL，兑换/撤销时清理
        await _cache.SetAsync(ReverseKey(info.AccessToken), refreshToken, expiry, ct);
        await _cache.SetAddAsync(UserRefreshIndexKey(info.UserId), refreshToken, expiry, ct);
    }

    public async Task<RefreshTokenInfo?> RedeemRefreshTokenAsync(string refreshToken, CancellationToken ct = default)
    {
        // GETDEL 原子兑换：并发双请求仅一方拿到记录（单次使用防重放）
        var info = await _cache.TakeAsync<RefreshTokenInfo>(RefreshKey(refreshToken), ct);
        if (info is not null)
        {
            // 轮换语义：旧 refresh 出索引（user 维度），新 refresh 经 Store 重新入索引
            await _cache.RemoveAsync(ReverseKey(info.AccessToken), ct);
            await _cache.SetRemoveAsync(UserRefreshIndexKey(info.UserId), refreshToken, ct);
        }
        return info;
    }

    public async Task RevokeRefreshTokenAsync(string refreshToken, CancellationToken ct = default)
    {
        // GETDEL 原子删除：并发兑换与吊销仅一方成功；幂等（记录不存在直接返回）
        var info = await _cache.TakeAsync<RefreshTokenInfo>(RefreshKey(refreshToken), ct);
        if (info is null)
        {
            return;
        }
        await _cache.RemoveAsync(ReverseKey(info.AccessToken), ct);
        await _cache.SetRemoveAsync(UserRefreshIndexKey(info.UserId), refreshToken, ct);
    }

    public Task<LoginUser?> LoadSessionAsync(string token, CancellationToken ct = default)
        => _cache.GetAsync<LoginUser>(SessionKey(token), ct);

    public async Task RemoveSessionAsync(string token, CancellationToken ct = default)
    {
        var user = await LoadSessionAsync(token, ct);
        await _cache.RemoveAsync(SessionKey(token), ct);
        if (user?.UserId is { } userId)
        {
            await _cache.SetRemoveAsync(UserIndexKey(userId), token, ct);
        }
    }

    public async Task RevokeAsync(string accessToken, CancellationToken ct = default)
    {
        var loginUser = await LoadSessionAsync(accessToken, ct);

        // fail-closed 顺序（auth-security-remediation-plan S4.1）：先删 refresh 再删会话，
        // 中途失败时 refresh 已不可用（安全方向偏移），压缩"读会话到删会话"之间 refresh 被兑换的 TOCTOU 窗口。
        // 会话快照优先定位 refresh；会话已过期时经反向键兜底，堵住"refresh 残留可复活会话"。
        var refreshToken = loginUser?.RefreshToken;
        if (string.IsNullOrEmpty(refreshToken))
        {
            refreshToken = await _cache.GetAsync<string>(ReverseKey(accessToken), ct);
        }
        if (!string.IsNullOrEmpty(refreshToken))
        {
            await RevokeRefreshTokenAsync(refreshToken, ct);
        }
        else
        {
            await _cache.RemoveAsync(ReverseKey(accessToken), ct);
        }

        await _cache.RemoveAsync(SessionKey(accessToken), ct);
        if (loginUser?.UserId is { } userId)
        {
            await _cache.SetRemoveAsync(UserIndexKey(userId), accessToken, ct);
        }
    }

    public string SessionKey(string token) => TokenConstants.LoginTokenPrefix + token;

    public static string UserIndexKey(long userId) => TokenConstants.LoginUserTokensPrefix + userId;

    /// <summary>user 维度 refresh 反向索引（refresh_tokens:{userId}，成员 = refreshToken）</summary>
    public static string UserRefreshIndexKey(long userId) => TokenConstants.RefreshTokensPrefix + userId;

    private static string RefreshKey(string refreshToken) => RefreshKeyPrefix + refreshToken;

    private static string ReverseKey(string accessToken) => ReverseKeyPrefix + accessToken;
}
