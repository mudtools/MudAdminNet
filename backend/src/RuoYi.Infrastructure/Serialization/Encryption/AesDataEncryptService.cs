using System.Security.Cryptography;
using System.Text;

using Microsoft.Extensions.Options;

using RuoYi.SharedKernel.Serialization.Attributes;

namespace RuoYi.Infrastructure.Serialization.Encryption;

/// <summary>AES-256-CBC 字段加密（开发默认 key；生产经密钥服务注入，docs §7.3）</summary>
public sealed class AesDataEncryptService : IDataEncryptService
{
    private readonly string _key;
    private readonly string _iv;

    public AesDataEncryptService(IOptions<EncryptionOptions> options)
    {
        _key = options.Value.Keys.GetValueOrDefault(EncryptionKeys.DEFAULT_AES)
               ?? "ruoyi-net-aes-dev-0123456789abcdef";
        _iv = options.Value.Ivs.GetValueOrDefault(EncryptionKeys.DEFAULT_AES)
              ?? "ruoyi-net-iv-0123";
    }

    public EncryptAlgorithm Algorithm => EncryptAlgorithm.Aes;

    public string Encrypt(string plainText, string? keyId = null)
    {
        var (key, iv) = ResolveKeys(keyId);
        using var aes = Aes.Create();
        aes.Key = key;
        aes.IV = iv;
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;

        using var encryptor = aes.CreateEncryptor();
        var plainBytes = Encoding.UTF8.GetBytes(plainText);
        var cipherBytes = encryptor.TransformFinalBlock(plainBytes, 0, plainBytes.Length);
        return EncryptFieldAop.DEFAULT_PREFIX + Convert.ToBase64String(cipherBytes);
    }

    public string Decrypt(string cipherText, string? keyId = null)
    {
        var (key, iv) = ResolveKeys(keyId);
        var raw = EncryptFieldAop.StripPrefix(cipherText);
        using var aes = Aes.Create();
        aes.Key = key;
        aes.IV = iv;
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;

        using var decryptor = aes.CreateDecryptor();
        var cipherBytes = Convert.FromBase64String(raw);
        var plainBytes = decryptor.TransformFinalBlock(cipherBytes, 0, cipherBytes.Length);
        return Encoding.UTF8.GetString(plainBytes);
    }

    private (byte[] Key, byte[] Iv) ResolveKeys(string? keyId)
    {
        // PoC 单密钥；多密钥 keyed DI 扩展点（docs §3.3 keyed DI）
        return (Encoding.UTF8.GetBytes(_key), Encoding.UTF8.GetBytes(_iv).Take(16).ToArray());
    }
}

/// <summary>加密配置</summary>
public sealed class EncryptionOptions
{
    public Dictionary<string, string> Keys { get; set; } = [];
    public Dictionary<string, string> Ivs { get; set; } = [];
}