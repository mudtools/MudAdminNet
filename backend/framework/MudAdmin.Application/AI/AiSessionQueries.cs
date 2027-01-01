using MudAdmin.Api.Contracts.AI;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.AI;

/// <summary>当前用户的会话列表（GET /ai/session/list；按最后消息时间倒序分页）</summary>
public sealed record GetAiSessionListQuery(int PageNum, int PageSize) : IQuery<PageResult<AiSessionSummaryItem>>;

/// <summary>
/// 会话轮次（GET /ai/session/{sessionId}/turns）：
/// <paramref name="BeforeSeq"/> 用于向上翻页，<paramref name="Limit"/> 由实现夹在 [1, 100]。
/// </summary>
public sealed record GetAiSessionTurnsQuery(string SessionId, int? BeforeSeq, int Limit)
    : IQuery<AiSessionTurnsResult>;

/// <summary>
/// 上下文用量（GET /ai/session/{sessionId}/context-usage）：
/// 会话不存在/不属于当前用户返回 null，前端据此隐藏用量条。
/// </summary>
public sealed record GetAiContextUsageQuery(string SessionId) : IQuery<AiContextUsage?>;

/// <summary>
/// 会话压缩记录（GET /ai/session/{sessionId}/compactions）：按时间正序返回摘要审计；
/// <paramref name="Limit"/> 由实现夹在 [1,200]，会话不存在/越权返回空。
/// </summary>
public sealed record GetAiSessionCompactionsQuery(string SessionId, int Limit = 50)
    : IQuery<IReadOnlyList<AiChatCompactionItem>>;

/// <summary>运维会话列表（GET /ai/session/ops/page）：跨用户会话记录分页，权限码 ai:chat-session:list</summary>
public sealed record GetAiChatSessionOpsPageQuery(AiChatSessionOpsFilter Filter)
    : IQuery<PageResult<AiChatSessionOpsItem>>;

/// <summary>运维会话详情（GET /ai/session/ops/{sessionId}）：含轮次消息；会话不存在返回 null</summary>
public sealed record GetAiChatSessionOpsDetailQuery(string SessionId, int TurnLimit = 100)
    : IQuery<AiChatSessionOpsDetail?>;
