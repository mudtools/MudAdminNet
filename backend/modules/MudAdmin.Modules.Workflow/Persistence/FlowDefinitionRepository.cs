using MudAdmin.SharedKernel.Domain;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Persistence;

/// <summary>
/// 流程定义仓储实现（对应源 warm-flow WarmDao 系列）。
/// 引擎表不挂 MudAdmin 的 del_flag 全局过滤器（它们不继承 LogicalDeleteEntity），
/// 因此所有读写显式过滤 del_flag（等价 warm-flow 的 @TableLogic 语义）。
/// </summary>
public sealed class FlowDefinitionRepository(IFreeSql fsql, TimeProvider timeProvider) : IFlowDefinitionRepository
{
    public async Task<FlowDefinition?> GetAsync(long id, CancellationToken ct = default)
        => await Alive<FlowDefinition>().Where(a => a.Id == id).FirstAsync(ct);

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

        // FlowHisTask 无 create_by/update_by，故不继承 WarmFlowEntity：此处显式过滤 del_flag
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
        var affected = await fsql.Update<FlowDefinition>()
            .Set(a => a.FlowCode, definition.FlowCode)
            .Set(a => a.FlowName, definition.FlowName)
            .Set(a => a.ModelValue, definition.ModelValue)
            .Set(a => a.Category, definition.Category)
            .Set(a => a.Version, definition.Version)
            .Set(a => a.IsPublish, definition.IsPublish)
            .Set(a => a.FormCustom, definition.FormCustom)
            .Set(a => a.FormPath, definition.FormPath)
            .Set(a => a.ActivityStatus, definition.ActivityStatus)
            .Set(a => a.ListenerType, definition.ListenerType)
            .Set(a => a.ListenerPath, definition.ListenerPath)
            .Set(a => a.Ext, definition.Ext)
            .Set(a => a.DefConfig, definition.DefConfig)
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Where(a => a.Id == definition.Id)
            .ExecuteAffrowsAsync(ct);

        if (affected == 0)
        {
            return false;
        }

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
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Where(a => idArray.Contains(a.Id))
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

    public async Task<int> RebindFormIdAsync(IReadOnlyCollection<long> definitionIds, string oldFormPath,
        string newFormPath, CancellationToken ct = default)
    {
        var idArray = definitionIds as long[] ?? definitionIds.ToArray();
        if (idArray.Length == 0 || string.Equals(oldFormPath, newFormPath, StringComparison.Ordinal))
        {
            return 0;
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var affected = await fsql.Update<FlowDefinition>()
            .Set(a => a.FormPath, newFormPath)
            .Set(a => a.UpdateTime, now)
            .Where(a => idArray.Contains(a.Id)
                        && a.FormCustom == WorkflowFormRules.FormCustomY
                        && a.FormPath == oldFormPath
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ExecuteAffrowsAsync(ct);

        // 只改显式绑定库内表单的节点；FormCustom=N（业务路由）与继承节点保持原状
        affected += await fsql.Update<FlowNode>()
            .Set(a => a.FormPath, newFormPath)
            .Set(a => a.UpdateTime, now)
            .Where(a => idArray.Contains(a.DefinitionId)
                        && a.FormCustom == WorkflowFormRules.FormCustomY
                        && a.FormPath == oldFormPath
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ExecuteAffrowsAsync(ct);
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

    /// <summary>引擎表统一"未删除"过滤（del_flag 为 NULL 的历史数据按存在处理）</summary>
    private ISelect<T> Alive<T>() where T : LogicalDeleteEntity
        => fsql.Select<T>().Where(a => a.DelFlag == null || a.DelFlag != "1");
}
