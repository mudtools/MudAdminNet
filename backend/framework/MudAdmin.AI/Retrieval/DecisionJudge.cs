using System.Diagnostics;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.AI.Serialization;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.AI.Retrieval;

/// <summary>
/// 候选相关性判官：按问题意图对召回候选逐条打分（0~1），低于阈值者过滤。
/// <para>
/// <b>失败语义</b>：模型不可用 / 调用超时 / 输出不可解析一律返回「全部保留」降级（<see cref="AiDecisionJudgeOutcome.Degraded"/>=true），
/// 由调用方记录警告并继续检索，不重试、不阻断主链路；连续失败达到阈值后熔断，恢复期直接走降级。
/// </para>
/// <para>
/// <b>用量归因</b>：判定按 <see cref="AiUsageScenes.Retrieval"/> 落一行用量，写失败只告警，不占对话配额。
/// </para>
/// </summary>
public sealed partial class DecisionJudge(
    IAiModelRegistry modelRegistry,
    IAiChatClientProvider clientProvider,
    IOptions<AiRagOptions> ragOptions,
    ILoggerFactory loggerFactory,
    IAiUsageRecorder? usageRecorder = null,
    TimeProvider? timeProvider = null) : IDecisionJudge
{
    /// <summary>单条候选进入打分 prompt 的最大字符数，超出截断（控制 prompt 体积）。</summary>
    internal const int MaxSnippetChars = 1_500;

    private readonly ILogger _logger = loggerFactory.CreateLogger<DecisionJudge>();

    // 熔断计时统一走 TimeProvider（可注入 FakeTimeProvider 做确定性测试）。
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    // 熔断状态按进程共享：注册为 Scoped 时逐请求重建会让熔断失效，故用静态字段 + 原子操作。
    private static int _consecutiveFailures;
    private static long _breakerOpenedAt;

    public async Task<AiDecisionJudgeOutcome> JudgeAsync(AiDecisionJudgeRequest request,
        CancellationToken ct = default)
    {
        var allChunkIds = request.Candidates.Select(static candidate => candidate.ChunkId).ToArray();
        var judge = ragOptions.Value.Judge;
        if (request.Candidates.Count == 0)
        {
            return new AiDecisionJudgeOutcome(false, "empty", allChunkIds, []);
        }

        if (!judge.Enabled)
        {
            return new AiDecisionJudgeOutcome(false, "disabled", allChunkIds, []);
        }

        if (IsBreakerOpen(judge))
        {
            AiKnowledgeMetrics.OnJudge(1, "degraded", "circuit_open");
            Log.LogBreakerOpen(_logger);
            return new AiDecisionJudgeOutcome(true, "circuit_open", allChunkIds, []);
        }

        var model = await ResolveModelAsync(judge.ModelKey, ct).ConfigureAwait(false);
        if (model is null)
        {
            AiKnowledgeMetrics.OnJudge(1, "degraded", "model_missing");
            Log.ModelMissing(_logger);
            return new AiDecisionJudgeOutcome(true, "model_missing", allChunkIds, []);
        }

        var startedAt = Stopwatch.GetTimestamp();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(judge.TimeoutSeconds, 1, 60)));

            var scores = await ScoreAsync(model, request, judge, timeout.Token).ConfigureAwait(false);
            if (scores is null)
            {
                await RecordAsync(request.UserId, model, startedAt, success: false).ConfigureAwait(false);
                OpenBreaker(judge);
                AiKnowledgeMetrics.OnJudge(1, "degraded", "parse_failed");
                Log.LogParseFailed(_logger, model.ModelKey);
                return new AiDecisionJudgeOutcome(true, "parse_failed", allChunkIds, []);
            }

            ResetBreaker();
            var threshold = Math.Clamp(judge.Threshold, 0d, 1d);
            var kept = request.Candidates
                .Where((candidate, index) => scores[index] >= threshold)
                .Select(static candidate => candidate.ChunkId)
                .ToArray();
            await RecordAsync(request.UserId, model, startedAt, success: true).ConfigureAwait(false);

            AiKnowledgeMetrics.OnJudge(kept.Length, "kept");
            AiKnowledgeMetrics.OnJudge(allChunkIds.Length - kept.Length, "dropped");
            if (kept.Length != allChunkIds.Length)
            {
                Log.LogCandidatesFiltered(_logger, allChunkIds.Length - kept.Length, allChunkIds.Length, threshold);
            }

            return new AiDecisionJudgeOutcome(false, null, kept,
                request.Candidates.Select((candidate, index) => new AiDecisionJudgeScore(candidate.ChunkId, scores[index]))
                    .ToArray());
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex)
        {
            await RecordAsync(request.UserId, model, startedAt, success: false).ConfigureAwait(false);
            OpenBreaker(judge);
            AiKnowledgeMetrics.OnJudge(1, "degraded", "timeout");
            Log.LogJudgeFailed(_logger, ex, model.ModelKey, "timeout");
            return new AiDecisionJudgeOutcome(true, "timeout", allChunkIds, []);
        }
        catch (Exception ex)
        {
            await RecordAsync(request.UserId, model, startedAt, success: false).ConfigureAwait(false);
            OpenBreaker(judge);
            AiKnowledgeMetrics.OnJudge(1, "degraded", "error");
            Log.LogJudgeFailed(_logger, ex, model.ModelKey, "error");
            return new AiDecisionJudgeOutcome(true, "error", allChunkIds, []);
        }
    }

    /// <summary>按批打分：单批失败即整次降级；批次间按并发上限并行。</summary>
    private async Task<double[]?> ScoreAsync(AiModelDescriptor model, AiDecisionJudgeRequest request,
        AiRagJudgeOptions judge, CancellationToken ct)
    {
        var candidates = request.Candidates;
        var batchSize = Math.Clamp(judge.MaxCandidatesPerCall, 1, candidates.Count);
        var batchCount = (candidates.Count + batchSize - 1) / batchSize;
        if (batchCount == 1)
        {
            return await ScoreBatchAsync(model, request.Question, candidates, 0, ct).ConfigureAwait(false);
        }

        var concurrency = Math.Clamp(judge.MaxConcurrent, 1, batchCount);
        using var gate = new SemaphoreSlim(concurrency, concurrency);
        var results = new double[batchCount][];
        var failed = 0;
        var tasks = Enumerable.Range(0, batchCount)
            .Select(async batchIndex =>
            {
                await gate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    var slice = candidates.Skip(batchIndex * batchSize).Take(batchSize).ToArray();
                    var batch = await ScoreBatchAsync(model, request.Question, slice,
                        batchIndex * batchSize, ct).ConfigureAwait(false);
                    if (batch is null)
                    {
                        Interlocked.Increment(ref failed);
                    }
                    else
                    {
                        results[batchIndex] = batch;
                    }
                }
                finally
                {
                    gate.Release();
                }
            });
        await Task.WhenAll(tasks).ConfigureAwait(false);

        // 任一批次解析失败即整次视为解析失败（降级语义不区分批次）。
        if (failed > 0)
        {
            return null;
        }

        return results.SelectMany(static batch => batch).ToArray();
    }

    private async Task<double[]?> ScoreBatchAsync(AiModelDescriptor model, string question,
        IReadOnlyList<AiDecisionJudgeCandidate> candidates, int indexOffset, CancellationToken ct)
    {
        var client = clientProvider.GetClient(model);
        var budget = Math.Clamp(candidates.Count * 24, 128, 2_000);
        // 推理型模型会把预算耗在思考上导致正文为空，由统一口径关闭推理并抬升预算重试一次。
        var invocation = await AiStructuredInvoker.InvokeAsync(client,
            new ChatMessage(ChatRole.User, BuildPrompt(question, candidates, indexOffset)), budget,
            text => AiClaimFilter.ParseProbabilities(text, candidates.Count) is not null, ct: ct).ConfigureAwait(false);
        // 复用 Claim Filter 的解析口径（index/prob 结构完全同构），避免第二套解析实现。
        return AiClaimFilter.ParseProbabilities(invocation.Text, candidates.Count);
    }

    /// <summary>判官提示词：用户问题 + 候选片段（含文件名/标题定位），要求逐条返回相关分 JSON。</summary>
    private static string BuildPrompt(string question, IReadOnlyList<AiDecisionJudgeCandidate> candidates,
        int indexOffset)
    {
        var prompt = new System.Text.StringBuilder();
        prompt.AppendLine("你是检索候选相关性判官。请阅读用户问题与候选片段，逐条判断该片段与问题的相关程度。");
        prompt.AppendLine("只输出 JSON，格式为 {\"items\":[{\"index\":0,\"prob\":0.91}]}：index 为候选编号（从 0 开始），prob 为 0 到 1 的相关概率；必须覆盖全部候选，不要输出任何解释。");
        prompt.AppendLine();
        prompt.AppendLine("用户问题：").AppendLine(question);
        prompt.AppendLine();
        prompt.AppendLine("候选片段：");
        for (var i = 0; i < candidates.Count; i++)
        {
            var candidate = candidates[i];
            prompt.Append("【候选 ").Append(indexOffset + i).Append("】文件：").Append(candidate.FileName);
            if (!string.IsNullOrWhiteSpace(candidate.Heading))
            {
                prompt.Append("；标题：").Append(candidate.Heading);
            }

            prompt.AppendLine();
            var snippet = candidate.Snippet;
            prompt.AppendLine(snippet.Length <= MaxSnippetChars ? snippet : snippet[..MaxSnippetChars]);
        }

        return prompt.ToString();
    }

    /// <summary>配置模型键优先，否则取默认聊天模型；无可用模型返回 null（由调用方降级）。</summary>
    private async Task<AiModelDescriptor?> ResolveModelAsync(string? modelKey, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(modelKey))
        {
            return await modelRegistry.FindAsync(modelKey, ct).ConfigureAwait(false);
        }

        var chatModels = (await modelRegistry.ListEnabledAsync(ct).ConfigureAwait(false))
            .Where(model => model.ModelType == AiModelTypes.Chat)
            .ToArray();
        return chatModels.FirstOrDefault(candidate => candidate.IsDefault) ?? chatModels.FirstOrDefault();
    }

    private bool IsBreakerOpen(AiRagJudgeOptions judge)
    {
        var openedAt = Interlocked.Read(ref _breakerOpenedAt);
        return openedAt != 0
            && _timeProvider.GetElapsedTime(openedAt).TotalSeconds
                < Math.Clamp(judge.BreakerRecoverySeconds, 1, 3_600);
    }

    private void OpenBreaker(AiRagJudgeOptions judge)
    {
        if (Math.Clamp(judge.BreakerFailureThreshold, 1, 100) == 1
            || Interlocked.Increment(ref _consecutiveFailures) >= Math.Clamp(judge.BreakerFailureThreshold, 1, 100))
        {
            Interlocked.Exchange(ref _breakerOpenedAt, _timeProvider.GetTimestamp());
        }
    }

    private static void ResetBreaker()
    {
        Interlocked.Exchange(ref _consecutiveFailures, 0);
        Interlocked.Exchange(ref _breakerOpenedAt, 0);
    }

    /// <summary>按 Retrieval 场景记一行；写失败只告警，不影响检索主流程。</summary>
    private Task RecordAsync(long userId, AiModelDescriptor model, long startedAt, bool success)
        => usageRecorder is null
            ? Task.CompletedTask
            : usageRecorder.RecordAsync(userId, model.ModelKey, model.ModelName, AiUsageScenes.Retrieval,
                startedAt, 0, 0, success, CancellationToken.None);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "候选判官完成：过滤 {Dropped}/{Total} 条（阈值 {Threshold:F2}）")]
        public static partial void LogCandidatesFiltered(ILogger logger, int dropped, int total, double threshold);

        [LoggerMessage(Level = LogLevel.Warning, Message = "候选判官输出无法解析（模型 {ModelKey}），已降级为全部保留")]
        public static partial void LogParseFailed(ILogger logger, string modelKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "候选判官失败（模型 {ModelKey}，原因 {Reason}），已降级为全部保留")]
        public static partial void LogJudgeFailed(ILogger logger, Exception exception, string modelKey, string reason);

        [LoggerMessage(Level = LogLevel.Information, Message = "没有可用的聊天模型，候选判官已跳过并全部保留")]
        public static partial void ModelMissing(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "候选判官熔断开启，恢复期内直接全部保留")]
        public static partial void LogBreakerOpen(ILogger logger);
    }
}
