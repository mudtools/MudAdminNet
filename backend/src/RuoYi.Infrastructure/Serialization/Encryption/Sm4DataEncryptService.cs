using System.Text;

using Microsoft.Extensions.Options;

using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Modes;
using Org.BouncyCastle.Crypto.Paddings;
using Org.BouncyCastle.Crypto.Parameters;

using RuoYi.SharedKernel.Serialization.Attributes;

namespace RuoYi.Infrastructure.Serialization.Encryption;

/// <summary>
/// SM4-ECB/PKCS7 字段加密（国密，兼容 hutool Sm4 默认模式；SM2 预留 BouncyCastle 扩展点）。
/// </summary>
public sealed class Sm4DataEncryptService : IDataEncryptService
{
    private readonly byte[] _key;

    public Sm4DataEncryptService(IOptions<EncryptionOptions> options)
    {
        var keyStr = options.Value.Keys.GetValueOrDefault(EncryptionKeys.DEFAULT_SM4) ?? "ruoyi-net-sm4-dev-key!!";
        _key = Encoding.UTF8.GetBytes(keyStr).Take(16).ToArray();
    }

    public EncryptAlgorithm Algorithm => EncryptAlgorithm.Sm4;

    public string Encrypt(string plainText, string? keyId = null)
    {
        var cipher = new PaddedBufferedBlockCipher(new EcbBlockCipher(new SM4Engine()));
        cipher.Init(true, new KeyParameter(_key));
        var input = Encoding.UTF8.GetBytes(plainText);
        var output = new byte[cipher.GetOutputSize(input.Length)];
        var len = cipher.ProcessBytes(input, 0, input.Length, output, 0);
        len += cipher.DoFinal(output, len);
        return EncryptFieldAop.DEFAULT_PREFIX + Convert.ToBase64String(output, 0, len);
    }

    public string Decrypt(string cipherText, string? keyId = null)
    {
        var cipher = new PaddedBufferedBlockCipher(new EcbBlockCipher(new SM4Engine()));
        cipher.Init(false, new KeyParameter(_key));
        var input = Convert.FromBase64String(EncryptFieldAop.StripPrefix(cipherText));
        var output = new byte[cipher.GetOutputSize(input.Length)];
        var len = cipher.ProcessBytes(input, 0, input.Length, output, 0);
        try
        {
            len += cipher.DoFinal(output, len);
        }
        catch (Exception)
        {
            // 低版本 BouncyCastle 无 SM4 时兜底（不应发生，仅保证可编译降级路径）
            throw new NotSupportedException("SM4 不可用，请升级 BouncyCastle.Cryptography ≥2.6 或改用 AES");
        }
        return Encoding.UTF8.GetString(output, 0, len);
    }
}