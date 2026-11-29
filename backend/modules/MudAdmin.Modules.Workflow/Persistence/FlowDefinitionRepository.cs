using MudAdmin.SharedKernel.Domain;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Persistence;

/// <summary>
/// 流程定义仓储实现（对应源 warm-flow WarmDao 系列）。
/// 引擎表不挂 MudAdmin 的 del_flag 全局过滤器（它们不继承 LogicalDeleteEntity），
/// 因此所有读写显式过滤 del_flag（等价 warm-flow 的 @TableLogic 语义）。
/// </summary>
public sealed class FlowDefinitionRepository(IFreeSql fsql, TimeProvider timeProvider,
    ITransactionState transactionState) : IFlowDefinitionRepository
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
                .Where(a => a.Id == node.Id && (a.DelFlag == null || a.DelFlag != "1"))
                .ExecuteAffrowsAsync(ct);
        }
        return affected;
    }

    public async Task<int> DeleteNodesAsync(long definitionId, CancellationToken ct = default)
        => await fsql.Update<FlowNode>()
            .Set(a => a.DelFlag, "1")
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Where(a => a.DefinitionId == definitionId)
            .ExecuteAffrowsAsync(ct);

    public async Task<int> DeleteSkipsAsync(long definitionId, CancellationToken ct = default)
        => await fsql.Update<FlowSkip>()
            .Set(a => a.DelFlag, "1")
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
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
            .Where(a => idArray.Contains(a.Id))
            .ExecuteAffrowsAsync(ct);
    }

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
