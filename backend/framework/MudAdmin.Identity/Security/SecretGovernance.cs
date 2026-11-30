using System.Security.Cryptography;
using System.Text;

using Microsoft.Extensions.Configuration;

using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Identity.Security;

/// <summary>
/// 密钥治理启动守卫（docs §7.3）：非 Development/Local 环境若仍使用仓库里的示例密钥/口令，直接拒绝启动，
/// 避免"示例值上生产"这类静默风险。生产要求：环境变量或密钥管理服务注入（本地可用 user-secrets）。
/// 校验分两层：
/// <list type="number">
/// <item>结构性校验（所有环境生效）：签名密钥缺失或长度不足 256 位时任何环境都签不出令牌，属于必错配置；</item>
/// <item>示例值校验（仅非 Development/Local 且未显式放行时生效）：仓库示例密钥/口令不得上生产。</item>
/// </list>
/// 只有"字段加密实际启用"时才校验 <c>Encryption:Password</c>，避免未启用时误伤；同理仅
/// <c>ApiDecrypt:Enabled=true</c> 时才要求请求解密私钥与响应加密公钥。两方向独立配对，互不要求同源。
/// </summary>
public static class SecretGovernance
{
    /// <summary>仓库示例 JWT 签名密钥（仅 Development 使用，与 appsettings.Development.json 保持一致）</summary>
    public const string DevelopmentJwtKey =
        "dev-only-jwt-signing-key-do-not-use-in-production-0123456789";

    /// <summary>
    /// 仓库示例字段加密口令（AES-256：UTF-8 恰好 32 字节；AES/SM4 对长度有强约束，
    /// 示例口令本身必须是合法密钥，否则本地一启用加密就会在首次写入时炸）
    /// </summary>
    public const string DevelopmentEncryptionPassword = "mudadmin-encrypt-key-0123456789a";

    /// <summary>HS256 要求的最小密钥字节数（256 位）</summary>
    private const int MinimumJwtKeyBytes = 32;

    /// <summary>仓库示例 Redis 口令</summary>
    private const string DevelopmentRedisPassword = "password=letmein";

    private const int MinimumProductionRsaKeySize = 2048;

    /// <summary>仓库示例请求私钥对应公钥的 SPKI DER SHA-256 指纹。</summary>
    private const string DevelopmentRsaRequestPublicKeySha256 =
        "dd839a74f1ecbb77c50f61712326358bf73db6e02eccd0ac12d9408757989e05";

    /// <summary>仓库示例响应加密公钥规范化后的 SPKI DER SHA-256 指纹。</summary>
    private const string DevelopmentRsaPublicKeySha256 =
        "a3ca859c9961d00f203b4a6899e1143b8adc81eaeb84faf4b283b5dc7d435280";

    /// <summary>结构性违规（任何环境都拒绝启动）：收集违规项，空集合表示通过</summary>
    public static IReadOnlyList<string> FindStructuralViolations(IConfiguration configuration, bool requireJwt)
    {
        var violations = new List<string>();

        // 执行端（JobWorker）不签发令牌，只跳过 JWT 结构校验；接口加解密结构校验仍按开关生效
        if (requireJwt)
        {
            var jwtKey = configuration["Jwt:IssuerSigningKey"];
            if (string.IsNullOrWhiteSpace(jwtKey))
            {
                violations.Add("Jwt:IssuerSigningKey 未配置（必须由环境变量 Jwt__IssuerSigningKey 或 user-secrets 提供）");
            }
            else if (Encoding.UTF8.GetByteCount(jwtKey) < MinimumJwtKeyBytes)
            {
                violations.Add(
                    $"Jwt:IssuerSigningKey 长度不足（HS256 至少需要 {MinimumJwtKeyBytes} 字节，当前 {Encoding.UTF8.GetByteCount(jwtKey)} 字节）");
            }
        }

        if (configuration.GetValue("ApiDecrypt:Enabled", false))
        {
            var publicKey = configuration["ApiDecrypt:PublicKey"];
            var privateKey = configuration["ApiDecrypt:PrivateKey"];
            if (string.IsNullOrWhiteSpace(publicKey))
            {
                violations.Add("ApiDecrypt:PublicKey 未配置（已启用接口加解密，响应加密需要公钥）");
            }

            if (string.IsNullOrWhiteSpace(privateKey))
            {
                violations.Add("ApiDecrypt:PrivateKey 未配置（已启用接口加解密，请求解密需要私钥）");
            }

            if (!string.IsNullOrWhiteSpace(publicKey))
            {
                try
                {
                    using var rsa = RSA.Create();
                    rsa.ImportSubjectPublicKeyInfo(DecodeKey(publicKey), out _);
                }
                catch (Exception ex) when (ex is CryptographicException or FormatException)
                {
                    violations.Add("ApiDecrypt:PublicKey 格式无效（响应加密需要 SPKI 公钥，Base64 或 Hex）");
                }
            }

            if (!string.IsNullOrWhiteSpace(privateKey))
            {
                try
                {
                    using var rsa = RSA.Create();
                    rsa.ImportPkcs8PrivateKey(DecodeKey(privateKey), out _);
                }
                catch (Exception ex) when (ex is CryptographicException or FormatException)
                {
                    violations.Add("ApiDecrypt:PrivateKey 格式无效（请求解密需要 PKCS#8 私钥，Base64 或 Hex）");
                }
            }
        }

        return violations;
    }

