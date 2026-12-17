using Microsoft.Extensions.Configuration;

using MudAdmin.Hosting.Configuration;
using MudAdmin.Hosting.Configuration.Consistency;

namespace MudAdmin.UnitTests.Configuration;

/// <summary>
/// 配置一致性启动自检聚合门面：验证规则合并、告警/错误分流，以及规则注册顺序快照。
/// 各域规则的正反用例见同名规则测试类（AuthConfigRulesTests 等）。
/// </summary>
public sealed class ConfigConsistencyValidatorTests
{
    private static IConfiguration Config(params (string Key, string Value)[] values)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(values.ToDictionary(pair => pair.Key, pair => (string?)pair.Value))
            .Build();

    [Fact]
    public void 空配置不应产生任何问题()
    {
        Assert.Empty(ConfigConsistencyValidator.FindIssues(Config(), "Production"));
    }

    [Fact]
    public void 告警只输出不阻断_错误项才抛异常()
    {
        var warnings = new List<string>();
        var warningOnly = Config(("Seeds:AutoSync", "false"));

        var exception = Record.Exception(() =>
            ConfigConsistencyValidator.ValidateOrThrow(warningOnly, "Production", warnings.Add));

        Assert.Null(exception);
        Assert.Single(warnings);

        // 金丝雀：错误级配置必须真正拦住启动
        var fatal = Config(("Scheduling:UseAdoStore", "true"));
        var thrown = Assert.Throws<InvalidOperationException>(() =>
            ConfigConsistencyValidator.ValidateOrThrow(fatal, "Production", _ => { }));
        Assert.Contains("配置一致性自检失败", thrown.Message);
    }

    /// <summary>
    /// 规则注册顺序快照：顺序即问题输出顺序，也是"新增规则必须登记到聚合数组"的金丝雀。
    /// 调整顺序必须同步修改本用例（排错顺序变化会导致同一配置的问题清单前后不一致，难以比对日志）。
    /// </summary>
    [Fact]
    public void 规则注册顺序应与域职责矩阵一致()
    {
        var order = ConfigConsistencyValidator.Rules.Select(rule => rule.GetType().Name).ToArray();

        Assert.Equal(
        [
            "AuthConfigRules",
            "RuntimeConfigRules",
            "SchedulingConfigRules",
            "SecurityConfigRules",
            "AiPlatformConfigRules",
            "AiSkillConfigRules",
            "AiKnowledgeConfigRules",
            "AiKnowledgeOcrConfigRules",
            "AiKnowledgeLayoutConfigRules",
            "AiKnowledgeRetrievalConfigRules",
            "DeploymentConfigRules",
        ], order);

        Assert.All(ConfigConsistencyValidator.Rules,
            rule => Assert.IsAssignableFrom<IConfigConsistencyRule>(rule));
    }
}
