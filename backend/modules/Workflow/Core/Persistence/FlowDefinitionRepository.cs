using MudAdmin.Api.Contracts.Context;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Persistence;

/// <summary>
/// 流程定义仓储实现。
/// 引擎表不挂 MudAdmin 的 del_flag 全局过滤器（它们不继承 LogicalDeleteEntity），
/// 因此所有读写显式过滤 del_flag（等价 warm-flow 的 @TableLogic 语义）。
/// </summary>
public sealed class FlowDefinitionRepository(IFreeSql fsql, TimeProvider timeProvider,
    ITransactionState transactionState, ICurrentUser currentUser) : IFlowDefinitionRepository
{
    public async Task<FlowDefinition?> GetAsync(long id, CancellationToken ct = default)
        => await Alive<FlowDefinition>().Where(a => a.Id == id).FirstAsync(ct);

    public async Task<FlowDefinition?> GetForUpdateAsync(long id, CancellationToken ct = default)
    {
        EnsureTransaction();
        await AcquireSqliteWriteLockAsync(fsql.Update<FlowDefinition>().Where(a => a.Id == id), ct);
        return await Alive<FlowDefinition>()
            .Where(a => a.Id == id)
            .ForUpdate()
            .FirstAsync(ct);
    }

    public async Task LockFlowCodeAsync(string flowCode, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(flowCode))
        {
            throw new DomainException("流程编码不能为空!");
        }
        EnsureTransaction();
        var normalized = flowCode.Trim();
        await AcquireSqliteWriteLockAsync(fsql.Update<FlowDefinition>().Where(a => a.FlowCode == normalized), ct);
        await Alive<FlowDefinition>()
            .Where(a => a.FlowCode == normalized)
            .OrderBy(a => a.Id)
            .ForUpdate()
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<FlowDefinition>> GetByIdsAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default)
    {
        var idArray = ids as long[] ?? ids.ToArray();
        if (idArray.Length == 0)
        {
            return [];
        }
        return await Alive<FlowDefinition>().Where(a => idArray.Contains(a.Id)).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<FlowDefinition>> GetByFlowCodeAsync(string flowCode,
        CancellationToken ct = default)
        => await Alive<FlowDefinition>()
            .Where(a => a.FlowCode == flowCode)
            .OrderBy(a => a.Id)
            .ToListAsync(ct);

    public async Task<FlowDefinition?> GetLatestStartableByFlowCodeAsync(string flowCode,
        CancellationToken ct = default)
        => await Alive<FlowDefinition>()
            .Where(a => a.FlowCode == flowCode
                        && a.IsPublish == WorkflowPublishStatus.Published
                        && a.ActivityStatus == WorkflowActivityStatus.Active)
            .OrderByDescending(a => a.Id)
            .FirstAsync(ct);

    public async Task<IReadOnlyList<FlowNode>> GetNodesAsync(long definitionId, CancellationToken ct = default)
        => await Alive<FlowNode>()
            .Where(a => a.DefinitionId == definitionId)
            .OrderBy(a => a.Id)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<FlowSkip>> GetSkipsAsync(long definitionId, CancellationToken ct = default)
        => await Alive<FlowSkip>()
            .Where(a => a.DefinitionId == definitionId)
            .OrderBy(a => a.Id)
            .ToListAsync(ct);

    public async Task<bool> HasInstanceAsync(long definitionId, CancellationToken ct = default)
        => await Alive<FlowInstance>().Where(a => a.DefinitionId == definitionId).AnyAsync(ct);

    public async Task<IReadOnlyDictionary<long, int>> CountInstancesAsync(IReadOnlyCollection<long> definitionIds,
        CancellationToken ct = default)
    {
        var result = definitionIds.Distinct().ToDictionary(id => id, _ => 0);
        if (result.Count == 0)
        {
            return result;
        }

        var used = await Alive<FlowInstance>()
            .Where(a => result.Keys.Contains(a.DefinitionId))
            .ToListAsync(a => a.DefinitionId, ct);
        foreach (var group in used.GroupBy(id => id))
        {
            result[group.Key] = group.Count();
        }
        return result;
    }

    public async Task<IReadOnlyCollection<long>> GetUsedDefinitionIdsAsync(IReadOnlyCollection<long> definitionIds,
        CancellationToken ct = default)
    {
        var idArray = definitionIds as long[] ?? definitionIds.ToArray();
        if (idArray.Length == 0)
        {
            return [];
        }

        var used = await Alive<FlowInstance>()
            .Where(a => idArray.Contains(a.DefinitionId))
            .ToListAsync(a => a.DefinitionId, ct);
        return used.Distinct().ToArray();
    }

    public async Task<IReadOnlyCollection<long>> GetHistoryUsedDefinitionIdsAsync(
        IReadOnlyCollection<long> definitionIds, CancellationToken ct = default)
    {
        var idArray = definitionIds as long[] ?? definitionIds.ToArray();
        if (idArray.Length == 0)
        {
            return [];
        }

        // 引擎表未挂全局逻辑删除过滤器，此处显式过滤 del_flag
        var used = await fsql.Select<FlowHisTask>()
            .Where(a => (a.DelFlag == null || a.DelFlag != "1") && idArray.Contains(a.DefinitionId))
            .ToListAsync(a => a.DefinitionId, ct);
        return used.Distinct().ToArray();
    }

    public async Task AddAsync(FlowDefinition definition, CancellationToken ct = default)
    {
        await fsql.Insert(definition).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(definition);
    }

    public async Task<bool> UpdateAsync(FlowDefinition definition, CancellationToken ct = default)
    {
        var expectedRevision = definition.DesignRevision;
        var updateTime = timeProvider.GetUtcNow().UtcDateTime;
        var affected = await fsql.Update<FlowDefinition>()
            .Set(a => a.FlowCode, definition.FlowCode)
            .Set(a => a.FlowName, definition.FlowName)
            .Set(a => a.ModelValue, definition.ModelValue)
            .Set(a => a.Category, definition.Category)
            .Set(a => a.Icon, definition.Icon)
            .Set(a => a.Color, definition.Color)
            .Set(a => a.Description, definition.Description)
            .Set(a => a.Version, definition.Version)
            .Set(a => a.IsPublish, definition.IsPublish)
            .Set(a => a.DesignRevision, expectedRevision + 1)
            .Set(a => a.ActivityStatus, definition.ActivityStatus)
            .Set(a => a.ListenerType, definition.ListenerType)
            .Set(a => a.ListenerPath, definition.ListenerPath)
            .Set(a => a.Ext, definition.Ext)
            .Set(a => a.UpdateTime, updateTime)
            .Set(a => a.UpdateBy, currentUser.UserId)
            .Where(a => a.Id == definition.Id
                        && a.DesignRevision == expectedRevision
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ExecuteAffrowsAsync(ct);

        if (affected == 0)
        {
            throw new ConcurrencyConflictException("流程定义已被其他操作修改，请刷新后重试");
        }

        definition.DesignRevision = expectedRevision + 1;
        definition.UpdateTime = updateTime;
        AggregateEvents.MarkSaved(definition);
        return true;
    }

    public async Task<int> UpdatePublishStatusAsync(IReadOnlyCollection<long> ids, int publishStatus,
        CancellationToken ct = default)
    {
        var idArray = ids as long[] ?? ids.ToArray();
        if (idArray.Length == 0)
        {
            return 0;
        }

        return await fsql.Update<FlowDefinition>()
            .Set(a => a.IsPublish, publishStatus)
            .SetRaw("design_revision = design_revision + 1")
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Set(a => a.UpdateBy, currentUser.UserId)
            .Where(a => idArray.Contains(a.Id) && a.IsPublish != publishStatus)
            .ExecuteAffrowsAsync(ct);
    }

    public async Task AddNodesAsync(IReadOnlyList<FlowNode> nodes, CancellationToken ct = default)
    {
        if (nodes.Count == 0)
        {
            return;
        }
        // FreeSql 批量插入需具体集合类型（IReadOnlyList 会触发分片 SQL 生成的 NRE）
        await fsql.Insert(nodes as List<FlowNode> ?? nodes.ToList()).ExecuteAffrowsAsync(ct);
    }

    public async Task AddSkipsAsync(IReadOnlyList<FlowSkip> skips, CancellationToken ct = default)
    {
        if (skips.Count == 0)
        {
            return;
        }
        await fsql.Insert(skips as List<FlowSkip> ?? skips.ToList()).ExecuteAffrowsAsync(ct);
    }

    public async Task<int> UpdateNodeFormBindingAsync(IReadOnlyList<FlowNode> nodes, CancellationToken ct = default)
    {
        if (nodes.Count == 0)
        {
            return 0;
        }
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var affected = 0;
        foreach (var node in nodes)
        {
            affected += await fsql.Update<FlowNode>()
                .Set(a => a.FormBinding, node.FormBinding)
                .Set(a => a.UpdateTime, now)
                .Set(a => a.UpdateBy, currentUser.UserId)
                .Where(a => a.Id == node.Id && (a.DelFlag == null || a.DelFlag != "1"))
                .ExecuteAffrowsAsync(ct);
        }
        return affected;
    }

    public async Task<int> DeleteNodesAsync(long definitionId, CancellationToken ct = default)
        => await fsql.Update<FlowNode>()
            .Set(a => a.DelFlag, "1")
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Set(a => a.UpdateBy, currentUser.UserId)
            .Where(a => a.DefinitionId == definitionId)
            .ExecuteAffrowsAsync(ct);

    public async Task<int> DeleteSkipsAsync(long definitionId, CancellationToken ct = default)
        => await fsql.Update<FlowSkip>()
            .Set(a => a.DelFlag, "1")
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Set(a => a.UpdateBy, currentUser.UserId)
            .Where(a => a.DefinitionId == definitionId)
            .ExecuteAffrowsAsync(ct);

    public async Task<int> DeleteAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default)
    {
        var idArray = ids as long[] ?? ids.ToArray();
        if (idArray.Length == 0)
        {
            return 0;
        }

        return await fsql.Update<FlowDefinition>()
            .Set(a => a.DelFlag, "1")
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Set(a => a.UpdateBy, currentUser.UserId)
            .Where(a => idArray.Contains(a.Id))
            .ExecuteAffrowsAsync(ct);
    }

    /// <summary>
    /// 设计器保存的差异同步：按节点编码、跳转边键把提交结构与库内行配对，复用未变行主键，
    /// 仅更新变化行、插入新增、软删移除；被移除后再次提交的编码/边键优先复活旧行，
    /// 避免"全删重插"造成的主键漂移与 del_flag=1 累积。
    /// </summary>
    public async Task SyncGraphAsync(long definitionId, IReadOnlyList<FlowNode> nodes,
        IReadOnlyList<FlowSkip> skips, CancellationToken ct = default)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var updateBy = currentUser.UserId;

        var nodeRows = await fsql.Select<FlowNode>()
            .Where(a => a.DefinitionId == definitionId)
            .ToListAsync(ct);
        await SyncNodesAsync(nodes, nodeRows, now, updateBy, ct);

        var skipRows = await fsql.Select<FlowSkip>()
            .Where(a => a.DefinitionId == definitionId)
            .ToListAsync(ct);
        await SyncSkipsAsync(skips, skipRows, now, updateBy, ct);
    }

    private async Task SyncNodesAsync(IReadOnlyList<FlowNode> incoming, List<FlowNode> rows,
        DateTime now, long? updateBy, CancellationToken ct)
    {
        var aliveByCode = rows.Where(IsAliveRow)
            .GroupBy(row => row.NodeCode, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => new Queue<FlowNode>(group.OrderBy(row => row.Id)),
                StringComparer.Ordinal);
        var deletedByCode = rows.Where(row => !IsAliveRow(row))
            .GroupBy(row => row.NodeCode, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => new Queue<FlowNode>(group.OrderBy(row => row.Id)),
                StringComparer.Ordinal);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var updates = new List<(long Id, FlowNode Node, bool Revive)>();
        var inserted = new List<FlowNode>();

        foreach (var node in incoming)
        {
            if (!seen.Add(node.NodeCode))
            {
                throw new DomainException($"节点编码重复，无法同步：{node.NodeCode}");
            }

            var match = TakeNodeMatch(aliveByCode, deletedByCode, node.NodeCode, out var revive);
            if (match is null)
            {
                inserted.Add(node);
            }
            else if (revive || !NodeEquals(match, node))
            {
                updates.Add((match.Id, node, revive));
            }
        }

        // 未被提交结构匹配到的存活行即本次移除的节点
        var removedIds = new List<long>();
        foreach (var queue in aliveByCode.Values)
        {
            while (queue.Count > 0)
            {
                removedIds.Add(queue.Dequeue().Id);
            }
        }

        await ApplyNodeSoftDeleteAsync(removedIds, now, updateBy, ct);

        foreach (var (id, node, revive) in updates)
        {
            var update = fsql.Update<FlowNode>()
                .Set(a => a.NodeType, node.NodeType)
                .Set(a => a.NodeName, node.NodeName)
                .Set(a => a.PermissionFlag, node.PermissionFlag)
                .Set(a => a.NodeRatio, node.NodeRatio)
                .Set(a => a.Coordinate, node.Coordinate)
                .Set(a => a.AnyNodeSkip, node.AnyNodeSkip)
                .Set(a => a.ListenerType, node.ListenerType)
                .Set(a => a.ListenerPath, node.ListenerPath)
                .Set(a => a.FormBinding, node.FormBinding)
                .Set(a => a.Ext, node.Ext)
                .Set(a => a.EventType, node.EventType)
                .Set(a => a.EventName, node.EventName)
                .Set(a => a.AttachedToNodeCode, node.AttachedToNodeCode)
                .Set(a => a.Interrupting, node.Interrupting)
                .Set(a => a.UpdateTime, now)
                .Set(a => a.UpdateBy, updateBy)
                .Where(a => a.Id == id);
            if (revive)
            {
                update = update.Set(a => a.DelFlag, "0");
            }

            await update.ExecuteAffrowsAsync(ct);
        }

        if (inserted.Count > 0)
        {
            await fsql.Insert(inserted).ExecuteAffrowsAsync(ct);
        }
    }

    private async Task SyncSkipsAsync(IReadOnlyList<FlowSkip> incoming, List<FlowSkip> rows,
        DateTime now, long? updateBy, CancellationToken ct)
    {
        var aliveByEdge = rows.Where(IsAliveRow)
            .GroupBy(row => EdgeKey(row.NowNodeCode, row.NextNodeCode))
            .ToDictionary(group => group.Key, group => new Queue<FlowSkip>(group.OrderBy(row => row.Id)));
        var deletedByEdge = rows.Where(row => !IsAliveRow(row))
            .GroupBy(row => EdgeKey(row.NowNodeCode, row.NextNodeCode))
            .ToDictionary(group => group.Key, group => new Queue<FlowSkip>(group.OrderBy(row => row.Id)));

        var updates = new List<(long Id, FlowSkip Skip, bool Revive)>();
        var inserted = new List<FlowSkip>();

        foreach (var group in incoming.GroupBy(skip => EdgeKey(skip.NowNodeCode, skip.NextNodeCode)))
        {
            var hasAlive = aliveByEdge.TryGetValue(group.Key, out var alive);
            var hasDeleted = deletedByEdge.TryGetValue(group.Key, out var deleted);
            foreach (var skip in group)
            {
                FlowSkip? match = null;
                var revive = false;
                if (hasAlive && alive!.Count > 0)
                {
                    match = alive.Dequeue();
                }
                else if (hasDeleted && deleted!.Count > 0)
                {
                    match = deleted.Dequeue();
                    revive = true;
                }

                if (match is null)
                {
                    inserted.Add(skip);
                }
                else if (revive || !SkipEquals(match, skip))
                {
                    updates.Add((match.Id, skip, revive));
                }
            }
        }

        var removedIds = new List<long>();
        foreach (var queue in aliveByEdge.Values)
        {
            while (queue.Count > 0)
            {
                removedIds.Add(queue.Dequeue().Id);
            }
        }

        await ApplySkipSoftDeleteAsync(removedIds, now, updateBy, ct);

        foreach (var (id, skip, revive) in updates)
        {
            var update = fsql.Update<FlowSkip>()
                .Set(a => a.NowNodeType, skip.NowNodeType)
                .Set(a => a.NextNodeType, skip.NextNodeType)
                .Set(a => a.SkipName, skip.SkipName)
                .Set(a => a.SkipType, skip.SkipType)
                .Set(a => a.SkipCondition, skip.SkipCondition)
                .Set(a => a.Coordinate, skip.Coordinate)
                .Set(a => a.UpdateTime, now)
                .Set(a => a.UpdateBy, updateBy)
                .Where(a => a.Id == id);
            if (revive)
            {
                update = update.Set(a => a.DelFlag, "0");
            }

            await update.ExecuteAffrowsAsync(ct);
        }

        if (inserted.Count > 0)
        {
            await fsql.Insert(inserted).ExecuteAffrowsAsync(ct);
        }
    }

    private static FlowNode? TakeNodeMatch(
        Dictionary<string, Queue<FlowNode>> aliveByCode,
        Dictionary<string, Queue<FlowNode>> deletedByCode,
        string nodeCode,
        out bool revive)
    {
        if (aliveByCode.TryGetValue(nodeCode, out var alive) && alive.Count > 0)
        {
            revive = false;
            return alive.Dequeue();
        }

        if (deletedByCode.TryGetValue(nodeCode, out var deleted) && deleted.Count > 0)
        {
            revive = true;
            return deleted.Dequeue();
        }

        revive = false;
        return null;
    }

    private async Task ApplyNodeSoftDeleteAsync(List<long> ids, DateTime now, long? updateBy,
        CancellationToken ct)
    {
        if (ids.Count == 0)
        {
            return;
        }

        await fsql.Update<FlowNode>()
            .Set(a => a.DelFlag, "1")
            .Set(a => a.UpdateTime, now)
            .Set(a => a.UpdateBy, updateBy)
            .Where(a => ids.Contains(a.Id))
            .ExecuteAffrowsAsync(ct);
    }

    private async Task ApplySkipSoftDeleteAsync(List<long> ids, DateTime now, long? updateBy,
        CancellationToken ct)
    {
        if (ids.Count == 0)
        {
            return;
        }

        await fsql.Update<FlowSkip>()
            .Set(a => a.DelFlag, "1")
            .Set(a => a.UpdateTime, now)
            .Set(a => a.UpdateBy, updateBy)
            .Where(a => ids.Contains(a.Id))
            .ExecuteAffrowsAsync(ct);
    }

    private static (string Now, string Next) EdgeKey(string nowNodeCode, string nextNodeCode)
        => (nowNodeCode, nextNodeCode);

    private static bool IsAliveRow(LogicalDeleteEntity row)
        => row.DelFlag == null || row.DelFlag != "1";

    private static bool NodeEquals(FlowNode row, FlowNode node)
        => row.NodeType == node.NodeType
           && string.Equals(row.NodeName, node.NodeName, StringComparison.Ordinal)
           && string.Equals(row.PermissionFlag, node.PermissionFlag, StringComparison.Ordinal)
           && string.Equals(row.NodeRatio, node.NodeRatio, StringComparison.Ordinal)
           && string.Equals(row.Coordinate, node.Coordinate, StringComparison.Ordinal)
           && string.Equals(row.AnyNodeSkip, node.AnyNodeSkip, StringComparison.Ordinal)
           && string.Equals(row.ListenerType, node.ListenerType, StringComparison.Ordinal)
           && string.Equals(row.ListenerPath, node.ListenerPath, StringComparison.Ordinal)
           && string.Equals(row.FormBinding, node.FormBinding, StringComparison.Ordinal)
           && string.Equals(row.Ext, node.Ext, StringComparison.Ordinal)
           && string.Equals(row.EventType, node.EventType, StringComparison.Ordinal)
           && string.Equals(row.EventName, node.EventName, StringComparison.Ordinal)
           && string.Equals(row.AttachedToNodeCode, node.AttachedToNodeCode, StringComparison.Ordinal)
           && string.Equals(row.Interrupting, node.Interrupting, StringComparison.Ordinal);

    private static bool SkipEquals(FlowSkip row, FlowSkip skip)
        => row.NowNodeType == skip.NowNodeType
           && row.NextNodeType == skip.NextNodeType
           && string.Equals(row.SkipName, skip.SkipName, StringComparison.Ordinal)
           && string.Equals(row.SkipType, skip.SkipType, StringComparison.Ordinal)
           && string.Equals(row.SkipCondition, skip.SkipCondition, StringComparison.Ordinal)
           && string.Equals(row.Coordinate, skip.Coordinate, StringComparison.Ordinal);

    /// <summary>定义写入与版本族切换必须在同一事务内，避免校验和写入之间被并发插入</summary>
    private void EnsureTransaction()
    {
        if (!transactionState.IsActive)
        {
            throw new InvalidOperationException("流程定义锁定与写入必须在事务内执行");
        }
    }

    /// <summary>SQLite 不支持行锁；无字段变化的 UPDATE 在事务内取得库级写锁后再执行兼容查询</summary>
    private async Task AcquireSqliteWriteLockAsync(IUpdate<FlowDefinition> update, CancellationToken ct)
    {
        if (fsql.Ado.DataType == DataType.Sqlite)
        {
            await update.SetRaw("update_time = update_time").ExecuteAffrowsAsync(ct);
        }
    }

    /// <summary>引擎表统一"未删除"过滤（del_flag 为 NULL 的历史数据按存在处理）</summary>
    private ISelect<T> Alive<T>() where T : LogicalDeleteEntity
        => fsql.Select<T>().Where(a => a.DelFlag == null || a.DelFlag != "1");
}
