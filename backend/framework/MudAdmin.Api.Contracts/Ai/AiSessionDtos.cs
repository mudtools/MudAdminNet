using System.Text.Json.Serialization;

namespace MudAdmin.Api.Contracts.Ai;

/// <summary>会话列表项（GET /ai/session/list；不返回消息正文，避免列表过大）</summary>
public sealed record AiSessionSummaryItem(
    string SessionId,
    string ModelKey,
    string Title,
    int TurnCount,
    DateTime LastMessageAt,
    long? AgentId = null,
    long? AgentVersionId = null);

/// <summary>单条历史消息（GET /ai/session/{id}/turns；<paramref name="Seq"/> 会话内递增）</summary>
public sealed record AiSessionTurnItem(
    int Seq,
    string Role,
    string Content,
    string? ModelKey,
    string? DegradedFrom,
    DateTime CreateTime,
    IReadOnlyList<AiChatAttachment>? Attachments = null,
    IReadOnlyList<AiChatCitation>? Citations = null);

/// <summary>轮次分页结果：<paramref name="HasMore"/>=true 表示还有更早的轮次可加载</summary>
public sealed record AiSessionTurnsResult(
    string SessionId,
    IReadOnlyList<AiSessionTurnItem> Turns,
    bool HasMore,
    [property: JsonIgnore] long? AgentId = null,
    [property: JsonIgnore] long? AgentVersionId = null);
