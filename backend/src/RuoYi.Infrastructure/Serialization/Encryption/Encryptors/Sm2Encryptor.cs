using System.Text;

using Org.BouncyCastle.Asn1.GM;
using Org.BouncyCastle.Crypto.Digests;
using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Math;
using Org.BouncyCastle.Security;

using RuoYi.SharedKernel.Attributes;

namespace RuoYi.Infrastructure.Serialization.Encryption.Encryptors;

/// <summary>
/// SM2 加密器（对应源 Sm2Encryptor + EncryptUtils.encryptBySm2）：
/// 密文布局 C1C3C2（源 SM2 默认 Mode.C1C3C2），公钥 X509 / 私钥 PKCS#8，
/// 兼容源端「裸私钥 D 值」「裸公钥点」两种宽松格式，解密前按源缺口补齐 04 前缀。
/// </summary>
public sealed class Sm2Encryptor : IEncryptor
{
    private const string CURVE_NAME = "sm2p256v1";

    private readonly string? _publicKey;
    private readonly string? _privateKey;

    public Sm2Encryptor(string? publicKey, string? privateKey)
    {
        _publicKey = publicKey;
        _privateKey = privateKey;
    }

    public EncryptAlgorithm Algorithm => EncryptAlgorithm.Sm2;

    public string Encrypt(string value, EncryptEncode encode)
    {
        if (string.IsNullOrWhiteSpace(_publicKey))
        {
            throw new ArgumentException("SM2 需要传入公钥进行加密");
        }
        var engine = CreateEngine();
        engine.Init(true, new ParametersWithRandom(ResolvePublicKey(_publicKey), new SecureRandom()));
        var plain = Encoding.UTF8.GetBytes(value);
        return CryptoCodec.Encode(engine.ProcessBlock(plain, 0, plain.Length), encode);
    }

    public string Decrypt(string value)
    {
        if (string.IsNullOrWhiteSpace(_privateKey))
        {
            throw new ArgumentException("SM2 需要传入私钥进行解密");
        }
        var cipher = CryptoCodec.Decode(value);
        if (cipher.Length > 1 && cipher[0] is not (0x04 or 0x02 or 0x03))
        {
            // 源端兼容省略非压缩点前缀的密文
            cipher = [0x04, .. cipher];
        }
        var engine = CreateEngine();
        engine.Init(false, ResolvePrivateKey(_privateKey));
        return Encoding.UTF8.GetString(engine.ProcessBlock(cipher, 0, cipher.Length));
    }

    private static SM2Engine CreateEngine() => new(new SM3Digest(), SM2Engine.Mode.C1C3C2);

    private static ECPublicKeyParameters ResolvePublicKey(string key)
    {
        var bytes = CryptoCodec.Decode(key);
        try
        {
            return (ECPublicKeyParameters)PublicKeyFactory.CreateKey(bytes);
        }
        catch (Exception)
        {
            var curve = GMNamedCurves.GetByName(CURVE_NAME);
            return new ECPublicKeyParameters(
                curve.Curve.DecodePoint(bytes),
                new ECDomainParameters(curve.Curve, curve.G, curve.N, curve.H));
        }
    }

    private static ECPrivateKeyParameters ResolvePrivateKey(string key)
    {
        var bytes = CryptoCodec.Decode(key);
        try
        {
            return (ECPrivateKeyParameters)PrivateKeyFactory.CreateKey(bytes);
        }
        catch (Exception)
        {
            var curve = GMNamedCurves.GetByName(CURVE_NAME);
            return new ECPrivateKeyParameters(
                new BigInteger(1, bytes),
                new ECDomainParameters(curve.Curve, curve.G, curve.N, curve.H));
        }
    }
}
