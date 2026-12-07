using System.Security.Cryptography;

namespace MudAdmin.Infrastructure.Install;

/// <summary>
/// 安装期部署密钥自动供给（纯函数 + 加密随机数，便于单测）：
/// JWT 签名密钥与字段加密口令在全新安装时随机生成并写入部署配置，避免人工生成弱密钥或跨环境复用。
/// 判定口径见 <see cref="ResolveSigningKey"/> / <see cref="ResolveEncryptionPassword"/>；
/// 字段加密口令是数据绑定密钥，重新生成会使既有密文不可解密，防线检查由调用方负责
/// （见 <c>InstallService.EnsureNoExistingEncryptedData</c>）。方案见 docs/install-key-provisioning-plan.md。
/// </summary>
internal static class InstallSecretProvisioner
{
    /// <summary>加密口令字符集：去除易混淆字符（0/O/1/l/I）的大小写字母数字，UTF-8 下每字符 1 字节</summary>
    private const string PasswordAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZabcdefghjkmnpqrstuvwxyz23456789";

    /// <summary>JWT 签名密钥随机字节数：Base64 后 64 个 ASCII 字符（≥ SecretGovernance 要求的 32 字节）</summary>
    private const int JwtKeyBytes = 48;

    /// <summary>字段加密口令长度：AES-256 要求 16/24/32 字节（UTF-8），取上限 32</summary>
    private const int EncryptionPasswordLength = 32;

    /// <summary>
    /// 解析 JWT 签名密钥：部署配置已有 → 沿用（返回 null 不写入）；运行配置已提供（环境变量/环境覆盖文件）→ 不落盘；
    /// 两者皆无 → 生成随机密钥。
    /// </summary>
    public static string? ResolveSigningKey(string? existingFileValue, string? runtimeValue)
    {
        if (!string.IsNullOrWhiteSpace(existingFileValue) || !string.IsNullOrWhiteSpace(runtimeValue))
        {
            return null;
        }

        return GenerateJwtSigningKey();
    }

    /// <summary>解析字段加密口令：判定口径与 <see cref="ResolveSigningKey"/> 相同</summary>
    public static string? ResolveEncryptionPassword(string? existingFileValue, string? runtimeValue)
    {
        if (!string.IsNullOrWhiteSpace(existingFileValue) || !string.IsNullOrWhiteSpace(runtimeValue))
        {
            return null;
        }

        return GenerateEncryptionPassword();
    }

    /// <summary>生成 JWT 签名密钥（48 字节随机 → Base64）</summary>
    public static string GenerateJwtSigningKey()
        => Convert.ToBase64String(RandomNumberGenerator.GetBytes(JwtKeyBytes));

    /// <summary>生成字段加密口令（32 字符，加密随机、无偏采样，AES-256 合法长度）</summary>
    public static string GenerateEncryptionPassword()
        => RandomNumberGenerator.GetString(PasswordAlphabet, EncryptionPasswordLength);

    /// <summary>从部署配置节取字符串键值（大小写不敏感；节缺失或键缺失返回 null）</summary>
    public static string? TryGetString(IReadOnlyDictionary<string, object?> map, string section, string key)
    {
        if (!map.TryGetValue(section, out var node)
            || node is not System.Text.Json.JsonElement { ValueKind: System.Text.Json.JsonValueKind.Object } element)
        {
            return null;
        }

        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, key, StringComparison.OrdinalIgnoreCase)
                && property.Value.ValueKind is System.Text.Json.JsonValueKind.String)
            {
                return property.Value.GetString();
            }
        }

        return null;
    }
}
