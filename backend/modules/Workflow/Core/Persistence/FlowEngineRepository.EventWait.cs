using System.Data.Common;

using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Persistence;

// 仓储分块：事件等待行的排期扫描、租约抢占与状态更新。
public sealed partial class FlowEngineRepository
{
    public async Task AddEventWaitAsync(FlowEventWait wait, CancellationToken ct = default)
        => await fsql.Insert(wait).ExecuteAffrowsAsync(ct);

    public async Task<FlowEventWait?> GetEventWaitAsync(long id, CancellationToken ct = default)
        => await fsql.Select<FlowEventWait>()
            .Where(a => a.Id == id && (a.DelFlag == null || a.DelFlag != "1"))
            .FirstAsync(ct);

    public async Task<IReadOnlyList<FlowEventWait>> GetDueEventWaitsAsync(DateTime now, int limit,
        CancellationToken ct = default)
        => await fsql.Select<FlowEventWait>()
            .Where(a => (a.DelFlag == null || a.DelFlag != "1")
                        && ((a.Status == WorkflowEventWaitStatus.Waiting
                             && (a.EventType == WorkflowEventType.TimerCatch
                                 || a.EventType == WorkflowEventType.TimerStart
                                 || a.EventType == WorkflowEventType.TimerBoundary
                                 || a.EventType == WorkflowEventType.TimerTask)
                             && a.NextTriggerAt != null
                             && a.NextTriggerAt <= now)
                            // 失败重试：pending 的 RETRY 行到点后重新参与扫描
                            || (a.Status == WorkflowEventWaitStatus.Retry
                                && a.RetryAt != null
                                && a.RetryAt <= now)))
            .OrderBy(a => a.NextTriggerAt)
            .Take(limit)
            .ToListAsync(ct);

