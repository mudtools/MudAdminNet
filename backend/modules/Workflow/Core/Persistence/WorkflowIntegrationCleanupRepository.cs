using Microsoft.Extensions.Options;

using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.Workflow.Persistence;

/// <summary>集成子系统历史数据清理（触发器记录/投递行、事件等待行）。</summary>
public sealed partial class WorkflowIntegrationRepository
{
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

}
