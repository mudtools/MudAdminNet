using MudAdmin.Modules.AiOrchestration.Domain;

namespace MudAdmin.Modules.AiOrchestration.Dtos;

/// <summary>
/// 评测运行运维筛选条件（GET /ai/orchestration/eval/runs/ops/page）：全部可选；
/// 时间区间为半开 [BeginUtc, EndExclusiveUtc)，按运行触发时刻（create_time）过滤。
/// </summary>
public sealed record AiEvalRunOpsFilter(
    string? Status = null,
    long? EvalSetId = null,
    DateTime? BeginUtc = null,
    DateTime? EndExclusiveUtc = null,
    int PageNum = 1,
    int PageSize = 20);

/// <summary>评测运行运维列表项：不携带回归报告正文，报告仍由运行详情端点按需读取。</summary>
public sealed record AiEvalRunOpsItem(
    long RunId,
    long EvalSetId,
    string EvalSetName,
    string StrategyLabel,
    string Status,
    int TotalCases,
    int PassedCases,
    double AvgScore,
    string? ErrorCode,
    string? ErrorMessage,
    DateTime? StartedAt,
    DateTime? FinishedAt,
    DateTime? CreateTime);

/// <summary>评测运行与所属评测集名称（存储层回填名称，控制器投影为列表项）。</summary>
public sealed record AiEvalRunOpsRow(SysAiEvalRun Run, string EvalSetName);
