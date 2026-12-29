using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;

using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Identity;

/// <summary>
/// 令牌服务（对应 sa-token + JWT 会话层）：
/// 签发 JWT（claims 对齐 sa-token）、维护会话与 refresh 记录的 Redis 生命周期。
/// 职责分离：签发只签名（不写会话），调用方补齐 Token/RefreshToken/ExpireTime 后显式 SaveSession，
/// 避免"会话快照早于字段赋值"导致 refresh 无法清理。
/// </summary>
public sealed class TokenService : ITokenService
{
    private const string RefreshKeyPrefix = "refresh_token:";
    private const string ReverseKeyPrefix = "access_refresh:";
    private readonly JwtOptions _jwt;
    private readonly ICacheStore _cache;
    private readonly TimeProvider _timeProvider;

    public TokenService(IOptions<JwtOptions> jwt, ICacheStore cache, TimeProvider? timeProvider = null)
    {
        _jwt = jwt.Value;
        _cache = cache;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public Task<string> CreateAccessTokenAsync(LoginUser user, string clientId, long expiresSeconds,
        CancellationToken ct = default)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.GetLoginId()),
            new(TokenConstants.UserIdClaim, user.UserId?.ToString(CultureInfo.CurrentCulture)!, ClaimValueTypes.Integer64),
            new(TokenConstants.DeptIdClaim, (user.DeptId ?? 0).ToString(CultureInfo.CurrentCulture), ClaimValueTypes.Integer64),
            new(TokenConstants.ClientIdClaim, clientId),
            new(TokenConstants.DeviceClaim, user.DeviceType ?? string.Empty),
            new(TokenConstants.DeviceIdClaim, user.DeviceId ?? string.Empty),
            new(TokenConstants.ClientVersionClaim, user.ClientVersion ?? string.Empty),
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
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public async Task SaveSessionAsync(string token, LoginUser user, TimeSpan expiry, CancellationToken ct = default)
    {
        await _cache.SetAsync(SessionKey(token), user, expiry, ct);
        if (user.UserId is { } userId)
        {
            await _cache.SetAddAsync(UserIndexKey(userId), token, expiry, ct);
            if (!string.IsNullOrEmpty(user.DeviceId))
            {
                await _cache.SetAddAsync(DeviceAccessIndexKey(userId, user.DeviceId), token, expiry, ct);
            }
        }
    }

    public async Task StoreRefreshTokenAsync(string refreshToken, RefreshTokenInfo info, TimeSpan expiry,
        CancellationToken ct = default)
    {
        if (await IsDeviceRevokedAsync(info.UserId, info.DeviceId, ct))
        {
            throw new NotLoginException("当前设备已被撤销，请重新登录");
        }

        await _cache.SetAsync(RefreshKey(refreshToken), info, expiry, ct);
        await _cache.SetAsync(ReverseKey(info.AccessToken), refreshToken, expiry, ct);
        await _cache.SetAddAsync(UserRefreshIndexKey(info.UserId), refreshToken, expiry, ct);
        if (!string.IsNullOrEmpty(info.DeviceId))
        {
            await _cache.SetAddAsync(DeviceRefreshIndexKey(info.UserId, info.DeviceId), refreshToken, expiry, ct);
        }
    }

    public async Task<RefreshTokenInfo?> RedeemRefreshTokenAsync(string refreshToken, CancellationToken ct = default)
    {
        var info = await _cache.TakeAsync<RefreshTokenInfo>(RefreshKey(refreshToken), ct);
        if (info is null)
        {
            return null;
        }

        await _cache.RemoveAsync(ReverseKey(info.AccessToken), ct);
        await _cache.SetRemoveAsync(UserRefreshIndexKey(info.UserId), refreshToken, ct);
        if (!string.IsNullOrEmpty(info.DeviceId))
        {
            await _cache.SetRemoveAsync(DeviceRefreshIndexKey(info.UserId, info.DeviceId), refreshToken, ct);
            if (await IsDeviceRevokedAsync(info.UserId, info.DeviceId, ct))
            {
                return null;
            }
        }
        return info;
    }

    public async Task RevokeRefreshTokenAsync(string refreshToken, CancellationToken ct = default)
    {
        var info = await _cache.TakeAsync<RefreshTokenInfo>(RefreshKey(refreshToken), ct);
        if (info is null)
        {
            return;
        }
        await _cache.RemoveAsync(ReverseKey(info.AccessToken), ct);
        await _cache.SetRemoveAsync(UserRefreshIndexKey(info.UserId), refreshToken, ct);
        if (!string.IsNullOrEmpty(info.DeviceId))
        {
            await _cache.SetRemoveAsync(DeviceRefreshIndexKey(info.UserId, info.DeviceId), refreshToken, ct);
        }
    }

