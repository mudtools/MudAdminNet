using System.Text;

using RuoYi.SharedKernel.Attributes;

namespace RuoYi.Infrastructure.Serialization.Encryption.Encryptors;

/// <summary>Base64 编码器（对应源 Base64Encryptor：非加密，仅混淆；编码方式固定 Base64）</summary>
public sealed class Base64Encryptor : IEncryptor
{
    public EncryptAlgorithm Algorithm => EncryptAlgorithm.Base64;

    public string Encrypt(string value, EncryptEncode encode)
        => Convert.ToBase64String(Encoding.UTF8.GetBytes(value));

    public string Decrypt(string value)
        => Encoding.UTF8.GetString(CryptoCodec.Decode(value));
}
