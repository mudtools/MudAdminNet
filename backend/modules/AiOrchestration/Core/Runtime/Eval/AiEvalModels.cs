namespace MudAdmin.Modules.AiOrchestration.Runtime.Eval;

/// <summary>
/// 一条「用例 × 策略」的评测评分：<paramref name="Passed"/> 按该用例阈值判定（分数 ≥ 阈值即达标）。
/// <paramref name="CitationAccuracy"/> 仅在策略声明关注引用时由裁判给出，其余场景为 null。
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
    int OutputTokens,
    double? CitationAccuracy = null,
    string? ReplayMode = null);

/// <summary>按策略聚合的回归指标；<paramref name="AvgCitationAccuracy"/> 为有值用例的均值。</summary>
public sealed record AiEvalStrategyReport(
    string Label,
    string ModelKey,
    int Total,
    int Passed,
    double AvgScore,
    int InputTokens,
    int OutputTokens,
    double? AvgCitationAccuracy = null,
    string? ReplayMode = null);

/// <summary>
/// 图谱收益评测结论：多跳问题占比（样本结构）、答案质量增益（图谱策略对基线的差值）与
/// 图谱侧引用准确率（绝对水平）。<see cref="Recommended"/> 为 true 才允许默认推荐开启图谱抽取。
/// </summary>
public sealed record AiEvalGraphBenefitSummary(
    string BaselineLabel,
    string GraphLabel,
    int TotalCases,
    int MultiHopCases,
    double MultiHopRatio,
    double BaselineAnswerQuality,
    double GraphAnswerQuality,
    double AnswerQualityLift,
    double? GraphCitationAccuracy,
    bool Recommended,
    string VerdictReason);

/// <summary>
/// 评测回归报告：落库 <c>sys_ai_eval_run.report_json</c>，camelCase 序列化。
/// <see cref="GraphBenefit"/> 仅由图谱收益评测写入，普通批跑为 null；
/// <see cref="Regressions"/> 仅在有可用基线且漂移达阈值时非空。
/// </summary>
public sealed record AiEvalReport(
    long EvalSetId,
    DateTime FinishedAtUtc,
    IReadOnlyList<AiEvalStrategyReport> Strategies,
    IReadOnlyList<AiEvalCaseScore> Cases,
    AiEvalGraphBenefitSummary? GraphBenefit = null, IReadOnlyList<AiEvalRegression>? Regressions = null);
