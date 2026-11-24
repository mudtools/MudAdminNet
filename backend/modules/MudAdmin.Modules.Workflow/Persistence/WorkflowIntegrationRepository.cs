using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Persistence;

/// <summary>
/// 集成子系统仓储实现（触发器 / 执行记录 / 连接器）。
/// 事务随工作单元传递；并发收敛点：配置编码唯一（存活行）、执行记录幂等键唯一、定时下次触发时间 CAS。
/// </summary>
public sealed class WorkflowIntegrationRepository(IFreeSql fsql) : IWorkflowIntegrationRepository
{
    private static ISelect<FlowTrigger> LiveTriggers(IFreeSql fsql)
        => fsql.Select<FlowTrigger>().Where(a => a.DelFlag == null || a.DelFlag != "1");

    private static ISelect<FlowConnector> LiveConnectors(IFreeSql fsql)
        => fsql.Select<FlowConnector>().Where(a => a.DelFlag == null || a.DelFlag != "1");

    // ---------------- 触发器 ----------------

    public async Task<FlowTrigger?> GetTriggerAsync(long id, CancellationToken ct = default)
        => await LiveTriggers(fsql).Where(a => a.Id == id).FirstAsync(ct);

    public async Task<FlowTrigger?> GetTriggerByCodeAsync(string code, CancellationToken ct = default)
        => await LiveTriggers(fsql).Where(a => a.Code == code).FirstAsync(ct);

    public async Task<bool> ExistsTriggerCodeAsync(string code, long? excludeId = null,
        CancellationToken ct = default)
    {
        var select = LiveTriggers(fsql).Where(a => a.Code == code);
        if (excludeId.HasValue)
        {
            select = select.Where(a => a.Id != excludeId.Value);
        }
        return await select.AnyAsync(ct);
    }

    public async Task<IReadOnlyList<FlowTrigger>> ListEnabledEventTriggersAsync(string eventName,
        CancellationToken ct = default)
        => await LiveTriggers(fsql)
            .Where(a => a.SourceType == WorkflowTriggerSourceType.Event
                        && a.Enabled == 1
                        && (a.EventKey == null || a.EventKey == "" || a.EventKey == "*" || a.EventKey == eventName))
            .OrderBy(a => a.Id)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<FlowTrigger>> ListDueTimerTriggersAsync(DateTime nowUtc, int limit,
        CancellationToken ct = default)
        => await LiveTriggers(fsql)
            .Where(a => a.SourceType == WorkflowTriggerSourceType.Timer
                        && a.Enabled == 1
                        && (a.NextFireAt == null || a.NextFireAt <= nowUtc))
            .OrderBy(a => a.Id)
            .Limit(Math.Max(1, limit))
            .ToListAsync(ct);

    public async Task<bool> AdvanceTimerAsync(long id, DateTime? expectedNextFireAt, DateTime nextFireAt,
        CancellationToken ct = default)
    {
        var update = fsql.Update<FlowTrigger>()
            .Set(a => a.NextFireAt, nextFireAt)
            .Set(a => a.UpdateTime, DateTime.UtcNow)
            .Where(a => a.Id == id
                        && a.SourceType == WorkflowTriggerSourceType.Timer
                        && a.Enabled == 1
                        && (a.DelFlag == null || a.DelFlag != "1"));
        update = expectedNextFireAt.HasValue
            ? update.Where(a => a.NextFireAt == expectedNextFireAt.Value)
            : update.Where(a => a.NextFireAt == null);
        return await update.ExecuteAffrowsAsync(ct) == 1;
    }

    public async Task AddTriggerAsync(FlowTrigger entity, CancellationToken ct = default)
    {
        await PurgeDeletedTriggerAsync(entity.Code, ct);
        await fsql.Insert(entity).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(entity);
    }

    public async Task<bool> UpdateTriggerAsync(FlowTrigger entity, CancellationToken ct = default)
    {
        var affected = await fsql.Update<FlowTrigger>()
            .Set(a => a.Code, entity.Code)
            .Set(a => a.Name, entity.Name)
            .Set(a => a.SourceType, entity.SourceType)
            .Set(a => a.EventKey, entity.EventKey)
            .Set(a => a.Filter, entity.Filter)
            .Set(a => a.DefinitionId, entity.DefinitionId)
            .Set(a => a.VersionPolicy, entity.VersionPolicy)
            .Set(a => a.DefinitionVersion, entity.DefinitionVersion)
            .Set(a => a.InputMapping, entity.InputMapping)
            .Set(a => a.DedupeKey, entity.DedupeKey)
            .Set(a => a.WebhookSecret, entity.WebhookSecret)
            .Set(a => a.TimerCron, entity.TimerCron)
            .Set(a => a.TimerTimezone, entity.TimerTimezone)
            .Set(a => a.NextFireAt, entity.NextFireAt)
            .Set(a => a.Enabled, entity.Enabled)
            .Set(a => a.Remark, entity.Remark)
            .Where(a => a.Id == entity.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ExecuteAffrowsAsync(ct);

        if (affected == 0)
        {
            return false;
        }

        AggregateEvents.MarkSaved(entity);
        return true;
    }

    public async Task<int> DeleteTriggersAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default)
    {
        var idArray = ids as long[] ?? ids.ToArray();
        if (idArray.Length == 0)
        {
            return 0;
        }

        return await fsql.Update<FlowTrigger>()
            .Set(a => a.DelFlag, "1")
            .Where(a => idArray.Contains(a.Id) && (a.DelFlag == null || a.DelFlag != "1"))
            .ExecuteAffrowsAsync(ct);
    }

