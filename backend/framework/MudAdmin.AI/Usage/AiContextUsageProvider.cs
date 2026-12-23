using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.AI.Usage;

/// <summary>
/// 上下文用量（docs/需求说明-05-AI.md FR-2）：
/// 预算优先取模型上下文窗口 token（未配置时按会话字符预算折算上界），占比统一按 token 口径计算。
/// 有最近落库轮次的分类快照时返回 6 类明细并以之和为已用量；无快照时回退为保留历史与摘要的 token 估算。
/// </summary>
public sealed partial class AiContextUsageProvider(
    IAiChatSessionStore sessionStore,
    IAiAgentRuntimeReader agentReader,
    IAiModelRegistry modelRegistry,
    ICurrentUser currentUser,
    IOptionsMonitor<AiOptions> options,
    IAiTokenCounter tokenCounter,
    ILogger<AiContextUsageProvider> logger) : IAiContextUsageProvider
{
    private const int DefaultMaxContextChars = 24_000;

    public async Task<AiContextUsage?> GetAsync(string sessionId, CancellationToken ct = default)
    {
        var userId = currentUser.UserId ?? throw new NotLoginException("未登录，无法读取上下文用量");
        var brief = await sessionStore.GetBriefAsync(userId, sessionId, ct);
        if (brief is null)
        {
            return null;
        }

        var settings = options.CurrentValue;
        var agent = await TryGetAgentAsync(brief.AgentId, ct);
        var model = await TryFindModelAsync(brief.ModelKey, ct);

        var maxMessages = agent?.Config.Orchestration.MaxMessages ?? settings.MaxMessages;
        if (model is { MaxContextMessages: > 0 })
        {
            maxMessages = Math.Min(maxMessages, model.MaxContextMessages);
        }
        maxMessages = Math.Clamp(maxMessages, 1, 200);
        var maxTurns = Math.Max(1, maxMessages / 2);
        var maxChars = Math.Clamp(agent?.Config.Orchestration.MaxContextChars ?? DefaultMaxContextChars,
            1_000, 1_000_000);

        var snapshot = await sessionStore.GetUsageSnapshotAsync(userId, sessionId, maxTurns, maxChars, ct);
        if (snapshot is null)
        {
            return null;
        }

        var summaryTokens = tokenCounter.Count(brief.Summary ?? string.Empty);
        var breakdown = AiContextBreakdownCalculator.ParseJson(snapshot.ContextBreakdownJson);
        int usedTokens;
        if (breakdown is not null)
        {
            usedTokens = breakdown.Sum(item => item.Tokens);
        }
        else
        {
            var retainedText = string.Concat(snapshot.RetainedMessages.Select(message => message.Content));
            usedTokens = tokenCounter.Count(retainedText) + summaryTokens;
        }

        var budgetTokens = model is { ContextWindowTokens: > 0 }
            ? model.ContextWindowTokens
            : tokenCounter.CharsToTokens(maxChars);
        var percent = budgetTokens > 0 ? Math.Clamp((double)usedTokens / budgetTokens, 0, 1) : 0;

        return new AiContextUsage(
            usedTokens,
            budgetTokens,
            Math.Round(percent, 4),
            snapshot.Compacted,
            summaryTokens,
            (snapshot.RetainedMessages.Count + 1) / 2,
            snapshot.RetainedMessages.Count,
            breakdown);
    }

    private async Task<AiPublishedAgent?> TryGetAgentAsync(long? agentId, CancellationToken ct)
    {
        if (agentId is not > 0)
        {
            return null;
        }

        try
        {
            return await agentReader.GetAsync(agentId.Value, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.LogAgentDegraded(logger, ex, agentId.Value);
            return null;
        }
    }

    private async Task<AiModelDescriptor?> TryFindModelAsync(string? modelKey, CancellationToken ct)
    {
        try
        {
            return await modelRegistry.FindAsync(modelKey, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.LogModelDegraded(logger, ex);
            return null;
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "读取智能体 {AgentId} 失败，上下文用量回落到部署默认预算")]
        public static partial void LogAgentDegraded(ILogger logger, Exception exception, long agentId);

        [LoggerMessage(Level = LogLevel.Debug, Message = "读取会话模型失败，上下文用量回落到部署默认预算")]
        public static partial void LogModelDegraded(ILogger logger, Exception exception);
    }
}
