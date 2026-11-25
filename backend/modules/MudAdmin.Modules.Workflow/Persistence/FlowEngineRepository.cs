using System.Data.Common;

using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Persistence;

/// <summary>
/// 流程引擎运行时仓储实现（对应源 warm-flow InsService/TaskService/UserService/HisTaskService 的 DAO 部分）。
/// 引擎表实体继承 <see cref="LogicalDeleteEntity"/>，查询已由 del_flag 全局过滤器排除已删行；
/// 这里的显式过滤用于条件更新（幂等关闭）与不依赖横切的稳定语义（等价 warm-flow @TableLogic）。
/// </summary>
public sealed class FlowEngineRepository(IFreeSql fsql, TimeProvider timeProvider) : IFlowEngineRepository
{
    public async Task<FlowInstance?> GetInstanceAsync(long instanceId, CancellationToken ct = default)
        => await fsql.Select<FlowInstance>()
            .Where(a => a.Id == instanceId && (a.DelFlag == null || a.DelFlag != "1"))
            .FirstAsync(ct);

    public async Task<FlowInstance?> GetInstanceByBusinessIdAsync(string businessId, CancellationToken ct = default)
        => await fsql.Select<FlowInstance>()
            .Where(a => a.BusinessId == businessId && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderByDescending(a => a.CreateTime)
            .FirstAsync(ct);

    public async Task<IReadOnlyList<FlowInstance>> GetInstancesByBusinessIdsAsync(
        IReadOnlyCollection<string> businessIds, CancellationToken ct = default)
    {
        var idArray = businessIds as string[] ?? [.. businessIds];
        if (idArray.Length == 0)
        {
            return [];
        }

        return await fsql.Select<FlowInstance>()
            .Where(a => idArray.Contains(a.BusinessId) && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<FlowInstance>> GetChildInstancesAsync(long parentInstanceId,
        CancellationToken ct = default)
        => await fsql.Select<FlowInstance>()
            .Where(a => a.ParentInstanceId == parentInstanceId && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderBy(a => a.Id)
            .ToListAsync(ct);

    public async Task<int> DeleteInstancesCascadeAsync(IReadOnlyCollection<long> instanceIds,
        CancellationToken ct = default)
    {
        var idArray = instanceIds as long[] ?? instanceIds.ToArray();
        if (idArray.Length == 0)
        {
            return 0;
        }

        // 子流程实例递归展开：业务单据删除后子实例不应残留成孤儿
        var expanded = new HashSet<long>(idArray);
        var frontier = idArray.ToList();
        while (frontier.Count > 0)
        {
            var children = await fsql.Select<FlowInstance>()
                .Where(a => a.ParentInstanceId != null && frontier.Contains(a.ParentInstanceId.Value)
                                                                  && (a.DelFlag == null || a.DelFlag != "1"))
                .ToListAsync(a => a.Id, ct);
            frontier = children.Where(id => expanded.Add(id)).ToList();
        }
        idArray = [.. expanded];

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var taskIds = await fsql.Select<FlowTask>()
            .Where(a => idArray.Contains(a.InstanceId) && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync(a => a.Id, ct);
        // 办理人权限行挂在待办/历史任务上，按关联 id 一并清理
        var hisTaskIds = await fsql.Select<FlowHisTask>()
            .Where(a => idArray.Contains(a.InstanceId) && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync(a => a.Id, ct);
        var associatedIds = taskIds.Concat(hisTaskIds).Distinct().ToArray();
        if (associatedIds.Length > 0)
        {
            await fsql.Update<FlowTaskUser>()
                .Set(a => a.DelFlag, "1")
                .Set(a => a.UpdateTime, now)
                .Where(a => associatedIds.Contains(a.TaskId))
                .ExecuteAffrowsAsync(ct);
        }

        // 抄送接收行按实例归属清理（flow_cc 不再挂在 flow_task_user 上）
        await fsql.Update<FlowCc>()
            .Set(a => a.DelFlag, "1")
            .Set(a => a.UpdateTime, now)
            .Where(a => idArray.Contains(a.InstanceId))
            .ExecuteAffrowsAsync(ct);

        await fsql.Update<FlowTask>()
            .Set(a => a.DelFlag, "1")
            .Set(a => a.UpdateTime, now)
            .Where(a => idArray.Contains(a.InstanceId))
            .ExecuteAffrowsAsync(ct);
        // 等待行随实例一并取消：单据删除后不再有定时扫描噪音与永久重试
        await fsql.Update<FlowEventWait>()
            .Set(a => a.Status, WorkflowEventWaitStatus.Cancelled)
            .Set(a => a.NextTriggerAt, (DateTime?)null)
            .Set(a => a.UpdateTime, now)
            .Where(a => a.InstanceId != null && idArray.Contains(a.InstanceId.Value))
            .ExecuteAffrowsAsync(ct);
        // 令牌随实例删除：先退出汇聚唯一约束（join_group 置 NULL）再逻辑删除
        await fsql.Update<FlowToken>()
            .Set(a => a.DelFlag, "1")
            .Set(a => a.JoinGroup, (string?)null)
            .Set(a => a.UpdateTime, now)
            .Where(a => idArray.Contains(a.InstanceId))
            .ExecuteAffrowsAsync(ct);
        await fsql.Update<FlowHisTask>()
            .Set(a => a.DelFlag, "1")
            .Set(a => a.UpdateTime, now)
            .Where(a => idArray.Contains(a.InstanceId))
            .ExecuteAffrowsAsync(ct);
        return await fsql.Update<FlowInstance>()
            .Set(a => a.DelFlag, "1")
            .Set(a => a.ActiveBusinessKey, (string?)null)
            .Set(a => a.UpdateTime, now)
            .Where(a => idArray.Contains(a.Id))
            .ExecuteAffrowsAsync(ct);
    }

    public async Task AddInstanceAsync(FlowInstance instance, CancellationToken ct = default)
    {
        instance.SyncActiveBusinessKey();
        // 引擎实体不承载领域事件，故无需 MarkSaved（IAggregateRoot 仅用于业务聚合）
        try
        {
            await fsql.Insert(instance).ExecuteAffrowsAsync(ct);
        }
        catch (Exception ex) when (IsActiveBusinessConflict(ex))
        {
            throw new DomainException("该业务已存在进行中的流程实例，请勿重复发起!");
        }
    }

    private static bool IsActiveBusinessConflict(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current.Message.Contains("uk_flow_instance_active_business", StringComparison.OrdinalIgnoreCase)
                || current.Message.Contains("active_business_key", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    public async Task<bool> UpdateInstanceAsync(FlowInstance instance, CancellationToken ct = default)
    {
        instance.SyncActiveBusinessKey();
        var affected = await fsql.Update<FlowInstance>()
            .Set(a => a.DefinitionId, instance.DefinitionId)
            .Set(a => a.DefinitionVersion, instance.DefinitionVersion)
            .Set(a => a.NodeType, instance.NodeType)
            .Set(a => a.NodeCode, instance.NodeCode)
            .Set(a => a.NodeName, instance.NodeName)
            .Set(a => a.Variable, instance.Variable)
            .Set(a => a.FlowStatus, instance.FlowStatus)
            .Set(a => a.ActivityStatus, instance.ActivityStatus)
            .Set(a => a.FormBinding, instance.FormBinding)
            .Set(a => a.Ext, instance.Ext)
            .Set(a => a.ActiveBusinessKey, instance.ActiveBusinessKey)
            .Set(a => a.Version, (instance.Version ?? 1) + 1)
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Where(a => a.Id == instance.Id
                        && a.Version == instance.Version
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            throw new ConcurrencyConflictException("流程实例已被其他操作变更，请刷新后重试");
        }

        instance.Version = (instance.Version ?? 1) + 1;
        return true;
    }

    public async Task<FlowTask?> GetTaskAsync(long taskId, CancellationToken ct = default)
        => await fsql.Select<FlowTask>()
            .Where(a => a.Id == taskId && (a.DelFlag == null || a.DelFlag != "1"))
            .FirstAsync(ct);

    public async Task<IReadOnlyList<FlowTask>> GetTasksAsync(long instanceId, CancellationToken ct = default)
        => await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == instanceId && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderBy(a => a.Id)
            .ToListAsync(ct);

    public async Task AddTasksAsync(IReadOnlyList<FlowTask> tasks, CancellationToken ct = default)
    {
        if (tasks.Count == 0)
        {
            return;
        }
        // FreeSql 批量插入需具体集合类型（IReadOnlyList 会触发分片 SQL 生成的 NRE）
        await fsql.Insert(tasks as List<FlowTask> ?? tasks.ToList()).ExecuteAffrowsAsync(ct);
    }

    public async Task<bool> UpdateTaskAsync(FlowTask task, CancellationToken ct = default)
    {
        var affected = await fsql.Update<FlowTask>()
            .Set(a => a.DefinitionId, task.DefinitionId)
            .Set(a => a.NodeCode, task.NodeCode)
            .Set(a => a.NodeName, task.NodeName)
            .Set(a => a.NodeType, task.NodeType)
            .Set(a => a.FlowStatus, task.FlowStatus)
            .Set(a => a.FormBinding, task.FormBinding)
            .Set(a => a.PendingHandlers, task.PendingHandlers)
            .Set(a => a.ApproverSnapshot, task.ApproverSnapshot)
            .Set(a => a.ClaimedBy, task.ClaimedBy)
            .Set(a => a.Version, (task.Version ?? 1) + 1)
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Where(a => a.Id == task.Id
                        && a.Version == task.Version
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            throw new ConcurrencyConflictException("待办任务已被其他操作变更，请刷新后重试");
        }

        task.Version = (task.Version ?? 1) + 1;
        return true;
    }

    public async Task<bool> TryReserveTaskAsync(FlowTask task, CancellationToken ct = default)
    {
        var expected = task.Version ?? 1;
        var affected = await fsql.Update<FlowTask>()
            .Set(a => a.Version, expected + 1)
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Where(a => a.Id == task.Id
                        && a.Version == expected
                        && a.FlowStatus == WorkflowTaskStatus.Pending
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            return false;
        }

        task.Version = expected + 1;
        return true;
    }

    public async Task<bool> TryClaimTaskAsync(long taskId, long userId, CancellationToken ct = default)
    {
        var affected = await fsql.Update<FlowTask>()
            .Set(a => a.ClaimedBy, userId)
            .Set(a => a.ApproverSnapshot, userId.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .SetRaw("version = version + 1")
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Where(a => a.Id == taskId
                        && a.FlowStatus == WorkflowTaskStatus.Pending
                        && a.ClaimedBy == null
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ExecuteAffrowsAsync(ct);
        return affected == 1;
    }

    public async Task<int> DeleteTasksAsync(IReadOnlyCollection<long> taskIds, CancellationToken ct = default)
    {
        var idArray = taskIds as long[] ?? [.. taskIds];
        if (idArray.Length == 0)
        {
            return 0;
        }

        return await fsql.Update<FlowTask>()
            .Set(a => a.DelFlag, "1")
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Where(a => idArray.Contains(a.Id) && (a.DelFlag == null || a.DelFlag != "1"))
            .ExecuteAffrowsAsync(ct);
    }

    public async Task<bool> CloseTaskAsync(long taskId, CancellationToken ct = default)
    {
        var affected = await fsql.Update<FlowTask>()
            .Set(a => a.DelFlag, "1")
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Where(a => a.Id == taskId
                        && a.FlowStatus == WorkflowTaskStatus.Pending
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ExecuteAffrowsAsync(ct);
        return affected > 0;
    }

    public async Task<IReadOnlyList<FlowTaskUser>> GetTaskUsersAsync(IReadOnlyCollection<long> associatedIds,
        CancellationToken ct = default)
    {
        var idArray = associatedIds as long[] ?? [.. associatedIds];
        if (idArray.Length == 0)
        {
            return [];
        }

        return await fsql.Select<FlowTaskUser>()
            .Where(a => idArray.Contains(a.TaskId) && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync(ct);
    }

    public async Task AddTaskUsersAsync(IReadOnlyList<FlowTaskUser> users, CancellationToken ct = default)
    {
        if (users.Count == 0)
        {
            return;
        }
        await fsql.Insert(users as List<FlowTaskUser> ?? users.ToList()).ExecuteAffrowsAsync(ct);
    }

    public async Task<int> DeleteTaskUsersAsync(IReadOnlyCollection<long> associatedIds, CancellationToken ct = default)
    {
        var idArray = associatedIds as long[] ?? [.. associatedIds];
        if (idArray.Length == 0)
        {
            return 0;
        }

        return await fsql.Update<FlowTaskUser>()
            .Set(a => a.DelFlag, "1")
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Where(a => idArray.Contains(a.TaskId))
            .ExecuteAffrowsAsync(ct);
    }

    public async Task AddCcsAsync(IReadOnlyList<FlowCc> ccs, CancellationToken ct = default)
    {
        if (ccs.Count == 0)
        {
            return;
        }
        await fsql.Insert(ccs as List<FlowCc> ?? ccs.ToList()).ExecuteAffrowsAsync(ct);
    }

    public async Task<bool> MarkCcReadAsync(long hisTaskId, long userId, CancellationToken ct = default)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var unread = WorkflowCcReadStatus.Unread;
        return await fsql.Update<FlowCc>()
            .Set(a => a.ReadStatus, WorkflowCcReadStatus.Read)
            .Set(a => a.ReadAt, now)
            .Set(a => a.UpdateTime, now)
            .Where(a => a.HisTaskId == hisTaskId && a.UserId == userId
                        && a.ReadStatus == unread
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ExecuteAffrowsAsync(ct) > 0;
    }

    public async Task AddHisTasksAsync(IReadOnlyList<FlowHisTask> hisTasks, CancellationToken ct = default)
    {
        if (hisTasks.Count == 0)
        {
            return;
        }
        await fsql.Insert(hisTasks as List<FlowHisTask> ?? hisTasks.ToList()).ExecuteAffrowsAsync(ct);
    }

    public async Task<FlowHisTask?> GetLatestBetweenHisTaskAsync(long instanceId, string? excludeNodeCode = null,
        CancellationToken ct = default)
    {
        var none = WorkflowSkipType.None;
        var copy = WorkflowTaskStatus.Copy;
        return await fsql.Select<FlowHisTask>()
            .Where(a => a.InstanceId == instanceId
                        && a.NodeType == WorkflowNodeType.Between
                        // 协作留痕（转办/委派/加减签）与抄送留痕也写 flow_his_task，不能作为退回落点
                        && a.SkipType != null
                        && a.SkipType != none
                        && a.FlowStatus != copy
                        && (excludeNodeCode == null || a.NodeCode != excludeNodeCode)
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderByDescending(a => a.UpdateTime)
            .OrderByDescending(a => a.Id)
            .FirstAsync(ct);
    }

    public async Task<IReadOnlySet<string>> GetVisitedNodeCodesAsync(long instanceId,
        CancellationToken ct = default)
    {
        var none = WorkflowSkipType.None;
        var copy = WorkflowTaskStatus.Copy;
        var codes = await fsql.Select<FlowHisTask>()
            .Where(a => a.InstanceId == instanceId
                        && a.NodeType == WorkflowNodeType.Between
                        && a.SkipType != null
                        && a.SkipType != none
                        && a.FlowStatus != copy
                        && a.NodeCode != null
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync(a => a.NodeCode!, ct);
        return codes.ToHashSet(StringComparer.Ordinal);
    }

    public async Task<FlowHisTask?> GetHisTaskAsync(long hisTaskId, CancellationToken ct = default)
        => await fsql.Select<FlowHisTask>()
            .Where(a => a.Id == hisTaskId && (a.DelFlag == null || a.DelFlag != "1"))
            .FirstAsync(ct);
    public Task<long> CountHandledHisTasksAfterAsync(long instanceId, long excludeHisTaskId,
        CancellationToken ct = default)
        => fsql.Select<FlowHisTask>()
            .Where(a => a.InstanceId == instanceId && a.Id > excludeHisTaskId
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .Where(a => a.FlowStatus == WorkflowTaskStatus.Pass
                        || a.FlowStatus == WorkflowTaskStatus.Back
                        || a.FlowStatus == WorkflowTaskStatus.AutoPass
                        || a.FlowStatus == WorkflowTaskStatus.TakeBack)
            .CountAsync(ct);

    public async Task<IReadOnlyList<FlowHisTask>> GetHisTasksByTaskAsync(long taskId, CancellationToken ct = default)
        => await fsql.Select<FlowHisTask>()
            .Where(a => a.TaskId == taskId && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync(ct);

    public async Task<int> DeleteTaskUserAsync(long taskId, long userId, CancellationToken ct = default)
        => await fsql.Update<FlowTaskUser>()
            .Set(a => a.DelFlag, "1")
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Where(a => a.TaskId == taskId
                        && a.UserId == userId
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ExecuteAffrowsAsync(ct);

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
