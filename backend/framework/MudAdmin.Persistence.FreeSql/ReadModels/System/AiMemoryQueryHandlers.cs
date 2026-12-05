using Mediator;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>当前用户记忆分页：强制以登录用户过滤，越权不可见。</summary>
public sealed class GetAiMemoryPageQueryHandler(IAiAgentMemoryStore store, ICurrentUser currentUser)
    : IQueryHandler<GetAiMemoryPageQuery, PageResult<AiMemoryItem>>
{
    public ValueTask<PageResult<AiMemoryItem>> Handle(GetAiMemoryPageQuery query,
        CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId ?? throw new NotLoginException("未登录，无法读取记忆");
        return new ValueTask<PageResult<AiMemoryItem>>(
            store.ListAsync(userId, query.PageNum, query.PageSize, query.MemoryType, cancellationToken));
    }
}
