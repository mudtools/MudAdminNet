using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.Ai;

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
