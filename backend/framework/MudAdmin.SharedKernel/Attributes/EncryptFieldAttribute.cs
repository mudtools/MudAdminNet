namespace MudAdmin.SharedKernel.Attributes;

/// <summary>
/// 加密算法（对应源 AlgorithmType）。<see cref="Default"/> 表示取配置中的默认算法（源 mybatis-encryptor.algorithm）。
/// </summary>
public enum EncryptAlgorithm
{
    /// <summary>使用配置默认算法</summary>
    Default,

    /// <summary>Base64 编码（非加密，仅混淆；源 BASE64）</summary>
    Base64,

    /// <summary>AES/ECB/PKCS5Padding（源 AesEncryptor）</summary>
    Aes,

    /// <summary>RSA/ECB/PKCS1Padding（源 RsaEncryptor）</summary>
    Rsa,

    /// <summary>SM2（C1C3C2，源 Sm2Encryptor）</summary>
    Sm2,

    /// <summary>SM4/ECB/PKCS5Padding（源 Sm4Encryptor）</summary>
    Sm4
}

/// <summary>
/// 密文编码方式（对应源 EncodeType）。<see cref="Default"/> 表示取配置中的默认编码；Base64 算法本身不受其影响。
/// </summary>
public enum EncryptEncode
{
    /// <summary>使用配置默认编码</summary>
    Default,

    /// <summary>Base64 编码</summary>
    Base64,

    /// <summary>16 进制编码（小写）</summary>
    Hex
}

/// <summary>
/// 字段加密标记（对应源 org.dromara.common.encrypt.annotation.EncryptField）。
/// 落地：FreeSql Aop.AuditValue 写前加密 + Aop.AuditDataReader 读后解密（见 Infrastructure Encryption/EncryptFieldAop）。
/// 密钥与算法均按字段声明，未声明的项回落到配置（源 EncryptContextFactory 语义）。
/// 例：<c>[EncryptField(Algorithm = EncryptAlgorithm.Aes, Password = "...")] public string? Value { get; set; }</c>
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class EncryptFieldAttribute : Attribute
{
    /// <summary>密文头标记（源 Constants.ENCRYPT_HEADER）：用于识别密文与防止重复加密</summary>
    public const string EncryptHeader = "ENC_";

    /// <summary>加密算法（默认取配置）</summary>
    public EncryptAlgorithm Algorithm { get; set; } = EncryptAlgorithm.Default;

    /// <summary>对称算法秘钥：AES 需 16/24/32 位、SM4 需 16 位；为空取配置</summary>
    public string? Password { get; set; }

    /// <summary>公钥（RSA/SM2 加密用，X509/PKCS8 的 Base64 或 Hex）；为空取配置</summary>
    public string? PublicKey { get; set; }

    /// <summary>私钥（RSA/SM2 解密用，PKCS8 的 Base64 或 Hex）；为空取配置</summary>
    public string? PrivateKey { get; set; }

    /// <summary>密文编码方式（默认取配置）</summary>
    public EncryptEncode Encode { get; set; } = EncryptEncode.Default;
}
