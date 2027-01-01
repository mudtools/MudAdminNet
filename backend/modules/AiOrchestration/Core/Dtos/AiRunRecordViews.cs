using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Domain;

namespace MudAdmin.Modules.AiOrchestration.Dtos;

/// <summary>运行记录运维列表投影：字段映射集中一处，控制器与测试共用，避免两处各自拼装导致漂移。</summary>
public static class AiRunRecordViews
{
    /// <summary>编排运行 → 运维列表项。</summary>
    public static AiWorkflowRunOpsItem ToWorkflowOpsItem(SysAiWorkflowRun run) => new(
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
        run.JobId,
        run.SessionId,
        run.ErrorCode,
        run.ErrorMessage,
        run.StartedAt,
        run.FinishedAt,
        run.CreateTime,
        run.ForkedFromCheckpointId);

    /// <summary>评测运行 → 运维列表项（集合名称由存储层回填）。</summary>
    public static AiEvalRunOpsItem ToEvalOpsItem(AiEvalRunOpsRow row) => new(
        row.Run.Id,
        row.Run.EvalSetId,
        row.EvalSetName,
        row.Run.StrategyLabel,
        row.Run.Status,
        row.Run.TotalCases,
        row.Run.PassedCases,
        row.Run.AvgScore,
        row.Run.ErrorCode,
        row.Run.ErrorMessage,
        row.Run.StartedAt,
        row.Run.FinishedAt,
        row.Run.CreateTime);
}
