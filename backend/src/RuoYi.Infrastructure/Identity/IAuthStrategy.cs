namespace RuoYi.Infrastructure.Identity;

// IAuthStrategy 抽象已下沉至 RuoYi.Api.Contracts.Auth（打破 Application → Infrastructure 反向依赖），
// 本文件仅保留认证配置项，实现类位于 Infrastructure.Identity（PasswordAuthStrategy 等）。

/// <summary>认证相关配置（对应源 sys_client / captcha 开关）</summary>
public sealed class AuthOptions
{
    /// <summary>是否启用验证码校验（源端 captchaEnabled）</summary>
    public bool CaptchaEnabled { get; set; } = true;

    /// <summary>默认客户端ID（未传 clientId 时兜底）</summary>
    public string DefaultClientId { get; set; } = "e5cd7e4891bf95d1d19206ce24a7b32e";

    /// <summary>access_token 有效期（秒）</summary>
    public long AccessTokenExpiresSeconds { get; set; } = RuoYi.SharedKernel.Constants.TokenConstants.ACCESS_TOKEN_EXPIRE_SECONDS;

    /// <summary>refresh_token 有效期（秒）</summary>
    public long RefreshTokenExpiresSeconds { get; set; } = RuoYi.SharedKernel.Constants.TokenConstants.REFRESH_TOKEN_EXPIRE_SECONDS;

    /// <summary>设备类型：pc / app / xcx</summary>
    public string DefaultDeviceType { get; set; } = "pc";
}
