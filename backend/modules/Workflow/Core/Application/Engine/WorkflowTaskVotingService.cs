using System.Globalization;

using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application.Engine;

/// <summary>
/// 办理短路判定（源 <c>TaskServiceImpl.handleDepute</c> / <c>cooperate</c> / 顺签放行）：
/// 委派回退、会签/票签阈值、顺签队列消费。
/// <para>
/// 与推进核心的分工：本类只回答“本节点是否未办结、流程不推进”，一律返回 <c>true</c> 表示不推进，
/// 由引擎决定关闭待办并流转；因此本类不依赖关闭/推进逻辑，可独立单测。
/// </para>
/// </summary>
public sealed class WorkflowTaskVotingService(
    IFlowDefinitionRepository definitions,
    IFlowEngineRepository runtime,
    WorkflowTaskWriter taskWriter,
    IWorkflowSpelBeanResolver spelBeans,
    WorkflowNotifier notifier,
    TimeProvider timeProvider)
{
    /// <summary>
    /// 委派办理（源 <c>TaskServiceImpl.handleDepute</c>）：受托人处理完成后回到委托人，流程不推进。
    /// </summary>
    public async Task<bool> TryHandleDeputeAsync(FlowTask task, long userId, string? message, CancellationToken ct)
    {
        var users = await runtime.GetTaskUsersAsync([task.Id], ct);
        // 同时是审批人（含转办接手人）与受托人时按"审批"处理，避免误走委派回退分支
        if (users.Any(user => user.UserId == userId
                              && user.Type is WorkflowUserType.Approver or WorkflowUserType.Transfer))
        {
            return false;
        }

        var myDepute = users.FirstOrDefault(user => user.Type == WorkflowUserType.Delegate
                                                    && user.UserId == userId);
        if (myDepute is null)
        {
            return false;
        }

        await runtime.AddHisTasksAsync([new FlowHisTask
        {
            DefinitionId = task.DefinitionId,
            InstanceId = task.InstanceId,
            TaskId = task.Id,
            NodeCode = task.NodeCode,
            NodeName = task.NodeName,
            NodeType = task.NodeType,
            Approver = userId.ToString(CultureInfo.CurrentCulture),
            CooperateType = "delegate",
            SkipType = WorkflowSkipType.None,
            FlowStatus = WorkflowTaskStatus.Approval,
            FormBinding = task.FormBinding,
            Message = message,
            CreateTime = task.CreateTime,
            UpdateTime = timeProvider.GetUtcNow().UtcDateTime
        }], ct);
        await runtime.DeleteTaskUserAsync(task.Id, userId, ct);

        if (myDepute.CreateBy is { } originalId && originalId > 0)
        {
            if (!users.Any(user => user.Type == WorkflowUserType.Approver && user.UserId == originalId))
            {
                await runtime.AddTaskUsersAsync([new FlowTaskUser
                {
                    Type = WorkflowUserType.Approver,
                    UserId = originalId,
                    TaskId = task.Id,
                    CreateBy = userId
                }], ct);
            }
        }
        await taskWriter.SyncApproverSnapshotAsync(task, ct);
        return true;
    }

    /// <summary>
    /// 会签/票签协作判定（源 <c>TaskServiceImpl.cooperate</c>）：返回 true 表示本节点未办结、流程不推进。
    /// 达阈值或或签时返回 false，由主流程关闭任务并流转；表达式策略（spel/default）暂按或签处理。
    /// </summary>
    public async Task<bool> TryHandleCooperateAsync(FlowTask task, long userId, bool reject, string? message,
        string variableJson, CancellationToken ct)
    {
        var nodes = await definitions.GetNodesAsync(task.DefinitionId, ct);
        var node = nodes.FirstOrDefault(item => item.NodeCode == task.NodeCode);
        if (node is null)
        {
            return false;
        }

        var mode = WorkflowCooperate.Parse(node.NodeRatio);
        if (mode is WorkflowCooperateMode.OrSign)
        {
            return false;
        }

        var users = await runtime.GetTaskUsersAsync([task.Id], ct);
        var todoUsers = users
            .Where(user => user.Type is WorkflowUserType.Approver or WorkflowUserType.Transfer or WorkflowUserType.Delegate)
            .ToList();
        if (todoUsers.Count <= 1)
        {
            // 只剩一位待办用户时由当前用户决定走向
            return false;
        }

        var doneList = await runtime.GetHisTasksByTaskAsync(task.Id, ct);
        var donePass = doneList.Count(his => his.SkipType == WorkflowSkipType.Pass);
        var doneReject = doneList.Count(his => his.SkipType == WorkflowSkipType.Reject);

        // 会签驳回直接结束（剩余办理人由主流程统一清理）
        if (mode == WorkflowCooperateMode.Countersign && reject)
        {
            return false;
        }

        if (WorkflowCooperate.ShouldFinish(mode, node.NodeRatio, !reject, donePass, doneReject, todoUsers.Count,
                WorkflowVariables.ToMap(variableJson), spelBeans))
        {
            return false;
        }

        // 未达阈值：写会签/票签办理记录，移除本办理人的待办权限，任务保持待办
        await runtime.AddHisTasksAsync([new FlowHisTask
        {
            DefinitionId = task.DefinitionId,
            InstanceId = task.InstanceId,
            TaskId = task.Id,
            NodeCode = task.NodeCode,
            NodeName = task.NodeName,
            NodeType = task.NodeType,
            Approver = userId.ToString(CultureInfo.CurrentCulture),
            CooperateType = mode == WorkflowCooperateMode.Countersign ? "countersign" : "vote",
            SkipType = reject ? WorkflowSkipType.Reject : WorkflowSkipType.Pass,
            FlowStatus = reject ? WorkflowTaskStatus.Back : WorkflowTaskStatus.Pass,
            FormBinding = task.FormBinding,
            Message = message,
            CreateTime = task.CreateTime,
            UpdateTime = timeProvider.GetUtcNow().UtcDateTime
        }], ct);
        await runtime.DeleteTaskUserAsync(task.Id, userId, ct);
        return true;
    }

    /// <summary>
    /// 顺签放行（nodeRatio 带 @sequence 后缀）：当前办理人通过后，队列中的下一位接管待办权限，
    /// 任务保持待办、流程不推进；驳回或队列已空时返回 false，交给主流程正常关闭/流转。
    /// </summary>
    public async Task<bool> TryHandleSequenceAsync(FlowTask task, long userId, bool reject, FlowCompleteBo bo,
        FlowInstance instance, FlowDefinition definition, string? variableJson, CancellationToken ct)
    {
        var pending = WorkflowTaskSequence.Parse(task.PendingHandlers);
        if (pending.Count == 0 || reject)
        {
            return false;
        }

        // 当前办理人通过留痕（与会签未达阈值的中间记录同形：pass、任务保持待办）
        await runtime.AddHisTasksAsync([new FlowHisTask
        {
            DefinitionId = task.DefinitionId,
            InstanceId = task.InstanceId,
            TaskId = task.Id,
            NodeCode = task.NodeCode,
            NodeName = task.NodeName,
            NodeType = task.NodeType,
            Approver = userId.ToString(CultureInfo.CurrentCulture),
            CooperateType = "sequence",
            SkipType = WorkflowSkipType.Pass,
            FlowStatus = WorkflowTaskStatus.Pass,
            FormBinding = task.FormBinding,
            Message = bo.Message,
            Variable = variableJson,
            Ext = bo.FileId,
            CreateTime = task.CreateTime,
            UpdateTime = timeProvider.GetUtcNow().UtcDateTime
        }], ct);
        await runtime.DeleteTaskUserAsync(task.Id, userId, ct);

        var next = pending[0];
        task.PendingHandlers = WorkflowTaskSequence.Serialize(pending.Skip(1));
        await runtime.UpdateTaskAsync(task, ct);
        await runtime.AddTaskUsersAsync([WorkflowTaskWriter.NewUser(task.Id, next)], ct);

        // 只通知接手的下一位（队列中其余用户暂不推送，避免提前催办）
        var plan = new NextTaskPlan();
        plan.Tasks.Add(task);
        plan.Approvers[task.Id] = [next];
        await notifier.NotifyNextHandlersAsync(instance, definition, plan, bo, ct);
        return true;
    }
}
