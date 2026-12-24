using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.AI.Chat.Turns;

/// <summary>
/// 历史装配结果：本轮可见历史、上下文代际重置标记与待压缩草稿。
/// 摘要计算已迁出到 SummarizationMiddleware，本对象只保留触发摘要所需的冻结输入。
/// </summary>
internal sealed record AiHistoryAssembly(
    IReadOnlyList<AiChatHistoryMessage> History,
    bool ContextReset,
    AiHistorySummaryDraft? SummaryDraft);

/// <summary>
/// 待压缩草稿：触发条件命中时由装配阶段冻结（被裁剪轮次、截止序号、缓存摘要与字符预算），
/// 由 SummarizationMiddleware 在 BeforeAgent 钩子内消费，跨尝试复用同一份事实。
/// </summary>
internal sealed record AiHistorySummaryDraft(
    IReadOnlyList<AiChatHistoryMessage> Dropped,
    long DroppedThroughSeq,
    string? CompactionSource,
    string? CachedSummary,
    int HistoryChars);

/// <summary>
/// 历史装配阶段：字符/token 预算、读取会话上下文、上下文重置命令、压缩审计写入。
/// 每次模型尝试各执行一次（降级重投会重新读取并可能命中不同压缩水位）。
/// </summary>
internal sealed partial class AiHistoryAssembler(
    IAiChatSessionStore sessionStore,
    IAiContextSummarizer summarizer,
    IAiTokenCounter tokenCounter,
    AiChatTurnRecorder recorder,
    IOptionsMonitor<AiOptions> options,
    TimeProvider timeProvider,
    ICurrentUser currentUser,
    ILogger<AiHistoryAssembler> logger)
{
    /// <summary>装配本轮历史并冻结压缩草稿（摘要生成见 <see cref="SummarizeAsync"/>）。</summary>
    public async Task<AiHistoryAssembly> AssembleAsync(AiPublishedAgent agent, AiModelDescriptor model,
        AiChatScope scope, string? instructions, IReadOnlyList<AiChatHistoryMessage> knowledgeContext,
        AiTurnPreparedInput input, CancellationToken ct)
    {
        // 上下文消息上限：智能体编排预算为主，模型级 max_context_messages 非 0 时只能更小。
        var maxMessages = agent.Config.Orchestration.MaxMessages;
        if (model.MaxContextMessages > 0)
        {
            maxMessages = Math.Min(maxMessages, model.MaxContextMessages);
        }

        var maxTurns = Math.Max(1, maxMessages / 2);
        var maxContextChars = Math.Clamp(agent.Config.Orchestration.MaxContextChars, 1_000, 1_000_000);
        // 可用预算= 编排字符预算 − 本轮检索字符 − 系统指令字符；
        // token 口径同源换算后传给存储，使「触发判定」与「裁剪执行」用同一把尺。
        var retrievalChars = knowledgeContext.Sum(message => message.Content.Length);
        var instructionsChars = instructions?.Length ?? 0;
        var historyChars = Math.Max(1, maxContextChars - retrievalChars - instructionsChars);
        var compactionSettings = options.CurrentValue.Rag.Compaction;
        var capacityTokens = tokenCounter.CharsToTokens(historyChars);
        var userId = currentUser.UserId ?? 0;
        var context = await sessionStore.FindContextAsync(new AiChatContextSpec(
            userId, input.SessionId, model.ModelKey, agent.AgentId, agent.AgentVersionId,
            scope.Kind, scope.ScopeId)
        {
            NowUtc = timeProvider.GetUtcNow().UtcDateTime,
            IdleWindow = TimeSpan.FromMinutes(Math.Max(1, options.CurrentValue.SessionTtlMinutes)),
            MaxTurns = maxTurns,
            MaxChars = historyChars,
            MaxTokens = capacityTokens,
            Compaction = new AiCompactionPolicy(compactionSettings.MinKeptTurns,
                compactionSettings.TriggerRatio, compactionSettings.TargetRatio)
        }, ct);

        var contextReset = context is { ContextReset: true };
        if (!input.Preview && contextReset)
        {
            await recorder.ResetContextAsync(input.SessionId, model.ModelKey, agent.AgentId,
                agent.AgentVersionId, scope.Kind, scope.ScopeId, ct);
        }

        var history = context?.Messages ?? [];
        var draft = BuildSummaryDraft(context, historyChars);
        return new AiHistoryAssembly(history, contextReset, draft);
    }

    /// <summary>
    /// 摘要压缩（由 SummarizationMiddleware 调用）：有被裁剪的历史时并入摘要前缀。
    /// 库内摘要命中直接复用；否则调 LLM（成功则落库缓存），失败回退规则拼接（不落库，每次重算）。
    /// 审计按来源分别记录一次。
    /// </summary>
    public async Task<string?> SummarizeAsync(AiHistoryAssembly assembly, AiPublishedAgent agent,
        AiModelDescriptor model, long userId, string sessionId, CancellationToken ct)
    {
        if (assembly.SummaryDraft is not { } draft)
        {
            return null;
        }

        var summary = draft.CachedSummary;
        if (summary is null)
        {
            var compactionSettings = options.CurrentValue.Rag.Compaction;
            var summaryMaxChars = Math.Clamp(
                (int)(draft.HistoryChars * compactionSettings.SummaryMaxRatio),
                1, AiCompactionOptions.AiContextSummarizerMaxSummaryChars);
            var llmSummary = await summarizer.SummarizeAsync(model, draft.Dropped, summaryMaxChars, ct);
            if (llmSummary is not null)
            {
                summary = llmSummary;
                try
                {
                    await sessionStore.SaveContextSummaryAsync(userId, sessionId, llmSummary,
                        draft.DroppedThroughSeq, ct);
                }
                catch (Exception ex)
                {
                    Log.LogSummarySaveFailed(logger, ex, sessionId);
                }
            }
            else
            {
                summary = AiTurnMessageComposer.BuildRuleSummary(draft.Dropped);
            }
        }

        if (!string.IsNullOrWhiteSpace(summary))
        {
            var source = draft.CompactionSource ?? AiCompactionSources.Passive;
            try
            {
                await sessionStore.AddCompactionAsync(new AiChatCompactionWrite(
                    userId, sessionId, model.ModelKey, agent.AgentId, agent.AgentVersionId,
                    draft.DroppedThroughSeq, summary, Math.Max(1, draft.Dropped.Count / 2), source), ct);
            }
            catch (Exception ex)
            {
                Log.LogCompactionRecordFailed(logger, ex, sessionId, source);
            }
        }

        return summary;
    }

    private static AiHistorySummaryDraft? BuildSummaryDraft(AiChatSessionContext? context, int historyChars)
    {
        if (context is not { ContextReset: false, DroppedThroughSeq: > 0 }
            || context.Dropped is not { Count: > 0 } droppedTurns)
        {
            return null;
        }

        return new AiHistorySummaryDraft(droppedTurns, context.DroppedThroughSeq.Value,
            context.CompactionSource, context.CachedSummary, historyChars);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "AI 会话 {SessionId} 上下文摘要缓存写入失败（下轮将重新生成）")]
        public static partial void LogSummarySaveFailed(ILogger logger, Exception exception, string sessionId);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "AI 会话 {SessionId} 压缩审计写入失败（来源 {Source}，不影响对话）")]
        public static partial void LogCompactionRecordFailed(ILogger logger, Exception exception,
            string sessionId, string source);
    }
}
