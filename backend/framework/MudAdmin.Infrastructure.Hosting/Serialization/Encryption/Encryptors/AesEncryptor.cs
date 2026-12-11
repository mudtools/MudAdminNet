using System.Security.Cryptography;
using System.Text;

using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Platform.Serialization.Encryption.Encryptors;

/// <summary>
/// AES 加密器（对应源 AesEncryptor + EncryptUtils.encryptByAes，算法升级为 AES/CBC/PKCS7）：
/// 秘钥长度 16/24/32 位，每次加密生成随机 16 字节 IV，载荷 = IV ‖ CipherText 后按 encode 输出 Base64/Hex。
/// 不使用 ECB：相同明文块会产生相同密文块，字段加密易暴露数据规律。
/// </summary>
public sealed class AesEncryptor : IEncryptor
{
    private readonly byte[] _key;

    /// <summary>CBC 模式 IV 长度（字节）</summary>
    private const int IvByteLength = 16;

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
        aes.GenerateIV();
        var iv = aes.IV;
        using var encryptor = aes.CreateEncryptor();
        var plain = Encoding.UTF8.GetBytes(value);
        var cipher = encryptor.TransformFinalBlock(plain, 0, plain.Length);
        var payload = new byte[iv.Length + cipher.Length];
        iv.CopyTo(payload, 0);
        cipher.CopyTo(payload, iv.Length);
        return CryptoCodec.Encode(payload, encode);
    }

    public string Decrypt(string value)
    {
        var payload = CryptoCodec.Decode(value);
        if (payload.Length <= IvByteLength)
        {
            throw new CryptographicException("AES 密文缺少 IV 前缀或长度不足");
        }
        using var aes = CreateCipher();
        aes.IV = payload[..IvByteLength];
        using var decryptor = aes.CreateDecryptor();
        return Encoding.UTF8.GetString(
            decryptor.TransformFinalBlock(payload, IvByteLength, payload.Length - IvByteLength));
    }

    private Aes CreateCipher()
    {
        var aes = Aes.Create();
        aes.Key = _key;
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        return aes;
    }
}
