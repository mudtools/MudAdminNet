using MudAdmin.Modules.AiOrchestration.Runtime;
using MudAdmin.Modules.AiOrchestration.Runtime.Eval;

namespace MudAdmin.Modules.AiOrchestration.Models;

/// <summary>
/// 评测集列表项：不含用例明细，列表页直接展示用例数。
/// </summary>
public sealed record AiEvalSetView(
    long Id,
    string Name,
    string? Description,
    long? OwnerUserId,
    long AgentId,
    long AgentVersionId,
    int CasesCount,
    DateTime? CreateTime);

/// <summary>评测用例明细：输入/期望/来源轨迹与达标阈值。</summary>
public sealed record AiEvalCaseView(
    long Id,
    string Title,
    string InputJson,
    string ExpectationJson,
    long? SourceRunId,
    double Threshold);

/// <summary>评测集详情：集合信息 + 全部用例（按主键升序，执行顺序稳定）。</summary>
public sealed record AiEvalSetDetail(AiEvalSetView Set, IReadOnlyList<AiEvalCaseView> Cases);

/// <summary>
/// 由生产轨迹创建评测集的入参（管理端）：<paramref name="OwnerUserId"/> 恒取当前登录用户，
/// 客户端传入的归属人被忽略，防止越权把评测集挂到他人名下。
/// </summary>
public sealed record AiEvalSetCreateRequest(
    string Name,
    string? Description,
    long AgentId,
    long AgentVersionId,
    IReadOnlyList<long> SourceRunIds,
    double Threshold = 0.6);

/// <summary>
/// 单个评测策略入参：模型键必填；<paramref name="ReplayMode"/> 取 live（真实模型）或 recorded
/// （按来源轨迹录制载荷确定性回放，绝不触达真实模型与工具）。
/// </summary>
public sealed record AiEvalStrategyRequest(string Label, string ModelKey,
    string ReplayMode = MudAdmin.Api.Contracts.Ai.AiEvalReplayModes.Live, bool CitationFocused = false);

/// <summary>批跑入参：至少一个策略；执行总数为「用例数 × 策略数」。</summary>
public sealed record AiEvalBatchRunRequest(IReadOnlyList<AiEvalStrategyRequest> Strategies);

/// <summary>
/// 图谱收益评测入参：基线（无图谱）与图谱策略各一，标签必须不同；
/// <paramref name="MultiHopCaseIds"/> 必须是评测集内的多跳用例 id，用于量化样本结构占比。
/// </summary>
public sealed record AiEvalGraphBenefitRequest(
    AiEvalStrategyRequest Baseline,
    AiEvalStrategyRequest Graph,
    IReadOnlyList<long> MultiHopCaseIds);

/// <summary>
/// 评测运行详情：状态、聚合指标与解析后的回归报告（未完成时 <see cref="Report"/> 为空）。
/// </summary>
public sealed record AiEvalRunView(
    long Id,
    long EvalSetId,
    string StrategyLabel,
    string Status,
    int TotalCases,
    int PassedCases,
    double AvgScore,
    string? ErrorCode,
    string? ErrorMessage,
    DateTime? StartedAt,
    DateTime? FinishedAt,
    AiEvalReport? Report);