    /// <summary>示例值违规（非 Development 且未显式放行时拒绝启动）；纯函数便于单测</summary>
    public static IReadOnlyList<string> FindViolations(IConfiguration configuration, bool requireJwt)
    {
        var violations = new List<string>();

        var jwtKey = configuration["Jwt:IssuerSigningKey"];
        if (!string.IsNullOrWhiteSpace(jwtKey) && jwtKey == DevelopmentJwtKey)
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
            var publicKey = configuration["ApiDecrypt:PublicKey"];
            if (!string.IsNullOrWhiteSpace(publicKey))
            {
                try
                {
                    using var rsa = RSA.Create();
                    rsa.ImportSubjectPublicKeyInfo(DecodeKey(publicKey), out _);
                    if (rsa.KeySize < MinimumProductionRsaKeySize)
                    {
                        violations.Add($"ApiDecrypt:PublicKey 密钥长度不足（生产要求 {MinimumProductionRsaKeySize} 位及以上）");
                    }

                    if (IsDevelopmentRsaPublicKey(rsa))
                    {
                        violations.Add("ApiDecrypt:PublicKey 仍为仓库示例响应加密密钥");
                    }
                }
                catch (Exception ex) when (ex is CryptographicException or FormatException)
                {
                    // 格式问题已由结构性校验报告，这里不重复追加。
                }
            }

            var privateKey = configuration["ApiDecrypt:PrivateKey"];
            if (!string.IsNullOrWhiteSpace(privateKey))
            {
                try
                {
                    using var rsa = RSA.Create();
                    rsa.ImportPkcs8PrivateKey(DecodeKey(privateKey), out _);
                    if (rsa.KeySize < MinimumProductionRsaKeySize)
                    {
                        violations.Add($"ApiDecrypt:PrivateKey 密钥长度不足（生产要求 {MinimumProductionRsaKeySize} 位及以上）");
                    }

                    if (IsDevelopmentRsaRequestKey(rsa))
                    {
                        violations.Add("ApiDecrypt:PrivateKey 仍为仓库示例请求解密密钥");
                    }
                }
                catch (Exception ex) when (ex is CryptographicException or FormatException)
                {
                    // 格式问题已由结构性校验报告，这里不重复追加。
                }
            }
        }

        // 字段加密未启用时该口令无任何消费方，不参与判定（避免"改对了开关反而起不来"）
        if (configuration.GetValue("Encryption:Enabled", false)
            && configuration["Encryption:Password"] == DevelopmentEncryptionPassword)
        {
            violations.Add("Encryption:Password 仍为仓库示例值（已启用字段加密）");
        }

        return violations;
    }

    private static byte[] DecodeKey(string value)
        => value.Length > 0 && value.All(Uri.IsHexDigit)
            ? Convert.FromHexString(value)
            : Convert.FromBase64String(value);

    private static bool IsDevelopmentRsaRequestKey(RSA rsa)
    {
        var fingerprint = SHA256.HashData(rsa.ExportSubjectPublicKeyInfo());
        return fingerprint.AsSpan().SequenceEqual(Convert.FromHexString(DevelopmentRsaRequestPublicKeySha256));
    }

    private static bool IsDevelopmentRsaPublicKey(RSA rsa)
    {
        var fingerprint = SHA256.HashData(rsa.ExportSubjectPublicKeyInfo());
        return fingerprint.AsSpan().SequenceEqual(Convert.FromHexString(DevelopmentRsaPublicKeySha256));
    }

    /// <summary>
    /// 启动期校验：结构性违规在任何环境都抛异常；示例值违规在非 Development/Local 且未显式放行时抛异常。
    /// 异常消息含逐项原因与整改方式。
    /// </summary>
    public static void ValidateOrThrow(string environmentName, IConfiguration configuration, bool requireJwt)
    {
        var structural = FindStructuralViolations(configuration, requireJwt);
        if (structural.Count > 0)
        {
            throw new InvalidOperationException(
                $"密钥配置不完整（环境 {environmentName}）：{string.Join("；", structural)}。" +
                "请通过环境变量或 user-secrets 注入签名密钥（Jwt__IssuerSigningKey，至少 32 字节）；"
                + "接口加解密启用时还需注入格式正确的 PKCS#8 请求私钥与 SPKI 响应公钥（两方向独立配对）。");
        }

        // Local 为本地调试环境（显式 opt-in），与 Development 同等放行仓库示例密钥
        if (HostEnvironmentNames.IsDevelopmentLike(environmentName))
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
            "请通过环境变量或 user-secrets 注入生产密钥。");
    }
}
