namespace MudAdmin.Modules.AiOrchestration.Runtime.Eval;

/// <summary>
/// 评测报告组装器：把「用例 × 策略」评分聚合为回归报告，并在图谱收益场景追加收益结论。
/// 纯函数、无状态，普通批跑与图谱收益评测共用同一份分组/均值口径。
/// </summary>
internal static class AiEvalReportComposer
{
    /// <summary>
    /// 按「策略标签 + 执行模式」分组聚合评分：同名策略跑 live/recorded 是常态对比，
    /// 只按 Label 分组会把两种模式混成一行均值。有基线时同步产出 <c>regressions</c> 漂移清单。
    /// </summary>
    public static AiEvalReport BuildReport(long evalSetId, IReadOnlyList<AiEvalCaseScore> scores,
        DateTime finishedAtUtc, AiEvalReport? baseline = null, double driftThreshold = 0.1)
    {
        var strategies = scores
            .GroupBy(static score => (Label: score.StrategyLabel, Mode: score.ReplayMode ?? string.Empty))
            .OrderBy(static group => group.Key.Label, StringComparer.Ordinal)
            .ThenBy(static group => group.Key.Mode, StringComparer.Ordinal)
            .Select(static group =>
            {
                var items = group.ToList();
                var citations = items.Where(static item => item.CitationAccuracy.HasValue)
                    .Select(static item => item.CitationAccuracy!.Value)
                    .ToList();
                return new AiEvalStrategyReport(
                    group.Key.Label,
                    items[0].ModelKey,
                    items.Count,
                    items.Count(static item => item.Passed),
                    items.Count == 0 ? 0 : items.Average(static item => item.Score),
                    items.Sum(static item => item.InputTokens),
                    items.Sum(static item => item.OutputTokens),
                    citations.Count == 0 ? null : citations.Average(),
                    items[0].ReplayMode);
            })
            .ToList();

        return new AiEvalReport(evalSetId, finishedAtUtc, strategies,
            scores.OrderBy(static score => score.CaseId)
                .ThenBy(static score => score.StrategyLabel, StringComparer.Ordinal)
                .ThenBy(static score => score.ReplayMode, StringComparer.Ordinal)
                .ToList(),
            Regressions: baseline is null ? [] : AiEvalRegressionAnalyzer.FindRegressions(baseline, scores, driftThreshold));
    }

    /// <summary>
    /// 在批跑报告上附加图谱收益结论：基线/图谱策略的平均分差即答案质量增益，
    /// 引用准确率取图谱策略的裁判均值；三项达阈值才判定可推荐默认开启。
    /// </summary>
    public static AiEvalReport BuildReportWithBenefit(long evalSetId, IReadOnlyList<AiEvalCaseScore> scores,
        DateTime finishedAtUtc, string baselineLabel, string graphLabel, int totalCases, int multiHopCases,
        AiGraphBenefitOptions options)
    {
        var report = BuildReport(evalSetId, scores, finishedAtUtc);
        var baseline = report.Strategies.FirstOrDefault(item => item.Label == baselineLabel);
        var graph = report.Strategies.FirstOrDefault(item => item.Label == graphLabel);
        var multiHopRatio = Math.Round(totalCases == 0 ? 0d : (double)multiHopCases / totalCases, 4);
        var baselineQuality = Math.Round(baseline?.AvgScore ?? 0, 4);
        var graphQuality = Math.Round(graph?.AvgScore ?? 0, 4);
        var qualityLift = Math.Round(graphQuality - baselineQuality, 4);

        var failures = new List<string>();
        if (baseline is null || graph is null)
        {
            failures.Add("基线/图谱策略结果缺失");
        }

        if (multiHopRatio < options.MinMultiHopRatio)
        {
            failures.Add($"多跳问题占比 {multiHopRatio:0.####} 低于阈值 {options.MinMultiHopRatio:0.####}");
        }

        if (qualityLift < options.MinAnswerQualityLift)
        {
            failures.Add($"答案质量增益 {qualityLift:0.####} 低于阈值 {options.MinAnswerQualityLift:0.####}");
        }

        var citationAccuracy = graph?.AvgCitationAccuracy;
        if (citationAccuracy is null)
        {
            failures.Add("裁判未给出引用准确率，无法验证关键论断的引用支撑");
        }
        else if (citationAccuracy < options.MinCitationAccuracy)
        {
            failures.Add($"引用准确率 {citationAccuracy:0.####} 低于阈值 {options.MinCitationAccuracy:0.####}");
        }

        var recommended = failures.Count == 0;
        var summary = new AiEvalGraphBenefitSummary(
            baselineLabel,
            graphLabel,
            totalCases,
            multiHopCases,
            multiHopRatio,
            baselineQuality,
            graphQuality,
            qualityLift,
            citationAccuracy,
            recommended,
            recommended
                ? "多跳占比、答案质量增益与引用准确率均达标，可默认推荐开启图谱抽取"
                : "未达收益门槛，保持默认关闭：" + string.Join("；", failures));
        return report with { GraphBenefit = summary };
    }

    /// <summary>未执行（CAS 未命中）时的兜底结论：一律不推荐，保留原因供留档追溯。</summary>
    public static AiEvalGraphBenefitSummary BuildNotRecommended(MudAdmin.Api.Contracts.AI.AiEvalStrategy baseline,
        MudAdmin.Api.Contracts.AI.AiEvalStrategy graph, int totalCases, int multiHopCases, string reason)
        => new(baseline.Label, graph.Label, totalCases, multiHopCases,
            Math.Round(totalCases == 0 ? 0d : (double)multiHopCases / totalCases, 4),
            0, 0, 0, null, false, reason);
}
