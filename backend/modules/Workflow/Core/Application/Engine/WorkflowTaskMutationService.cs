using System.Globalization;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application.Engine;

/// <summary>
/// 任务变更协作者：改派、转办/委派、加签/减签、认领，以及办理时的委派回退、会签/票签阈值、顺签放行判定。
/// <para>
/// 与推进核心的分工：本类只改"这条待办归谁办"，一律返回 <c>true</c> 表示"本节点未办结、流程不推进"，
/// 由引擎决定关闭待办并流转；因此本类不依赖关闭/推进逻辑，可独立单测。
/// </para>
/// </summary>
public sealed partial class WorkflowTaskMutationService(
    IFlowDefinitionRepository definitions,
    IFlowEngineRepository runtime,
    WorkflowTaskWriter taskWriter,
    WorkflowNotifier notifier,
    IWorkflowSpelBeanResolver spelBeans,
    ICurrentUser currentUser,
    ISystemDirectory directory,
    TimeProvider timeProvider,
    ILogger<WorkflowTaskMutationService> logger)
{
    /// <summary>
    /// 批量改派（源 <c>FlwTaskServiceImpl.updateAssignee</c>）：
    /// 删除任务现有办理人记录，按新用户重建待办权限，并写一条改派留痕；
    /// 任务不存在或目标用户非法时抛业务异常，不静默返回 false。
    /// </summary>
    public async Task<bool> ReassignAsync(IReadOnlyCollection<long> taskIds, string userId,
        CancellationToken ct)
    {
        var ids = taskIds as long[] ?? [.. taskIds];
        if (ids.Length == 0)
        {
            throw new DomainException("任务id不能为空");
        }
        if (!long.TryParse(userId, out var assignee) || assignee <= 0)
        {
            throw new DomainException($"改派目标用户[{userId}]不合法");
        }

        var operatorId = currentUser.UserId;
        var changed = 0;
        foreach (var taskId in ids.Distinct())
        {
            var task = await runtime.GetTaskAsync(taskId, ct);
            if (task is null)
            {
                continue;
            }

            var instance = await runtime.GetInstanceAsync(task.InstanceId, ct);
            if (!await runtime.TryReserveTaskAsync(task, ct))
            {
                continue;
            }
            task.ClaimedBy = null;
            task.PendingHandlers = null;
            task.ApproverSnapshot = assignee.ToString(CultureInfo.InvariantCulture);
            await runtime.UpdateTaskAsync(task, ct);
            await runtime.DeleteTaskUsersAsync([taskId], ct);
            await runtime.AddTaskUsersAsync([new FlowTaskUser
            {
                Type = WorkflowUserType.Approver,
                UserId = assignee,
                TaskId = taskId,
                CreateBy = operatorId
            }], ct);
            await runtime.AddHisTasksAsync([new FlowHisTask
            {
                DefinitionId = task.DefinitionId,
                InstanceId = task.InstanceId,
                TaskId = task.Id,
                NodeCode = task.NodeCode,
                NodeName = task.NodeName,
                NodeType = task.NodeType,
                TargetNodeCode = task.NodeCode,
                TargetNodeName = task.NodeName,
                Approver = operatorId?.ToString(CultureInfo.CurrentCulture),
                CooperateType = "change_assignee",
                Collaborator = assignee.ToString(CultureInfo.CurrentCulture),
                SkipType = WorkflowSkipType.None,
                FlowStatus = WorkflowTaskStatus.Approval,
                FormBinding = task.FormBinding,
                Message = "改派办理人",
                Variable = instance?.Variable,
                CreateTime = task.CreateTime,
                UpdateTime = timeProvider.GetUtcNow().UtcDateTime
            }], ct);
            changed++;
        }

        if (changed == 0)
        {
            throw new DomainException("任务不存在或已办理，无法改派");
        }
        return true;
    }

    /// <summary>转办（源 transfer）：任务转给他人，原办理人失去待办。</summary>
    public Task<bool> TransferAsync(long taskId, IReadOnlyList<string> handlers, string? message, CancellationToken ct)
        => ChangeHandlersAsync(taskId, WorkflowUserType.Transfer, "transfer", handlers, [], message, ct);

    /// <summary>委派（源 depute）：委托人失去待办，受托人处理后回到委托人。</summary>
    public Task<bool> DeputeAsync(long taskId, IReadOnlyList<string> handlers, string? message, CancellationToken ct)
        => ChangeHandlersAsync(taskId, WorkflowUserType.Delegate, "delegate", handlers, [], message, ct);

    /// <summary>加签（源 addSignature）：追加同节点办理人，原办理人保留。</summary>
    public Task<bool> AddSignatureAsync(long taskId, IReadOnlyList<string> handlers, string? message,
        CancellationToken ct)
        => ChangeHandlersAsync(taskId, WorkflowUserType.Approver, "add_signer", handlers, [], message, ct);

    /// <summary>减签（源 reductionSignature）：移除指定办理人，至少保留一位。</summary>
    public Task<bool> ReduceSignatureAsync(long taskId, IReadOnlyList<string> handlers, string? message,
        CancellationToken ct)
        => ChangeHandlersAsync(taskId, null, "remove_signer", [], handlers, message, ct);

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

    /// <summary>
    /// 候选池任务认领：仅 candidate 兜底且尚无办理人的待办可认领；
    /// 认领以条件更新抢占（claimed_by 为空才成功），成功后写入办理人，之后按普通待办办理。
    /// </summary>
    public async Task<bool> ClaimAsync(long taskId, CancellationToken ct)
    {
        var task = await runtime.GetTaskAsync(taskId, ct)
                   ?? throw new DomainException("任务不存在或已办理!");
        var instance = await runtime.GetInstanceAsync(task.InstanceId, ct)
                       ?? throw new DomainException(WorkflowMessages.InstanceNotFound);
        if (instance.FlowStatus is WorkflowStatus.Finish or WorkflowStatus.Invalid
            or WorkflowStatus.Termination or WorkflowStatus.Cancel)
        {
            throw new DomainException("流程已结束，无法认领!");
        }

        var definition = await definitions.GetAsync(instance.DefinitionId, ct)
                         ?? throw new DomainException(WorkflowMessages.DefinitionNotFound);
        var node = (await definitions.GetNodesAsync(definition.Id, ct))
                       .FirstOrDefault(item => item.NodeCode == task.NodeCode)
                   ?? throw new DomainException($"节点【{task.NodeCode}】不存在");
        if (WorkflowApproverFallback.Parse(node).Mode != WorkflowFallbackMode.Candidate)
        {
            throw new DomainException("该任务不支持认领");
        }

        var userId = currentUser.UserId ?? throw new NotLoginException();
        var text = userId.ToString(CultureInfo.CurrentCulture);
        var users = await runtime.GetTaskUsersAsync([taskId], ct);
        if (users.Any(user => user.UserId == userId))
        {
            return true;
        }
        if (users.Count > 0)
        {
            throw new DomainException("任务已被认领!");
        }
        if (!await runtime.TryClaimTaskAsync(taskId, userId, ct))
        {
            throw new DomainException("任务已被他人认领!");
        }

        await runtime.AddTaskUsersAsync([WorkflowTaskWriter.NewUser(taskId, userId)], ct);
        Log.LogClaimed(logger, task.Id, text);
        return true;
    }

    /// <summary>办理人校验：不是本人办理时抛无权限异常（403），而不是通用业务异常（601）。</summary>
    public async Task EnsureAssigneeAsync(long taskId, long userId, CancellationToken ct)
    {
        if (!await IsAssigneeAsync(taskId, userId, ct))
        {
            throw new NotPermissionException("当前用户不是该任务的办理人!");
        }
    }

    public async Task<bool> IsAssigneeAsync(long taskId, long userId, CancellationToken ct)
    {
        var users = await runtime.GetTaskUsersAsync([taskId], ct);
        return users.Any(user => user.UserId == userId);
    }

    /// <summary>实例当前任一待办的办理人（作废/挂起类操作的权限判定）。</summary>
    public async Task<bool> IsInstanceAssigneeAsync(long instanceId, long userId, CancellationToken ct)
    {
        var tasks = await runtime.GetTasksAsync(instanceId, ct);
        if (tasks.Count == 0)
        {
            return false;
        }

        var users = await runtime.GetTaskUsersAsync(tasks.Select(task => task.Id).ToArray(), ct);
        return users.Any(user => user.UserId == userId);
    }

    /// <summary>
    /// 协作动作统一实现（源 <c>TaskServiceImpl.updateHandler</c>）：
    /// 校验当前人权限 → 写协作留痕（skipType=NONE、状态 approval）→ 移除/新增办理人权限。
    /// </summary>
    private async Task<bool> ChangeHandlersAsync(long taskId, string? addUserType, string cooperateType,
        IReadOnlyList<string> addHandlers, IReadOnlyList<string> reduceHandlers, string? message,
        CancellationToken ct)
    {
        var task = await runtime.GetTaskAsync(taskId, ct)
                   ?? throw new DomainException("任务不存在或已办理!");
        var instance = await runtime.GetInstanceAsync(task.InstanceId, ct)
                       ?? throw new DomainException(WorkflowMessages.InstanceNotFound);
        var userId = currentUser.UserId ?? throw new NotLoginException();
        await EnsureAssigneeAsync(taskId, userId, ct);

        var users = await runtime.GetTaskUsersAsync([taskId], ct);
        var todoUsers = users
            .Where(user => user.Type is WorkflowUserType.Approver or WorkflowUserType.Transfer or WorkflowUserType.Delegate)
            .ToList();
        if (todoUsers.Count == 0)
        {
            throw new DomainException("该任务没有待办办理人!");
        }

        var add = addHandlers.Where(handler => !string.IsNullOrWhiteSpace(handler))
            .Select(handler => handler.Trim())
            .Select(WorkflowVariables.ToUserId).OfType<long>()
            .Distinct()
            .ToList();
        var reduce = reduceHandlers.Where(handler => !string.IsNullOrWhiteSpace(handler))
            .Select(handler => handler.Trim())
            .Select(WorkflowVariables.ToUserId).OfType<long>()
            .Distinct()
            .ToList();

        switch (cooperateType)
        {
            case "transfer":
            case "delegate":
                if (add.Count == 0)
                {
                    throw new DomainException("请选择转办/委派的目标用户!");
                }
                if (users.Any(user => user.Type == addUserType && add.Contains(user.UserId)))
                {
                    throw new DomainException("该用户已在此任务中，请勿重复操作!");
                }
                reduce.Add(userId);
                break;
            case "add_signer":
                if (add.Count == 0)
                {
                    throw new DomainException("请选择加签用户!");
                }
                if (users.Any(user => user.Type == WorkflowUserType.Approver && add.Contains(user.UserId)))
                {
                    throw new DomainException("该用户已是该任务的办理人!");
                }
                break;
            case "remove_signer":
                if (reduce.Count == 0)
                {
                    throw new DomainException("请选择减签用户!");
                }
                var remains = todoUsers.Count(user => !reduce.Contains(user.UserId));
                if (remains < 1)
                {
                    throw new DomainException("减签后至少保留一位办理人!");
                }
                break;
        }

        // 目录校验必须先于版本抢占与任何留痕/删除/新增，非法目标不能留下半截写入。
        await EnsureAddTargetsAsync(add, ct);
        if (cooperateType == "remove_signer")
        {
            await EnsureReduceTargetsExistAsync(reduce, ct);
        }
        if (!await runtime.TryReserveTaskAsync(task, ct))
        {
            throw new DomainException(WorkflowMessages.TaskAlreadyDone);
        }

        await runtime.AddHisTasksAsync([new FlowHisTask
        {
            DefinitionId = task.DefinitionId,
            InstanceId = task.InstanceId,
            TaskId = task.Id,
            NodeCode = task.NodeCode,
            NodeName = task.NodeName,
            NodeType = task.NodeType,
            TargetNodeCode = task.NodeCode,
            TargetNodeName = task.NodeName,
            Approver = userId.ToString(CultureInfo.CurrentCulture),
            CooperateType = cooperateType,
            Collaborator = string.Join(",", (cooperateType == "remove_signer" ? reduce : add)
                .Select(id => id.ToString(CultureInfo.InvariantCulture))),
            SkipType = WorkflowSkipType.None,
            FlowStatus = WorkflowTaskStatus.Approval,
            FormBinding = task.FormBinding,
            Message = message,
            Variable = instance.Variable,
            CreateTime = task.CreateTime,
            UpdateTime = timeProvider.GetUtcNow().UtcDateTime
        }], ct);

        // 顺签：加签进排队队列，减签先作用于队列（当前持办人仍走原有权限校验）
        var nodeRatio = (await definitions.GetNodesAsync(task.DefinitionId, ct))
            .FirstOrDefault(node => node.NodeCode == task.NodeCode)?.NodeRatio;
        var sequence = WorkflowCooperate.IsSequence(nodeRatio);
        if (sequence)
        {
            var pending = WorkflowTaskSequence.Parse(task.PendingHandlers).ToList();
            var pendingChanged = false;
            if (cooperateType == "add_signer")
            {
                foreach (var handler in add)
                {
                    if (handler != userId && !pending.Contains(handler))
                    {
                        pending.Add(handler);
                        pendingChanged = true;
                    }
                }
            }
            else if (cooperateType == "remove_signer")
            {
                var removeIds = reduce.ToHashSet();
                pendingChanged = pending.RemoveAll(removeIds.Contains) > 0;
            }

            if (pendingChanged)
            {
                task.PendingHandlers = WorkflowTaskSequence.Serialize(pending);
                await runtime.UpdateTaskAsync(task, ct);
            }
        }

        foreach (var handler in reduce)
        {
            await runtime.DeleteTaskUserAsync(taskId, handler, ct);
        }
        if (add.Count > 0 && addUserType is not null && !(sequence && cooperateType == "add_signer"))
        {
            await runtime.AddTaskUsersAsync(add.Select(handler => new FlowTaskUser
            {
                Type = addUserType,
                UserId = handler,
                TaskId = taskId,
                CreateBy = userId
            }).ToList(), ct);
        }
        await taskWriter.SyncApproverSnapshotAsync(task, ct);
        return true;
    }

    /// <summary>新增办理人必须存在且启用；移动端还限定为操作人的直属部门。</summary>
    private async Task EnsureAddTargetsAsync(List<long> add, CancellationToken ct)
    {
        if (add.Count == 0)
        {
            return;
        }

        var enabled = (await directory.GetEnabledUserIdsAsync(add, ct)).ToHashSet();
        if (enabled.Count != add.Count)
        {
            throw new DomainException("目标用户不存在或已停用!");
        }

        if (!string.Equals(currentUser.LoginUser?.DeviceType, "app", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }
        if (currentUser.DeptId is not { } deptId || deptId <= 0)
        {
            throw new DomainException("当前用户未配置部门，无法选择转办/委派/加签目标!");
        }

        foreach (var userId in add)
        {
            var targetDeptId = await directory.GetUserDeptIdAsync(userId, ct);
            if (targetDeptId != deptId)
            {
                throw new DomainException("转办/委派/加签目标必须属于当前用户的直属部门!");
            }
        }
    }

    /// <summary>减签只移除既有权限，目标只需存在（停用用户也允许被清理）。</summary>
    private async Task EnsureReduceTargetsExistAsync(List<long> reduce, CancellationToken ct)
    {
        if (reduce.Count == 0)
        {
            return;
        }

        var existing = await directory.GetUserNamesAsync(reduce, ct);
        if (existing.Count != reduce.Count)
        {
            throw new DomainException("减签目标用户不存在!");
        }
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "候选任务认领：taskId={TaskId} user={User}")]
        public static partial void LogClaimed(ILogger logger, long taskId, string user);
    }
}
