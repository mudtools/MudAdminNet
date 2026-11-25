using System.Globalization;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.Workflow.Application.Listeners;
using MudAdmin.Modules.Workflow.Application.Observability;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application.Engine;

/// <summary>
/// 实例生命周期协作者：终止、撤销、作废、挂起/激活、变量更新。
/// <para>
/// 共同点：都不推进流程，只改实例终态或活动状态，并把权限判据统一为"办理人 / 发起人 / 管理员三选一"。
/// 子流程级联终止经 <see cref="IWorkflowSubProcessLauncher"/> 端口，与其他协作者口径一致。
/// </para>
/// </summary>
public sealed partial class WorkflowInstanceLifecycleService(
    IFlowDefinitionRepository definitions,
    IFlowEngineRepository runtime,
    WorkflowTaskWriter taskWriter,
    WorkflowTaskMutationService mutations,
    WorkflowNotifier notifier,
    WorkflowListenerDispatcher listeners,
    IWorkflowSubProcessLauncher subProcesses,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    ILogger<WorkflowInstanceLifecycleService> logger)
{
    /// <summary>终止流程（源 terminationTask）：结束全部待办并置实例 termination。</summary>
    public async Task<bool> TerminateAsync(FlowTerminateBo bo, CancellationToken ct)
    {
        if (bo.TaskId is not { } taskId)
        {
            throw new DomainException("任务id不能为空");
        }

        var task = await runtime.GetTaskAsync(taskId, ct)
                   ?? throw new DomainException("任务不存在或已办理!");
        var instance = await runtime.GetInstanceAsync(task.InstanceId, ct)
                       ?? throw new DomainException(WorkflowMessages.InstanceNotFound);

        if (instance.FlowStatus is WorkflowStatus.Finish or WorkflowStatus.Invalid
            or WorkflowStatus.Termination)
        {
            throw new DomainException("流程已结束，无法终止!");
        }

        var userId = currentUser.UserId ?? throw new ServiceException("当前用户未登录");
        var isAssignee = await mutations.IsAssigneeAsync(taskId, userId, ct);
        var isInitiator = instance.CreateBy == userId;
        if (!isAssignee && !isInitiator && !currentUser.IsAdmin)
        {
            throw new NotPermissionException("权限不足，无法终止流程!");
        }

        // 开始监听器（源 TaskServiceImpl.termination：终止前执行，便于业务拦截/留痕）
        var definition = await definitions.GetAsync(instance.DefinitionId, ct);
        var variableJson = instance.Variable;
        if (definition is not null)
        {
            var nodes = await definitions.GetNodesAsync(definition.Id, ct);
            var skips = await definitions.GetSkipsAsync(definition.Id, ct);
            var variableMap = WorkflowVariables.ToMap(instance.Variable);
            await listeners.NotifyAsync(WorkflowListenerTypes.Start, new WorkflowListenerContext
            {
                Definition = definition,
                Instance = instance,
                Node = nodes.FirstOrDefault(node => node.NodeCode == task.NodeCode),
                Task = task,
                Variables = variableMap,
                Approvers = new Dictionary<long, List<long>>(),
                ApplyNodeCode = WorkflowPath.ResolveApplyNode(nodes, skips).NodeCode,
                Handler = userId.ToString(CultureInfo.CurrentCulture),
                Message = bo.Comment,
                SkipType = WorkflowSkipType.None
            }, ct);
            variableJson = WorkflowVariables.Serialize(variableMap);
        }

        var tasks = await runtime.GetTasksAsync(instance.Id, ct);
        await taskWriter.CloseAsync(tasks, WorkflowSkipType.None, WorkflowTaskStatus.Termination,
            null, userId.ToString(CultureInfo.CurrentCulture), bo.Comment, variableJson, ct,
            tokenStatus: WorkflowTokenStatus.Cancelled);
        await runtime.CancelInstanceTokensAsync(instance.Id, ct);
        await subProcesses.TerminateChildrenAsync(instance.Id, "父流程终止，子流程终止", ct);
        instance.Variable = variableJson;

        instance.TransitionTo(WorkflowStatus.Termination);
        await runtime.UpdateInstanceAsync(instance, ct);
        WorkflowTelemetry.RecordInstanceFinished(WorkflowStatus.Termination, instance.CreateTime,
            timeProvider.GetUtcNow().UtcDateTime);
        await notifier.NotifyBusinessStatusAsync(instance, ct);
        return true;
    }

    /// <summary>撤销流程（源 cancelProcessApply → revoke）：仅发起人或管理员。</summary>
    public async Task<bool> CancelAsync(FlowCancelBo bo, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(bo.BusinessId))
        {
            throw new DomainException("业务id不能为空");
        }

        var instance = await runtime.GetInstanceByBusinessIdAsync(bo.BusinessId!, ct)
                       ?? throw new DomainException(WorkflowMessages.InstanceNotFound);
        var userId = currentUser.UserId ?? throw new ServiceException("当前用户未登录");
        if (instance.CreateBy != userId && !currentUser.IsAdmin)
        {
            throw new NotPermissionException("权限不足，无法撤销流程!");
        }
        if (instance.FlowStatus is WorkflowStatus.Finish or WorkflowStatus.Invalid
            or WorkflowStatus.Termination or WorkflowStatus.Cancel)
        {
            throw new DomainException("流程已结束或已撤销，不能重复操作!");
        }

        var tasks = await runtime.GetTasksAsync(instance.Id, ct);
        await taskWriter.CloseAsync(tasks, WorkflowSkipType.Reject, WorkflowTaskStatus.Cancel,
            null, userId.ToString(CultureInfo.CurrentCulture), bo.Message, instance.Variable, ct,
            tokenStatus: WorkflowTokenStatus.Cancelled);
        await runtime.CancelInstanceTokensAsync(instance.Id, ct);
        await subProcesses.TerminateChildrenAsync(instance.Id, "父流程撤销，子流程终止", ct);

        instance.TransitionTo(WorkflowStatus.Cancel);
        await runtime.UpdateInstanceAsync(instance, ct);
        WorkflowTelemetry.RecordInstanceFinished(WorkflowStatus.Cancel, instance.CreateTime,
            timeProvider.GetUtcNow().UtcDateTime);
        await notifier.NotifyBusinessStatusAsync(instance, ct);
        return true;
    }

    /// <summary>作废流程（源 invalid）：结束全部待办并置实例 invalid。</summary>
    public async Task<bool> InvalidAsync(FlowInvalidBo bo, CancellationToken ct)
    {
        if (bo.Id is not { } instanceId)
        {
            throw new DomainException("流程实例id不能为空");
        }

        var instance = await runtime.GetInstanceAsync(instanceId, ct)
                       ?? throw new DomainException(WorkflowMessages.InstanceNotFound);
        if (instance.FlowStatus is WorkflowStatus.Finish or WorkflowStatus.Invalid
            or WorkflowStatus.Termination)
        {
            throw new DomainException("流程已结束，无法作废!");
        }

        var userId = currentUser.UserId ?? throw new ServiceException("当前用户未登录");
        // 与终止一致：当前待办办理人 / 发起人 / 管理员三选一（作废等同强制结束流程）
        var isAssignee = await mutations.IsInstanceAssigneeAsync(instance.Id, userId, ct);
        if (!isAssignee && instance.CreateBy != userId && !currentUser.IsAdmin)
        {
            throw new NotPermissionException("权限不足，无法作废流程!");
        }

        var tasks = await runtime.GetTasksAsync(instance.Id, ct);
        await taskWriter.CloseAsync(tasks, WorkflowSkipType.None, WorkflowTaskStatus.Invalid,
            null, userId.ToString(CultureInfo.CurrentCulture), bo.Comment, instance.Variable, ct,
            tokenStatus: WorkflowTokenStatus.Cancelled);
        await runtime.CancelInstanceTokensAsync(instance.Id, ct);
        await subProcesses.TerminateChildrenAsync(instance.Id, "父流程作废，子流程终止", ct);

        instance.TransitionTo(WorkflowStatus.Invalid);
        await runtime.UpdateInstanceAsync(instance, ct);
        WorkflowTelemetry.RecordInstanceFinished(WorkflowStatus.Invalid, instance.CreateTime,
            timeProvider.GetUtcNow().UtcDateTime);
        await notifier.NotifyBusinessStatusAsync(instance, ct);
        return true;
    }

    /// <summary>
    /// 挂起/激活实例（源 insService.active/unActive）：
    /// 已结束实例不可挂起/激活；仅发起人、当前办理人或管理员可操作；状态未变化时幂等返回 true。
    /// </summary>
    public async Task<bool> ActivateAsync(long instanceId, bool active, CancellationToken ct)
    {
        var instance = await runtime.GetInstanceAsync(instanceId, ct)
                       ?? throw new DomainException(WorkflowMessages.InstanceNotFound);
        if (WorkflowStatus.Finished.Contains(instance.FlowStatus))
        {
            throw new DomainException(WorkflowMessages.InstanceFinished);
        }

        var userId = currentUser.UserId ?? throw new ServiceException("当前用户未登录");
        if (instance.CreateBy != userId
            && !currentUser.IsAdmin
            && !await mutations.IsInstanceAssigneeAsync(instance.Id, userId, ct))
        {
            throw new NotPermissionException("权限不足，只有发起人、当前办理人或管理员可以挂起/激活流程!");
        }

        var target = active ? WorkflowActivityStatus.Active : WorkflowActivityStatus.Suspended;
        if (instance.ActivityStatus == target)
        {
            return true;
        }

        instance.SetActivityStatus(target);
        var updated = await runtime.UpdateInstanceAsync(instance, ct);
        await notifier.NotifyBusinessStatusAsync(instance, ct);
        Log.LogActivityChanged(logger, instance.Id, active, userId);
        return updated;
    }

    /// <summary>更新流程变量（源 updateVariable：合并写入实例）。</summary>
    public async Task<bool> UpdateVariableAsync(FlowVariableBo bo, CancellationToken ct)
    {
        if (bo.InstanceId is not { } instanceId)
        {
            throw new DomainException("流程实例id不能为空");
        }
        if (string.IsNullOrWhiteSpace(bo.Key))
        {
            throw new DomainException("流程变量key不能为空");
        }

        var instance = await runtime.GetInstanceAsync(instanceId, ct)
                       ?? throw new DomainException(WorkflowMessages.InstanceNotFound);

        if (!WorkflowInstanceState.CanRun(instance.FlowStatus))
        {
            throw new DomainException(WorkflowMessages.InstanceFinished);
        }
        instance.Variable = WorkflowVariables.Merge(instance.Variable,
            new Dictionary<string, object?> { [bo.Key.Trim()] = bo.Value });
        return await runtime.UpdateInstanceAsync(instance, ct);
    }

    /// <summary>按业务 id 删除流程实例（源 workflowService.deleteInstance：业务单据删除时联动清理）。</summary>
    public Task<bool> DeleteByBusinessIdsAsync(IReadOnlyCollection<string> businessIds, CancellationToken ct)
        => DeleteByBusinessIdsCoreAsync(businessIds, null, ct);

    /// <summary>业务模块级联删除时限定流程编码，避免相同业务号误删其它模块实例。</summary>
    public Task<bool> DeleteByBusinessIdsAsync(IReadOnlyCollection<string> businessIds, string flowCode,
        CancellationToken ct)
        => DeleteByBusinessIdsCoreAsync(businessIds, flowCode, ct);

    /// <summary>按实例 id 删除流程实例（源 deleteByInstanceIds：级联逻辑删除待办/办理人/历史任务）。</summary>
    public async Task<bool> DeleteByInstanceIdsAsync(IReadOnlyCollection<long> instanceIds, CancellationToken ct)
    {
        var ids = instanceIds as long[] ?? [.. instanceIds];
        if (ids.Length == 0)
        {
            return false;
        }
        return await runtime.DeleteInstancesCascadeAsync(ids, ct) > 0;
    }

    /// <summary>删除已结束的流程实例（对应源 DELETE /workflow/instance/deleteHisByInstanceIds：仅清理已结束实例）。</summary>
    public async Task<bool> DeleteFinishedByInstanceIdsAsync(IReadOnlyCollection<long> instanceIds,
        CancellationToken ct)
    {
        var ids = instanceIds as long[] ?? [.. instanceIds];
        if (ids.Length == 0)
        {
            return false;
        }

        var finished = new List<long>(ids.Length);
        foreach (var id in ids.Distinct())
        {
            var instance = await runtime.GetInstanceAsync(id, ct);
            if (instance is not null && WorkflowStatus.Finished.Contains(instance.FlowStatus))
            {
                finished.Add(id);
            }
        }
        if (finished.Count == 0)
        {
            return false;
        }

        return await runtime.DeleteInstancesCascadeAsync(finished, ct) > 0;
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "流程挂起状态变更：instanceId={InstanceId} active={Active} operator={Operator}")]
        public static partial void LogActivityChanged(ILogger logger, long instanceId, bool active, long @operator);
    }

    private async Task<bool> DeleteByBusinessIdsCoreAsync(IReadOnlyCollection<string> businessIds,
        string? flowCode, CancellationToken ct)
    {
        var instances = await runtime.GetInstancesByBusinessIdsAsync(businessIds, ct);
        if (flowCode is not null)
        {
            var definitionIds = (await definitions.GetByFlowCodeAsync(flowCode, ct))
                .Select(definition => definition.Id).ToHashSet();
            instances = instances.Where(instance => definitionIds.Contains(instance.DefinitionId)).ToArray();
        }
        if (instances.Count == 0)
        {
            return false;
        }

        await runtime.DeleteInstancesCascadeAsync(instances.Select(instance => instance.Id).ToArray(), ct);
        return true;
    }
}
