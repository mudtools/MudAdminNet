using System.Security.Cryptography;
using System.Text;

using Microsoft.Extensions.Configuration;

using MudAdmin.Identity.Security;

namespace MudAdmin.UnitTests;

/// <summary>
/// 密钥治理启动守卫（docs §7.3）：
/// 1) 结构性校验（缺失/过短签名密钥）在所有环境都拒绝启动——这类配置签不出令牌，属必错；
/// 2) 示例值校验仅在非 Development/Local 生效（开发用 appsettings.Development.json / appsettings.Local.json 的专用密钥）；
/// 3) 字段加密与接口加解密只在"实际启用"时才要求密钥，避免未启用时的误伤。
/// </summary>
public sealed class SecretGovernanceTests
{
    private static IConfiguration Config(params (string Key, string Value)[] values)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(values.ToDictionary(pair => pair.Key, pair => (string?)pair.Value))
            .Build();

    private static IConfiguration DevelopmentSamples()
    {
        var (publicKey, privateKey) = CreateRsaPair(1024);
        return Config(
            ("Jwt:IssuerSigningKey", SecretGovernance.DevelopmentJwtKey),
            ("Redis:Configuration", "127.0.0.1:6379,password=letmein"),
            ("FreeSql:ConnectionString", "Server=127.0.0.1;Database=ry;Uid=root;Pwd=root;"),
            ("Encryption:Enabled", "true"),
            ("Encryption:Password", SecretGovernance.DevelopmentEncryptionPassword),
            ("ApiDecrypt:Enabled", "true"),
            ("ApiDecrypt:PublicKey", publicKey),
            ("ApiDecrypt:PrivateKey", privateKey));
    }

    private static IConfiguration StrongSecrets()
    {
        var (publicKey, privateKey) = CreateRsaPair(2048);
        return Config(
            ("Jwt:IssuerSigningKey", new string('k', 64)),
            ("Redis:Configuration", "10.0.0.8:6379,password=StrongP@ss"),
            ("FreeSql:ConnectionString", "Server=10.0.0.9;Database=ry;Uid=mudadmin;Pwd=StrongP@ss;"),
            ("Encryption:Enabled", "true"),
            ("Encryption:Password", "another-strong-password"),
            ("ApiDecrypt:Enabled", "true"),
            ("ApiDecrypt:PublicKey", publicKey),
            ("ApiDecrypt:PrivateKey", privateKey));
    }

