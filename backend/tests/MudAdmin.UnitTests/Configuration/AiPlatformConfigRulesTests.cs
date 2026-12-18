using Microsoft.Extensions.Configuration;

using MudAdmin.Hosting.Configuration;

namespace MudAdmin.UnitTests.Configuration;

/// <summary>
/// AI 平台规则用例：违规命中与合规不误伤成对覆盖，配置经聚合门面读取以保持与生产一致的合并语义。
/// </summary>
public sealed class AiPlatformConfigRulesTests
{
    private static IConfiguration Config(params (string Key, string Value)[] values)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(values.ToDictionary(pair => pair.Key, pair => (string?)pair.Value))
            .Build();

    [Fact]
    public void AI已启用但未开启列加密在生产应拒绝启动()
    {
        // 模型密钥已迁入 sys_ai_model 且走 [EncryptField]：加密未开启时密钥会明文落库，
        // 非开发环境按安全基线拒绝启动
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Enabled", "true")), "Production");

        Assert.Contains(issues,
            issue => issue.Level == ConfigIssueLevel.Error && issue.Message.Contains("Encryption:Enabled"));
    }

    [Fact]
    public void AI已启用但未开启列加密在开发态只告警()
    {
        // 开发态保持零依赖开箱体验：只告警，不阻断启动
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Enabled", "true")), "Development");

        Assert.Contains(issues,
            issue => issue.Level == ConfigIssueLevel.Warning && issue.Message.Contains("Encryption:Enabled"));
        Assert.DoesNotContain(issues, issue => issue.Level == ConfigIssueLevel.Error);
    }

    [Fact]
    public void AI已启用且列加密开启不应告警()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Enabled", "true"),
            ("Encryption:Enabled", "true"),
            ("Encryption:Algorithm", "AES"),
            ("Encryption:Password", "0123456789abcdef")), "Production");

        Assert.Empty(issues);
    }

    [Fact]
    public void 外部向量提供程序缺少连接配置应拒绝启动()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:VectorStore:Provider", "Qdrant")), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error
            && issue.Message.Contains("QdrantEndpoint"));
    }

    [Fact]
    public void 外部向量提供程序配置完整时不应拒绝启动()
    {
        Assert.Empty(ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:VectorStore:Provider", "Qdrant"),
            ("Ai:VectorStore:QdrantEndpoint", "http://127.0.0.1:6333")), "Production"));
        Assert.Empty(ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:VectorStore:Provider", "PgVector"),
            ("Ai:VectorStore:PgVectorConnectionString", "Host=127.0.0.1;Database=mudadmin")), "Production"));
    }
}
