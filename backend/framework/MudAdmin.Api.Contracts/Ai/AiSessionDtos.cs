using System.Text.Json.Serialization;

namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// 会话列表项（GET /ai/session/list；不返回消息正文，避免列表过大）。
/// <paramref name="ScopeKind"/>/<paramref name="ScopeId"/> 标识会话检索作用域，
/// 前端据此打标并在打开历史会话时恢复作用域（<c>knowledge</c> 时 ScopeId 为知识库 ID）。
/// </summary>
public sealed record AiSessionSummaryItem(
    string SessionId,
    string ModelKey,
    string Title,
    int TurnCount,
    DateTime LastMessageAt,
    long? AgentId = null,
    long? AgentVersionId = null,
    string ScopeKind = AiChatScopeKinds.Agent,
    long ScopeId = 0);

/// <summary>
/// 单条助手回答的反馈（会话归属人可见；他人会话不可见）。
/// 未反馈时为 null；<paramref name="ReasonTags"/> 已去重且按稳定码顺序，长度 ≤3。
/// </summary>
public sealed record AiTurnFeedback(
    string Rating,
    IReadOnlyList<string> ReasonTags,
    string? Comment = null,
    DateTime? UpdateTime = null);

/// <summary>单条历史消息（GET /ai/session/{id}/turns；<paramref name="Seq"/> 会话内递增）。
/// <paramref name="ReasoningContent"/> 回放已落库的思考内容：非空时前端按实时流同样的折叠区展示，
/// 保证重新加载历史会话不丢推理信息。Token/耗时仅助手行有值；用户行恒为 0 且不展示。</summary>
public sealed record AiSessionTurnItem(
    int Seq,
    string Role,
    string Content,
    string? ModelKey,
    string? DegradedFrom,
    DateTime CreateTime,
    IReadOnlyList<AiChatAttachment>? Attachments = null,
    IReadOnlyList<AiChatCitation>? Citations = null,
    string? ReasoningContent = null,
    int InputTokens = 0,
    int OutputTokens = 0,
    int DurationMs = 0,
    AiTurnFeedback? Feedback = null);

/// <summary>轮次分页结果：<paramref name="HasMore"/>=true 表示还有更早的轮次可加载</summary>
public sealed record AiSessionTurnsResult(
    string SessionId,
    IReadOnlyList<AiSessionTurnItem> Turns,
    bool HasMore,
    [property: JsonIgnore] long? AgentId = null,
    [property: JsonIgnore] long? AgentVersionId = null);
