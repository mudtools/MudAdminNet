using Microsoft.Extensions.Configuration;

using MudAdmin.Hosting.Configuration.Consistency;
using MudAdmin.Hosting.Configuration.Consistency.Rules;

namespace MudAdmin.Hosting.Configuration;

/// <summary>配置自检问题级别</summary>
public enum ConfigIssueLevel
{
    /// <summary>可启动但存在风险（记录告警，不阻断）</summary>
    Warning,

    /// <summary>必然导致故障或安全失效（拒绝启动）</summary>
    Error,
}

/// <summary>单条配置自检问题</summary>
/// <param name="Level">级别</param>
/// <param name="Message">中文说明（含键名与整改方式）</param>
public sealed record ConfigIssue(ConfigIssueLevel Level, string Message);

/// <summary>
/// 配置一致性启动自检（薄门面）：按 <see cref="Rules"/> 声明顺序执行各域规则并合并问题。
/// 把"要等到运行期才爆炸"的组合配置提前到启动期暴露，坚持"宁可起不来也不静默失效"的取向；
/// 只做跨键一致性判断，不重复各 Options 类的取值范围校验。
/// 分级口径：Warning = 可启动但需人工确认；Error = 必然故障或安全失效。
/// </summary>
public static class ConfigConsistencyValidator
{
    /// <summary>
    /// 有序规则聚合。顺序即问题输出顺序，由规则注册顺序快照测试守护，
    /// 新增规则必须登记在此并实现 <see cref="IConfigConsistencyRule"/>。
    /// </summary>
    internal static readonly IConfigConsistencyRule[] Rules =
    [
        new AuthConfigRules(),
        new RuntimeConfigRules(),
        new SchedulingConfigRules(),
        new SecurityConfigRules(),
        new AiPlatformConfigRules(),
        new AiSkillConfigRules(),
        new AiKnowledgeConfigRules(),
        new AiKnowledgeOcrConfigRules(),
        new AiKnowledgeLayoutConfigRules(),
        new AiKnowledgeRetrievalConfigRules(),
        new DeploymentConfigRules(),
    ];

    /// <summary>收集全部问题（空集合表示通过）；纯函数便于单测。
    /// <paramref name="hostRole"/> 可选传入宿主角色（"api"/"worker"），用于校验 Scheduling:ManageOnly 的同键反义语义。</summary>
    public static IReadOnlyList<ConfigIssue> FindIssues(IConfiguration configuration, string environmentName,
        string? hostRole = null)
    {
        var context = new ConfigCheckContext(configuration, environmentName, hostRole);
        var issues = new List<ConfigIssue>();

        foreach (var rule in Rules)
        {
            issues.AddRange(rule.Evaluate(context));
        }

        return issues;
    }

    /// <summary>存在 Error 级问题时抛异常；Warning 经 <paramref name="warn"/> 输出后继续启动。
    /// <paramref name="hostRole"/> 传 "api"/"worker" 以启用宿主语义校验。</summary>
    public static void ValidateOrThrow(IConfiguration configuration, string environmentName,
        Action<string>? warn = null, string? hostRole = null)
    {
        var issues = FindIssues(configuration, environmentName, hostRole);
        if (issues.Count == 0)
        {
            return;
        }

        foreach (var issue in issues.Where(issue => issue.Level == ConfigIssueLevel.Warning))
        {
            warn?.Invoke(issue.Message);
        }

        var errors = issues.Where(issue => issue.Level == ConfigIssueLevel.Error).Select(issue => issue.Message).ToList();
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(
                $"配置一致性自检失败（环境 {environmentName}）：{string.Join("；", errors)}。");
        }
    }
}
