using System.Diagnostics;

using Mediator;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.AI;
using MudAdmin.Application.AI.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.AI.Chat.Turns;

/// <summary>一轮可见输出的落库请求：会话/模型/正文/用量/归因/作用域与子轮标记。</summary>
internal sealed record AiTurnAppend(
    string SessionId,
    string ModelKey,
    string UserContent,
    string? AttachmentsJson,
    string AssistantContent,
    string? DegradedFrom,
    int InputTokens,
    int OutputTokens,
    int DurationMs,
    long AgentId,
    long? AgentVersionId,
    IReadOnlyList<AiChatCitation> Citations,
    string? CitationAuditJson,
    string ScopeKind,
    long ScopeId,
    string? ReasoningContent,
    bool IsSubAgentThread,
    bool IsAutomatedRun = false,
    string? ContextBreakdownJson = null);

/// <summary>
/// 对话链路唯一的 CQRS 交互点：上下文重置、轮次追加（截断、引号化口径、时间、子轮标记）。
/// 写失败只告警，绝不影响已生成的回复。
/// </summary>
internal sealed partial class AiChatTurnRecorder(
    IMediator mediator,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    IOptionsMonitor<AiOptions> options,
    ILogger<AiChatTurnRecorder> logger) : IAiTurnRecorder
{
    /// <summary>入库正文截断标记</summary>
    private const string StoredTruncationMarker = "……（内容过长，已截断）";

    /// <summary>重置上下文代际并绑定新模型/智能体版本/作用域（非预览轮次调用）。</summary>
    public async Task ResetContextAsync(string sessionId, string modelKey, long agentId,
        long? agentVersionId, string scopeKind, long scopeId, CancellationToken ct)
    {
        try
        {
            await mediator.Send(new ResetAiChatContextCommand(sessionId, modelKey, agentId, agentVersionId,
                scopeKind, scopeId, timeProvider.GetUtcNow().UtcDateTime), ct);
        }
        catch (Exception ex)
        {
            Log.LogSessionResetFailed(logger, ex, sessionId);
        }
    }

    /// <summary>
    /// 追加一轮（user + assistant 两行原子写入）：仅当产出可见内容且已登录时执行。
    /// 成功返回本轮 user/assistant seq；跳过或失败返回 null（失败仅告警，绝不影响已生成的回复）。
    /// </summary>
    public async Task<AiChatTurnWriteResult?> AppendTurnAsync(AiTurnAppend append, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(append.AssistantContent))
        {
            return null;
        }

        var userId = currentUser.UserId;
        if (userId is null)
        {
            return null;
        }

        try
        {
            var maxStored = Math.Max(1, options.CurrentValue.Rag.Compaction.MaxStoredContentChars);
            // 入库前截断：单条正文超限即截断并加标记；
            // 携带附件的 user 轮次不截——证据链完整优先于体积。
            var hasAttachments = !string.IsNullOrWhiteSpace(append.AttachmentsJson);
            var storedUser = hasAttachments
                ? append.UserContent
                : ShrinkForStorage(append.UserContent, maxStored);
            var write = new AiChatTurnWrite(
                userId.Value,
                append.SessionId,
                append.ModelKey,
                storedUser,
                append.AttachmentsJson,
                ShrinkForStorage(append.AssistantContent, maxStored),
                append.DegradedFrom,
                InputTokens: append.InputTokens,
                OutputTokens: append.OutputTokens,
                DurationMs: append.DurationMs,
                NowUtc: timeProvider.GetUtcNow().UtcDateTime,
                AgentId: append.AgentId,
                AgentVersionId: append.AgentVersionId,
                CitationsJson: AiCitationJson.Serialize(append.Citations),
                CitationAuditJson: append.CitationAuditJson,
                ScopeKind: append.ScopeKind,
                ScopeId: append.ScopeId,
                ReasoningContent: append.ReasoningContent,
                IsSubAgentThread: append.IsSubAgentThread,
                IsAutomatedRun: append.IsAutomatedRun,
                ContextBreakdownJson: append.ContextBreakdownJson);
            return await mediator.Send(new AppendAiChatTurnCommand(write), CancellationToken.None);
        }
        catch (Exception ex)
        {
            Log.LogSessionAppendFailed(logger, ex, append.SessionId, append.ModelKey);
            return null;
        }
    }

    /// <summary>入库前截断：超过 <paramref name="maxChars"/> 时截断并追加标记，只影响落库副本、不下发。</summary>
    internal static string ShrinkForStorage(string content, int maxChars)
    {
        if (content.Length <= maxChars)
        {
            return content;
        }

        var keep = Math.Max(0, maxChars - StoredTruncationMarker.Length);
        return content[..keep] + StoredTruncationMarker;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "AI 会话上下文重置失败（sessionId={SessionId}），本轮继续")]
        public static partial void LogSessionResetFailed(ILogger logger, Exception exception, string sessionId);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "AI 会话轮次落库失败（sessionId={SessionId}, modelKey={ModelKey}），不影响已生成回复")]
        public static partial void LogSessionAppendFailed(ILogger logger, Exception exception,
            string sessionId, string modelKey);
    }
}
