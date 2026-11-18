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
