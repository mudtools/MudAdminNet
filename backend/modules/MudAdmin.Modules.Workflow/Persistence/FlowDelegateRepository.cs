using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Persistence;

/// <summary>委托代理仓储实现；事务随工作单元传递，生效映射按时间窗与范围在内存收敛</summary>
public sealed class FlowDelegateRepository(IFreeSql fsql, TimeProvider timeProvider,
    ITransactionState transactionState) : IFlowDelegateRepository
{
    private static ISelect<FlowDelegation> LiveDelegates(IFreeSql fsql)
        => fsql.Select<FlowDelegation>().Where(a => a.DelFlag == null || a.DelFlag != "1");

    public async Task<FlowDelegation?> GetAsync(long id, CancellationToken ct = default)
        => await LiveDelegates(fsql).Where(a => a.Id == id).FirstAsync(ct);

    public async Task<bool> OverlapsAsync(long delegatorId, DateTime startAt, DateTime endAt, long? excludeId = null,
        CancellationToken ct = default)
    {
        var select = LiveDelegates(fsql)
            .Where(a => a.DelegatorId == delegatorId && a.Enabled == 1)
            .Where(a => a.StartAt < endAt && a.EndAt > startAt);
        if (excludeId.HasValue)
        {
            select = select.Where(a => a.Id != excludeId.Value);
        }
        return await select.AnyAsync(ct);
    }

    public async Task AcquireDelegatorLockAsync(long delegatorId, CancellationToken ct = default)
    {
        if (!transactionState.IsActive)
        {
            throw new InvalidOperationException("委托写入必须在事务内执行，才能串行化时间窗校验");
        }

        // 原子 Upsert 同时解决首次并发插入互斥行的问题；IF NOTHING 避免 PostgreSQL 唯一键冲突中止事务。
        await fsql.InsertOrUpdate<FlowDelegateLock>()
            .SetSource(new FlowDelegateLock { DelegatorId = delegatorId })
            .IfExistsDoNothing()
            .ExecuteAffrowsAsync(ct);
        // MySQL/PostgreSQL/SQL Server/Oracle 排他锁；SQLite 由上面的 INSERT OR IGNORE 写语句取得库级写锁。
        await fsql.Select<FlowDelegateLock>()
            .Where(a => a.DelegatorId == delegatorId)
            .ForUpdate()
            .FirstAsync(ct);
    }

    public async Task<bool> CategoryExistsAsync(long categoryId, CancellationToken ct = default)
        => await fsql.Select<FlowCategory>()
            .Where(a => a.CategoryId == categoryId && (a.DelFlag == null || a.DelFlag != "1"))
            .AnyAsync(ct);

    public async Task<bool> DefinitionExistsAsync(long definitionId, CancellationToken ct = default)
        => await fsql.Select<FlowDefinition>()
            .Where(a => a.Id == definitionId && (a.DelFlag == null || a.DelFlag != "1"))
            .AnyAsync(ct);

    public async Task AddAsync(FlowDelegation entity, CancellationToken ct = default)
    {
        await fsql.Insert(entity).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(entity);
    }

    public async Task<bool> UpdateIfOwnedAsync(FlowDelegation entity, long expectedDelegatorId, long? ownerId,
        CancellationToken ct = default)
    {
        var updateTime = timeProvider.GetUtcNow().UtcDateTime;
        var update = fsql.Update<FlowDelegation>()
            .Set(a => a.DelegatorId, entity.DelegatorId)
            .Set(a => a.DelegateId, entity.DelegateId)
            .Set(a => a.ScopeType, entity.ScopeType)
            .Set(a => a.ScopeId, entity.ScopeId)
            .Set(a => a.StartAt, entity.StartAt)
            .Set(a => a.EndAt, entity.EndAt)
            .Set(a => a.Enabled, entity.Enabled)
            .Set(a => a.Remark, entity.Remark)
            .Set(a => a.UpdateTime, updateTime)
            .Where(a => a.Id == entity.Id
                        && a.DelegatorId == expectedDelegatorId
                        && a.UpdateTime == entity.UpdateTime
                        && (a.DelFlag == null || a.DelFlag != "1"));
        if (ownerId is { } currentOwner)
        {
            update = update.Where(a => a.DelegatorId == currentOwner);
        }

        var affected = await update.ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            return false;
        }

        entity.UpdateTime = updateTime;
        AggregateEvents.MarkSaved(entity);
        return true;
    }

    public async Task<int> DeleteIfOwnedAsync(IReadOnlyCollection<long> ids, long? ownerId,
        CancellationToken ct = default)
    {
        var idArray = ids as long[] ?? ids.ToArray();
        if (idArray.Length == 0)
        {
            return 0;
        }

        var update = fsql.Update<FlowDelegation>()
            .Set(a => a.DelFlag, "1")
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Where(a => idArray.Contains(a.Id) && (a.DelFlag == null || a.DelFlag != "1"));
        if (ownerId is { } currentOwner)
        {
            update = update.Where(a => a.DelegatorId == currentOwner);
        }
        return await update.ExecuteAffrowsAsync(ct);
    }

    public async Task<IReadOnlyDictionary<long, long>> GetActiveMappingsAsync(IReadOnlyCollection<long> delegatorIds,
        long definitionId, long? categoryId, DateTime nowUtc, CancellationToken ct = default)
    {
        var ids = delegatorIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return new Dictionary<long, long>();
        }

        var rows = await LiveDelegates(fsql)
            .Where(a => ids.Contains(a.DelegatorId) && a.Enabled == 1)
            .Where(a => a.StartAt <= nowUtc && a.EndAt > nowUtc)
            .ToListAsync(ct);
        if (rows.Count == 0)
        {
            return new Dictionary<long, long>();
        }

        var mappings = new Dictionary<long, long>();
        foreach (var group in rows.GroupBy(a => a.DelegatorId))
        {
            var chosen = group
                .Where(a => a.ScopeType switch
                {
                    WorkflowDelegateScope.All => true,
                    WorkflowDelegateScope.Category => categoryId.HasValue && a.ScopeId == categoryId,
                    WorkflowDelegateScope.Definition => a.ScopeId == definitionId,
                    _ => false
                })
                .OrderByDescending(a => ScopeRank(a.ScopeType))
                .ThenByDescending(a => a.StartAt)
                .ThenByDescending(a => a.Id)
                .FirstOrDefault();
            if (chosen is not null)
            {
                mappings[group.Key] = chosen.DelegateId;
            }
        }
        return mappings;
    }

    private static int ScopeRank(string scopeType) => scopeType switch
    {
        WorkflowDelegateScope.Definition => 3,
        WorkflowDelegateScope.Category => 2,
        _ => 1
    };
}
