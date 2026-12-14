using System.Security.Cryptography;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

using Org.BouncyCastle.Asn1.GM;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Pkcs;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;

using MudAdmin.Platform.Serialization.Encryption;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.SharedKernel.Security;

/// <summary>
/// [EncryptField] 回归：密文头/幂等/编码与四种算法（AES/SM4/RSA/SM2）往返，
/// 字段配置为空时回落默认配置。
/// </summary>
public class EncryptFieldTests
{
    private const string AesPassword = "0123456789abcdef";
    private const string Sm4Password = "0123456789abcdef";

    private sealed class DemoEntity
    {
        [EncryptField]
        public string? Secret { get; set; }

        [EncryptField(Algorithm = EncryptAlgorithm.Aes, Password = AesPassword, Encode = EncryptEncode.Hex)]
        public string? AesSecret { get; set; }

        [EncryptField(Algorithm = EncryptAlgorithm.Sm4)]
        public string? Sm4Secret { get; set; }

        [EncryptField(Algorithm = EncryptAlgorithm.Rsa)]
        public string? RsaSecret { get; set; }

        [EncryptField(Algorithm = EncryptAlgorithm.Sm2)]
        public string? Sm2Secret { get; set; }

        public string? Plain { get; set; }
    }

    private static EncryptorManager Manager(Action<EncryptionOptions>? configure = null)
    {
        var options = new EncryptionOptions { Password = Sm4Password };
        configure?.Invoke(options);
        return new EncryptorManager(Options.Create(options));
    }

    private static EncryptContext ContextOf<T>(EncryptorManager manager, string propertyName)
        => manager.ContextOf(typeof(T).GetProperty(propertyName)!)!;

    [Fact]
    public void 默认算法应为AES且密文带ENC头()
    {
        // 项目基线：EncryptionOptions.Algorithm 默认 AES（真加密）；Base64 仅显式声明时生效
        var manager = Manager();
        var context = ContextOf<DemoEntity>(manager, nameof(DemoEntity.Secret));

        Assert.Equal(EncryptAlgorithm.Aes, context.Algorithm);
        var cipher = manager.Encrypt("hello", context);

        Assert.StartsWith("ENC_", cipher);
        Assert.Equal("hello", manager.Decrypt(cipher, context));
    }

    [Fact]
    public void 已加密的值应幂等且明文原样返回()
    {
        var manager = Manager();
        var context = ContextOf<DemoEntity>(manager, nameof(DemoEntity.Secret));

        var once = manager.Encrypt("hello", context)!;
        Assert.Equal(once, manager.Encrypt(once, context));
        Assert.Equal("plain", manager.Decrypt("plain", context));
    }

    [Fact]
    public void AES应按Hex输出并可解密()
    {
        var manager = Manager();
        var context = ContextOf<DemoEntity>(manager, nameof(DemoEntity.AesSecret));

        var cipher = manager.Encrypt("敏感内容", context)!;

        Assert.Equal(EncryptEncode.Hex, context.Encode);
        Assert.StartsWith("ENC_", cipher);
        Assert.True(cipher["ENC_".Length..].All(Uri.IsHexDigit));
        Assert.Equal("敏感内容", manager.Decrypt(cipher, context));
    }

    [Fact]
    public void SM4应回落默认秘钥并往返()
    {
        var manager = Manager();
        var context = ContextOf<DemoEntity>(manager, nameof(DemoEntity.Sm4Secret));

        Assert.Equal(Sm4Password, context.Password);
        Assert.Equal("国密字段", manager.Decrypt(manager.Encrypt("国密字段", context), context));
    }

    [Fact]
    public void RSA应使用配置密钥对往返()
    {
        using var rsa = RSA.Create(2048);
        var manager = Manager(o =>
        {
            o.PublicKey = Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo());
            o.PrivateKey = Convert.ToBase64String(rsa.ExportPkcs8PrivateKey());
        });
        var context = ContextOf<DemoEntity>(manager, nameof(DemoEntity.RsaSecret));

