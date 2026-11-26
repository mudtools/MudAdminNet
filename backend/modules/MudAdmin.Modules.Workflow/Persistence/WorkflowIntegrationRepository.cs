using Microsoft.Extensions.Options;

using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.Workflow.Persistence;

/// <summary>
/// 集成子系统仓储实现（触发器 / 执行记录 / 连接器）。
/// 事务随工作单元传递；并发收敛点：配置编码唯一（存活行）、执行记录幂等键唯一、定时下次触发时间 CAS。
/// </summary>
public sealed class WorkflowIntegrationRepository(
    IFreeSql fsql,
    IOptions<EncryptionOptions> encryptionOptions) : IWorkflowIntegrationRepository
{
    private const int MaxCleanupBatchSize = 500;

    private readonly EncryptionOptions _encryption = encryptionOptions.Value;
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
        if (entity.SourceType == WorkflowTriggerSourceType.Webhook)
        {
            EnsureSecretEncryption();
        }
        await PurgeDeletedTriggerAsync(entity.Code, ct);
        await fsql.Insert(entity).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(entity);
    }

    public async Task<bool> UpdateTriggerAsync(FlowTrigger entity, CancellationToken ct = default)
    {
        if (entity.SourceType == WorkflowTriggerSourceType.Webhook)
        {
            EnsureSecretEncryption();
        }
        // SetSource 才会经过 AuditValue → [EncryptField]；逐列 Set 会把密钥明文写回。
        var affected = await fsql.Update<FlowTrigger>()
            .SetSource(entity)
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

    private void EnsureSecretEncryption()
    {
        if (!_encryption.Enabled)
        {
            throw new DomainException("保存 Webhook/连接器密钥前必须开启 Encryption:Enabled");
        }
        if (!_encryption.HasValidAesPassword)
        {
            throw new DomainException("保存 Webhook/连接器密钥前必须配置 UTF-8 长度为 16/24/32 的 Encryption:Password");
        }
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
        // 时间由调用方按 TimeProvider 写入；领域实体不再默认取当前时间，落库前显式拒绝空时间。
        EnsureTimestamps(record.CreateTime, record.UpdateTime);
        var existing = await FindRecordAsync(record.TriggerId, record.DedupeKey, ct);
        if (existing is not null)
        {
            return (false, existing);
        }

        // 由数据库原子忽略唯一冲突；不能捕获所有异常后继续 SELECT，PostgreSQL 唯一冲突会中止当前事务。
        var affected = await fsql.InsertOrUpdate<FlowTriggerRecord>()
            .SetSource(record)
            .IfExistsDoNothing()
            .ExecuteAffrowsAsync(ct);
        if (affected == 1)
        {
            return (true, null);
        }

        var raced = await FindRecordAsync(record.TriggerId, record.DedupeKey, ct);
        return raced is not null
            ? (false, raced)
            : throw new DomainException("触发器执行记录写入冲突，且未找到对应幂等记录");
    }

    public async Task<bool> UpdateRecordAsync(FlowTriggerRecord record, CancellationToken ct = default)
    {
        var affected = await fsql.Update<FlowTriggerRecord>()
            .Set(a => a.Status, record.Status)
            .Set(a => a.InstanceId, record.InstanceId)
            .Set(a => a.Error, record.Error)
            .Set(a => a.RetryCount, record.RetryCount)
            .Set(a => a.NextRetryAt, record.NextRetryAt)
            .Set(a => a.Context, record.Context)
            .Set(a => a.LockOwner, record.LockOwner)
            .Set(a => a.LockUntil, record.LockUntil)
            .Set(a => a.LastAttemptAt, record.LastAttemptAt)
            .Set(a => a.UpdateTime, DateTime.UtcNow)
            .Where(a => a.Id == record.Id)
            .ExecuteAffrowsAsync(ct);
        return affected == 1;
    }

    public async Task<bool> TryClaimRecordAsync(long id, string lockOwner, DateTime lockUntil, DateTime nowUtc,
        CancellationToken ct = default)
    {
        var affected = await fsql.Update<FlowTriggerRecord>()
            .Set(a => a.LockOwner, lockOwner)
            .Set(a => a.LockUntil, lockUntil)
            .Set(a => a.LastAttemptAt, nowUtc)
            .Set(a => a.UpdateTime, nowUtc)
            .Where(a => a.Id == id
                        && (a.Status == FlowTriggerRecord.StatusPending
                            || (a.Status == FlowTriggerRecord.StatusFailed
                                && a.NextRetryAt != null && a.NextRetryAt <= nowUtc))
                        && (a.LockUntil == null || a.LockUntil <= nowUtc))
            .ExecuteAffrowsAsync(ct);
        return affected == 1;
    }

    public async Task<bool> UpdateClaimedRecordAsync(FlowTriggerRecord record, string lockOwner,
        CancellationToken ct = default)
    {
        var affected = await fsql.Update<FlowTriggerRecord>()
            .Set(a => a.Status, record.Status)
            .Set(a => a.InstanceId, record.InstanceId)
            .Set(a => a.Error, record.Error)
            .Set(a => a.RetryCount, record.RetryCount)
            .Set(a => a.NextRetryAt, record.NextRetryAt)
            .Set(a => a.Context, record.Context)
            .Set(a => a.LockOwner, record.LockOwner)
            .Set(a => a.LockUntil, record.LockUntil)
            .Set(a => a.LastAttemptAt, record.LastAttemptAt)
            .Set(a => a.UpdateTime, record.UpdateTime)
            .Where(a => a.Id == record.Id && a.LockOwner == lockOwner)
            .ExecuteAffrowsAsync(ct);
        return affected == 1;
    }

    public async Task<IReadOnlyList<FlowTriggerRecord>> ListDueRetryRecordsAsync(DateTime nowUtc, int limit,
        CancellationToken ct = default)
        => await fsql.Select<FlowTriggerRecord>()
            .Where(a => (a.Status == FlowTriggerRecord.StatusPending
                         || (a.Status == FlowTriggerRecord.StatusFailed
                             && a.NextRetryAt != null && a.NextRetryAt <= nowUtc))
                        && (a.LockUntil == null || a.LockUntil <= nowUtc))
            .OrderBy(a => a.Id)
            .Limit(Math.Max(1, limit))
            .ToListAsync(ct);

    // ---------------- EVENT 持久化投递 ----------------

    public async Task<(bool Inserted, FlowTriggerDelivery? Existing)> TryAddDeliveryAsync(
        FlowTriggerDelivery delivery, CancellationToken ct = default)
    {
        EnsureTimestamps(delivery.CreateTime, delivery.UpdateTime);
        var existing = await fsql.Select<FlowTriggerDelivery>()
            .Where(a => a.OutboxId == delivery.OutboxId && a.TriggerId == delivery.TriggerId)
            .FirstAsync(ct);
        if (existing is not null)
        {
            return (false, existing);
        }

        // 与执行记录相同，使用数据库原子冲突忽略，避免唯一冲突中止事务后再回查。
        var affected = await fsql.InsertOrUpdate<FlowTriggerDelivery>()
            .SetSource(delivery)
            .IfExistsDoNothing()
            .ExecuteAffrowsAsync(ct);
        if (affected == 1)
        {
            return (true, null);
        }

        var raced = await fsql.Select<FlowTriggerDelivery>()
            .Where(a => a.OutboxId == delivery.OutboxId && a.TriggerId == delivery.TriggerId)
            .FirstAsync(ct);
        return raced is not null
            ? (false, raced)
            : throw new DomainException("事件持久化投递写入冲突，且未找到对应投递记录");
    }

    public async Task<IReadOnlyList<FlowTriggerDelivery>> ListDueDeliveriesAsync(DateTime nowUtc, int limit,
        CancellationToken ct = default)
        => await fsql.Select<FlowTriggerDelivery>()
            .Where(a => a.Status == FlowTriggerDelivery.StatusPending
                        && (a.NextRetryAt == null || a.NextRetryAt <= nowUtc)
                        && (a.LockUntil == null || a.LockUntil <= nowUtc))
            .OrderBy(a => a.Id)
            .Limit(Math.Max(1, limit))
            .ToListAsync(ct);

    public async Task<FlowTriggerDelivery?> GetDeliveryAsync(long id, CancellationToken ct = default)
        => await fsql.Select<FlowTriggerDelivery>().Where(a => a.Id == id).FirstAsync(ct);

    public async Task<bool> TryClaimDeliveryAsync(long id, string lockOwner, DateTime lockUntil, DateTime nowUtc,
        CancellationToken ct = default)
    {
        var affected = await fsql.Update<FlowTriggerDelivery>()
            .Set(a => a.LockOwner, lockOwner)
            .Set(a => a.LockUntil, lockUntil)
            .Set(a => a.UpdateTime, nowUtc)
            .Where(a => a.Id == id && a.Status == FlowTriggerDelivery.StatusPending
                        && (a.NextRetryAt == null || a.NextRetryAt <= nowUtc)
                        && (a.LockUntil == null || a.LockUntil <= nowUtc))
            .ExecuteAffrowsAsync(ct);
        return affected == 1;
    }

    public async Task<bool> UpdateClaimedDeliveryAsync(FlowTriggerDelivery delivery, string lockOwner,
        CancellationToken ct = default)
    {
        var affected = await fsql.Update<FlowTriggerDelivery>()
            .Set(a => a.Status, delivery.Status)
            .Set(a => a.RecordId, delivery.RecordId)
            .Set(a => a.RetryCount, delivery.RetryCount)
            .Set(a => a.NextRetryAt, delivery.NextRetryAt)
            .Set(a => a.LockOwner, delivery.LockOwner)
            .Set(a => a.LockUntil, delivery.LockUntil)
            .Set(a => a.LastError, delivery.LastError)
            .Set(a => a.UpdateTime, delivery.UpdateTime)
            .Where(a => a.Id == delivery.Id && a.LockOwner == lockOwner)
            .ExecuteAffrowsAsync(ct);
        return affected == 1;
    }

    public async Task<int> CleanupTriggerRecordsAsync(DateTime cutoffUtc, int batchSize,
        CancellationToken ct = default)
    {
        EnsureCleanupBatchSize(batchSize);
        var nowUtc = DateTime.UtcNow;
        var ids = await fsql.Select<FlowTriggerRecord>()
            .Where(a => a.CreateTime < cutoffUtc
                        && (a.Status == FlowTriggerRecord.StatusSuccess
                            || a.Status == FlowTriggerRecord.StatusIgnored
                            || (a.Status == FlowTriggerRecord.StatusFailed
                                && a.NextRetryAt == null
                                && (a.LockUntil == null || a.LockUntil <= nowUtc))))
            .OrderBy(a => a.Id)
            .Limit(batchSize)
            .ToListAsync(a => a.Id, ct);
        return ids.Count == 0 ? 0 : await fsql.Delete<FlowTriggerRecord>()
            .Where(a => ids.Contains(a.Id)
                        && a.CreateTime < cutoffUtc
                        && (a.Status == FlowTriggerRecord.StatusSuccess
                            || a.Status == FlowTriggerRecord.StatusIgnored
                            || (a.Status == FlowTriggerRecord.StatusFailed
                                && a.NextRetryAt == null
                                && (a.LockUntil == null || a.LockUntil <= nowUtc))))
            .ExecuteAffrowsAsync(ct);
    }

    public async Task<int> CleanupTriggerDeliveriesAsync(DateTime cutoffUtc, int batchSize,
        CancellationToken ct = default)
    {
        EnsureCleanupBatchSize(batchSize);
        var nowUtc = DateTime.UtcNow;
        var ids = await fsql.Select<FlowTriggerDelivery>()
            .Where(a => a.CreateTime < cutoffUtc
                        && (a.Status == FlowTriggerDelivery.StatusSuccess
                            || (a.Status == FlowTriggerDelivery.StatusFailed
                                && a.NextRetryAt == null
                                && (a.LockUntil == null || a.LockUntil <= nowUtc))))
            .OrderBy(a => a.Id)
            .Limit(batchSize)
            .ToListAsync(a => a.Id, ct);
        return ids.Count == 0 ? 0 : await fsql.Delete<FlowTriggerDelivery>()
            .Where(a => ids.Contains(a.Id)
                        && a.CreateTime < cutoffUtc
                        && (a.Status == FlowTriggerDelivery.StatusSuccess
                            || (a.Status == FlowTriggerDelivery.StatusFailed
                                && a.NextRetryAt == null
                                && (a.LockUntil == null || a.LockUntil <= nowUtc))))
            .ExecuteAffrowsAsync(ct);
    }

    private static void EnsureCleanupBatchSize(int batchSize)
    {
        if (batchSize is < 1 or > MaxCleanupBatchSize)
        {
            throw new DomainException($"工作流历史清理批次大小必须为 1~{MaxCleanupBatchSize}");
        }
    }

    public async Task<int> CleanupEventWaitsAsync(DateTime cutoffUtc, int batchSize,
        CancellationToken ct = default)
    {
        EnsureCleanupBatchSize(batchSize);
        var ids = await fsql.Select<FlowEventWait>()
            .Where(a => a.UpdateTime < cutoffUtc
                        && (a.Status == WorkflowEventWaitStatus.Cancelled
                            || a.Status == WorkflowEventWaitStatus.Dead))
            .OrderBy(a => a.Id)
            .Limit(batchSize)
            .ToListAsync(a => a.Id, ct);
        return ids.Count == 0 ? 0 : await fsql.Delete<FlowEventWait>()
            .Where(a => ids.Contains(a.Id)
                        && a.UpdateTime < cutoffUtc
                        && (a.Status == WorkflowEventWaitStatus.Cancelled
                            || a.Status == WorkflowEventWaitStatus.Dead))
            .ExecuteAffrowsAsync(ct);
    }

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
        if (entity.CredentialType != WorkflowConnectorCredentialType.None
            || !string.IsNullOrWhiteSpace(entity.CredentialSecret))
        {
            EnsureSecretEncryption();
        }
        await fsql.Delete<FlowConnector>().DisableGlobalFilter()
            .Where(a => a.Code == entity.Code && a.DelFlag == "1")
            .ExecuteAffrowsAsync(ct);
        await fsql.Insert(entity).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(entity);
    }

    public async Task<bool> UpdateConnectorAsync(FlowConnector entity, CancellationToken ct = default)
    {
        if (entity.CredentialType != WorkflowConnectorCredentialType.None
            || !string.IsNullOrWhiteSpace(entity.CredentialSecret))
        {
            EnsureSecretEncryption();
        }
        // 凭据 Secret 标记了字段级 AES，必须经 SetSource/AuditValue 写入。
        var affected = await fsql.Update<FlowConnector>()
            .SetSource(entity)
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

    /// <summary>
    /// 触发器记录/投递行的创建与更新时间不变量。
    /// <see cref="FlowTriggerRecord"/> / <see cref="FlowTriggerDelivery"/> 继承 <c>EntityBase</c>（无审计列，不走
    /// <c>AuditAop</c>），时间必须由调用方按 <c>TimeProvider</c> 显式写入；此处兜住漏填，避免落库 0001-01-01。
    /// </summary>
    private static void EnsureTimestamps(DateTime createTime, DateTime updateTime)
    {
        if (createTime == default || updateTime == default)
        {
            throw new DomainException("流程触发器记录缺少创建/更新时间");
        }
    }
}
