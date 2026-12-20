using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Hosting.Configuration.Consistency.Rules;

/// <summary>
/// AI 技能注入预算与工具结果硬上限的跨键一致性。
/// </summary>
internal sealed class AiSkillConfigRules : IConfigConsistencyRule
{
    public IReadOnlyList<ConfigIssue> Evaluate(ConfigCheckContext context)
    {
        var issues = new List<ConfigIssue>();

        // 技能注入预算与工具结果硬上限的跨键一致性（P2-2）：
        //   技能正文是"单工具结果"，若 MaxInjectChars 不小于单条硬上限，超长技能会被通用护栏二次截断，
        //   尽管护栏已做边界保留，仍可能挤压正文；从配置源头约束可降低触发概率。
        var toolRuntimeDefaults = new AiToolRuntimeOptions();
        var skillInjectChars = context.GetValue("Ai:Skill:MaxInjectChars",
            new AiSkillOptions().MaxInjectChars);
        var hardResultCharsCap = context.GetValue("Ai:Tools:HardResultCharsCap",
            toolRuntimeDefaults.HardResultCharsCap);
        var maxTotalResultChars = context.GetValue("Ai:Tools:MaxTotalResultChars",
            toolRuntimeDefaults.MaxTotalResultChars);
        if (hardResultCharsCap > 0 && maxTotalResultChars > 0 && hardResultCharsCap > maxTotalResultChars)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                $"Ai:Tools:HardResultCharsCap({hardResultCharsCap}) 不得大于 Ai:Tools:MaxTotalResultChars({maxTotalResultChars})"));
        }
        if (skillInjectChars > 0 && hardResultCharsCap > 0 && skillInjectChars >= hardResultCharsCap)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                $"Ai:Skill:MaxInjectChars({skillInjectChars}) 应小于 Ai:Tools:HardResultCharsCap({hardResultCharsCap})：" +
                "否则超长技能结果会被通用工具护栏二次截断"));
        }

        // 资源读取的单次返回上限若大于通用单条硬上限，实际生效值是硬上限：
        // 声明值与生效值不一致会让"按 MaxResourceCharsPerRead 分页"的预期落空
        var resourceCharsPerRead = context.GetValue("Ai:Skill:MaxResourceCharsPerRead",
            new AiSkillOptions().MaxResourceCharsPerRead);
        if (resourceCharsPerRead > 0 && hardResultCharsCap > 0 && resourceCharsPerRead > hardResultCharsCap)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                $"Ai:Skill:MaxResourceCharsPerRead({resourceCharsPerRead}) 应不大于 Ai:Tools:HardResultCharsCap({hardResultCharsCap})：" +
                "否则资源读取的实际返回上限被通用护栏压低，声明的分页上限不生效"));
        }

        return issues;
    }
}