        Assert.Equal("rsa-value", manager.Decrypt(manager.Encrypt("rsa-value", context), context));
    }

    [Fact]
    public void SM2应按C1C3C2往返()
    {
        var (publicKey, privateKey) = CreateSm2KeyPair();
        var manager = Manager(o =>
        {
            o.PublicKey = publicKey;
            o.PrivateKey = privateKey;
        });
        var context = ContextOf<DemoEntity>(manager, nameof(DemoEntity.Sm2Secret));

        var cipher = manager.Encrypt("sm2-value", context)!;

        Assert.StartsWith("ENC_", cipher);
        Assert.Equal("sm2-value", manager.Decrypt(cipher, context));
    }

    [Fact]
    public void 未标注字段不应产生加密上下文()
    {
        var manager = Manager();

        Assert.Null(manager.ContextOf(typeof(DemoEntity).GetProperty(nameof(DemoEntity.Plain))!));
    }

    [Fact]
    public void 未映射列的空属性应返回null上下文()
    {
        var manager = Manager();

        Assert.Null(manager.ContextOf(null));
    }

    [Fact]
    public void AES秘钥长度非法应在启动期报错()
    {
        // 长度校验已前移到 EncryptionOptions.Validate：不再等到首次写入才由 AesEncryptor 抛
        var exception = Assert.Throws<InvalidOperationException>(() => Manager(o =>
        {
            o.Enabled = true;
            o.Algorithm = EncryptAlgorithm.Aes;
            o.Password = "too-short";
        }));

        Assert.Contains("Encryption:Password", exception.Message);
    }

    [Fact]
    public void 默认算法缺少秘钥应校验失败()
    {
        var options = new EncryptionOptions { Enabled = true, Algorithm = EncryptAlgorithm.Aes };

        Assert.Throws<InvalidOperationException>(options.Validate);
    }

    [Fact]
    public void 秘钥长度非法应在启动期校验失败()
    {
        // Development 示例口令曾为 35 位，能过"非空"校验却会在 AesEncryptor 构造时炸
        var options = new EncryptionOptions
        {
            Enabled = true,
            Algorithm = EncryptAlgorithm.Base64,
            Password = "too-short"
        };

        var exception = Assert.Throws<InvalidOperationException>(options.Validate);
        Assert.Contains("Encryption:Password", exception.Message);
    }

    [Fact]
    public void 未定义算法应在启动校验时失败()
    {
        var options = new EncryptionOptions
        {
            Enabled = true,
            Algorithm = (EncryptAlgorithm)99,
            Password = "0123456789abcdef"
        };

        var exception = Assert.Throws<InvalidOperationException>(options.Validate);
        Assert.Contains("Encryption:Algorithm", exception.Message);
    }

    [Fact]
    public void 字符串加密上下文应按属性缓存()
    {
        var manager = Manager();

        Assert.Same(
            manager.ContextOf(typeof(DemoEntity).GetProperty(nameof(DemoEntity.Sm4Secret))!),
            manager.ContextOf(typeof(DemoEntity).GetProperty(nameof(DemoEntity.Sm4Secret))!));
    }

    [Fact]
    public void 配置应支持源端大写枚举值()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Encryption:Enabled"] = "true",
                ["Encryption:Algorithm"] = "AES",
                ["Encryption:Encode"] = "HEX",
                ["Encryption:Password"] = AesPassword
            })
            .Build();

        var options = configuration.GetSection("Encryption").Get<EncryptionOptions>();

        Assert.NotNull(options);
        Assert.True(options!.Enabled);
        Assert.Equal(EncryptAlgorithm.Aes, options.Algorithm);
        Assert.Equal(EncryptEncode.Hex, options.Encode);
        options.Validate();
    }

    /// <summary>生成 SM2（sm2p256v1）密钥对，导出 X509 公钥与 PKCS#8 私钥的 Base64（与源端格式一致）</summary>
    private static (string PublicKey, string PrivateKey) CreateSm2KeyPair()
    {
        var curve = GMNamedCurves.GetByName("sm2p256v1");
        var parameters = new ECDomainParameters(curve.Curve, curve.G, curve.N, curve.H);
        var generator = GeneratorUtilities.GetKeyPairGenerator("EC");
        generator.Init(new ECKeyGenerationParameters(parameters, new SecureRandom()));
        var pair = generator.GenerateKeyPair();

        var privateKey = PrivateKeyInfoFactory.CreatePrivateKeyInfo(pair.Private).GetEncoded();
        var publicKey = SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(pair.Public).GetEncoded();
        return (Convert.ToBase64String(publicKey), Convert.ToBase64String(privateKey));
    }
}
