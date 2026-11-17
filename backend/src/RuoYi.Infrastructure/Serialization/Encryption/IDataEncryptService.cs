using RuoYi.SharedKernel.Serialization.Attributes;

namespace RuoYi.Infrastructure.Serialization.Encryption;

/// <summary>
/// 字段加密服务（对应源 org.dromara.common.encrypt IEncryptor；@EncryptField 的四种算法）。
/// 按算法 keyed 注册：DataEncrypt_AEAD_AES / DataEncrypt_SM4 / DataEncrypt_RSA / DataEncrypt_SM2。
/// </summary>
public interface IDataEncryptService
{
    /// <summary>算法标识</summary>
    EncryptAlgorithm Algorithm { get; }

    /// <summary>加密（返回密文，带 StoragePrefix 前缀标记便于识别/防重复加密）</summary>
    string Encrypt(string plainText, string? keyId = null);

    /// <summary>解密（入参可为带前缀或裸密文）</summary>
    string Decrypt(string cipherText, string? keyId = null);
}

/// <summary>加密服务缺省 key 常量（配置段 Encryption:Keys:{keyId}）</summary>
public static class EncryptionKeys
{
    public const string DEFAULT_AES = "default-aes";
    public const string DEFAULT_SM4 = "default-sm4";
}