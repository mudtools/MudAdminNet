using Mediator;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Automation;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>
/// 运行记录列表读模型：非超管只能看本人归属的任务运行，其余筛选条件原样透传；
/// 超管不注入归属条件（可按任务/状态/时间全局检索）。
/// </summary>
public sealed class GetAiAgentRunListQueryHandler(
    IAiAgentRunStore runStore,
    ICurrentUser currentUser) : IQueryHandler<GetAiAgentRunListQuery, PageResult<AiAgentRunListItem>>
{
    public async ValueTask<PageResult<AiAgentRunListItem>> Handle(GetAiAgentRunListQuery query,
        CancellationToken cancellationToken)
    {
        var filter = query.Filter;
        if (!currentUser.IsAdmin)
        {
            filter = filter with { OwnerUserId = currentUser.UserId };
        }

        return await runStore.ListAsync(filter, cancellationToken);
    }
}

/// <summary>
/// 运行记录详情读模型：不存在或不可见返回 null，与「不可见行等价于不存在」的口径一致。
/// </summary>
public sealed class GetAiAgentRunDetailsQueryHandler(
    IAiAgentRunStore runStore,
    ICurrentUser currentUser) : IQueryHandler<GetAiAgentRunDetailsQuery, AiAgentRunDetails?>
{
    public async ValueTask<AiAgentRunDetails?> Handle(GetAiAgentRunDetailsQuery query,
        CancellationToken cancellationToken)
    {
        var details = await runStore.GetDetailsAsync(query.Id, cancellationToken);
        if (details is null || (!currentUser.IsAdmin && details.OwnerUserId != currentUser.UserId))
        {
            return null;
        }

        return details;
    }
}

/// <summary>
/// 运行轨迹读模型（P3）：先按运行记录做归属可见性校验，再以「执行身份」读取会话轮次与提案——
/// 授权口径只看运行行，轮次/提案不再叠加当前用户过滤（否则管理员无法审计他人任务）。
/// </summary>
public sealed class GetAiAgentRunTrailQueryHandler(
    IAiAgentRunStore runStore,
    IAiChatSessionStore sessionStore,
    IAiToolActionStore actionStore,
    ICurrentUser currentUser) : IQueryHandler<GetAiAgentRunTrailQuery, AiAgentRunTrailResult?>
{
    /// <summary>单次轨迹展示的轮次 / 提案条数上限</summary>
    private const int MaxTrailItems = 500;

    public async ValueTask<AiAgentRunTrailResult?> Handle(GetAiAgentRunTrailQuery query,
        CancellationToken cancellationToken)
    {
        var details = await runStore.GetDetailsAsync(query.Id, cancellationToken);
        if (details is null || (!currentUser.IsAdmin && details.OwnerUserId != currentUser.UserId))
        {
            return null;
        }

        var turns = await sessionStore.GetTurnsAsync(details.ExecutedUserId, details.SessionId, null,
            Math.Clamp(query.TurnLimit, 1, MaxTrailItems), cancellationToken);
        var proposals = await actionStore.ListBySessionAsync(details.ExecutedUserId, details.SessionId,
            Math.Clamp(query.ProposalLimit, 1, MaxTrailItems), cancellationToken);

        var toolCalls = details.ToolCalls ?? [];
        return new AiAgentRunTrailResult(details.Id, details.RunKey, details.JobId, details.JobName,
            details.Status, details.OwnerUserId, details.ExecutedUserId, details.SessionId, details.AgentId,
            details.AgentVersionId, details.UsedTurns, details.MaxTurns, details.UsedTokens, details.BudgetTokens,
            toolCalls, AiRetrievalTraceAggregator.CountRounds(toolCalls),
            AiRetrievalTraceAggregator.SelectCalls(toolCalls), turns.Turns,
            proposals.Select(static proposal => new AiAgentRunProposalItem(proposal.Id, proposal.ToolKey,
                proposal.Status, proposal.ExpireTime, proposal.CreateTime)).ToList());
    }
}
