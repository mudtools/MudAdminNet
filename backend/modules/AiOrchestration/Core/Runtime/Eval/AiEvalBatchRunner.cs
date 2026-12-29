using System.Text.Json;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiOrchestration.Runtime.Eval;

/// <summary>
/// 评测批跑执行器：按多个策略并发受限地执行「用例 × 策略」全组合，逐条评判后由报告组装器收口为运行终态。
/// 普通批跑与图谱收益评测共用本执行链，避免两套口径。
/// </summary>
internal sealed class AiEvalBatchRunner(
    IAiEvalSetStore sets,
    IAiEvalCaseStore cases,
    IAiEvalRunStore runs,
    IAiEvalExecutionPort executor,
    AiReplayOptions replayOptions,
    TimeProvider clock,
    ILogger logger,
    AiEvalJudge judge)
{
    private readonly IAiEvalSetStore _sets = sets ?? throw new ArgumentNullException(nameof(sets));
    private readonly IAiEvalCaseStore _cases = cases ?? throw new ArgumentNullException(nameof(cases));
    private readonly IAiEvalRunStore _runs = runs ?? throw new ArgumentNullException(nameof(runs));
    private readonly IAiEvalExecutionPort _executor = executor ?? throw new ArgumentNullException(nameof(executor));
    private readonly AiReplayOptions _replayOptions = replayOptions ?? throw new ArgumentNullException(nameof(replayOptions));
    private readonly AiEvalJudge _judge = judge ?? throw new ArgumentNullException(nameof(judge));

    /// <summary>
    /// 按多个策略批量执行评测集并输出回归报告：全部「用例 × 策略」组合并发受限地执行，
    /// 逐条 LLM-as-judge 打分后按策略聚合，终态写回 <c>sys_ai_eval_run</c>。
    /// </summary>
    public async Task<SysAiEvalRun> BatchRunAsync(long evalSetId, IReadOnlyList<AiEvalStrategy> strategies,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(strategies);
        AiEvalJsonCodec.ValidateReplayModes(strategies);
        EnsureReplayEnabled("批跑");

        var (set, evalCases) = await LoadSetWithCasesAsync(evalSetId, ct).ConfigureAwait(false);

        if (strategies.Count == 0)
        {
            throw new ArgumentException("至少需要一个评测策略", nameof(strategies));
        }

        var run = await _runs.CreateAsync(new SysAiEvalRun
        {
            EvalSetId = evalSetId,
            StrategyLabel = BuildStrategyLabel(string.Join(" / ", strategies.Select(static strategy => strategy.Label))),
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

        try
        {
            var (_, completedRun) = await ExecuteAndCompleteAsync(set, evalCases, strategies, run,
                scores => AiEvalReportComposer.BuildReport(evalSetId, scores, clock.GetUtcNow().UtcDateTime), ct)
                .ConfigureAwait(false);
            return completedRun;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 基础设施级失败（存储不可用等）收口为 Failed，保留已执行事实，随后原样上抛
            await FailRunAsync(run, "EVAL_BATCH_FAILED", ex.Message, ct).ConfigureAwait(false);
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
        EnsureReplayEnabled("收益评测");

        if (!_replayOptions.GraphBenefit.Enabled)
        {
            throw new InvalidOperationException(
                $"{AiReplayOptions.SectionName}:GraphBenefit:Enabled=false，图谱收益评测未开启");
        }

        if (string.Equals(baseline.Label, graph.Label, StringComparison.Ordinal))
        {
            throw new ArgumentException("基线策略与图谱策略的标签必须不同", nameof(graph));
        }

        var (set, evalCases) = await LoadSetWithCasesAsync(evalSetId, ct).ConfigureAwait(false);

        // 多跳用例必须在评测集内，重复主键只计一次，避免虚增样本结构占比。
        var caseIdSet = evalCases.Select(static item => item.Id).ToHashSet();
        var multiHopCount = multiHopCaseIds.Where(caseIdSet.Contains).Distinct().Count();

        var run = await _runs.CreateAsync(new SysAiEvalRun
        {
            EvalSetId = evalSetId,
            StrategyLabel = BuildStrategyLabel($"{baseline.Label} / {graph.Label}"),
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
            var (report, completedRun) = await ExecuteAndCompleteAsync(set, evalCases,
                new[] { baseline, graph }, run,
                scores => AiEvalReportComposer.BuildReportWithBenefit(evalSetId, scores,
                    clock.GetUtcNow().UtcDateTime, baseline.Label, graph.Label, evalCases.Count, multiHopCount,
                    options),
                ct).ConfigureAwait(false);
            AiEvalLog.LogGraphBenefitEvaluated(logger, completedRun.Id, report.GraphBenefit!.Recommended,
                report.GraphBenefit.MultiHopRatio, report.GraphBenefit.AnswerQualityLift);
            return report.GraphBenefit;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await FailRunAsync(run, "GRAPH_BENEFIT_FAILED", ex.Message, ct).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>总闸关闭时按操作语义拒绝发起，避免两处入口各写一套提示。</summary>
    private void EnsureReplayEnabled(string operation)
    {
        if (_replayOptions.Enabled) return;

        throw new InvalidOperationException(
            $"回放/评测总闸 {AiReplayOptions.SectionName}:Enabled=false，{operation}拒绝发起");
    }

    /// <summary>策略标签拼接后按列长截断，避免超长标签写入 varchar(128) 时整单失败。</summary>
    private static string BuildStrategyLabel(string label) => AiEvalJsonCodec.Truncate(label, SysAiEvalRun.StrategyLabelMaxLength);

    /// <summary>加载评测集与其用例并做存在性/非空校验，两个入口共用同一组前置条件。</summary>
    private async Task<(SysAiEvalSet Set, IReadOnlyList<SysAiEvalCase> Cases)> LoadSetWithCasesAsync(
        long evalSetId, CancellationToken ct)
    {
        var set = await _sets.GetAsync(evalSetId, ct).ConfigureAwait(false)
            ?? throw new ArgumentException($"评测集不存在：{evalSetId}", nameof(evalSetId));
        var evalCases = await _cases.ListBySetAsync(evalSetId, ct).ConfigureAwait(false);
        if (evalCases.Count == 0)
        {
            throw new ArgumentException($"评测集没有用例：{evalSetId}", nameof(evalSetId));
        }

        return (set, evalCases);
    }

    /// <summary>基础设施级失败收口为 Failed：截断错误信息后写终态，保留已执行事实。</summary>
    private async Task FailRunAsync(SysAiEvalRun run, string errorCode, string message, CancellationToken ct)
    {
        var finishedAt = clock.GetUtcNow().UtcDateTime;
        await _runs.CompleteAsync(run.Id, AiEvalRunStatuses.Failed, run.TotalCases, 0, 0, null,
            errorCode, AiEvalJsonCodec.Truncate(message, SysAiEvalRun.ErrorMessageMaxLength), finishedAt, ct)
            .ConfigureAwait(false);
    }
    /// <summary>
    /// 执行「用例 × 策略」全组合并按传入的报告构造器收口为运行终态；
    /// 普通批跑与图谱收益评测共用同一条并发受限执行链，避免两套口径。
    /// </summary>
    private async Task<(AiEvalReport Report, SysAiEvalRun Run)> ExecuteAndCompleteAsync(SysAiEvalSet set,
        IReadOnlyList<SysAiEvalCase> evalCases, IReadOnlyList<AiEvalStrategy> strategies, SysAiEvalRun run,
        Func<IReadOnlyList<AiEvalCaseScore>, AiEvalReport> buildReport, CancellationToken ct)
    {
        using var gate = new SemaphoreSlim(_replayOptions.MaxEvalParallel, _replayOptions.MaxEvalParallel);
        var tasks = new List<Task<AiEvalCaseScore>>(evalCases.Count * strategies.Count);
        foreach (var evalCase in evalCases)
        {
            foreach (var strategy in strategies)
            {
                tasks.Add(RunOneAsync(set, evalCase, strategy, gate, ct));
            }
        }

        var scores = await Task.WhenAll(tasks).ConfigureAwait(false);
        var report = buildReport(scores);
        var finishedAt = clock.GetUtcNow().UtcDateTime;
        var completed = await _runs.CompleteAsync(run.Id, AiEvalRunStatuses.Succeeded,
            report.Cases.Count, report.Strategies.Sum(static item => item.Passed),
            report.Cases.Count == 0 ? 0 : report.Cases.Average(static item => item.Score),
            JsonSerializer.Serialize(report, JsonDefaults.Storage), null, null, finishedAt, ct)
            .ConfigureAwait(false);
        if (!completed)
        {
            AiEvalLog.LogEvalCompleteConflict(logger, run.Id);
        }

        return (report, await _runs.GetAsync(run.Id, ct).ConfigureAwait(false) ?? run);
    }

    private async Task<AiEvalCaseScore> RunOneAsync(SysAiEvalSet set, SysAiEvalCase evalCase,
        AiEvalStrategy strategy, SemaphoreSlim gate, CancellationToken ct)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var input = AiEvalJsonCodec.ParseInput(evalCase.InputJson);
            AiEvalExecutionResult executed;
            try
            {
                executed = await _executor.ExecuteAsync(set.AgentId, set.AgentVersionId, input, strategy, ct)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return new AiEvalCaseScore(evalCase.Id, strategy.Label, strategy.ModelKey, 0, false,
                    $"执行失败：{AiEvalJsonCodec.Truncate(ex.Message, 200)}", "Failed", 0, 0,
                    ReplayMode: strategy.ReplayMode);
            }

            if (string.IsNullOrWhiteSpace(executed.Content))
            {
                var detail = string.IsNullOrEmpty(executed.ErrorCode) ? string.Empty : $"，{executed.ErrorCode}";
                return new AiEvalCaseScore(evalCase.Id, strategy.Label, strategy.ModelKey, 0, false,
                    $"无终态输出（状态 {executed.Status}{detail}）", executed.Status,
                    executed.InputTokens, executed.OutputTokens, ReplayMode: strategy.ReplayMode);
            }

            return await _judge.JudgeAsync(set, evalCase, strategy, executed, ct).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }
}
