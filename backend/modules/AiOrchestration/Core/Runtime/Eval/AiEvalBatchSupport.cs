using System.Text.Json;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiOrchestration.Runtime.Eval;

/// <summary>
/// 评测批跑协作支持：把执行链中可复用的私有环节（总闸、标签、装载、失败收口、并发执行与单条评判）
/// 从 <see cref="AiEvalBatchRunner"/> 抽出，普通批跑与图谱收益评测共用同一份口径，避免两处各写一遍。
/// </summary>
internal static class AiEvalBatchSupport
{
    /// <summary>总闸关闭时按操作语义拒绝发起，避免两处入口各写一套提示。</summary>
    public static void EnsureReplayEnabled(AiReplayOptions options, string operation)
    {
        if (options.Enabled) return;

        throw new InvalidOperationException(
            $"{AiReplayOptions.SectionName}:Enabled=false，{operation}拒绝发起");
    }

    /// <summary>策略标签拼接后按列长截断，避免超长标签写入 varchar(128) 时整单失败。</summary>
    public static string BuildStrategyLabel(string label)
        => AiEvalJsonCodec.Truncate(label, SysAiEvalRun.StrategyLabelMaxLength);

    /// <summary>加载评测集与其用例并做存在性/非空校验，两个入口共用同一组前置条件。</summary>
    public static async Task<(SysAiEvalSet Set, IReadOnlyList<SysAiEvalCase> Cases)> LoadSetWithCasesAsync(
        IAiEvalSetStore sets, IAiEvalCaseStore cases, long evalSetId, CancellationToken ct)
    {
        var set = await sets.GetAsync(evalSetId, ct).ConfigureAwait(false)
            ?? throw new ArgumentException($"评测集不存在：{evalSetId}", nameof(evalSetId));
        var evalCases = await cases.ListBySetAsync(evalSetId, ct).ConfigureAwait(false);
        if (evalCases.Count == 0)
        {
            throw new ArgumentException($"评测集没有用例：{evalSetId}", nameof(evalSetId));
        }

        return (set, evalCases);
    }

    /// <summary>
    /// 加载该评测集的基线运行报告：取本次之前最近一次成功的运行（首次 run 即基线），
    /// 无历史成功运行或报告脏数据时返回 null（不阻塞本次评测）。
    /// </summary>
    public static async Task<AiEvalReport?> LoadBaselineAsync(IAiEvalRunStore runs, long evalSetId,
        long currentRunId, CancellationToken ct)
    {
        var rows = await runs.ListBySetAsync(evalSetId, 50, ct).ConfigureAwait(false);
        var baselineRow = rows
            .Where(row => row.Id != currentRunId
                && row.Status == AiEvalRunStatuses.Succeeded
                && !string.IsNullOrWhiteSpace(row.ReportJson))
            .OrderBy(static row => row.CreateTime)
            .ThenBy(static row => row.Id)
            .FirstOrDefault();
        if (baselineRow is null)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<AiEvalReport>(baselineRow.ReportJson ?? "null", JsonDefaults.Storage);
        }
        catch (JsonException)
        {
            // 基线报告脏数据按无基线处理，绝不阻塞本次评测
            return null;
        }
    }

    /// <summary>基础设施级失败收口为 Failed：截断错误信息后写终态，保留已执行事实。</summary>
    public static async Task FailRunAsync(IAiEvalRunStore runs, SysAiEvalRun run, TimeProvider clock,
        string errorCode, string message, CancellationToken ct)
    {
        var finishedAt = clock.GetUtcNow().UtcDateTime;
        await runs.CompleteAsync(run.Id, AiEvalRunStatuses.Failed, run.TotalCases, 0, 0, null,
            errorCode, AiEvalJsonCodec.Truncate(message, SysAiEvalRun.ErrorMessageMaxLength), finishedAt, ct)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// 执行「用例 × 策略」全组合并按传入的报告构造器收口为运行终态；
    /// 普通批跑与图谱收益评测共用同一条并发受限执行链，避免两套口径。
    /// </summary>
    public static async Task<(AiEvalReport Report, SysAiEvalRun Run)> ExecuteAndCompleteAsync(
        IAiEvalRunStore runs, IAiEvalExecutionPort executor, AiEvalJudge judge, SysAiEvalSet set,
        IReadOnlyList<SysAiEvalCase> evalCases, IReadOnlyList<AiEvalStrategy> strategies, SysAiEvalRun run,
        Func<IReadOnlyList<AiEvalCaseScore>, AiEvalReport> buildReport, AiReplayOptions replayOptions,
        ILogger logger, TimeProvider clock, double driftThreshold, CancellationToken ct)
    {
        using var gate = new SemaphoreSlim(replayOptions.MaxEvalParallel, replayOptions.MaxEvalParallel);
        var tasks = new List<Task<AiEvalCaseScore>>(evalCases.Count * strategies.Count);
        foreach (var evalCase in evalCases)
        {
            foreach (var strategy in strategies)
            {
                tasks.Add(RunOneAsync(executor, judge, set, evalCase, strategy, gate, ct));
            }
        }

        var scores = await Task.WhenAll(tasks).ConfigureAwait(false);
        var report = buildReport(scores);
        if (report.Regressions is { Count: > 0 })
        {
            AiEvalRegressionLog.LogEvalRegressions(logger, run.Id, report.Regressions.Count, driftThreshold);
        }

        var finishedAt = clock.GetUtcNow().UtcDateTime;
        var completed = await runs.CompleteAsync(run.Id, AiEvalRunStatuses.Succeeded,
            report.Cases.Count, report.Strategies.Sum(static item => item.Passed),
            report.Cases.Count == 0 ? 0 : report.Cases.Average(static item => item.Score),
            JsonSerializer.Serialize(report, JsonDefaults.Storage), null, null, finishedAt, ct)
            .ConfigureAwait(false);
        if (!completed)
        {
            AiEvalLog.LogEvalCompleteConflict(logger, run.Id);
        }

        return (report, await runs.GetAsync(run.Id, ct).ConfigureAwait(false) ?? run);
    }

    private static async Task<AiEvalCaseScore> RunOneAsync(IAiEvalExecutionPort executor, AiEvalJudge judge,
        SysAiEvalSet set, SysAiEvalCase evalCase, AiEvalStrategy strategy, SemaphoreSlim gate,
        CancellationToken ct)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var input = AiEvalJsonCodec.ParseInput(evalCase.InputJson);
            AiEvalExecutionResult executed;
            try
            {
                executed = await executor.ExecuteAsync(set.AgentId, set.AgentVersionId, input, strategy, ct)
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

            return await judge.JudgeAsync(set, evalCase, strategy, executed, ct).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }
}
