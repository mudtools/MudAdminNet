using Microsoft.Extensions.Configuration;

namespace RuoYi.Infrastructure.Security;

/// <summary>
/// 密钥治理启动守卫（docs §7.3）：非 Development 环境若仍使用仓库里的示例密钥/口令，直接拒绝启动，
/// 避免"示例值上生产"这类静默风险。生产要求：user-secrets（开发）或环境变量/密钥管理服务（生产）。
/// 离线演示确需跳过时显式设置 <c>Security:AllowInsecureSecrets=true</c>，不得作为默认值提交。
/// </summary>
public static class SecretGovernance
{
    /// <summary>仓库示例 JWT 签名密钥（appsettings.json 中的开发值）</summary>
    public const string DevelopmentJwtKey =
        "abcdefghijklmnopqrstuvwxyzabcdefghijklmnopqrstuvwxyzabcdefghijklmn";

    /// <summary>仓库示例字段加密口令</summary>
    public const string DevelopmentEncryptionPassword = "ruoyi-encrypt-key-0123456789abcd";

    /// <summary>仓库示例 Redis 口令</summary>
    private const string DevelopmentRedisPassword = "password=letmein";

    /// <summary>开发用 1024 位 RSA 私钥长度上限（生产要求 2048 位及以上，约 1600+ 字符）</summary>
    private const int MinimumRsaPrivateKeyLength = 1200;

    /// <summary>收集违规项（空集合表示通过）；纯函数便于单测</summary>
    public static IReadOnlyList<string> FindViolations(IConfiguration configuration, bool requireJwt)
    {
        var violations = new List<string>();

        var jwtKey = configuration["Jwt:IssuerSigningKey"];
        if (requireJwt && string.IsNullOrWhiteSpace(jwtKey))
        {
            violations.Add("Jwt:IssuerSigningKey 未配置（生产必须由环境变量/user-secrets 提供）");
        }
        else if (!string.IsNullOrWhiteSpace(jwtKey) && jwtKey == DevelopmentJwtKey)
        {
            violations.Add("Jwt:IssuerSigningKey 仍为仓库示例值");
        }

        var redis = configuration["Redis:Configuration"];
        if (!string.IsNullOrWhiteSpace(redis)
            && redis.Contains(DevelopmentRedisPassword, StringComparison.OrdinalIgnoreCase))
        {
            violations.Add("Redis:Configuration 仍含仓库示例口令（password=letmein）");
        }

        var connection = configuration["FreeSql:ConnectionString"];
        if (!string.IsNullOrWhiteSpace(connection)
            && (connection.Contains("pwd=root", StringComparison.OrdinalIgnoreCase)
                || connection.Contains("pwd=letmein", StringComparison.OrdinalIgnoreCase)
                || connection.Contains("password=root", StringComparison.OrdinalIgnoreCase)
                || connection.Contains("password=letmein", StringComparison.OrdinalIgnoreCase)))
        {
            violations.Add("FreeSql:ConnectionString 仍含仓库示例数据库口令（root/letmein）");
        }

        // 读写分离从库连接串同样不得携带示例口令
        var slaveConnection = configuration["FreeSql:SlaveConnectionString"];
        if (!string.IsNullOrWhiteSpace(slaveConnection)
            && (slaveConnection.Contains("pwd=root", StringComparison.OrdinalIgnoreCase)
                || slaveConnection.Contains("pwd=letmein", StringComparison.OrdinalIgnoreCase)
                || slaveConnection.Contains("password=root", StringComparison.OrdinalIgnoreCase)
                || slaveConnection.Contains("password=letmein", StringComparison.OrdinalIgnoreCase)))
        {
            violations.Add("FreeSql:SlaveConnectionString 仍含仓库示例数据库口令（root/letmein）");
        }

        if (configuration.GetValue("ApiDecrypt:Enabled", false))
        {
            var privateKey = configuration["ApiDecrypt:PrivateKey"];
            if (string.IsNullOrWhiteSpace(privateKey))
            {
                violations.Add("ApiDecrypt:PrivateKey 未配置（已启用接口加解密）");
            }
            else if (privateKey.Length < MinimumRsaPrivateKeyLength)
            {
                violations.Add("ApiDecrypt:PrivateKey 疑似开发用 1024 位示例密钥（生产要求 2048 位及以上）");
            }
        }

        if (configuration["Encryption:Password"] == DevelopmentEncryptionPassword)
        {
            violations.Add("Encryption:Password 仍为仓库示例值");
        }

        return violations;
    }

    /// <summary>非 Development 且存在违规项时抛异常（消息含逐项原因与整改方式）</summary>
    public static void ValidateOrThrow(string environmentName, IConfiguration configuration, bool requireJwt,
        bool allowInsecure)
    {
        if (string.Equals(environmentName, "Development", StringComparison.OrdinalIgnoreCase) || allowInsecure)
        {
            return;
        }

        var violations = FindViolations(configuration, requireJwt);
        if (violations.Count == 0)
        {
            return;
        }

        throw new InvalidOperationException(
            $"密钥治理校验失败（环境 {environmentName}）：{string.Join("；", violations)}。" +
            "请通过环境变量或 user-secrets 注入生产密钥；仅离线演示可显式设置 Security:AllowInsecureSecrets=true。");
    }
}
