using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Domain;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.Application.Engine;

/// <summary>
/// 拿回用例（源 warm-flow <c>TaskServiceImpl.revoke</c> 语义的本端实现）：
/// 办理人把自己刚办结的任务拿回，流程回到该节点重新待办。
/// <para>
/// 不开启事务：事务由外层命令/引擎既有边界负责，本类只做单用例的失效与重建。
/// </para>
/// </summary>
public sealed class WorkflowTakeBackService(
    IFlowDefinitionRepository definitions,
    IFlowEngineRepository runtime,
    WorkflowTaskWriter taskWriter,
    WorkflowNextTaskPlanner planner,
    IWorkflowSubProcessLauncher subProcesses,
    WorkflowNotifier notifier,
    ICurrentUser currentUser)
{
    /// <summary>
    /// 仅当该次办理之后没有任何人继续办理（无更晚的审批类历史）时允许，避免覆盖他人审批结果；
    /// 仅原办理人或超管可操作，实例须处于运行中且未挂起。
    /// 副作用：当前待办全部失效（flow_status=take_back 留痕）→ 原节点重建待办与办理人权限
    /// → 重建边界/超时等待行 → 派发 create 监听器 → 回写业务状态。
    /// </summary>
    public async Task<bool> TakeBackAsync(long hisTaskId, string? message, CancellationToken ct)
    {
        var his = await runtime.GetHisTaskAsync(hisTaskId, ct)
                  ?? throw new DomainException("历史任务不存在!");
        if (!string.Equals(his.FlowStatus, WorkflowTaskStatus.Pass, StringComparison.Ordinal)
            || !string.Equals(his.SkipType, WorkflowSkipType.Pass, StringComparison.Ordinal))
        {
            throw new DomainException("仅已通过的办理记录支持拿回!");
        }

        var userId = currentUser.UserId ?? throw new NotLoginException();
        var isSuperAdmin = currentUser.LoginUser?.IsSuperAdmin == true;
        if (!isSuperAdmin
            && !string.Equals(his.Approver, userId.ToString(CultureInfo.CurrentCulture), StringComparison.Ordinal))
        {
            throw new NotPermissionException("只有原办理人可以拿回该任务!");
        }

        var instance = await runtime.GetInstanceAsync(his.InstanceId, ct)
                       ?? throw new DomainException(WorkflowMessages.InstanceNotFound);
        if (instance.FlowStatus is WorkflowStatus.Finish or WorkflowStatus.Termination
            or WorkflowStatus.Cancel or WorkflowStatus.Invalid)
        {
            throw new DomainException("流程已结束，无法拿回!");
        }
        if (instance.ActivityStatus == WorkflowActivityStatus.Suspended)
        {
            throw new DomainException("流程已挂起，无法拿回!");
        }

        // 该次办理之后若已有人继续办理，拿回会覆盖他人结论，直接拒绝。
        // 历史记录 id 反映写入顺序，避免同秒时间精度把同任务的前一签误判为后续办理。
        var handledAfter = await runtime.CountHandledHisTasksAfterAsync(instance.Id, his.Id, ct);
        if (handledAfter > 0)
        {
            throw new DomainException("后续任务已办理，无法拿回!");
        }

        var definition = await definitions.GetAsync(instance.DefinitionId, ct)
                         ?? throw new DomainException(WorkflowMessages.DefinitionNotFound);
        var nodes = await definitions.GetNodesAsync(definition.Id, ct);
        var skips = await definitions.GetSkipsAsync(definition.Id, ct);
        var node = nodes.FirstOrDefault(item => item.NodeCode == his.NodeCode)
                   ?? throw new DomainException($"节点【{his.NodeCode}】不存在，流程定义可能已被修改");
        var applyNodeCode = WorkflowPath.ResolveApplyNode(nodes, skips).NodeCode;

        // 1) 当前待办全部失效（take_back 留痕；CloseAsync 内部同步取消边界/超时等待行）
        var pending = await runtime.GetTasksAsync(instance.Id, ct);
        if (pending.Count > 0
            && !await taskWriter.CloseAsync(pending, WorkflowSkipType.None, WorkflowTaskStatus.TakeBack, node,
                userId.ToString(CultureInfo.CurrentCulture), message, instance.Variable, ct,
                requireAllClosed: true, tokenStatus: WorkflowTokenStatus.Cancelled))
        {
            throw new DomainException(WorkflowMessages.TaskAlreadyDone);
        }
        // 未集齐的汇聚作用域随本次办理一起作废，重走分裂时重新登记
        await runtime.CancelInstanceTokensAsync(instance.Id, ct);
        await subProcesses.TerminateChildrenAsync(instance.Id, "父流程拿回，子流程终止", ct);

        // 2) 原节点重建待办 + 办理人权限：按办理时的完整快照恢复会签/票签/顺签范围
        var task = WorkflowTaskWriter.NewTask(instance, node);
        var restoredToken = taskWriter.NewToken(instance, node, null, null);
        await runtime.AddTokensAsync([restoredToken], ct);
        task.TokenId = restoredToken.Id;

        var restored = WorkflowTaskSequence.Parse(his.ApproverSnapshot).ToList();
        if (restored.Count == 0)
        {
            restored = (await runtime.GetTaskUsersAsync([his.TaskId], ct))
                .Select(user => user.UserId)
                .Where(id => id > 0)
                .Distinct()
                .ToList();
        }
        if (restored.Count == 0 && WorkflowVariables.ToUserId(his.Approver) is { } approverId)
        {
            restored.Add(approverId);
        }
        if (restored.Count == 0)
        {
            throw new DomainException("原任务办理人已失效，无法拿回!");
        }

        task.ApproverSnapshot = WorkflowTaskSequence.Serialize(restored);
        var sequence = WorkflowCooperate.IsSequence(node.NodeRatio);
        if (sequence && restored.Count > 1)
        {
            task.PendingHandlers = WorkflowTaskSequence.Serialize(restored.Skip(1));
        }
        if (WorkflowApproverFallback.Parse(node).Mode == WorkflowFallbackMode.Candidate)
        {
            task.ClaimedBy = restored[0];
        }
        await runtime.AddTasksAsync([task], ct);
        await runtime.AddTaskUsersAsync(sequence && restored.Count > 1
            ? [WorkflowTaskWriter.NewUser(task.Id, restored[0])]
            : restored.Select(id => WorkflowTaskWriter.NewUser(task.Id, id)).ToList(), ct);

        await planner.AddWaitsForTaskAsync(nodes, node, instance, task.Id, ct);

        // 3) 实例回到原节点待办态
        instance.NodeType = node.NodeType;
        instance.NodeCode = node.NodeCode;
        instance.NodeName = node.NodeName;
        instance.TransitionTo(WorkflowStatus.Waiting);
        await runtime.UpdateInstanceAsync(instance, ct);

        // 4) create 监听器 + 业务状态回写
        var variables = WorkflowVariables.ToMap(instance.Variable);
        await planner.DispatchCreateAsync(definition, instance, [node], [task], variables, applyNodeCode,
            userId.ToString(CultureInfo.CurrentCulture), message, WorkflowSkipType.None, ct);
        await notifier.NotifyBusinessStatusAsync(instance, ct);
        return true;
    }
}
