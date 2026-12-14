using System.Text;

using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.SharedKernel.Options;

/// <summary>
/// 字段加解密配置。
/// 默认关闭：与源一致（mybatis-encryptor.enable=false），未开启时不挂载 AOP，[EncryptField] 不产生任何行为。
/// </summary>
public sealed class EncryptionOptions
{
    /// <summary>是否启用字段加解密（源 mybatis-encryptor.enable）</summary>
    public bool Enabled { get; set; }

    /// <summary>默认算法（字段未指定或 Default 时使用）。项目基线为 AES 真加密：启用加密即要求
    /// Encryption:Password 的 UTF-8 长度为 16/24/32 字节，缺失或非法由启动自检拒绝启动；
    /// 需要非默认算法时由部署注入 Encryption__Algorithm。</summary>
    public EncryptAlgorithm Algorithm { get; set; } = EncryptAlgorithm.Aes;

    /// <summary>默认密文编码（AES/SM4/RSA/SM2 字段的密文输出编码）</summary>
    public EncryptEncode Encode { get; set; } = EncryptEncode.Base64;

    /// <summary>默认对称秘钥（AES/SM4）</summary>
    public string? Password { get; set; }

    /// <summary>默认公钥（RSA/SM2）</summary>
    public string? PublicKey { get; set; }

    /// <summary>默认私钥（RSA/SM2）</summary>
    public string? PrivateKey { get; set; }

    /// <summary>显式 AES 字段（如 Webhook/连接器密钥）是否具备可用的全局 AES 密钥。</summary>
    public bool HasValidAesPassword
        => !string.IsNullOrWhiteSpace(Password) && Encoding.UTF8.GetByteCount(Password) is 16 or 24 or 32;

    /// <summary>校验全局 AES 密钥；默认算法为 RSA/SM2 时也用于保护显式 AES 字段。</summary>
    public void ValidateAesPassword()
    {
        if (string.IsNullOrWhiteSpace(Password))
        {
            throw new InvalidOperationException("Encryption:Password 不能为空（AES 字段需要秘钥）");
        }
        var keyBytes = Encoding.UTF8.GetByteCount(Password);
        if (keyBytes is not (16 or 24 or 32))
        {
            throw new InvalidOperationException(
                $"Encryption:Password 的 UTF-8 长度必须为 16/24/32 字节（当前 {keyBytes} 字节）");
        }
    }

    /// <summary>校验默认配置完整性</summary>
    public void Validate()
    {
        // 字段级 [EncryptField(Algorithm=Aes)] 未自带 Password 时会回落本节配置；
        // 长度非法要等到首次写入才由 AesEncryptor/Sm4Encryptor 抛异常，这里提前到启动期暴露。
        if (!string.IsNullOrWhiteSpace(Password))
        {
            var keyLength = Encoding.UTF8.GetByteCount(Password);
            var validLength = Algorithm == EncryptAlgorithm.Sm4
                ? keyLength == 16
                : keyLength is 16 or 24 or 32;
            if (!validLength)
            {
                throw new InvalidOperationException(Algorithm == EncryptAlgorithm.Sm4
                    ? $"Encryption:Password 长度要求为 16 位（SM4 秘钥），当前 {keyLength} 位"
                    : $"Encryption:Password 长度要求为 16/24/32 位（AES 秘钥），当前 {keyLength} 位");
            }
        }

        switch (Algorithm)
        {
            case EncryptAlgorithm.Aes:
                ValidateAesPassword();
                break;
            case EncryptAlgorithm.Sm4:
                if (string.IsNullOrWhiteSpace(Password))
                {
                    throw new InvalidOperationException("Encryption:Password 不能为空（默认算法 SM4 需要秘钥）");
                }
                var keyBytes = Encoding.UTF8.GetByteCount(Password);
                if (keyBytes != 16)
                {
                    throw new InvalidOperationException(
                        $"Encryption:Password 的 UTF-8 长度必须为 16 字节（当前 {keyBytes} 字节）");
                }
                break;
            case EncryptAlgorithm.Rsa:
            case EncryptAlgorithm.Sm2:
                if (string.IsNullOrWhiteSpace(PublicKey) || string.IsNullOrWhiteSpace(PrivateKey))
                {
                    throw new InvalidOperationException("Encryption:PublicKey 与 Encryption:PrivateKey 不能为空（默认算法 RSA/SM2 需要密钥对）");
                }
                break;
            case EncryptAlgorithm.Base64:
            case EncryptAlgorithm.Default:
                break;
            default:
                throw new InvalidOperationException(
                    $"Encryption:Algorithm={Algorithm} 非法：只接受 AES、SM4、RSA、SM2、Base64、Default");
        }
    }
}
