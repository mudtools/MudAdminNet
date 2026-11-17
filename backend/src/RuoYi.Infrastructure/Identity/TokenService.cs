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
/// 签发 JWT（claims 对齐 sa-token），LoginUser 存 Redis 会话（key = Authorization:login:token:*），
/// 会话存在性是踢人/顶线/续期/登出即时失效的唯二依据（JWT 本身无状态）。
/// 接口抽象位于 RuoYi.Api.Contracts.Auth.ITokenService。
/// </summary>
public sealed class TokenService : ITokenService
{
    private readonly JwtOptions _jwt;
    private readonly ICacheStore _cache;

    public TokenService(IOptions<JwtOptions> jwt, ICacheStore cache)
    {
        _jwt = jwt.Value;
        _cache = cache;
    }

    public async Task<string> CreateAccessTokenAsync(LoginUser user, string clientId, long expiresSeconds, CancellationToken ct = default)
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

        var tokenValue = new JwtSecurityTokenHandler().WriteToken(token);

        // 写会话（会话级过期与 token 一致）；必须 await：否则签发成功而会话未落地，
        // 客户端拿到的 token 在 OnTokenValidated 查不到会话 → 随机 401。
        await SaveSessionAsync(tokenValue, user, TimeSpan.FromSeconds(expiresSeconds), ct);
        return tokenValue;
    }

    public string CreateRefreshToken()
    {
        // 自研 refresh 语义：随机 256bit + 仅存 Redis(只允许一次换取，防重放)，此处回随机串由上层续期流程处理
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public Task<LoginUser?> LoadSessionAsync(string token, CancellationToken ct = default)
        => _cache.GetAsync<LoginUser>(SessionKey(token), ct);

    public Task SaveSessionAsync(string token, LoginUser user, TimeSpan expiry, CancellationToken ct = default)
        => _cache.SetAsync(SessionKey(token), user, expiry, ct);

    public Task RemoveSessionAsync(string token, CancellationToken ct = default)
        => _cache.RemoveAsync(SessionKey(token), ct);

    public string SessionKey(string token) => TokenConstants.LOGIN_TOKEN_PREFIX + token;
}