    public async Task<LoginUser?> LoadSessionAsync(string token, CancellationToken ct = default)
    {
        var session = await LoadSessionCoreAsync(token, ct);
        if (session is not null && await IsDeviceRevokedAsync(session.UserId ?? 0, session.DeviceId, ct))
        {
            return null;
        }
        return session;
    }

    private async Task<LoginUser?> LoadSessionCoreAsync(string token, CancellationToken ct)
    {
        var session = await _cache.GetAsync<LoginUser>(SessionKey(token), ct);
        if (session is null)
        {
            return null;
        }

        // 会话失效以「活跃过期」与「固定绝对过期」中更早者为准：正常由 Redis TTL 兜底，
        // 这里额外显式校验 ExpireTime，避免键因迁移或持久化丢失 TTL 时会话被永久视为在线。
        var now = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        if (session.ExpireTime is { } activeExpire && now >= activeExpire)
        {
            return null;
        }
        if (session.AbsoluteExpireTime is { } absoluteExpire && now >= absoluteExpire)
        {
            return null;
        }
        return session;
    }

    public async Task RemoveSessionAsync(string token, CancellationToken ct = default)
    {
        var user = await LoadSessionCoreAsync(token, ct);
        await _cache.RemoveAsync(SessionKey(token), ct);
        if (user?.UserId is { } userId)
        {
            await _cache.SetRemoveAsync(UserIndexKey(userId), token, ct);
            if (!string.IsNullOrEmpty(user.DeviceId))
            {
                await _cache.SetRemoveAsync(DeviceAccessIndexKey(userId, user.DeviceId), token, ct);
            }
        }
    }

    public async Task RevokeAsync(string accessToken, CancellationToken ct = default)
    {
        var loginUser = await LoadSessionCoreAsync(accessToken, ct);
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
            if (!string.IsNullOrEmpty(loginUser.DeviceId))
            {
                await _cache.SetRemoveAsync(DeviceAccessIndexKey(userId, loginUser.DeviceId), accessToken, ct);
            }
        }
    }

    public async Task<IReadOnlyList<string>> RevokeByDeviceAsync(long userId, string deviceId,
        TimeSpan revokedMarkerTtl, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return [];
        }

        await _cache.SetAsync(DeviceRevokedKey(userId, deviceId), "1", revokedMarkerTtl, ct);
        var accessTokens = await _cache.SetMembersAsync(DeviceAccessIndexKey(userId, deviceId), ct);
        foreach (var token in accessTokens)
        {
            await RevokeAsync(token, ct);
        }
        foreach (var refreshToken in await _cache.SetMembersAsync(DeviceRefreshIndexKey(userId, deviceId), ct))
        {
            await RevokeRefreshTokenAsync(refreshToken, ct);
        }
        await _cache.RemoveAsync(DeviceAccessIndexKey(userId, deviceId), ct);
        await _cache.RemoveAsync(DeviceRefreshIndexKey(userId, deviceId), ct);
        return accessTokens;
    }

    public Task<bool> IsDeviceRevokedAsync(long userId, string? deviceId, CancellationToken ct = default)
        => string.IsNullOrWhiteSpace(deviceId)
            ? Task.FromResult(false)
            : _cache.ExistsAsync(DeviceRevokedKey(userId, deviceId), ct);

    public Task ClearDeviceRevocationAsync(long userId, string deviceId, CancellationToken ct = default)
        => string.IsNullOrWhiteSpace(deviceId)
            ? Task.CompletedTask
            : _cache.RemoveAsync(DeviceRevokedKey(userId, deviceId), ct);

    public string SessionKey(string token) => TokenConstants.LoginTokenPrefix + token;

    public static string UserIndexKey(long userId) => TokenConstants.LoginUserTokensPrefix + userId;

    public static string UserRefreshIndexKey(long userId) => TokenConstants.RefreshTokensPrefix + userId;

    public static string DeviceAccessIndexKey(long userId, string deviceId)
        => TokenConstants.DeviceAccessTokensPrefix + userId + ":" + deviceId;

    public static string DeviceRefreshIndexKey(long userId, string deviceId)
        => TokenConstants.DeviceRefreshTokensPrefix + userId + ":" + deviceId;

    private static string DeviceRevokedKey(long userId, string deviceId)
        => TokenConstants.DeviceRevokedPrefix + userId + ":" + deviceId;

    private static string RefreshKey(string refreshToken) => RefreshKeyPrefix + refreshToken;

    private static string ReverseKey(string accessToken) => ReverseKeyPrefix + accessToken;
}
