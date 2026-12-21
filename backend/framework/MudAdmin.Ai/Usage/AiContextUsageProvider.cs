using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Infrastructure.Abstractions.Text;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.AI.Usage;

/// <summary>
/// 上下文用量（docs/需求说明-05-AI.md FR-2）：
/// 复用会话存储的裁剪口径（轮数 + 字符预算）与 tokenizer 估算，
/// 返回已用/预算/百分比、是否压缩、摘要 token 与保留轮次。
/// <para>
/// 预算来源与对话链路一致：智能体编排预算为主，模型级 <c>max_context_messages</c> 只能收紧；
/// 智能体缺失时回落到部署级 <see cref="AiOptions.MaxMessages"/> 与默认 24000 字符。
/// 百分比按字符口径计算（与裁剪阈值同单位），token 仅作展示估算。
/// </para>
/// </summary>
public sealed partial class AiContextUsageProvider(
    IAiChatSessionStore sessionStore,
    IAiAgentRuntimeReader agentReader,
    IAiModelRegistry modelRegistry,
    ICurrentUser currentUser,
    IOptionsMonitor<AiOptions> options,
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

        var tokenizerModel = settings.Rag.ChunkTokenizerModel;
        var retainedText = string.Concat(snapshot.RetainedMessages.Select(message => message.Content));
        var summaryText = brief.Summary ?? string.Empty;
        var citationText = string.Concat(snapshot.Citations.Select(citation => citation.Snippet));

        var usedTokens = TokenCounter.Count(tokenizerModel, retainedText)
                         + TokenCounter.Count(tokenizerModel, summaryText)
                         + TokenCounter.Count(tokenizerModel, citationText);
        var usedChars = retainedText.Length + summaryText.Length + citationText.Length;
        var percent = maxChars > 0 ? Math.Clamp((double)usedChars / maxChars, 0, 1) : 0;

        return new AiContextUsage(
            usedTokens,
            maxChars,
            Math.Round(percent, 4),
            snapshot.Compacted,
            TokenCounter.Count(tokenizerModel, summaryText),
            (snapshot.RetainedMessages.Count + 1) / 2,
            snapshot.RetainedMessages.Count);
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
