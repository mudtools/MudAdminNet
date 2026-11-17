namespace RuoYi.SharedKernel.Serialization.Attributes;

/// <summary>
/// 字段加密算法（对应源 @EncryptField 的算法维度：aes/rsa/sm2/sm4）
/// </summary>
public enum EncryptAlgorithm
{
    Aes,
    Rsa,
    Sm2,
    Sm4
}

/// <summary>
/// 字段加密标记（对应源 org.dromara.common.encrypt.annotation.EncryptField）。
/// 落地：FreeSql Aop.AuditValue 写前加密 + Aop.AuditDataReader 读后解密（见 Infrastructure Encryption/EncryptFieldAop）。
/// 例：<c>[EncryptField(EncryptAlgorithm.Aes)] public string? BankCard { get; set; }</c>
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class EncryptFieldAttribute(EncryptAlgorithm algorithm) : Attribute
{
    /// <summary>密文前缀标记（防重复加密；读取时按此前缀识别是否已加密）</summary>
    public const string DEFAULT_PREFIX = "enc:v1:";

    public EncryptAlgorithm Algorithm { get; } = algorithm;

    /// <summary>密钥标识（多密钥注入点；默认取配置中同名密钥）</summary>
    public string? KeyId { get; set; }

    /// <summary>密文前缀标记（防重复加密；读取时按此前缀识别是否已加密）</summary>
    public string StoragePrefix { get; set; } = DEFAULT_PREFIX;
}