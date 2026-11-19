using RuoYi.Modules.Workflow.Application.Ports;
using RuoYi.Modules.Workflow.Domain;

namespace RuoYi.Modules.Workflow.Persistence;

/// <summary>
/// 流程引擎运行时仓储实现（对应源 warm-flow InsService/TaskService/UserService/HisTaskService 的 DAO 部分）。
/// 引擎表不挂 del_flag 全局过滤器：所有读写显式过滤 del_flag（等价 warm-flow @TableLogic）。
/// </summary>
public sealed class FlowEngineRepository(IFreeSql fsql) : IFlowEngineRepository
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

    public async Task<int> DeleteInstancesCascadeAsync(IReadOnlyCollection<long> instanceIds,
        CancellationToken ct = default)
    {
        var idArray = instanceIds as long[] ?? [.. instanceIds];
        if (idArray.Length == 0)
        {
            return 0;
        }

        var now = DateTime.Now;
        var taskIds = await fsql.Select<FlowTask>()
            .Where(a => idArray.Contains(a.InstanceId) && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync(a => a.Id, ct);
        if (taskIds.Count > 0)
        {
            await fsql.Update<FlowUser>()
                .Set(a => a.DelFlag, "1")
                .Set(a => a.UpdateTime, now)
                .Where(a => taskIds.Contains(a.Associated))
                .ExecuteAffrowsAsync(ct);
        }

        await fsql.Update<FlowTask>()
            .Set(a => a.DelFlag, "1")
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
            .Set(a => a.UpdateTime, now)
            .Where(a => idArray.Contains(a.Id))
            .ExecuteAffrowsAsync(ct);
    }

    public async Task AddInstanceAsync(FlowInstance instance, CancellationToken ct = default)
    {
        // 引擎实体不承载领域事件，故无需 MarkSaved（IAggregateRoot 仅用于业务聚合）
        await fsql.Insert(instance).ExecuteAffrowsAsync(ct);
    }

    public async Task<bool> UpdateInstanceAsync(FlowInstance instance, CancellationToken ct = default)
    {
        var affected = await fsql.Update<FlowInstance>()
            .Set(a => a.NodeType, instance.NodeType)
            .Set(a => a.NodeCode, instance.NodeCode)
            .Set(a => a.NodeName, instance.NodeName)
            .Set(a => a.Variable, instance.Variable)
            .Set(a => a.FlowStatus, instance.FlowStatus)
            .Set(a => a.ActivityStatus, instance.ActivityStatus)
            .Set(a => a.DefJson, instance.DefJson)
            .Set(a => a.Ext, instance.Ext)
            .Set(a => a.UpdateTime, DateTime.Now)
            .Where(a => a.Id == instance.Id)
            .ExecuteAffrowsAsync(ct);

        return affected > 0;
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

    public async Task<int> DeleteTasksAsync(IReadOnlyCollection<long> taskIds, CancellationToken ct = default)
    {
        var idArray = taskIds as long[] ?? [.. taskIds];
        if (idArray.Length == 0)
        {
            return 0;
        }

        return await fsql.Update<FlowTask>()
            .Set(a => a.DelFlag, "1")
            .Set(a => a.UpdateTime, DateTime.Now)
            .Where(a => idArray.Contains(a.Id))
            .ExecuteAffrowsAsync(ct);
    }

    public async Task<IReadOnlyList<FlowUser>> GetUsersAsync(IReadOnlyCollection<long> associatedIds,
        CancellationToken ct = default)
    {
        var idArray = associatedIds as long[] ?? [.. associatedIds];
        if (idArray.Length == 0)
        {
            return [];
        }

        return await fsql.Select<FlowUser>()
            .Where(a => idArray.Contains(a.Associated) && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync(ct);
    }

    public async Task AddUsersAsync(IReadOnlyList<FlowUser> users, CancellationToken ct = default)
    {
        if (users.Count == 0)
        {
            return;
        }
        await fsql.Insert(users as List<FlowUser> ?? users.ToList()).ExecuteAffrowsAsync(ct);
    }

    public async Task<int> DeleteUsersAsync(IReadOnlyCollection<long> associatedIds, CancellationToken ct = default)
    {
        var idArray = associatedIds as long[] ?? [.. associatedIds];
        if (idArray.Length == 0)
        {
            return 0;
        }

        return await fsql.Update<FlowUser>()
            .Set(a => a.DelFlag, "1")
            .Set(a => a.UpdateTime, DateTime.Now)
            .Where(a => idArray.Contains(a.Associated))
            .ExecuteAffrowsAsync(ct);
    }

    public async Task AddHisTasksAsync(IReadOnlyList<FlowHisTask> hisTasks, CancellationToken ct = default)
    {
        if (hisTasks.Count == 0)
        {
            return;
        }
        await fsql.Insert(hisTasks as List<FlowHisTask> ?? hisTasks.ToList()).ExecuteAffrowsAsync(ct);
    }

    public async Task<FlowHisTask?> GetLatestBetweenHisTaskAsync(long instanceId, CancellationToken ct = default)
        => await fsql.Select<FlowHisTask>()
            .Where(a => a.InstanceId == instanceId
                        && a.NodeType == WorkflowNodeType.BETWEEN
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderByDescending(a => a.UpdateTime)
            .FirstAsync(ct);

    public async Task<FlowHisTask?> GetHisTaskAsync(long hisTaskId, CancellationToken ct = default)
        => await fsql.Select<FlowHisTask>()
            .Where(a => a.Id == hisTaskId && (a.DelFlag == null || a.DelFlag != "1"))
            .FirstAsync(ct);
    public async Task<IReadOnlyList<FlowHisTask>> GetHisTasksByTaskAsync(long taskId, CancellationToken ct = default)
        => await fsql.Select<FlowHisTask>()
            .Where(a => a.TaskId == taskId && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync(ct);

    public async Task<int> DeleteUserAsync(long associated, string processedBy, CancellationToken ct = default)
        => await fsql.Update<FlowUser>()
            .Set(a => a.DelFlag, "1")
            .Set(a => a.UpdateTime, DateTime.Now)
            .Where(a => a.Associated == associated
                        && a.ProcessedBy == processedBy
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ExecuteAffrowsAsync(ct);

    public async Task AddBizExtAsync(FlowInstanceBizExt bizExt, CancellationToken ct = default)
        => await fsql.Insert(bizExt).ExecuteAffrowsAsync(ct);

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
                        && ((a.Status == WorkflowEventWaitStatus.WAITING
                             && (a.EventType == WorkflowEventType.TIMER_CATCH
                                 || a.EventType == WorkflowEventType.TIMER_START
                                 || a.EventType == WorkflowEventType.TIMER_BOUNDARY
                                 || a.EventType == WorkflowEventType.TIMER_TASK)
                             && a.NextTriggerAt != null
                             && a.NextTriggerAt <= now)
                            // 失败重试：pending 的 RETRY 行到点后重新参与扫描
                            || (a.Status == WorkflowEventWaitStatus.RETRY
                                && a.RetryAt != null
                                && a.RetryAt <= now)))
            .OrderBy(a => a.NextTriggerAt)
            .Take(limit)
            .ToListAsync(ct);

    public async Task<int> CancelStartWaitsAsync(long definitionId, CancellationToken ct = default)
        => await fsql.Update<FlowEventWait>()
            .Set(a => a.Status, WorkflowEventWaitStatus.CANCELLED)
            .Set(a => a.NextTriggerAt, (DateTime?)null)
            .Set(a => a.UpdateTime, DateTime.Now)
            .Where(a => a.DefinitionId == definitionId
                        && (a.EventType == WorkflowEventType.TIMER_START
                            || a.EventType == WorkflowEventType.MESSAGE_START)
                        && a.Status == WorkflowEventWaitStatus.WAITING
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
                        && (a.EventType == WorkflowEventType.MESSAGE_CATCH
                            || a.EventType == WorkflowEventType.MESSAGE_BOUNDARY)
                        && a.EventName == eventName
                        && a.Status == WorkflowEventWaitStatus.WAITING)
            .OrderBy(a => a.Id)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<FlowEventWait>> GetMessageStartWaitsAsync(string eventName,
        CancellationToken ct = default)
        => await fsql.Select<FlowEventWait>()
            .Where(a => (a.DelFlag == null || a.DelFlag != "1")
                        && a.EventType == WorkflowEventType.MESSAGE_START
                        && a.EventName == eventName
                        && a.InstanceId == null
                        && a.Status == WorkflowEventWaitStatus.WAITING)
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
            .Set(a => a.Status, WorkflowEventWaitStatus.CANCELLED)
            .Set(a => a.NextTriggerAt, (DateTime?)null)
            .Set(a => a.UpdateTime, DateTime.Now)
            .Where(a => a.AttachedTaskId != null
                        && idArray.Contains(a.AttachedTaskId.Value)
                        && (a.EventType == WorkflowEventType.TIMER_BOUNDARY
                            || a.EventType == WorkflowEventType.MESSAGE_BOUNDARY
                            // 任务超时随待办关闭一并取消（含自动审批时自身触发路径）
                            || a.EventType == WorkflowEventType.TIMER_TASK)
                        && a.Status == WorkflowEventWaitStatus.WAITING
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ExecuteAffrowsAsync(ct);
    }

    public async Task<bool> UpdateEventWaitAsync(FlowEventWait wait, CancellationToken ct = default)
    {
        var affected = await fsql.Update<FlowEventWait>()
            .Set(a => a.Status, wait.Status)
            .Set(a => a.NextTriggerAt, wait.NextTriggerAt)
            .Set(a => a.RepeatCount, wait.RepeatCount)
            .Set(a => a.RetryCount, wait.RetryCount)
            .Set(a => a.RetryAt, wait.RetryAt)
            .Set(a => a.Payload, wait.Payload)
            .Set(a => a.LastError, wait.LastError)
            .Set(a => a.LockOwner, wait.LockOwner)
            .Set(a => a.LockUntil, wait.LockUntil)
            .Set(a => a.Version, (wait.Version ?? 0) + 1)
            .Set(a => a.UpdateTime, DateTime.Now)
            .Where(a => a.Id == wait.Id)
            .ExecuteAffrowsAsync(ct);
        return affected > 0;
    }

    public async Task<FlowTask?> GetTaskByNodeAsync(long instanceId, string nodeCode, CancellationToken ct = default)
        => await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == instanceId
                        && a.NodeCode == nodeCode
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderByDescending(a => a.Id)
            .FirstAsync(ct);
}
