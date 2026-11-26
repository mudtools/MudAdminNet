using System.Data.Common;

using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Persistence;

// 仓储分块：执行令牌（分裂/汇聚/子流程）读写与汇聚原子累计。
public sealed partial class FlowEngineRepository
{
    public async Task<FlowToken?> GetTokenAsync(long tokenId, CancellationToken ct = default)
        => await fsql.Select<FlowToken>()
            .Where(a => a.Id == tokenId && (a.DelFlag == null || a.DelFlag != "1"))
            .FirstAsync(ct);

    public async Task<IReadOnlyList<FlowToken>> GetTokensAsync(long instanceId, CancellationToken ct = default)
        => await fsql.Select<FlowToken>()
            .Where(a => a.InstanceId == instanceId && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderBy(a => a.Id)
            .ToListAsync(ct);

    public async Task<FlowToken?> GetJoinScopeTokenAsync(long instanceId, string joinGroup,
        CancellationToken ct = default)
    {
        var active = WorkflowTokenStatus.Active;
        return await fsql.Select<FlowToken>()
            .Where(a => a.InstanceId == instanceId
                        && a.JoinGroup == joinGroup
                        && a.Status == active
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderByDescending(a => a.Id)
            .FirstAsync(ct);
    }

    public async Task AddTokensAsync(IReadOnlyList<FlowToken> tokens, CancellationToken ct = default)
    {
        if (tokens.Count == 0)
        {
            return;
        }
        // FreeSql 批量插入需具体集合类型（与待办批量插入同因）
        await fsql.Insert(tokens as List<FlowToken> ?? tokens.ToList()).ExecuteAffrowsAsync(ct);
    }

    public async Task<bool> UpdateTokenAsync(FlowToken token, CancellationToken ct = default)
    {
        var affected = await fsql.Update<FlowToken>()
            .Set(a => a.NodeCode, token.NodeCode)
            .Set(a => a.NodeType, token.NodeType)
            .Set(a => a.NodeKind, token.NodeKind)
            .Set(a => a.Status, token.Status)
            .Set(a => a.JoinGroup, token.JoinGroup)
            .Set(a => a.JoinExpect, token.JoinExpect)
            .Set(a => a.Version, token.Version + 1)
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Where(a => a.Id == token.Id
                        && a.Version == token.Version
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            return false;
        }

        token.Version++;
        return true;
    }

    public async Task<bool> ArriveJoinTokenAsync(long scopeTokenId, CancellationToken ct = default)
    {
        var active = WorkflowTokenStatus.Active;
        var completed = WorkflowTokenStatus.Completed;
        var now = timeProvider.GetUtcNow().UtcDateTime;

        // 条件递增：只有仍有剩余名额时才累加，重复/越位到达影响 0 行
        var incremented = await fsql.Update<FlowToken>()
            .SetRaw("join_arrived = join_arrived + 1, version = version + 1")
            .Set(a => a.UpdateTime, now)
            .Where(a => a.Id == scopeTokenId
                        && a.Status == active
                        && a.JoinArrived < a.JoinExpect
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ExecuteAffrowsAsync(ct);
        if (incremented == 0)
        {
            return false;
        }

        // 汇总竞争：最后一条到达的分支消费作用域令牌（COMPLETED + join_group=NULL），仅影响 1 行的一方放行下游
        var affected = await fsql.Update<FlowToken>()
            .Set(a => a.Status, completed)
            .Set(a => a.JoinGroup, (string?)null)
            .Set(a => a.UpdateTime, now)
            .Where(a => a.Id == scopeTokenId
                        && a.Status == active
                        && a.JoinArrived >= a.JoinExpect)
            .ExecuteAffrowsAsync(ct);
        return affected > 0;
    }

    public async Task<int> CompleteJoinWaitTokensAsync(long instanceId, string joinGroup,
        CancellationToken ct = default)
    {
        var waitingJoin = WorkflowTokenStatus.WaitingJoin;
        var completed = WorkflowTokenStatus.Completed;
        return await fsql.Update<FlowToken>()
            .Set(a => a.Status, completed)
            .Set(a => a.JoinGroup, (string?)null)
            .SetRaw("version = version + 1")
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Where(a => a.InstanceId == instanceId
                        && a.JoinGroup == joinGroup
                        && a.Status == waitingJoin
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ExecuteAffrowsAsync(ct);
    }

    public async Task<int> CancelInstanceTokensAsync(long instanceId, CancellationToken ct = default)
    {
        var cancelled = WorkflowTokenStatus.Cancelled;
        var completed = WorkflowTokenStatus.Completed;
        return await fsql.Update<FlowToken>()
            .Set(a => a.Status, cancelled)
            .Set(a => a.JoinGroup, (string?)null)
            .SetRaw("version = version + 1")
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Where(a => a.InstanceId == instanceId
                        && a.Status != completed
                        && a.Status != cancelled
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ExecuteAffrowsAsync(ct);
    }

    public async Task<int> CancelJoinTokensAsync(long instanceId, string joinGroup,
        CancellationToken ct = default)
    {
        var cancelled = WorkflowTokenStatus.Cancelled;
        var completed = WorkflowTokenStatus.Completed;
        return await fsql.Update<FlowToken>()
            .Set(a => a.Status, cancelled)
            .Set(a => a.JoinGroup, (string?)null)
            .SetRaw("version = version + 1")
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Where(a => a.InstanceId == instanceId
                        && a.JoinGroup == joinGroup
                        && a.Status != completed
                        && a.Status != cancelled
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ExecuteAffrowsAsync(ct);
    }
}
