using Microsoft.Extensions.Configuration;

using RuoYi.Infrastructure.Security;

namespace RuoYi.UnitTests;

/// <summary>
/// 密钥治理启动守卫（docs §7.3）：Development 放行；其它环境使用仓库示例密钥/口令时拒绝启动，
/// 且 Api（requireJwt=true）与 JobWorker（requireJwt=false）的强制范围不同。
/// </summary>
public sealed class SecretGovernanceTests
{
    private static IConfiguration Config(params (string Key, string Value)[] values)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(values.ToDictionary(pair => pair.Key, pair => (string?)pair.Value))
            .Build();

    private static IConfiguration DevelopmentSamples() => Config(
        ("Jwt:IssuerSigningKey", SecretGovernance.DevelopmentJwtKey),
        ("Redis:Configuration", "127.0.0.1:6379,password=letmein"),
        ("FreeSql:ConnectionString", "Server=127.0.0.1;Database=ry;Uid=root;Pwd=root;"),
        ("Encryption:Password", SecretGovernance.DevelopmentEncryptionPassword),
        ("ApiDecrypt:Enabled", "true"),
        ("ApiDecrypt:PrivateKey", "short-1024-bit-sample"));

    [Fact]
    public void Development环境不应拦截示例密钥()
    {
        var exception = Record.Exception(() => SecretGovernance.ValidateOrThrow(
            "Development", DevelopmentSamples(), requireJwt: true, allowInsecure: false));

        Assert.Null(exception);
    }

    [Fact]
    public void Production环境使用示例密钥应拒绝启动并逐项说明()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => SecretGovernance.ValidateOrThrow(
            "Production", DevelopmentSamples(), requireJwt: true, allowInsecure: false));

        Assert.Contains("Jwt:IssuerSigningKey", exception.Message);
        Assert.Contains("password=letmein", exception.Message);
        Assert.Contains("FreeSql:ConnectionString", exception.Message);
        Assert.Contains("ApiDecrypt:PrivateKey", exception.Message);
        Assert.Contains("Encryption:Password", exception.Message);
        Assert.Contains("user-secrets", exception.Message);
    }

    [Fact]
    public void 显式允许不安全密钥时应放行()
    {
        var exception = Record.Exception(() => SecretGovernance.ValidateOrThrow(
            "Production", DevelopmentSamples(), requireJwt: true, allowInsecure: true));

        Assert.Null(exception);
    }

    [Fact]
    public void Production环境使用强密钥应放行()
    {
        var configuration = Config(
            ("Jwt:IssuerSigningKey", new string('k', 64)),
            ("Redis:Configuration", "10.0.0.8:6379,password=StrongP@ss"),
            ("FreeSql:ConnectionString", "Server=10.0.0.9;Database=ry;Uid=ruoyi;Pwd=StrongP@ss;"),
            ("Encryption:Password", "another-strong-password"),
            ("ApiDecrypt:Enabled", "true"),
            ("ApiDecrypt:PrivateKey", new string('A', 1600)));

        var exception = Record.Exception(() => SecretGovernance.ValidateOrThrow(
            "Production", configuration, requireJwt: true, allowInsecure: false));

        Assert.Null(exception);
    }

    [Fact]
    public void 执行端不强制Jwt密钥()
    {
        var configuration = Config(
            ("Redis:Configuration", "127.0.0.1:6379,password=StrongP@ss"),
            ("FreeSql:ConnectionString", "Server=10.0.0.9;Database=ry;Uid=ruoyi;Pwd=StrongP@ss;"));

        var exception = Record.Exception(() => SecretGovernance.ValidateOrThrow(
            "Production", configuration, requireJwt: false, allowInsecure: false));

        Assert.Null(exception);
    }

    [Fact]
    public void Api启用加解密但私钥缺失应拒绝()
    {
        var configuration = Config(
            ("Jwt:IssuerSigningKey", new string('k', 64)),
            ("ApiDecrypt:Enabled", "true"));

        var exception = Assert.Throws<InvalidOperationException>(() => SecretGovernance.ValidateOrThrow(
            "Production", configuration, requireJwt: true, allowInsecure: false));

        Assert.Contains("ApiDecrypt:PrivateKey 未配置", exception.Message);
    }
}
