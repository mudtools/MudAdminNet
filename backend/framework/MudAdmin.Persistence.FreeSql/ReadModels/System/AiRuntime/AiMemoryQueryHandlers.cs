using Mediator;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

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
            store.ListAsync(userId, query.PageNum, query.PageSize, query.MemoryType, query.Keyword, query.Status,
                cancellationToken));
    }
}

/// <summary>当前用户记忆配额：活跃条数 / 上限。</summary>
public sealed class GetAiMemoryQuotaQueryHandler(
    IAiAgentMemoryStore store,
    IOptionsMonitor<AiOptions> options,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : IQueryHandler<GetAiMemoryQuotaQuery, AiMemoryQuotaVo>
{
    public async ValueTask<AiMemoryQuotaVo> Handle(GetAiMemoryQuotaQuery query, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId ?? throw new NotLoginException("未登录，无法读取记忆配额");
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var used = await store.CountActiveAsync(userId, nowUtc, cancellationToken);
        var limit = Math.Max(1, options.CurrentValue.Memory.MaxItemsPerUser);
        return new AiMemoryQuotaVo(used, limit);
    }
}
