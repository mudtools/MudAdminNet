using Microsoft.Extensions.Configuration;

using MudAdmin.Hosting.Configuration;

namespace MudAdmin.UnitTests.Configuration;

/// <summary>
/// AI 技能规则用例：违规命中与合规不误伤成对覆盖，配置经聚合门面读取以保持与生产一致的合并语义。
/// </summary>
public sealed class AiSkillConfigRulesTests
{
    private static IConfiguration Config(params (string Key, string Value)[] values)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(values.ToDictionary(pair => pair.Key, pair => (string?)pair.Value))
            .Build();

    [Fact]
    public void 技能注入上限不小于工具硬上限时应告警二次截断风险()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Skill:MaxInjectChars", "9000"),
            ("Ai:Tools:HardResultCharsCap", "8000"),
            ("Ai:Tools:MaxTotalResultChars", "48000")), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Warning
                                         && issue.Message.Contains("二次截断"));
    }

    [Fact]
    public void 技能注入上限明显小于工具硬上限不应误伤()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Skill:MaxInjectChars", "8000"),
            ("Ai:Tools:HardResultCharsCap", "24000"),
            ("Ai:Tools:MaxTotalResultChars", "48000")), "Production");

        Assert.Empty(issues);
    }

    [Fact]
    public void 工具硬上限大于总预算应拒绝启动()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Tools:HardResultCharsCap", "60000"),
            ("Ai:Tools:MaxTotalResultChars", "48000")), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error
                                         && issue.Message.Contains("HardResultCharsCap"));
    }

    [Fact]
    public void 资源单次读取上限大于工具硬上限时应告警声明值不生效()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Skill:MaxResourceCharsPerRead", "30000"),
            ("Ai:Tools:HardResultCharsCap", "24000"),
            ("Ai:Tools:MaxTotalResultChars", "48000")), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Warning
                                         && issue.Message.Contains("MaxResourceCharsPerRead"));
    }

    [Fact]
    public void 资源读取上限不超过工具硬上限不应误伤()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Skill:MaxResourceCharsPerRead", "8000"),
            ("Ai:Tools:HardResultCharsCap", "24000"),
            ("Ai:Tools:MaxTotalResultChars", "48000")), "Production");

        Assert.Empty(issues);
    }
}
