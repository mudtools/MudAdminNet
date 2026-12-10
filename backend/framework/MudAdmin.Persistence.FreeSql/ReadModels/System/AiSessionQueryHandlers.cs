using Mediator;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>会话列表读模型：直接复用会话存储的分页查询（同一用户过滤口径）</summary>
public sealed class GetAiSessionListQueryHandler(IAiChatSessionStore sessionStore, ICurrentUser currentUser)
    : IQueryHandler<GetAiSessionListQuery, PageResult<AiSessionSummaryItem>>
{
    public ValueTask<PageResult<AiSessionSummaryItem>> Handle(GetAiSessionListQuery query,
        CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId ?? throw new NotLoginException("未登录，无法读取会话列表");
        return new ValueTask<PageResult<AiSessionSummaryItem>>(
            sessionStore.ListAsync(userId, query.PageNum, query.PageSize, cancellationToken));
    }
}

/// <summary>会话轮次读模型：校验标识后按 userId 过滤，越权与不存在同语义（返回空）</summary>
public sealed class GetAiSessionTurnsQueryHandler(
    IAiChatSessionStore sessionStore,
    ICurrentUser currentUser,
    IEnumerable<IAiCitationAccessChecker> citationCheckers)
    : IQueryHandler<GetAiSessionTurnsQuery, AiSessionTurnsResult>
{
    public async ValueTask<AiSessionTurnsResult> Handle(GetAiSessionTurnsQuery query,
        CancellationToken cancellationToken)
    {
        var sessionId = query.SessionId?.Trim();
        if (!AiSessionKeys.IsValid(sessionId))
        {
            throw new DomainException("会话标识不合法");
        }

        var userId = currentUser.UserId ?? throw new NotLoginException("未登录，无法读取会话");
        var result = await sessionStore.GetTurnsAsync(userId, sessionId!, query.BeforeSeq, query.Limit, cancellationToken);
        var checker = citationCheckers.LastOrDefault();
        if (checker is null)
        {
            return result with
            {
                Turns = result.Turns.Select(turn => turn with { Citations = null }).ToList()
            };
        }

        var turns = new List<AiSessionTurnItem>(result.Turns.Count);
        foreach (var turn in result.Turns)
        {
            var citations = turn.Citations is { Count: > 0 }
                ? await checker.FilterAsync(userId, result.AgentId, result.AgentVersionId, turn.Citations, cancellationToken)
                : [];
            turns.Add(turn with { Citations = citations.Count > 0 ? citations : null });
        }

        return result with { Turns = turns };
    }
}

/// <summary>上下文用量：标识不合法按业务错误拒绝；不存在/越权返回 null。</summary>
public sealed class GetAiContextUsageQueryHandler(IAiContextUsageProvider usageProvider)
    : IQueryHandler<GetAiContextUsageQuery, AiContextUsage?>
{
    public async ValueTask<AiContextUsage?> Handle(GetAiContextUsageQuery query,
        CancellationToken cancellationToken)
    {
        var sessionId = query.SessionId?.Trim();
        if (!AiSessionKeys.IsValid(sessionId))
        {
            throw new DomainException("会话标识不合法");
        }

        return await usageProvider.GetAsync(sessionId!, cancellationToken);
    }
}

/// <summary>
/// 会话压缩记录：标识不合法按业务错误拒绝；存储层负责会话归属校验（越权与不存在同语义返回空）。
/// </summary>
public sealed class GetAiSessionCompactionsQueryHandler(IAiChatSessionStore sessionStore, ICurrentUser currentUser)
    : IQueryHandler<GetAiSessionCompactionsQuery, IReadOnlyList<AiChatCompactionItem>>
{
    public async ValueTask<IReadOnlyList<AiChatCompactionItem>> Handle(GetAiSessionCompactionsQuery query,
        CancellationToken cancellationToken)
    {
        var sessionId = query.SessionId?.Trim();
        if (!AiSessionKeys.IsValid(sessionId))
        {
            throw new DomainException("会话标识不合法");
        }

        var userId = currentUser.UserId ?? throw new NotLoginException("未登录，无法读取会话压缩记录");
        return await sessionStore.ListCompactionsAsync(userId, sessionId!, query.Limit, cancellationToken);
    }
}
