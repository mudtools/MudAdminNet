using Microsoft.Extensions.Logging;

using MudAdmin.AI.Chat.Turns;

namespace MudAdmin.AI.Middleware;

/// <summary>
/// 技能中间件：技能资源注入仍由技能来源在装配期完成（单一事实），本中间件是组合校验接缝——
/// 发布快照声明了技能但本轮一个技能工具都未挂载时给出可诊断日志，避免「静默丢技能」。
/// 不持有轮级字段，不复制技能装载逻辑。
/// </summary>
internal sealed partial class SkillMiddleware(ILogger<SkillMiddleware> logger) : IAiTurnMiddleware
{
    public int Order => 500;

    /// <inheritdoc />
    public ValueTask<AiTurnAgentDraft> BeforeAgentAsync(AiTurnAttemptScope scope, AiTurnAgentDraft draft,
        CancellationToken ct)
    {
        var declared = draft.Preparation.Agent.SkillRefs;
        if (declared is { Count: > 0 }
            && draft.Tools.All(tool => !tool.Name.StartsWith("skill_", StringComparison.Ordinal)))
        {
            Log.LogSkillsNotMounted(logger, draft.Preparation.Agent.AgentId, declared.Count);
        }

        return new ValueTask<AiTurnAgentDraft>(draft);
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "智能体 {AgentId} 声明了 {Count} 个技能但本轮未挂载任何技能工具")]
        public static partial void LogSkillsNotMounted(ILogger logger, long agentId, int count);
    }
}
