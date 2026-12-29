using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Domain;

namespace MudAdmin.Modules.AiOrchestration.Models;

/// <summary>
/// 运行摘要映射的唯一事实来源：编排会话时间线与评测来源轨迹共用同一投影，
/// 避免两个控制器各写一份导致字段漂移。
/// </summary>
internal static class AiWorkflowRunViews
{
    public static AiWorkflowRunSummary ToSummary(SysAiWorkflowRun run) => new(
        run.Id,
        run.RunKey,
        run.Source,
        run.AgentId,
        run.AgentVersionId,
        run.OrchestrationMode,
        run.Status,
        run.CurrentNodeId,
        run.UsedNodes,
        run.BudgetNodes,
        run.UsedTokens,
        run.BudgetTokens,
        run.StartedAt ?? default,
        run.FinishedAt,
        run.ErrorCode,
        run.ForkedFromCheckpointId);
}
