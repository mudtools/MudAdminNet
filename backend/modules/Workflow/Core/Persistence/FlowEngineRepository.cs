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
public sealed partial class FlowEngineRepository(IFreeSql fsql, TimeProvider timeProvider) : IFlowEngineRepository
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
}