    public async Task<int> CancelStartWaitsAsync(long definitionId, CancellationToken ct = default)
        => await fsql.Update<FlowEventWait>()
            .Set(a => a.Status, WorkflowEventWaitStatus.Cancelled)
            .Set(a => a.NextTriggerAt, (DateTime?)null)
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Where(a => a.DefinitionId == definitionId
                        && (a.EventType == WorkflowEventType.TimerStart
                            || a.EventType == WorkflowEventType.MessageStart)
                        && a.Status == WorkflowEventWaitStatus.Waiting
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ExecuteAffrowsAsync(ct);

    public async Task<IReadOnlyList<FlowEventWait>> GetEventWaitsByInstanceAsync(long instanceId,
        CancellationToken ct = default)
        => await fsql.Select<FlowEventWait>()
            .Where(a => a.InstanceId == instanceId && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderBy(a => a.Id)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<FlowEventWait>> GetMessageWaitsAsync(long instanceId, string eventName,
        CancellationToken ct = default)
        => await fsql.Select<FlowEventWait>()
            .Where(a => (a.DelFlag == null || a.DelFlag != "1")
                        && a.InstanceId == instanceId
                        && (a.EventType == WorkflowEventType.MessageCatch
                            || a.EventType == WorkflowEventType.MessageBoundary)
                        && a.EventName == eventName
                        && a.Status == WorkflowEventWaitStatus.Waiting)
            .OrderBy(a => a.Id)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<FlowEventWait>> GetMessageStartWaitsAsync(string eventName,
        CancellationToken ct = default)
        => await fsql.Select<FlowEventWait>()
            .Where(a => (a.DelFlag == null || a.DelFlag != "1")
                        && a.EventType == WorkflowEventType.MessageStart
                        && a.EventName == eventName
                        && a.InstanceId == null
                        && a.Status == WorkflowEventWaitStatus.Waiting)
            .OrderBy(a => a.Id)
            .ToListAsync(ct);

    public async Task<int> CancelBoundaryWaitsAsync(IReadOnlyCollection<long> attachedTaskIds,
        CancellationToken ct = default)
    {
        var idArray = attachedTaskIds as long[] ?? [.. attachedTaskIds];
        if (idArray.Length == 0)
        {
            return 0;
        }

        return await fsql.Update<FlowEventWait>()
            .Set(a => a.Status, WorkflowEventWaitStatus.Cancelled)
            .Set(a => a.NextTriggerAt, (DateTime?)null)
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Where(a => a.AttachedTaskId != null
                        && idArray.Contains(a.AttachedTaskId.Value)
                        && (a.EventType == WorkflowEventType.TimerBoundary
                            || a.EventType == WorkflowEventType.MessageBoundary
                            // 任务超时随待办关闭一并取消（含自动审批时自身触发路径）
                            || a.EventType == WorkflowEventType.TimerTask)
                        && a.Status == WorkflowEventWaitStatus.Waiting
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ExecuteAffrowsAsync(ct);
    }

    public async Task<bool> UpdateEventWaitAsync(FlowEventWait wait, CancellationToken ct = default)
    {
        var affected = await fsql.Update<FlowEventWait>()
            .Set(a => a.Status, wait.Status)
            .Set(a => a.NextTriggerAt, wait.NextTriggerAt)
            .Set(a => a.RepeatCount, wait.RepeatCount)
            .Set(a => a.MaxRetryCount, wait.MaxRetryCount)
            .Set(a => a.RetryCount, wait.RetryCount)
            .Set(a => a.RetryAt, wait.RetryAt)
            .Set(a => a.Payload, wait.Payload)
            .Set(a => a.LastError, wait.LastError)
            .Set(a => a.LockOwner, wait.LockOwner)
            .Set(a => a.LockUntil, wait.LockUntil)
            .Set(a => a.Version, (wait.Version ?? 1) + 1)
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Where(a => a.Id == wait.Id
                        && a.Version == wait.Version
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            throw new ConcurrencyConflictException("事件等待记录已被其他执行方处理，请勿重复提交");
        }

        wait.Version = (wait.Version ?? 1) + 1;
        return true;
    }

    public async Task<bool> TryLockEventWaitAsync(long eventWaitId, string lockOwner, DateTime lockUntil,
        CancellationToken ct = default)
    {
        var waiting = WorkflowEventWaitStatus.Waiting;
        var retry = WorkflowEventWaitStatus.Retry;
        var running = WorkflowEventWaitStatus.Running;
        var affected = await fsql.Update<FlowEventWait>()
            .Set(a => a.Status, running)
            .Set(a => a.LockOwner, lockOwner)
            .Set(a => a.LockUntil, lockUntil)
            .SetRaw("version = version + 1")
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Where(a => a.Id == eventWaitId
                        && (a.DelFlag == null || a.DelFlag != "1")
                        && (a.Status == waiting || a.Status == retry))
            .ExecuteAffrowsAsync(ct);
        return affected > 0;
    }

    public async Task<int> ReleaseExpiredEventLocksAsync(DateTime now, CancellationToken ct = default)
    {
        var running = WorkflowEventWaitStatus.Running;
        var waiting = WorkflowEventWaitStatus.Waiting;
        return await fsql.Update<FlowEventWait>()
            .Set(a => a.Status, waiting)
            .Set(a => a.LockOwner, (string?)null)
            .Set(a => a.LockUntil, (DateTime?)null)
            .SetRaw("version = version + 1")
            .Set(a => a.UpdateTime, now)
            .Where(a => a.Status == running
                        && a.LockUntil != null
                        && a.LockUntil < now)
            .ExecuteAffrowsAsync(ct);
    }

    public async Task<int> CountEventWaitsAsync(string status, CancellationToken ct = default)
        => (int)await fsql.Select<FlowEventWait>()
            .Where(a => a.Status == status && (a.DelFlag == null || a.DelFlag != "1"))
            .CountAsync(ct);

    public async Task<FlowTask?> GetTaskByNodeAsync(long instanceId, string nodeCode, CancellationToken ct = default)
        => await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == instanceId
                        && a.NodeCode == nodeCode
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderByDescending(a => a.Id)
            .FirstAsync(ct);
}
