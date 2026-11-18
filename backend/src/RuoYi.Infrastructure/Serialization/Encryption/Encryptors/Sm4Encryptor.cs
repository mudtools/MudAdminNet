using System.Text;

using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Modes;
using Org.BouncyCastle.Crypto.Paddings;
using Org.BouncyCastle.Crypto.Parameters;

using RuoYi.SharedKernel.Attributes;

namespace RuoYi.Infrastructure.Serialization.Encryption.Encryptors;

/// <summary>
/// SM4 加密器（对应源 Sm4Encryptor + EncryptUtils.encryptBySm4）：
/// 算法 SM4/ECB/PKCS5Padding（源 SmUtil.sm4(key) 默认值），秘钥固定 16 位，密文按 encode 输出 Base64/Hex。
/// </summary>
public sealed class Sm4Encryptor : IEncryptor
{
    private const int KEY_LENGTH = 16;

    private readonly byte[] _key;

    public Sm4Encryptor(string? password)
    {
        if (string.IsNullOrWhiteSpace(password))
        {
            throw new ArgumentException("SM4 需要传入秘钥信息");
        }
        _key = Encoding.UTF8.GetBytes(password);
        if (_key.Length != KEY_LENGTH)
        {
            throw new ArgumentException("SM4 秘钥长度要求为 16 位");
        }
    }

    public EncryptAlgorithm Algorithm => EncryptAlgorithm.Sm4;

    public string Encrypt(string value, EncryptEncode encode)
    {
        var cipher = CreateCipher();
        cipher.Init(true, new KeyParameter(_key));
        var input = Encoding.UTF8.GetBytes(value);
        var output = new byte[cipher.GetOutputSize(input.Length)];
        var length = cipher.ProcessBytes(input, 0, input.Length, output, 0);
        length += cipher.DoFinal(output, length);
        return CryptoCodec.Encode(output[..length], encode);
    }

    public string Decrypt(string value)
    {
        var cipher = CreateCipher();
        cipher.Init(false, new KeyParameter(_key));
        var input = CryptoCodec.Decode(value);
        var output = new byte[cipher.GetOutputSize(input.Length)];
        var length = cipher.ProcessBytes(input, 0, input.Length, output, 0);
        length += cipher.DoFinal(output, length);
        return Encoding.UTF8.GetString(output, 0, length);
    }

    /// <summary>ECB + PKCS7（BC 的 PaddedBufferedBlockCipher 默认 PKCS7）</summary>
    private static PaddedBufferedBlockCipher CreateCipher()
        => new(new EcbBlockCipher(new SM4Engine()));
}
