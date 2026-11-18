using System.Security.Cryptography;
using System.Text;

using RuoYi.SharedKernel.Attributes;

namespace RuoYi.Infrastructure.Serialization.Encryption.Encryptors;

/// <summary>
/// AES 加密器（对应源 AesEncryptor + EncryptUtils.encryptByAes）：
/// 算法串 AES/ECB/PKCS5Padding（源 SecureUtil.aes(key) 默认值），秘钥长度 16/24/32 位，密文按 encode 输出 Base64/Hex。
/// </summary>
public sealed class AesEncryptor : IEncryptor
{
    private readonly byte[] _key;

    public AesEncryptor(string? password)
    {
        if (string.IsNullOrWhiteSpace(password))
        {
            throw new ArgumentException("AES 需要传入秘钥信息");
        }
        _key = Encoding.UTF8.GetBytes(password);
        if (_key.Length is not (16 or 24 or 32))
        {
            throw new ArgumentException("AES 秘钥长度要求为 16 位、24 位、32 位");
        }
    }

    public EncryptAlgorithm Algorithm => EncryptAlgorithm.Aes;

    public string Encrypt(string value, EncryptEncode encode)
    {
        using var aes = CreateCipher();
        using var encryptor = aes.CreateEncryptor();
        var plain = Encoding.UTF8.GetBytes(value);
        return CryptoCodec.Encode(encryptor.TransformFinalBlock(plain, 0, plain.Length), encode);
    }

    public string Decrypt(string value)
    {
        using var aes = CreateCipher();
        using var decryptor = aes.CreateDecryptor();
        var cipher = CryptoCodec.Decode(value);
        return Encoding.UTF8.GetString(decryptor.TransformFinalBlock(cipher, 0, cipher.Length));
    }

    private Aes CreateCipher()
    {
        var aes = Aes.Create();
        aes.Key = _key;
        aes.Mode = CipherMode.ECB;
        aes.Padding = PaddingMode.PKCS7;
        return aes;
    }
}
