namespace MudAdmin.SharedKernel.Options;

/// <summary>
/// JWT 签名/校验参数（对应源端 jwt 配置段）。
/// 只承担签名与校验所需的 Key/Issuer/Audience；令牌有效期唯一来源是 <see cref="AuthOptions"/>，
/// 此处刻意不提供时长属性，避免"改 Jwt 节时长"这种无效表达入口。
/// 签名密钥必须由部署注入（环境变量 Jwt__IssuerSigningKey 或 user-secrets），仓库内不保留可用值。
/// </summary>
public sealed class JwtOptions
{
    /// <summary>签名密钥（HS256，至少 32 字节；缺失由启动自检拒绝启动）</summary>
    public string IssuerSigningKey { get; set; } = string.Empty;

    /// <summary>签发者</summary>
    public string Issuer { get; set; } = "mudadmin";

    /// <summary>受众</summary>
    public string Audience { get; set; } = "mudadmin";
}
