using Mediator;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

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
