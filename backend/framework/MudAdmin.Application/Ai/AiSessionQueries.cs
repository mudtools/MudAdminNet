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
