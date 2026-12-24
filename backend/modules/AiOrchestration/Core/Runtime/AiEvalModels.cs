namespace MudAdmin.Modules.AiOrchestration.Runtime;

/// <summary>
/// 一条「用例 × 策略」的评测评分：<paramref name="Passed"/> 按该用例阈值判定（分数 ≥ 阈值即达标）。
/// </summary>
public sealed record AiEvalCaseScore(
    long CaseId,
    string StrategyLabel,
    string ModelKey,
    double Score,
    bool Passed,
    string Reason,
    string Status,
    int InputTokens,
    int OutputTokens);

/// <summary>按策略聚合的回归指标。</summary>
public sealed record AiEvalStrategyReport(
    string Label,
    string ModelKey,
    int Total,
    int Passed,
    double AvgScore,
    int InputTokens,
    int OutputTokens);

/// <summary>
/// 评测回归报告：落库 <c>sys_ai_eval_run.report_json</c>，camelCase 序列化。
/// </summary>
public sealed record AiEvalReport(
    long EvalSetId,
    DateTime FinishedAtUtc,
    IReadOnlyList<AiEvalStrategyReport> Strategies,
    IReadOnlyList<AiEvalCaseScore> Cases);
