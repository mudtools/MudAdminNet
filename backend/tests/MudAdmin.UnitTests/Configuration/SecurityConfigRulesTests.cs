using Microsoft.Extensions.Configuration;

using MudAdmin.Hosting.Configuration;

namespace MudAdmin.UnitTests.Configuration;

/// <summary>
/// 安全规则用例：违规命中与合规不误伤成对覆盖，配置经聚合门面读取以保持与生产一致的合并语义。
/// </summary>
public sealed class SecurityConfigRulesTests
{
    private static IConfiguration Config(params (string Key, string Value)[] values)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(values.ToDictionary(pair => pair.Key, pair => (string?)pair.Value))
            .Build();

    [Fact]
    public void 字段加密启用但算法为Base64应告警()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Encryption:Enabled", "true"),
            ("Encryption:Algorithm", "BASE64"),
            ("Encryption:Password", "0123456789abcdef")), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Warning && issue.Message.Contains("Base64"));
    }

    [Theory]
    [InlineData("AES", "short")]
    [InlineData("SM4", "0123456789abcdef00")]
    public void 对称密钥长度非法应拒绝启动(string algorithm, string password)
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Encryption:Enabled", "true"),
            ("Encryption:Algorithm", algorithm),
            ("Encryption:Password", password)), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error && issue.Message.Contains("UTF-8 长度"));
    }

    [Theory]
    [InlineData("RSA")]
    [InlineData("SM2")]
    public void 非对称算法缺密钥对应拒绝启动(string algorithm)
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Encryption:Enabled", "true"),
            ("Encryption:Algorithm", algorithm),
            ("Encryption:Password", "0123456789abcdef"),
            ("Encryption:PublicKey", "public"),
            ("Encryption:PrivateKey", "")), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error && issue.Message.Contains("PrivateKey"));
    }

    [Fact]
    public void Api与JobWorker应加载同一份字段加密配置()
    {
        var sharedPath = ConfigFileExtensions.ResolveRequired(ConfigFileExtensions.SharedFileName);
        var backendRoot = Directory.GetParent(sharedPath)!.FullName;
        IConfiguration Build(string host)
        {
            var configuration = new ConfigurationBuilder()
                .AddJsonFile(sharedPath)
                .AddJsonFile(Path.Combine(backendRoot, host, "appsettings.json"))
                .Build();
            return configuration;
        }

        var api = Build("hosts/MudAdmin.Api");
        var worker = Build("hosts/MudAdmin.JobWorker");
        var apiValues = api.GetSection("Encryption").GetChildren()
            .ToDictionary(item => item.Key, item => item.Value);
        var workerValues = worker.GetSection("Encryption").GetChildren()
            .ToDictionary(item => item.Key, item => item.Value);

        Assert.NotEmpty(apiValues);
        Assert.Equal(apiValues, workerValues);
        // 共享配置刻意开启字段加密（默认算法 AES，Password 由开发文件/生产环境变量注入）；
        // 本用例只验证两宿主读到同一份配置，不应把"是否开启"固化成 false。
        Assert.True(api.GetValue("Encryption:Enabled", false));
        Assert.True(worker.GetValue("Encryption:Enabled", false));
    }

    [Fact]
    public void 字段加密启用但缺少秘钥应拒绝启动()
    {
        // sys_ai_model.api_key 等字段固定 [EncryptField(Aes)]，缺 Password 会拖到首次保存才抛
        // "AES 需要传入秘钥信息"；必须提前到启动期拦截
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Encryption:Enabled", "true")), "Production");

        var error = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Error, error.Level);
        Assert.Contains("Encryption:Password", error.Message);
    }

    [Theory]
    [InlineData("DES")]
    [InlineData("99")]
    public void 字段加密算法非法值应拒绝启动(string algorithm)
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Encryption:Enabled", "true"),
            ("Encryption:Algorithm", algorithm),
            ("Encryption:Password", "0123456789abcdef")), "Production");

        var error = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Error, error.Level);
        Assert.Contains("Encryption:Algorithm", error.Message);
    }

    [Theory]
    [InlineData("RSA")]
    [InlineData("SM2")]
    public void 非对称算法缺对称秘钥应只报一条错误(string algorithm)
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Encryption:Enabled", "true"),
            ("Encryption:Algorithm", algorithm),
            ("Encryption:PublicKey", "public"),
            ("Encryption:PrivateKey", "private")), "Production");

        var error = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Error, error.Level);
        Assert.Contains("Encryption:Password", error.Message);
        Assert.Contains("AES", error.Message);
    }

    [Fact]
    public void 字段加密未启用时不校验秘钥()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Encryption:Enabled", "false")), "Production");

        Assert.Empty(issues);
    }

    [Fact]
    public void 字段加密启用且算法为AES不应误报()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Encryption:Enabled", "true"),
            ("Encryption:Algorithm", "AES"),
            ("Encryption:Password", "0123456789abcdef")), "Production");

        Assert.Empty(issues);
    }

    [Fact]
    public void PDF导出上限大于Excel上限应告警()
    {
        // PDF 实际取两者较小者：配大了不生效也不报错，启动期提示一次
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Pdf:MaxExportRows", "9000"),
            ("Excel:MaxExportRows", "5000")), "Production");

        var warning = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Warning, warning.Level);
        Assert.Contains("Pdf:MaxExportRows", warning.Message);
    }

    [Fact]
    public void PDF导出上限不大于Excel上限不应告警()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Pdf:MaxExportRows", "5000"),
            ("Excel:MaxExportRows", "5000")), "Production");

        Assert.Empty(issues);
    }
}
