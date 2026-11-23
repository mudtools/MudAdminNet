using RuoYi.SharedKernel.Attributes;

namespace RuoYi.Infrastructure.Serialization.Encryption;

/// <summary>字段加密执行器（对应源 IEncryptor；算法实现见 Encryptors 目录）</summary>
public interface IEncryptor
{
    /// <summary>算法标识</summary>
    EncryptAlgorithm Algorithm { get; }

    /// <summary>加密（返回裸密文，密文头由 <see cref="EncryptorManager"/> 统一拼接）</summary>
    string Encrypt(string value, EncryptEncode encode);

    /// <summary>解密（入参为去掉密文头的裸密文，编码自动识别 Hex/Base64）</summary>
    string Decrypt(string value);
}