    private static IConfiguration RepositoryDevelopmentConfiguration()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null
               && !File.Exists(Path.Combine(directory.FullName, "backend", "config.manifest.json")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(directory!.FullName, "backend", "hosts", "MudAdmin.Api",
                "appsettings.Development.json"), optional: false)
            .Build();
    }

    private static (string PublicKey, string PrivateKey) CreateRsaPair(int keySize)
    {
        using var rsa = RSA.Create(keySize);
        return (Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo()),
            Convert.ToBase64String(rsa.ExportPkcs8PrivateKey()));
    }

    [Fact]
    public void Development环境不应拦截示例密钥()
    {
        var exception = Record.Exception(() => SecretGovernance.ValidateOrThrow(
            "Development", DevelopmentSamples(), requireJwt: true));

        Assert.Null(exception);
    }

    [Fact]
    public void Local环境应与Development同等放行示例密钥()
    {
        // Local 是本地调试环境（显式 opt-in），直接运行编译产物默认仍是 Production
        var exception = Record.Exception(() => SecretGovernance.ValidateOrThrow(
            "Local", DevelopmentSamples(), requireJwt: true));

        Assert.Null(exception);
    }

    [Fact]
    public void Production环境使用示例密钥应拒绝启动并逐项说明()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => SecretGovernance.ValidateOrThrow(
            "Production", DevelopmentSamples(), requireJwt: true));

        Assert.Contains("Jwt:IssuerSigningKey", exception.Message);
        Assert.Contains("password=letmein", exception.Message);
        Assert.Contains("FreeSql:ConnectionString", exception.Message);
        Assert.Contains("ApiDecrypt:PrivateKey", exception.Message);
        Assert.Contains("Encryption:Password", exception.Message);
    }

    [Fact]
    public void Production环境使用仓库开发RSA密钥对应拒绝启动()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => SecretGovernance.ValidateOrThrow(
            "Production", RepositoryDevelopmentConfiguration(), requireJwt: true));

        Assert.Contains("ApiDecrypt:PrivateKey 仍为仓库示例密钥对", exception.Message);
    }

    [Fact]
    public void Production环境使用带尾部冗余字节的仓库开发RSA密钥仍应拒绝启动()
    {
        var source = RepositoryDevelopmentConfiguration();
        var privateKey = Convert.ToBase64String([
            .. Convert.FromBase64String(source["ApiDecrypt:PrivateKey"]!), 0
        ]);
        var configuration = Config(
            ("Jwt:IssuerSigningKey", new string('k', 64)),
            ("ApiDecrypt:Enabled", "true"),
            ("ApiDecrypt:PublicKey", source["ApiDecrypt:PublicKey"]!),
            ("ApiDecrypt:PrivateKey", privateKey));

        Assert.Empty(SecretGovernance.FindStructuralViolations(configuration, requireJwt: true));
        var exception = Assert.Throws<InvalidOperationException>(() => SecretGovernance.ValidateOrThrow(
            "Production", configuration, requireJwt: true));

        Assert.Contains("ApiDecrypt:PrivateKey 仍为仓库示例密钥对", exception.Message);
    }

    [Fact]
    public void Production环境使用强密钥应放行()
    {
        var exception = Record.Exception(() => SecretGovernance.ValidateOrThrow(
            "Production", StrongSecrets(), requireJwt: true));

        Assert.Null(exception);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    public void 签名密钥缺失应在任何环境拒绝启动(string environment)
    {
        var exception = Assert.Throws<InvalidOperationException>(() => SecretGovernance.ValidateOrThrow(
            environment, Config(("Jwt:Issuer", "mudadmin")), requireJwt: true));

        Assert.Contains("Jwt:IssuerSigningKey 未配置", exception.Message);
    }

    [Fact]
    public void 签名密钥短于256位应拒绝启动()
    {
        // HS256 需要 ≥32 字节：26 字节密钥在签发阶段必然抛 IDX10720，必须提前到启动期暴露
        var exception = Assert.Throws<InvalidOperationException>(() => SecretGovernance.ValidateOrThrow(
            "Development", Config(("Jwt:IssuerSigningKey", "abcdefghijklmnopqrstuvwxyz")), requireJwt: true));

        Assert.Contains("长度不足", exception.Message);
        Assert.Contains("32", exception.Message);
    }

    [Fact]
    public void 字段加密未启用时示例口令不应误伤()
    {
        var configuration = Config(
            ("Jwt:IssuerSigningKey", new string('k', 64)),
            ("Encryption:Enabled", "false"),
            ("Encryption:Password", SecretGovernance.DevelopmentEncryptionPassword));

        var exception = Record.Exception(() => SecretGovernance.ValidateOrThrow(
            "Production", configuration, requireJwt: true));

        Assert.Null(exception);
    }

    [Fact]
    public void 字段加密启用时示例口令应拒绝()
    {
        var configuration = Config(
            ("Jwt:IssuerSigningKey", new string('k', 64)),
            ("Encryption:Enabled", "true"),
            ("Encryption:Password", SecretGovernance.DevelopmentEncryptionPassword));

        var exception = Assert.Throws<InvalidOperationException>(() => SecretGovernance.ValidateOrThrow(
            "Production", configuration, requireJwt: true));

        Assert.Contains("Encryption:Password 仍为仓库示例值", exception.Message);
    }

    [Fact]
    public void 接口加解密未启用时缺失RSA密钥不应误伤()
    {
        var configuration = Config(
            ("Jwt:IssuerSigningKey", new string('k', 64)),
            ("ApiDecrypt:Enabled", "false"));

        var exception = Record.Exception(() => SecretGovernance.ValidateOrThrow(
            "Production", configuration, requireJwt: true));

        Assert.Null(exception);
    }

    [Fact]
    public void 接口加解密启用但公钥缺失应拒绝()
    {
        var configuration = Config(
            ("Jwt:IssuerSigningKey", new string('k', 64)),
            ("ApiDecrypt:Enabled", "true"),
            ("ApiDecrypt:PrivateKey", new string('A', 1600)));

        var exception = Assert.Throws<InvalidOperationException>(() => SecretGovernance.ValidateOrThrow(
            "Production", configuration, requireJwt: true));

        Assert.Contains("ApiDecrypt:PublicKey 未配置", exception.Message);
    }

    [Fact]
    public void 接口加解密启用但私钥缺失应在任何环境拒绝()
    {
        // 私钥缺失属结构性违规：Development 也必须拒绝，否则请求解密会在首个加密请求时才炸
        var configuration = Config(
            ("Jwt:IssuerSigningKey", new string('k', 64)),
            ("ApiDecrypt:Enabled", "true"),
            ("ApiDecrypt:PublicKey", new string('B', 400)));

        var exception = Assert.Throws<InvalidOperationException>(() => SecretGovernance.ValidateOrThrow(
            "Development", configuration, requireJwt: true));

        Assert.Contains("ApiDecrypt:PrivateKey 未配置", exception.Message);
    }

    [Fact]
    public void 接口加解密启用但Rsa公私钥不配对应拒绝()
    {
        var (publicKey, _) = CreateRsaPair(2048);
        var (_, privateKey) = CreateRsaPair(2048);
        var configuration = Config(
            ("ApiDecrypt:Enabled", "true"),
            ("ApiDecrypt:PublicKey", publicKey),
            ("ApiDecrypt:PrivateKey", privateKey));

        var violations = SecretGovernance.FindStructuralViolations(configuration, requireJwt: false);

        Assert.Contains("不是同一对 RSA 密钥", Assert.Single(violations));
    }

    [Fact]
    public void 接口加解密启用但Rsa私钥不是Pkcs8应拒绝()
    {
        using var rsa = RSA.Create(2048);
        var configuration = Config(
            ("ApiDecrypt:Enabled", "true"),
            ("ApiDecrypt:PublicKey", Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo())),
            ("ApiDecrypt:PrivateKey", Convert.ToBase64String(rsa.ExportRSAPrivateKey())));

        var violations = SecretGovernance.FindStructuralViolations(configuration, requireJwt: false);

        Assert.Contains("密钥格式无效", Assert.Single(violations));
    }

    [Fact]
    public void 执行端不强制Jwt密钥()
    {
        var configuration = Config(
            ("Redis:Configuration", "127.0.0.1:6379,password=StrongP@ss"),
            ("FreeSql:ConnectionString", "Server=10.0.0.9;Database=ry;Uid=mudadmin;Pwd=StrongP@ss;"));

        var exception = Record.Exception(() => SecretGovernance.ValidateOrThrow(
            "Production", configuration, requireJwt: false));

        Assert.Null(exception);
    }

    [Fact]
    public void 开发专用密钥长度满足HS256要求()
    {
        // 防止 appsettings.Development.json 与守卫常量漂移导致开发环境启动失败
        Assert.True(Encoding.UTF8.GetByteCount(SecretGovernance.DevelopmentJwtKey) >= 32);
    }
}
