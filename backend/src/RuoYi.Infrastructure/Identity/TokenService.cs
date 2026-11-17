using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using RuoYi.Api.Contracts.Auth;
using RuoYi.Api.Contracts.Caching;
using RuoYi.Api.Contracts.Models;
using RuoYi.SharedKernel.Constants;

namespace RuoYi.Infrastructure.Identity;

/// <summary>JWT 配置（复用源 jwt-secret-key；生产经环境变量/密钥服务注入，见 docs §7.3）</summary>
public sealed class JwtOptions
{
    /// <summary>签名密钥（HS256）</summary>
    public string IssuerSigningKey { get; set; } = TokenConstants.SECRET;

    /// <summary>签发者</summary>
    public string Issuer { get; set; } = "ruoyi";

    /// <summary>受众</summary>
    public string Audience { get; set; } = "ruoyi";

    /// <summary>access_token 有效期（秒）</summary>
    public long AccessTokenExpiresSeconds { get; set; } = TokenConstants.ACCESS_TOKEN_EXPIRE_SECONDS;

    /// <summary>refresh_token 有效期（秒）</summary>
    public long RefreshTokenExpiresSeconds { get; set; } = TokenConstants.REFRESH_TOKEN_EXPIRE_SECONDS;
}

/// <summary>
/// 令牌服务（对应 sa-token + JWT 会话层 §5.1）：
/// 签发 JWT（claims 对齐 sa-token）、维护会话与 refresh 记录的 Redis 生命周期。
/// 职责分离：签发只签名（不写会话），调用方补齐 Token/RefreshToken/ExpireTime 后显式 SaveSession，
/// 避免"会话快照早于字段赋值"导致 refresh 无法清理。
/// </summary>
public sealed class TokenService : ITokenService
{
    private const string RefreshKeyPrefix = "refresh_token:";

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
            new(TokenConstants.USER_ID_CLAIM, user.UserId.ToString()!, ClaimValueTypes.Integer64),
            new(TokenConstants.DEPT_ID_CLAIM, (user.DeptId ?? 0).ToString(), ClaimValueTypes.Integer64),
            new(TokenConstants.CLIENT_ID_CLAIM, clientId),
            new(TokenConstants.DEVICE_CLAIM, user.DeviceType ?? string.Empty),
            new(TokenConstants.LOGIN_USER_KEY, user.UserId.ToString()!),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            new(JwtRegisteredClaimNames.Iat, new DateTimeOffset(now).ToUnixTimeSeconds().ToString(), ClaimValueTypes.Integer64)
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

    public Task SaveSessionAsync(string token, LoginUser user, TimeSpan expiry, CancellationToken ct = default)
        => _cache.SetAsync(SessionKey(token), user, expiry, ct);

    public Task StoreRefreshTokenAsync(string refreshToken, RefreshTokenInfo info, TimeSpan expiry,
        CancellationToken ct = default)
        => _cache.SetAsync(RefreshKey(refreshToken), info, expiry, ct);

    public async Task<RefreshTokenInfo?> RedeemRefreshTokenAsync(string refreshToken, CancellationToken ct = default)
    {
        var key = RefreshKey(refreshToken);
        var info = await _cache.GetAsync<RefreshTokenInfo>(key, ct);
        if (info is not null)
        {
            await _cache.RemoveAsync(key, ct);
        }
        return info;
    }

    public Task<LoginUser?> LoadSessionAsync(string token, CancellationToken ct = default)
        => _cache.GetAsync<LoginUser>(SessionKey(token), ct);

    public Task RemoveSessionAsync(string token, CancellationToken ct = default)
        => _cache.RemoveAsync(SessionKey(token), ct);

    public async Task RevokeAsync(string accessToken, CancellationToken ct = default)
    {
        var loginUser = await LoadSessionAsync(accessToken, ct);
        await RemoveSessionAsync(accessToken, ct);
        if (!string.IsNullOrEmpty(loginUser?.RefreshToken))
        {
            await _cache.RemoveAsync(RefreshKey(loginUser.RefreshToken), ct);
        }
    }

    public string SessionKey(string token) => TokenConstants.LOGIN_TOKEN_PREFIX + token;

    private static string RefreshKey(string refreshToken) => RefreshKeyPrefix + refreshToken;
}
