using System.Security.Cryptography;
using System.Text;

using RuoYi.SharedKernel.Attributes;

namespace RuoYi.Infrastructure.Serialization.Encryption.Encryptors;

/// <summary>
/// RSA 加密器（对应源 RsaEncryptor + EncryptUtils.encryptByRsa）：
/// 算法 RSA/ECB/PKCS1Padding，公钥 X509、私钥 PKCS#8（Base64 或 Hex，源端自动识别），密钥长度下限 1024 位。
/// </summary>
public sealed class RsaEncryptor : IEncryptor
{
    private const int MIN_RSA_KEY_SIZE = 1024;

    private readonly string? _publicKey;
    private readonly string? _privateKey;

    public RsaEncryptor(string? publicKey, string? privateKey)
    {
        _publicKey = publicKey;
        _privateKey = privateKey;
    }

    public EncryptAlgorithm Algorithm => EncryptAlgorithm.Rsa;

    public string Encrypt(string value, EncryptEncode encode)
    {
        if (string.IsNullOrWhiteSpace(_publicKey))
        {
            throw new ArgumentException("RSA 需要传入公钥进行加密");
        }
        using var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(CryptoCodec.Decode(_publicKey), out _);
        EnsureKeySize(rsa);
        var cipher = rsa.Encrypt(Encoding.UTF8.GetBytes(value), RSAEncryptionPadding.Pkcs1);
        return CryptoCodec.Encode(cipher, encode);
    }

    public string Decrypt(string value)
    {
        if (string.IsNullOrWhiteSpace(_privateKey))
        {
            throw new ArgumentException("RSA 需要传入私钥进行解密");
        }
        using var rsa = RSA.Create();
        rsa.ImportPkcs8PrivateKey(CryptoCodec.Decode(_privateKey), out _);
        EnsureKeySize(rsa);
        var plain = rsa.Decrypt(CryptoCodec.Decode(value), RSAEncryptionPadding.Pkcs1);
        return Encoding.UTF8.GetString(plain);
    }

    private static void EnsureKeySize(RSA rsa)
    {
        if (rsa.KeySize < MIN_RSA_KEY_SIZE)
        {
            throw new ArgumentException($"RSA 密钥长度不能低于 {MIN_RSA_KEY_SIZE} 位，当前为 {rsa.KeySize} 位");
        }
    }
}
