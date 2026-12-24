using Microsoft.Extensions.Logging;

using MudAdmin.AI.Chat.Turns;

namespace MudAdmin.AI.Middleware;

/// <summary>
/// 子智能体中间件：子智能体即工具仍由子智能体来源在装配期完成（单一事实），
/// 本中间件是组合校验接缝——发布快照声明了子智能体但本轮未挂载任何 agent_ 工具时给出可诊断日志。
/// 不持有轮级字段，不复制子智能体调用逻辑。
/// </summary>
internal sealed class SubAgentMiddleware(ILogger<SubAgentMiddleware> logger) : IAiTurnMiddleware
{
    public int Order => 600;

    /// <inheritdoc />
    public ValueTask<AiTurnAgentDraft> BeforeAgentAsync(AiTurnAttemptScope scope, AiTurnAgentDraft draft,
        CancellationToken ct)
    {
        var declared = draft.Preparation.Agent.SubAgentIds;
        if (declared is { Count: > 0 }
            && draft.Tools.All(tool => !tool.Name.StartsWith("agent_", StringComparison.Ordinal)))
        {
            logger.LogWarning("智能体 {AgentId} 声明了 {Count} 个子智能体但本轮未挂载任何子智能体工具",
                draft.Preparation.Agent.AgentId, declared.Count);
        }

        return new ValueTask<AiTurnAgentDraft>(draft);
    }
}
