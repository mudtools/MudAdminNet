using System.Data.Common;

using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Persistence;

// 仓储分块：待办、办理人、历史任务与抄送读取/条件更新。
public sealed partial class FlowEngineRepository
{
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
}
