namespace MudAdmin.SharedKernel.Options;

/// <summary>
/// 认证配置（对应源 sys_client / captcha 开关）。
/// 位于契约层：Application（刷新令牌用例）与 Infrastructure（登录策略）都需要读取有效期等参数，
/// 避免应用层反向依赖基础设施的配置类。
/// </summary>
public sealed class AuthOptions
{
    /// <summary>是否启用验证码校验（源端 captchaEnabled）</summary>
    public bool CaptchaEnabled { get; set; } = true;

    /// <summary>默认客户端ID（未传 clientId 时兜底）</summary>
    public string DefaultClientId { get; set; } = "e5cd7e4891bf95d1d19206ce24a7b32e";

    /// <summary>access_token 有效期（秒）</summary>
    public long AccessTokenExpiresSeconds { get; set; } = MudAdmin.SharedKernel.Constants.TokenConstants.AccessTokenExpireSeconds;

    /// <summary>refresh_token 有效期（秒）</summary>
    public long RefreshTokenExpiresSeconds { get; set; } = MudAdmin.SharedKernel.Constants.TokenConstants.RefreshTokenExpireSeconds;

    /// <summary>设备类型：pc / app / xcx</summary>
    public string DefaultDeviceType { get; set; } = "pc";
}
