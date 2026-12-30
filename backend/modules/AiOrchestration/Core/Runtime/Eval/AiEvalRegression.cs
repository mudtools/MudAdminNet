namespace MudAdmin.Modules.AiOrchestration.Runtime.Eval;

/// <summary>
/// 单条用例相对基线的回归结论：<paramref name="Drift"/> = 基线分 − 当前分，仅漂移达到阈值时登记。
/// </summary>
public sealed record AiEvalRegression(
    long CaseId,
    string StrategyLabel,
    double BaselineScore,
    double CurrentScore,
    double Drift,
    string? ReplayMode = null);

/// <summary>
/// 基线对比分析器（纯函数）：按「用例 + 策略标签 + 回放模式」对齐基线与本次评分，
/// 基线分 − 当前分 ≥ <paramref name="driftThreshold"/> 即视为跌破，进入报告 <c>regressions</c> 并触发告警。
/// </summary>
public static class AiEvalRegressionAnalyzer
{
    /// <summary>查找本次运行相对基线的回归用例；无基线或阈值非法时返回空集。</summary>
    public static IReadOnlyList<AiEvalRegression> FindRegressions(AiEvalReport? baseline,
        IReadOnlyList<AiEvalCaseScore> current, double driftThreshold)
    {
        if (baseline is null || double.IsNaN(driftThreshold) || driftThreshold is < 0 or > 1)
        {
            return [];
        }

        var baselineByKey = baseline.Cases
            .GroupBy(static score => Key(score.CaseId, score.StrategyLabel, score.ReplayMode))
            .ToDictionary(static group => group.Key, static group => group.First().Score);
        var regressions = new List<AiEvalRegression>();
        foreach (var score in current)
        {
            if (!baselineByKey.TryGetValue(Key(score.CaseId, score.StrategyLabel, score.ReplayMode),
                    out var baselineScore))
            {
                continue;
            }

            var drift = Math.Round(baselineScore - score.Score, 4);
            if (drift >= driftThreshold)
            {
                regressions.Add(new AiEvalRegression(score.CaseId, score.StrategyLabel, baselineScore,
                    score.Score, drift, score.ReplayMode));
            }
        }

        return regressions;
    }

    private static (long CaseId, string StrategyLabel, string ReplayMode) Key(long caseId, string strategyLabel,
        string? replayMode)
        => (caseId, strategyLabel, replayMode ?? string.Empty);
}
