using Microsoft.Extensions.Options;

using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.Workflow.Persistence;

/// <summary>触发器执行记录与事件投递持久化（幂等键唯一、抢占式领取、到点重试）。</summary>
public sealed partial class WorkflowIntegrationRepository
{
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

}
