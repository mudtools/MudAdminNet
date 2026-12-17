using Microsoft.Extensions.Configuration;

using MudAdmin.Hosting.Configuration;

namespace MudAdmin.UnitTests.Configuration;

/// <summary>
/// 运行时基础设施规则用例：违规命中与合规不误伤成对覆盖，配置经聚合门面读取以保持与生产一致的合并语义。
/// </summary>
public sealed class RuntimeConfigRulesTests
{
    private static IConfiguration Config(params (string Key, string Value)[] values)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(values.ToDictionary(pair => pair.Key, pair => (string?)pair.Value))
            .Build();

    [Fact]
    public void 推送启用但缓存连接为空应告警()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(("Message:Enabled", "true")), "Production");

        var warning = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Warning, warning.Level);
        Assert.Contains("Redis:Configuration", warning.Message);
    }

    [Fact]
    public void 非法时区应告警()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Display:TimeZone", "Mars/Olympus")), "Production");

        var warning = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Warning, warning.Level);
        Assert.Contains("Display:TimeZone", warning.Message);
    }

    [Fact]
    public void 配了从库串但未开开关应告警()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("FreeSql:SlaveConnectionString", "Server=slave;Database=x"),
            ("FreeSql:SlaveEnabled", "false")), "Production");

        var warning = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Warning, warning.Level);
        Assert.Contains("SlaveEnabled", warning.Message);
    }

    [Fact]
    public void 开了从库开关但没配串应告警()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("FreeSql:SlaveEnabled", "true")), "Production");

        var warning = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Warning, warning.Level);
        Assert.Contains("SlaveConnectionString", warning.Message);
    }

    [Fact]
    public void 读写分离两键一致不应告警()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("FreeSql:SlaveConnectionString", "Server=slave;Database=x"),
            ("FreeSql:SlaveEnabled", "true")), "Production");

        Assert.Empty(issues);
    }

    [Fact]
    public void 关闭种子补种应告警()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(("Seeds:AutoSync", "false")), "Production");

        var warning = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Warning, warning.Level);
        Assert.Contains("Seeds:AutoSync", warning.Message);
    }

    [Fact]
    public void 限流缩放越界应拒绝启动()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(("RateLimit:ScalePercent", "0")), "Production");

        var error = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Error, error.Level);
        Assert.Contains("ScalePercent", error.Message);
    }
}