    private async Task<int> PurgeDeletedTriggerAsync(string code, CancellationToken ct)
        => await fsql.Delete<FlowTrigger>().DisableGlobalFilter()
            .Where(a => a.Code == code && a.DelFlag == "1")
            .ExecuteAffrowsAsync(ct);

    // ---------------- 执行记录 ----------------

    public async Task<FlowTriggerRecord?> FindRecordAsync(long triggerId, string dedupeKey,
        CancellationToken ct = default)
        => await fsql.Select<FlowTriggerRecord>()
            .Where(a => a.TriggerId == triggerId && a.DedupeKey == dedupeKey)
            .FirstAsync(ct);

    public async Task<FlowTriggerRecord?> GetRecordAsync(long id, CancellationToken ct = default)
        => await fsql.Select<FlowTriggerRecord>().Where(a => a.Id == id).FirstAsync(ct);

    public async Task<(bool Inserted, FlowTriggerRecord? Existing)> TryAddRecordAsync(FlowTriggerRecord record,
        CancellationToken ct = default)
    {
        var existing = await FindRecordAsync(record.TriggerId, record.DedupeKey, ct);
        if (existing is not null)
        {
            return (false, existing);
        }

        try
        {
            await fsql.Insert(record).ExecuteAffrowsAsync(ct);
            return (true, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 并发请求同时通过先查：由 (trigger_id, dedupe_key) 唯一索引收敛，回读已存在记录
            var raced = await FindRecordAsync(record.TriggerId, record.DedupeKey, ct);
            if (raced is not null)
            {
                return (false, raced);
            }
            throw;
        }
    }

    public async Task<bool> UpdateRecordAsync(FlowTriggerRecord record, CancellationToken ct = default)
    {
        var affected = await fsql.Update<FlowTriggerRecord>()
            .Set(a => a.Status, record.Status)
            .Set(a => a.InstanceId, record.InstanceId)
            .Set(a => a.Error, record.Error)
            .Set(a => a.RetryCount, record.RetryCount)
            .Set(a => a.NextRetryAt, record.NextRetryAt)
            .Set(a => a.UpdateTime, DateTime.UtcNow)
            .Where(a => a.Id == record.Id)
            .ExecuteAffrowsAsync(ct);
        return affected == 1;
    }

    public async Task<IReadOnlyList<FlowTriggerRecord>> ListDueRetryRecordsAsync(DateTime nowUtc, int limit,
        CancellationToken ct = default)
        => await fsql.Select<FlowTriggerRecord>()
            .Where(a => a.Status == FlowTriggerRecord.StatusFailed
                        && a.NextRetryAt != null
                        && a.NextRetryAt <= nowUtc)
            .OrderBy(a => a.Id)
            .Limit(Math.Max(1, limit))
            .ToListAsync(ct);

    // ---------------- 连接器 ----------------

    public async Task<FlowConnector?> GetConnectorAsync(long id, CancellationToken ct = default)
        => await LiveConnectors(fsql).Where(a => a.Id == id).FirstAsync(ct);

    public async Task<FlowConnector?> GetConnectorByCodeAsync(string code, CancellationToken ct = default)
        => await LiveConnectors(fsql).Where(a => a.Code == code).FirstAsync(ct);

    public async Task<bool> ExistsConnectorCodeAsync(string code, long? excludeId = null,
        CancellationToken ct = default)
    {
        var select = LiveConnectors(fsql).Where(a => a.Code == code);
        if (excludeId.HasValue)
        {
            select = select.Where(a => a.Id != excludeId.Value);
        }
        return await select.AnyAsync(ct);
    }

    public async Task AddConnectorAsync(FlowConnector entity, CancellationToken ct = default)
    {
        await fsql.Delete<FlowConnector>().DisableGlobalFilter()
            .Where(a => a.Code == entity.Code && a.DelFlag == "1")
            .ExecuteAffrowsAsync(ct);
        await fsql.Insert(entity).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(entity);
    }

    public async Task<bool> UpdateConnectorAsync(FlowConnector entity, CancellationToken ct = default)
    {
        var affected = await fsql.Update<FlowConnector>()
            .Set(a => a.Code, entity.Code)
            .Set(a => a.Name, entity.Name)
            .Set(a => a.BaseUrl, entity.BaseUrl)
            .Set(a => a.Method, entity.Method)
            .Set(a => a.Headers, entity.Headers)
            .Set(a => a.TimeoutMs, entity.TimeoutMs)
            .Set(a => a.RetryCount, entity.RetryCount)
            .Set(a => a.CredentialType, entity.CredentialType)
            .Set(a => a.CredentialSecret, entity.CredentialSecret)
            .Set(a => a.Signature, entity.Signature)
            .Set(a => a.Enabled, entity.Enabled)
            .Set(a => a.Remark, entity.Remark)
            .Where(a => a.Id == entity.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ExecuteAffrowsAsync(ct);

        if (affected == 0)
        {
            return false;
        }

        AggregateEvents.MarkSaved(entity);
        return true;
    }

    public async Task<int> DeleteConnectorsAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default)
    {
        var idArray = ids as long[] ?? ids.ToArray();
        if (idArray.Length == 0)
        {
            return 0;
        }

        return await fsql.Update<FlowConnector>()
            .Set(a => a.DelFlag, "1")
            .Where(a => idArray.Contains(a.Id) && (a.DelFlag == null || a.DelFlag != "1"))
            .ExecuteAffrowsAsync(ct);
    }
}
