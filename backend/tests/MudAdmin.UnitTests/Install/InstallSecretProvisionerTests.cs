using System.Security.Cryptography;
using System.Text;

using MudAdmin.Infrastructure.Install;

namespace MudAdmin.UnitTests;

/// <summary>
/// 安装期部署密钥自动供给（docs/install-key-provisioning-plan.md）：
/// 生成值满足 SecretGovernance / ConfigConsistencyValidator 的长度与字符约束；
/// 判定口径为「文件已有 → 沿用、运行配置已提供 → 不落盘、两者皆无 → 生成」。
/// </summary>
public sealed class InstallSecretProvisionerTests
{
    [Fact]
    public void 生成的签名密钥应满足最小长度约束()
    {
        var key = InstallSecretProvisioner.GenerateJwtSigningKey();

        var keyBytes = Encoding.UTF8.GetByteCount(key);
        Assert.True(keyBytes >= 32, $"JWT 签名密钥 UTF-8 长度 {keyBytes} 不足 32 字节");
        Assert.Equal(48, Convert.FromBase64String(key).Length);
    }

    [Fact]
    public void 生成的加密口令应为合法_AES长度且不含易混淆字符()
    {
        var password = InstallSecretProvisioner.GenerateEncryptionPassword();

        Assert.Equal(32, Encoding.UTF8.GetByteCount(password));
        Assert.True(password.All(c => !"0O1lI".Contains(c)), "加密口令不应包含易混淆字符");
        // 两次生成必须不同（随机性）
        Assert.NotEqual(password, InstallSecretProvisioner.GenerateEncryptionPassword());
    }

    [Fact]
    public void 部署配置已有密钥时应沿用而不生成()
    {
        Assert.Null(InstallSecretProvisioner.ResolveSigningKey("existing-key", null));
        Assert.Null(InstallSecretProvisioner.ResolveEncryptionPassword("existing-password", null));
    }

    [Fact]
    public void 运行配置已提供密钥时不应落盘()
    {
        Assert.Null(InstallSecretProvisioner.ResolveSigningKey(null, "runtime-injected-key"));
        Assert.Null(InstallSecretProvisioner.ResolveEncryptionPassword(null, "runtime-injected-password"));
    }

    [Fact]
    public void 两者皆无时应生成密钥()
    {
        var signingKey = InstallSecretProvisioner.ResolveSigningKey(null, null);
        var password = InstallSecretProvisioner.ResolveEncryptionPassword(null, null);

        Assert.NotNull(signingKey);
        Assert.NotNull(password);
        Assert.True(Encoding.UTF8.GetByteCount(signingKey) >= 32);
        Assert.Equal(32, Encoding.UTF8.GetByteCount(password));
    }

    [Fact]
    public void 生成结果必须不可预测()
    {
        // 连续多轮生成的签名密钥不得重复（加密随机数基线）
        var keys = Enumerable.Range(0, 8).Select(_ => InstallSecretProvisioner.GenerateJwtSigningKey()).ToHashSet();
        Assert.Equal(8, keys.Count);
    }

    [Fact]
    public void 从部署配置节读取字符串应大小写不敏感()
    {
        var map = InstallConfigWriterStub();

        Assert.Equal("value-1", InstallSecretProvisioner.TryGetString(map, "Jwt", "IssuerSigningKey"));
        Assert.Equal("value-1", InstallSecretProvisioner.TryGetString(map, "jwt", "issuerSigningKey"));
        Assert.Equal("mysql", InstallSecretProvisioner.TryGetString(map, "freeSql", "provider"));
        Assert.Null(InstallSecretProvisioner.TryGetString(map, "encryption", "password"));
        Assert.Null(InstallSecretProvisioner.TryGetString(map, "freeSql", "password"));
    }

    private static Dictionary<string, object?> InstallConfigWriterStub() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["jwt"] = AsJsonElement("issuerSigningKey", "value-1"),
        ["freeSql"] = AsJsonElement("provider", "mysql")
    };

    private static System.Text.Json.JsonElement AsJsonElement(string name, string value)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(
            new Dictionary<string, string> { [name] = value });
        return System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(json);
    }
}
