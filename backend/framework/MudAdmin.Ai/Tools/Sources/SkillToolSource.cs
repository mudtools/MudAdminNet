using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Ai.Tools;

/// <summary>
/// 技能工具来源：按发布快照冻结的版本 ID 精确读取启用行；
/// 未声明/未启用/版本不存在时对模型隐藏，引用缺失留告警日志便于排查。
/// </summary>
internal sealed partial class SkillToolSource(
    IEnumerable<IAiSkillCatalog> skillCatalogs,
    IOptionsMonitor<AiOptions> options,
    ILogger<SkillToolSource> logger) : IAiToolSource
{
    public string Key => "skill";

    public async Task<IReadOnlyList<AiToolFunction>> GetFunctionsAsync(AiToolSourceContext context,
        CancellationToken ct)
    {
        var catalog = skillCatalogs.FirstOrDefault();
        if (catalog is null)
        {
            return [];
        }

        // 授权页列举当前端全部启用技能；运行期只挂发布快照冻结的版本 ID
        var skillIds = context.IncludeAllSkills
            ? (await catalog.ListEnabledAsync(ct)).Select(package => package.Id).ToArray()
            : context.SkillRefs is { Count: > 0 }
                ? context.SkillRefs
                : context.Skills?.SkillVersionIds;
        if (skillIds is not { Count: > 0 })
        {
            return [];
        }

        var packages = await catalog.ListEnabledByIdsAsync(skillIds, ct);
        var missing = skillIds.Where(id => packages.All(package => package.Id != id)).ToArray();
        if (missing.Length > 0)
        {
            // 防御告警：发布快照引用的技能未命中目录（被绕过管理端改动 / 数据不一致）
            Log.LogSkillsMissing(logger, string.Join(",", missing));
        }

        var maxInjectChars = options.CurrentValue.Skill.MaxInjectChars;
        return packages
            .Select(package =>
            {
                var toolName = AiSkillToolBuilder.ToolName(package.Name);
                var description = AiSkillToolBuilder.BuildDescription(package);
                var content = AiSkillToolBuilder.BuildContent(package, maxInjectChars);
                var function = AIFunctionFactory.Create(
                    (Func<Task<string>>)(() => Task.FromResult(content)), toolName, description);
                return new AiToolFunction(
                    AiToolDescriptors.Skill(package.Name, toolName, description), function);
            })
            .ToList();
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "发布快照引用的技能未命中运行时目录（不存在或已停用）：{SkillVersionIds}")]
        public static partial void LogSkillsMissing(ILogger logger, string skillVersionIds);
    }
}
