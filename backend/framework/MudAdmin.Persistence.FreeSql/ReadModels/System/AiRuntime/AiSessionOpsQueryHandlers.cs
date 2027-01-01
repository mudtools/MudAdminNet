using Mediator;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Application.AI;
using MudAdmin.Application.AI.Ports;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>对话记录运维列表读模型：全站会话（排除子智能体链路与自动任务运行会话），按最后活跃倒序。</summary>
public sealed class GetAiChatSessionOpsPageQueryHandler(IAiChatSessionStore sessionStore)
    : IQueryHandler<GetAiChatSessionOpsPageQuery, PageResult<AiChatSessionOpsItem>>
{
    public ValueTask<PageResult<AiChatSessionOpsItem>> Handle(GetAiChatSessionOpsPageQuery query,
        CancellationToken cancellationToken)
        => new(sessionStore.ListForOpsAsync(query.Filter, cancellationToken));
}

/// <summary>对话记录详情读模型：按会话标识读取轮次消息（只读），不存在返回 null。</summary>
public sealed class GetAiChatSessionOpsDetailQueryHandler(IAiChatSessionStore sessionStore)
    : IQueryHandler<GetAiChatSessionOpsDetailQuery, AiChatSessionOpsDetail?>
{
    /// <summary>单次详情最多返回的轮次条数上限（与存储层 GetTurnsAsync 的 100 上限保持一致）</summary>
    private const int MaxTurns = 100;

    public async ValueTask<AiChatSessionOpsDetail?> Handle(GetAiChatSessionOpsDetailQuery query,
        CancellationToken cancellationToken)
    {
        var sessionId = query.SessionId?.Trim();
        if (string.IsNullOrEmpty(sessionId))
        {
            return null;
        }

        return await sessionStore.GetForOpsAsync(sessionId, Math.Clamp(query.TurnLimit, 1, MaxTurns),
            cancellationToken).ConfigureAwait(false);
    }
}
