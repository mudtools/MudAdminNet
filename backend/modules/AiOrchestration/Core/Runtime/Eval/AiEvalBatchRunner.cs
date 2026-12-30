using System.Text.Json;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiOrchestration.Runtime.Eval;

/// <summary>
/// 评测批跑执行器：按多个策略并发受限地执行「用例 × 策略」全组合，逐条评判后由报告组装器收口为运行终态。
/// 普通批跑与图谱收益评测共用本执行链，避免两套口径；每次完成后与基线比对产出漂移告警。
/// </summary>
internal sealed class AiEvalBatchRunner(
    IAiEvalSetStore sets,
    IAiEvalCaseStore cases,
    IAiEvalRunStore runs,
    IAiEvalExecutionPort executor,
    AiReplayOptions replayOptions,
    IOptions<AiEvalAutoRegressionOptions> autoRegression,
    TimeProvider clock,
    ILogger logger,
    AiEvalJudge judge)
{
    private readonly IAiEvalSetStore _sets = sets ?? throw new ArgumentNullException(nameof(sets));
    private readonly IAiEvalCaseStore _cases = cases ?? throw new ArgumentNullException(nameof(cases));
    private readonly IAiEvalRunStore _runs = runs ?? throw new ArgumentNullException(nameof(runs));
    private readonly IAiEvalExecutionPort _executor = executor ?? throw new ArgumentNullException(nameof(executor));
    private readonly AiReplayOptions _replayOptions = replayOptions ?? throw new ArgumentNullException(nameof(replayOptions));
    private readonly AiEvalAutoRegressionOptions _autoRegression = autoRegression?.Value
        ?? throw new ArgumentNullException(nameof(autoRegression));
    private readonly AiEvalJudge _judge = judge ?? throw new ArgumentNullException(nameof(judge));

    /// <summary>
    /// 按多个策略批量执行评测集并输出回归报告：全部「用例 × 策略」组合并发受限地执行，
    /// 逐条 LLM-as-judge 打分后按策略聚合，并与该评测集基线比对漂移，终态写回 <c>sys_ai_eval_run</c>。
    /// </summary>
    public async Task<SysAiEvalRun> BatchRunAsync(long evalSetId, IReadOnlyList<AiEvalStrategy> strategies,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(strategies);
        AiEvalJsonCodec.ValidateReplayModes(strategies);
        AiEvalBatchSupport.EnsureReplayEnabled(_replayOptions, "批跑");

        var (set, evalCases) = await AiEvalBatchSupport.LoadSetWithCasesAsync(_sets, _cases, evalSetId, ct)
            .ConfigureAwait(false);

        if (strategies.Count == 0)
        {
            throw new ArgumentException("至少需要一个评测策略", nameof(strategies));
        }

        var run = await _runs.CreateAsync(new SysAiEvalRun
        {
            EvalSetId = evalSetId,
            StrategyLabel = AiEvalBatchSupport.BuildStrategyLabel(
                string.Join(" / ", strategies.Select(static strategy => strategy.Label))),
            StrategyJson = JsonSerializer.Serialize(strategies, JsonDefaults.Storage),
            Status = AiEvalRunStatuses.Pending,
            TotalCases = evalCases.Count * strategies.Count,
        }, ct).ConfigureAwait(false);

        var startedAt = clock.GetUtcNow().UtcDateTime;
        if (!await _runs.TryStartAsync(run.Id, startedAt, ct).ConfigureAwait(false))
        {
            // CAS 未获取执行权：并发重复提交或已被回收，返回当前状态而不抛错
            return await _runs.GetAsync(run.Id, ct).ConfigureAwait(false) ?? run;
        }

        var baseline = await AiEvalBatchSupport.LoadBaselineAsync(_runs, evalSetId, run.Id, ct)
            .ConfigureAwait(false);
        try
        {
            var (_, completedRun) = await AiEvalBatchSupport.ExecuteAndCompleteAsync(_runs, _executor, _judge,
                set, evalCases, strategies, run,
                scores => AiEvalReportComposer.BuildReport(evalSetId, scores,
                    clock.GetUtcNow().UtcDateTime, baseline, _autoRegression.DriftThreshold),
                _replayOptions, logger, clock, _autoRegression.DriftThreshold, ct).ConfigureAwait(false);
            return completedRun;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 基础设施级失败（存储不可用等）收口为 Failed，保留已执行事实，随后原样上抛
            await AiEvalBatchSupport.FailRunAsync(_runs, run, clock, "EVAL_BATCH_FAILED", ex.Message, ct)
                .ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// 图谱收益评测：同一评测集在基线（无图谱）与图谱策略下各跑一遍，量化多跳问题占比、
    /// 答案质量增益与图谱侧引用准确率；三项同时达阈值才允许默认推荐开启图谱抽取。
    /// 结论写入本次运行的 <c>report_json</c>（GraphBenefit 段），作为留档。
    /// </summary>
    public async Task<AiEvalGraphBenefitSummary> RunGraphBenefitAsync(long evalSetId,
        AiEvalStrategy baseline, AiEvalStrategy graph, IReadOnlyList<long> multiHopCaseIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(multiHopCaseIds);
        AiEvalJsonCodec.ValidateReplayModes(new[] { baseline, graph });
        AiEvalBatchSupport.EnsureReplayEnabled(_replayOptions, "收益评测");

        if (!_replayOptions.GraphBenefit.Enabled)
        {
            throw new InvalidOperationException(
                $"{AiReplayOptions.SectionName}:GraphBenefit:Enabled=false，图谱收益评测未开启");
        }

        if (string.Equals(baseline.Label, graph.Label, StringComparison.Ordinal))
        {
            throw new ArgumentException("基线策略与图谱策略的标签必须不同", nameof(graph));
        }

        var (set, evalCases) = await AiEvalBatchSupport.LoadSetWithCasesAsync(_sets, _cases, evalSetId, ct)
            .ConfigureAwait(false);

        // 多跳用例必须在评测集内，重复主键只计一次，避免虚增样本结构占比。
        var caseIdSet = evalCases.Select(static item => item.Id).ToHashSet();
        var multiHopCount = multiHopCaseIds.Where(caseIdSet.Contains).Distinct().Count();

        var run = await _runs.CreateAsync(new SysAiEvalRun
        {
            EvalSetId = evalSetId,
            StrategyLabel = AiEvalBatchSupport.BuildStrategyLabel($"{baseline.Label} / {graph.Label}"),
            StrategyJson = JsonSerializer.Serialize(new[] { baseline, graph }, JsonDefaults.Storage),
            Status = AiEvalRunStatuses.Pending,
            TotalCases = evalCases.Count * 2,
        }, ct).ConfigureAwait(false);

        var startedAt = clock.GetUtcNow().UtcDateTime;
        if (!await _runs.TryStartAsync(run.Id, startedAt, ct).ConfigureAwait(false))
        {
            // CAS 未获取执行权：并发重复提交或已被回收，返回「不推荐」结论而不抛错
            AiEvalLog.LogEvalCompleteConflict(logger, run.Id);
            return AiEvalReportComposer.BuildNotRecommended(baseline, graph, evalCases.Count, multiHopCount,
                "执行权 CAS 未命中");
        }

        var options = _replayOptions.GraphBenefit;
        try
        {
            var (report, completedRun) = await AiEvalBatchSupport.ExecuteAndCompleteAsync(_runs, _executor, _judge,
                set, evalCases, new[] { baseline, graph }, run,
                scores => AiEvalReportComposer.BuildReportWithBenefit(evalSetId, scores,
                    clock.GetUtcNow().UtcDateTime, baseline.Label, graph.Label, evalCases.Count, multiHopCount,
                    options),
                _replayOptions, logger, clock, _autoRegression.DriftThreshold, ct).ConfigureAwait(false);
            AiEvalLog.LogGraphBenefitEvaluated(logger, completedRun.Id, report.GraphBenefit!.Recommended,
                report.GraphBenefit.MultiHopRatio, report.GraphBenefit.AnswerQualityLift);
            return report.GraphBenefit;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await AiEvalBatchSupport.FailRunAsync(_runs, run, clock, "GRAPH_BENEFIT_FAILED", ex.Message, ct)
                .ConfigureAwait(false);
            throw;
        }
    }
}
