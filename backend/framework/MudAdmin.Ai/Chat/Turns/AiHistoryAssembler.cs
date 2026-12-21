using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.AI.Chat.Turns;

/// <summary>历史装配结果：本轮可见历史、摘要前缀与「上下文代际已重置」标记。</summary>
internal sealed record AiHistoryAssembly(
    IReadOnlyList<AiChatHistoryMessage> History,
    string? Summary,
    bool ContextReset);

/// <summary>
/// 历史装配阶段：字符/token 预算、读取会话上下文、上下文重置命令、LLM 摘要与缓存/规则摘要回退、
/// 压缩审计写入。每次模型尝试各执行一次（降级重投会重新读取并可能命中不同压缩水位）。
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
    /// <summary>装配本轮历史与摘要。</summary>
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
        var summary = await BuildSummaryAsync(context, historyChars, compactionSettings, agent, model,
            userId, input.SessionId, ct);

        return new AiHistoryAssembly(history, summary, contextReset);
    }

    /// <summary>
    /// 摘要压缩：有被裁剪的历史时并入摘要前缀。库内摘要命中直接复用；否则调 LLM（成功则落库缓存），
    /// 失败回退规则拼接（不落库，每次重算）。审计按来源分别记录一次。
    /// </summary>
    private async Task<string?> BuildSummaryAsync(AiChatSessionContext? context, int historyChars,
        AiCompactionOptions compactionSettings, AiPublishedAgent agent, AiModelDescriptor model,
        long userId, string sessionId, CancellationToken ct)
    {
        if (context is not { ContextReset: false, DroppedThroughSeq: > 0 }
            || context.Dropped is not { Count: > 0 } droppedTurns)
        {
            return null;
        }

        var summary = context.CachedSummary;
        if (summary is null)
        {
            var summaryMaxChars = Math.Clamp(
                (int)(historyChars * compactionSettings.SummaryMaxRatio),
                1, AiCompactionOptions.AiContextSummarizerMaxSummaryChars);
            var llmSummary = await summarizer.SummarizeAsync(model, droppedTurns, summaryMaxChars, ct);
            if (llmSummary is not null)
            {
                summary = llmSummary;
                try
                {
                    await sessionStore.SaveContextSummaryAsync(userId, sessionId, llmSummary,
                        context.DroppedThroughSeq.Value, ct);
                }
                catch (Exception ex)
                {
                    Log.LogSummarySaveFailed(logger, ex, sessionId);
                }
            }
            else
            {
                summary = AiTurnMessageComposer.BuildRuleSummary(droppedTurns);
            }
        }

        if (!string.IsNullOrWhiteSpace(summary))
        {
            var source = context.CompactionSource ?? AiCompactionSources.Passive;
            try
            {
                await sessionStore.AddCompactionAsync(new AiChatCompactionWrite(
                    userId, sessionId, model.ModelKey, agent.AgentId, agent.AgentVersionId,
                    context.DroppedThroughSeq.Value, summary, Math.Max(1, droppedTurns.Count / 2), source), ct);
            }
            catch (Exception ex)
            {
                Log.LogCompactionRecordFailed(logger, ex, sessionId, source);
            }
        }

        return summary;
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
