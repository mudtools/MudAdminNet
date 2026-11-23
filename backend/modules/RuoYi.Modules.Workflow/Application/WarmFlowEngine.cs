using System.Globalization;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Contracts.Directory;
using RuoYi.Api.Contracts.Events;
using RuoYi.Api.Contracts.Push;
using RuoYi.Modules.Workflow.Application.Completion;
using RuoYi.Modules.Workflow.Application.Listeners;
using RuoYi.Modules.Workflow.Application.Ports;
using RuoYi.Modules.Workflow.Domain;
using RuoYi.Modules.Workflow.Dtos;
using RuoYi.SharedKernel.Options;

namespace RuoYi.Modules.Workflow.Application;

/// <summary>
/// 流程引擎（对应源 warm-flow TaskServiceImpl / InsServiceImpl 的核心流转语义，去掉 LiteFlow 编排）。
/// 已实现：发起、通过、退回、任意跳转、终止、撤销、作废、挂起/激活、变量合并、
/// 会签/票签/或签、委派/转办/加减签、跳转条件求值、事件等待、定时启动、节点/定义/全局监听器。
/// 并发安全：待办关闭为条件更新（后到者失败），事件等待行由扫描侧抢占后串行处理。
/// </summary>
public sealed partial class WarmFlowEngine(
    IFlowDefinitionRepository definitions,
    IFlowEngineRepository runtime,
    WorkflowAssigneeService assignees,
    IWorkflowSpelBeanResolver spelBeans,
    ICurrentUser currentUser,
    IEnumerable<IFlowProcessListener> processListeners,
    WorkflowListenerDispatcher listeners,
    IMessageService messages,
    IProcessEventPublisher processEventPublisher,
    WorkflowCompletionChain completionChain,
    WorkflowAutomationExecutor automation,
    ISystemDirectory directory,
    TimeProvider timeProvider,
    IOptions<DisplayOptions> displayOptions,
    ILogger<WarmFlowEngine> logger)
{
    /// <summary>发起流程（源 TaskService.start）：实例 + 申请人节点待办 + 办理人 + 业务扩展</summary>
    public async Task<long> StartAsync(FlowStartBo bo, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(bo.BusinessId))
        {
            throw new DomainException("业务id不能为空");
        }

        var definition = await ResolveDefinitionAsync(bo, ct);
        if (definition.ActivityStatus != WorkflowActivityStatus.Active)
        {
            throw new DomainException("流程定义已挂起，不允许发起!");
        }

        // 同一业务单据不允许并行存在多个未结束实例（撤回/作废/终止/完成后可重新发起）
        var existing = await runtime.GetInstanceByBusinessIdAsync(bo.BusinessId!, ct);
        if (existing is not null
            && existing.FlowStatus is not (WorkflowStatus.Finish or WorkflowStatus.Invalid
                or WorkflowStatus.Termination or WorkflowStatus.Cancel))
        {
            throw new DomainException("该业务已存在进行中的流程实例，请勿重复发起!");
        }

        var nodes = await definitions.GetNodesAsync(definition.Id, ct);
        var skips = await definitions.GetSkipsAsync(definition.Id, ct);
        var applyNode = WorkflowPath.ResolveApplyNode(nodes, skips);
        var startNode = nodes.FirstOrDefault(node => node.NodeType == WorkflowNodeType.Start)
                        ?? throw new DomainException(WorkflowMessages.LostStartNode);
        var initiatorId = currentUser.UserId ?? throw new ServiceException("当前用户未登录");

        // 引擎内置变量覆盖调用方同名键（大小写不敏感），避免写入 initiator / INITIATOR 双键
        var variables = WorkflowVariables.CopyMap(bo.Variables);
        WorkflowVariables.SetBuiltIn(variables, WorkflowConstants.Initiator, initiatorId);
        WorkflowVariables.SetBuiltIn(variables, WorkflowConstants.BusinessId, bo.BusinessId);
        if (currentUser.DeptId is { } deptId)
        {
            variables.TryAdd(WorkflowConstants.InitiatorDeptId, deptId);
        }

        // 开始监听器：源 InsServiceImpl.start 在算下一节点之前执行，此时实例尚未创建
        await listeners.NotifyAsync(WorkflowListenerTypes.Start, new WorkflowListenerContext
        {
            Definition = definition,
            Node = startNode,
            Variables = variables,
            Approvers = new Dictionary<long, List<long>>(),
            ApplyNodeCode = applyNode.NodeCode,
            Handler = initiatorId.ToString(CultureInfo.CurrentCulture),
            SkipType = WorkflowSkipType.Pass
        }, ct);

        var instance = new FlowInstance
        {
            DefinitionId = definition.Id,
            BusinessId = bo.BusinessId!,
            NodeType = applyNode.NodeType,
            NodeCode = applyNode.NodeCode,
            NodeName = applyNode.NodeName,
            Variable = WorkflowVariables.Serialize(variables),
            FlowStatus = WorkflowStatus.Waiting,
            ActivityStatus = WorkflowActivityStatus.Active,
            DefJson = BuildSnapshot(definition, nodes, skips),
            // 发起人显式落库：撤销/挂起/作废的权限判定与 ${initiator} 回退都依赖它
            CreateBy = initiatorId
        };
        await runtime.AddInstanceAsync(instance, ct);

        var task = NewTask(instance, applyNode, definition);
        await runtime.AddTasksAsync([task], ct);
        await runtime.AddUsersAsync([NewUser(task.Id, initiatorId)], ct);
        await AddBoundaryWaitsAsync(nodes, applyNode, instance, task.Id, ct);
        await AddTaskTimeoutWaitAsync(applyNode, instance, task.Id, ct);

        // 分派 → 落实办理人 → 创建（源 InsServiceImpl.start 的 assignment/endCreateListener 两段）
        var planned = new Dictionary<long, List<long>> { [task.Id] = [initiatorId] };
        var desiredApprovers = new Dictionary<long, List<long>>(planned);
        var context = new WorkflowListenerContext
        {
            Definition = definition,
            Instance = instance,
            Node = startNode,
            NextNodes = [applyNode],
            NextTasks = [task],
            Variables = variables,
            Approvers = desiredApprovers,
            ApplyNodeCode = applyNode.NodeCode,
            Handler = initiatorId.ToString(CultureInfo.CurrentCulture),
            SkipType = WorkflowSkipType.Pass
        };
        await listeners.NotifyAsync(WorkflowListenerTypes.Assignment, context, ct);
        await ApplyApproverOverridesAsync(planned, desiredApprovers, new HashSet<long>(), ct);
        await DispatchCreateAsync(definition, instance, [applyNode], [task], variables, applyNode.NodeCode,
            initiatorId.ToString(CultureInfo.CurrentCulture), null, WorkflowSkipType.Pass, ct);

        instance.Variable = WorkflowVariables.Serialize(variables);
        await runtime.UpdateInstanceAsync(instance, ct);

        var businessCode = bo.BusinessCode ?? bo.FlowInstanceBizExtBo?.BusinessCode;
        var businessTitle = bo.BusinessTitle ?? bo.FlowInstanceBizExtBo?.BusinessTitle;
        if (!string.IsNullOrWhiteSpace(businessCode) || !string.IsNullOrWhiteSpace(businessTitle))
        {
            await runtime.AddBizExtAsync(new FlowInstanceBizExt
            {
                BusinessCode = businessCode,
                BusinessTitle = businessTitle,
                InstanceId = instance.Id,
                BusinessId = instance.BusinessId
            }, ct);
        }

        await NotifyListenersAsync(instance, ct);
        return instance.Id;
    }

    /// <summary>按业务 id 删除流程实例（对应源 workflowService.deleteInstance：业务单据删除时联动清理）</summary>
    public async Task<bool> DeleteByBusinessIdsAsync(IReadOnlyCollection<string> businessIds, CancellationToken ct)
    {
        var instances = await runtime.GetInstancesByBusinessIdsAsync(businessIds, ct);
        if (instances.Count == 0)
        {
            return false;
        }

        await runtime.DeleteInstancesCascadeAsync(instances.Select(instance => instance.Id).ToArray(), ct);
        return true;
    }

    /// <summary>按实例 id 删除流程实例（源 deleteByInstanceIds：级联逻辑删除待办/办理人/历史任务）</summary>
    public async Task<bool> DeleteByInstanceIdsAsync(IReadOnlyCollection<long> instanceIds, CancellationToken ct)
    {
        var ids = instanceIds as long[] ?? [.. instanceIds];
        if (ids.Length == 0)
        {
            return false;
        }
        return await runtime.DeleteInstancesCascadeAsync(ids, ct) > 0;
    }

    /// <summary>
    /// 广播流程状态变化（对应源 ProcessEvent 发布）：
    /// ① 进程内业务回写（IFlowProcessListener，如请假单状态）；
    /// ② 跨栈回调（IProcessEventPublisher，过渡期通知仍在 Java 侧的业务/流程；默认关闭）。
    /// 跨栈投递失败只记日志，不影响本地事务（最终一致）。
    /// </summary>
    private async Task NotifyListenersAsync(FlowInstance instance, CancellationToken ct)
    {
        foreach (var listener in processListeners)
        {
            await listener.OnStatusChangedAsync(instance.BusinessId, instance.FlowStatus, ct);
        }

        var definition = await definitions.GetAsync(instance.DefinitionId, ct);
        await processEventPublisher.PublishAsync(new ProcessEventSnapshot(
            instance.Id,
            definition?.FlowCode ?? string.Empty,
            instance.NodeCode,
            instance.FlowStatus,
            null,
            instance.CreateBy,
            timeProvider.GetUtcNow().UtcDateTime), ct);
    }

    /// <summary>办理任务（源 TaskService.skip）：关闭当前待办 → 写历史 → 生成下一节点待办/结束流程</summary>
    public async Task<bool> CompleteAsync(FlowCompleteBo bo, CancellationToken ct)
    {
        // 办理前置链路（docs §5.6：LiteFlow 办理链 → 显式责任链）：
        // 步骤 1 加载与权限校验、步骤 2 变量归一 + START 监听器；步骤 3（下一节点解析）
        // 必须在委派/会签短路判定之后执行，保持与源端 skip 的时序一致。
        var completion = new WorkflowCompletionContext(bo);
        await completionChain.ExecuteAsync(completion, ct, toOrder: 200);

        var task = completion.Task;
        var instance = completion.Instance;
        var definition = completion.Definition;
        var nodes = completion.Nodes;
        var userId = completion.UserId;
        var reject = completion.Reject;
        var skipType = completion.SkipType;
        var variableMap = completion.VariableMap;
        var applyNodeCode = completion.ApplyNodeCode;
        var variableJson = completion.VariableJson;

        // 办理人节点只允许提交：驳回/退回会把「只填单」变成跳过审批的旁路
        if (reject && WorkflowNodeKindConfig.Parse(completion.CurrentNode).IsRecipient)
        {
            throw new DomainException("办理人节点只能提交，不能退回或驳回");
        }

        // 委派办理：受托人处理完成后回到委托人，流程不推进（源 TaskServiceImpl.handleDepute）
        if (await HandleDeputeAsync(task, userId, bo.Message, ct))
        {
            return true;
        }

        // 会签/票签：未达阈值时仅记录当前人并保留任务，不推进流程（源 TaskServiceImpl.cooperate）
        if (await HandleCooperateAsync(task, userId, reject, bo.Message, variableJson, ct))
        {
            return true;
        }

        // 步骤 3：下一节点解析 + 落点白名单校验 + 网关分支展开
        await completionChain.ExecuteAsync(completion, ct, fromOrder: 300);
        var nextNodes = completion.NextNodes;
        var targetNode = completion.TargetNode;
        var lastHis = completion.LastHis;

        // 抄送/自动化节点就地执行并继续解析，返回真正需要阻塞的节点（退回不穿透）
        if (!reject && nextNodes.Count > 0)
        {
            nextNodes = (await ResolveBlockingNodesAsync(definition, instance, nodes, completion.Skips,
                nextNodes, variableMap, ct)).ToList();
            targetNode = nextNodes.FirstOrDefault() ?? completion.TargetNode;
        }

        // 关闭当前待办并留痕（并发办理时后到者在此失败并整体回滚）
        await CloseTasksAsync([task], skipType,
            reject ? WorkflowTaskStatus.Back : WorkflowTaskStatus.Pass,
            targetNode, userId.ToString(CultureInfo.CurrentCulture), bo.Message, variableJson, ct, bo.FileId, requireAllClosed: true);

        var betweenNodes = nextNodes.Where(node => node.NodeType == WorkflowNodeType.Between).ToList();
        var plan = new NextTaskPlan();
        if (betweenNodes.Count == 0)
        {
            // 并行/包容分支汇合：仍有其它分支待办时保持运行中，等最后一条分支办结才结束实例
            var remaining = await runtime.GetTasksAsync(instance.Id, ct);
            if (remaining.Count > 0)
            {
                instance.FlowStatus = reject ? WorkflowStatus.Back : WorkflowStatus.Waiting;
            }
            else
            {
                var endNode = nextNodes.FirstOrDefault(node => node.NodeType == WorkflowNodeType.End) ?? targetNode;
                instance.FlowStatus = WorkflowStatus.Finish;
                instance.NodeType = endNode.NodeType;
                instance.NodeCode = endNode.NodeCode;
                instance.NodeName = endNode.NodeName;
                await InvalidateRemainingTasksAsync(instance.Id, WorkflowTaskStatus.Invalid, ct);
            }
        }
        else
        {
            // 并行/包容网关会一次生成多条待办（每个分支一条）
            plan = await CreateNextTasksAsync(instance, definition, betweenNodes, nodes, lastHis, reject, variableMap, ct);

            instance.FlowStatus = reject ? WorkflowStatus.Back : WorkflowStatus.Waiting;
            instance.NodeType = betweenNodes[0].NodeType;
            instance.NodeCode = betweenNodes[0].NodeCode;
            instance.NodeName = betweenNodes[0].NodeName;

            // 退回：其余并行待办失效（源 oneVoteVeto）
            if (reject)
            {
                await InvalidateRemainingTasksAsync(instance.Id, WorkflowTaskStatus.Invalid, ct, plan.Tasks[0].Id);
            }
        }

        // 分派 → 落实办理人 → 完成 → 创建（源 ListenerUtil 的 assignment/endCreateListener 两段）
        var desiredApprovers = new Dictionary<long, List<long>>(plan.Approvers);
        var finishContext = new WorkflowListenerContext
        {
            Definition = definition,
            Instance = instance,
            Node = completion.CurrentNode,
            Task = task,
            NextNodes = betweenNodes,
            NextTasks = plan.Tasks,
            Variables = variableMap,
            Approvers = desiredApprovers,
            ApplyNodeCode = applyNodeCode,
            Handler = userId.ToString(CultureInfo.CurrentCulture),
            Message = bo.Message,
            SkipType = skipType
        };
        await listeners.NotifyAsync(WorkflowListenerTypes.Assignment, finishContext, ct);
        await ApplyApproverOverridesAsync(plan.Approvers, desiredApprovers, plan.CatchEventTasks, ct);
        EnsureApprovers(plan);
        await listeners.NotifyAsync(WorkflowListenerTypes.Finish, finishContext, ct);
        await DispatchCreateAsync(definition, instance, betweenNodes, plan.Tasks, variableMap, applyNodeCode,
            userId.ToString(CultureInfo.CurrentCulture), bo.Message, skipType, ct);

        // 抄送/通知配置是一次性办理上下文（源 finish 结束后 removeVariables），不随实例长期保存
        variableMap.Remove(WorkflowVariables.FlowCopyList);
        variableMap.Remove(WorkflowVariables.MessageType);
        variableMap.Remove(WorkflowVariables.MessageNotice);
        instance.Variable = WorkflowVariables.Serialize(variableMap);
        await runtime.UpdateInstanceAsync(instance, ct);

        // 抄送落库（源 WorkflowGlobalListener：办理与退回都写抄送历史与 flow_user type=4，并推送站内消息）
        await AddCopyRecordsAsync(task, bo.FlowCopyList, ct);

        // 待办通知（源 finish：回退到申请人时只保留「已退回」结果消息，不重复催办）
        var backToApply = reject
                          && string.Equals(targetNode.NodeCode, applyNodeCode, StringComparison.Ordinal);
        if (backToApply)
        {
            await NotifyBackToApplyAsync(instance, definition, bo, ct);
        }
        else
        {
            await NotifyNextHandlersAsync(instance, definition, plan, bo, ct);
        }

        await NotifyListenersAsync(instance, ct);
        return true;
    }

    /// <summary>终止流程（源 terminationTask）：结束全部待办并置实例 termination</summary>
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
        var isAssignee = await IsAssigneeAsync(taskId, userId, ct);
        var isInitiator = instance.CreateBy == userId;
        if (!isAssignee && !isInitiator && !currentUser.IsAdmin)
        {
            throw new ServiceException("权限不足，无法终止流程!");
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
        await CloseTasksAsync(tasks, WorkflowSkipType.None, WorkflowTaskStatus.Termination,
            null, userId.ToString(CultureInfo.CurrentCulture), bo.Comment, variableJson, ct);
        instance.Variable = variableJson;

        instance.FlowStatus = WorkflowStatus.Termination;
        await runtime.UpdateInstanceAsync(instance, ct);
        await NotifyListenersAsync(instance, ct);
        return true;
    }

    /// <summary>撤销流程（源 cancelProcessApply → revoke）：仅发起人或管理员</summary>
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
            throw new ServiceException("权限不足，无法撤销流程!");
        }
        if (instance.FlowStatus is WorkflowStatus.Finish or WorkflowStatus.Invalid
            or WorkflowStatus.Termination or WorkflowStatus.Cancel)
        {
            throw new DomainException("流程已结束或已撤销，不能重复操作!");
        }

        var tasks = await runtime.GetTasksAsync(instance.Id, ct);
        await CloseTasksAsync(tasks, WorkflowSkipType.Reject, WorkflowTaskStatus.Cancel,
            null, userId.ToString(CultureInfo.CurrentCulture), bo.Message, instance.Variable, ct);

        instance.FlowStatus = WorkflowStatus.Cancel;
        await runtime.UpdateInstanceAsync(instance, ct);
        await NotifyListenersAsync(instance, ct);
        return true;
    }

    /// <summary>作废流程（源 invalid）：结束全部待办并置实例 invalid</summary>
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
        var isAssignee = await IsInstanceAssigneeAsync(instance.Id, userId, ct);
        if (!isAssignee && instance.CreateBy != userId && !currentUser.IsAdmin)
        {
            throw new ServiceException("权限不足，无法作废流程!");
        }

        var tasks = await runtime.GetTasksAsync(instance.Id, ct);
        await CloseTasksAsync(tasks, WorkflowSkipType.None, WorkflowTaskStatus.Invalid,
            null, userId.ToString(CultureInfo.CurrentCulture), bo.Comment, instance.Variable, ct);

        instance.FlowStatus = WorkflowStatus.Invalid;
        await runtime.UpdateInstanceAsync(instance, ct);
        await NotifyListenersAsync(instance, ct);
        return true;
    }

    /// <summary>
    /// 挂起/激活实例（源 insService.active/unActive）：
    /// 已结束实例不可挂起/激活；仅发起人或管理员可操作；状态未变化时幂等返回 true。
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
            && !await IsInstanceAssigneeAsync(instance.Id, userId, ct))
        {
            throw new ServiceException("权限不足，只有发起人、当前办理人或管理员可以挂起/激活流程!");
        }

        var target = active ? WorkflowActivityStatus.Active : WorkflowActivityStatus.Suspended;
        if (instance.ActivityStatus == target)
        {
            return true;
        }

        instance.ActivityStatus = target;
        var updated = await runtime.UpdateInstanceAsync(instance, ct);
        await NotifyListenersAsync(instance, ct);
        Log.LogInformation1(logger, instance.Id, active, userId);
        return updated;
    }

    /// <summary>更新流程变量（源 updateVariable：合并写入实例）</summary>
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

        instance.Variable = WorkflowVariables.Merge(instance.Variable,
            new Dictionary<string, object?> { [bo.Key.Trim()] = bo.Value });
        return await runtime.UpdateInstanceAsync(instance, ct);
    }

    private async Task<FlowDefinition> ResolveDefinitionAsync(FlowStartBo bo, CancellationToken ct)
    {
        if (bo.DefinitionId is { } definitionId)
        {
            return await definitions.GetAsync(definitionId, ct)
                   ?? throw new DomainException(WorkflowMessages.DefinitionNotFound);
        }
        if (string.IsNullOrWhiteSpace(bo.FlowCode))
        {
            throw new DomainException("流程编码与流程定义id不能同时为空");
        }

        var siblings = await definitions.GetByFlowCodeAsync(bo.FlowCode!, ct);
        return siblings.Where(item => item.IsPublish == WorkflowPublishStatus.Published)
                   .OrderByDescending(item => item.Id)
                   .FirstOrDefault()
               ?? throw new DomainException($"流程【{bo.FlowCode}】未发布，无法发起!");
    }

    /// <summary>
    /// 触发事件等待（定时到点或收到消息）：关闭等待任务（系统留痕）→ 按 PASS 跳转继续流转。
    /// 重复型定时事件按 FIXED 间隔推进下一次触发时间；其余触发后置 DEAD。
    /// </summary>
    public async Task<bool> FireEventAsync(long eventWaitId, string? payload, CancellationToken ct)
    {
        var wait = await runtime.GetEventWaitAsync(eventWaitId, ct)
                   ?? throw new DomainException("事件等待记录不存在!");
        // RUNNING 表示已被扫描侧抢占（lock_owner 持有租约），同样允许执行
        if (wait.Status is not (WorkflowEventWaitStatus.Waiting or WorkflowEventWaitStatus.Running))
        {
            return false;
        }

        // 边界事件：挂载在待办上的定时/消息事件，触发后按是否中断处理附属待办并走边界分支
        if (wait.EventType is WorkflowEventType.TimerBoundary or WorkflowEventType.MessageBoundary)
        {
            return await FireBoundaryEventAsync(wait, payload, ct);
        }

        var instance = await runtime.GetInstanceAsync(wait.InstanceId ?? 0, ct)
                       ?? throw new DomainException(WorkflowMessages.InstanceNotFound);

        // 挂起期间不消费任何实例事件（定时/任务超时顺延，消息保持待触发）
        if (instance.ActivityStatus != WorkflowActivityStatus.Active)
        {
            return await DeferSuspendedEventAsync(wait, instance, ct);
        }

        var task = wait.AttachedTaskId is { } attached
            ? await runtime.GetTaskAsync(attached, ct)
            : null;
        if (task is null && !string.IsNullOrWhiteSpace(wait.NodeCode))
        {
            task = await runtime.GetTaskByNodeAsync(instance.Id, wait.NodeCode!, ct);
        }
        if (task is null)
        {
            wait.Status = WorkflowEventWaitStatus.Dead;
            wait.LastError = "等待任务已不存在";
            ClearEventLock(wait);
            await runtime.UpdateEventWaitAsync(wait, ct);
            return false;
        }

        var definition = await definitions.GetAsync(instance.DefinitionId, ct)
                         ?? throw new DomainException(WorkflowMessages.DefinitionNotFound);
        var nodes = await definitions.GetNodesAsync(definition.Id, ct);
        var skips = await definitions.GetSkipsAsync(definition.Id, ct);

        await CloseTasksAsync([task], WorkflowSkipType.Pass, WorkflowTaskStatus.AutoPass, null, "system",
            $"事件触发[{wait.EventType}]", instance.Variable, ct);

        await AdvanceAfterAutoPassAsync(instance, definition, nodes, skips, task, ct);

        // 等待行一次性消耗：任务已关闭，后续重复触发无对应待办（重复型定时事件应在节点再次进入时重新建行）
        wait.RepeatCount = (wait.RepeatCount ?? 0) + 1;
        if (!string.IsNullOrWhiteSpace(payload))
        {
            wait.Payload = payload;
        }
        wait.NextTriggerAt = null;
        wait.Status = WorkflowEventWaitStatus.Dead;
        ClearEventLock(wait);
        await runtime.UpdateEventWaitAsync(wait, ct);

        await NotifyListenersAsync(instance, ct);
        return true;
    }

    /// <summary>
    /// 挂起期间的事件顺延：不流转、不消耗、不报错。
    /// 定时类顺延一小时（避免每轮扫描重复命中），消息类保持待触发等激活后再投递；锁字段一并释放。
    /// </summary>
    private async Task<bool> DeferSuspendedEventAsync(FlowEventWait wait, FlowInstance instance,
        CancellationToken ct)
    {
        wait.Status = WorkflowEventWaitStatus.Waiting;
        if (wait.EventType.StartsWith("TIMER", StringComparison.Ordinal))
        {
            wait.NextTriggerAt = timeProvider.GetUtcNow().UtcDateTime.AddHours(1);
        }
        ClearEventLock(wait);
        await runtime.UpdateEventWaitAsync(wait, ct);
        Log.LogInformation2(logger, instance.Id, wait.EventType, wait.NodeCode);
        return false;
    }

    /// <summary>释放事件等待行的抢占租约字段</summary>
    private static void ClearEventLock(FlowEventWait wait)
    {
        wait.LockOwner = null;
        wait.LockUntil = null;
    }

    /// <summary>
    /// 边界事件触发（BPMN boundary event，对应 flow_event_wait 的 TIMER_BOUNDARY/MESSAGE_BOUNDARY）：
    /// 按 <c>attached_to_node_code</c> 的附属待办定位 → 中断型关闭附属待办并按边界节点 PASS 跳转继续流转；
    /// 非中断型保留附属待办，并行开出边界分支。同任务上的其它边界等待行由 <see cref="CloseTasksAsync"/> 一并取消。
    /// </summary>
    private async Task<bool> FireBoundaryEventAsync(FlowEventWait wait, string? payload, CancellationToken ct)
    {
        var instance = await runtime.GetInstanceAsync(wait.InstanceId ?? 0, ct)
                       ?? throw new DomainException(WorkflowMessages.InstanceNotFound);
        if (instance.ActivityStatus != WorkflowActivityStatus.Active)
        {
            return await DeferSuspendedEventAsync(wait, instance, ct);
        }

        var task = wait.AttachedTaskId is { } attached ? await runtime.GetTaskAsync(attached, ct) : null;
        if (task is null)
        {
            wait.Status = WorkflowEventWaitStatus.Dead;
            wait.NextTriggerAt = null;
            wait.LastError = "边界事件附属待办已不存在";
            ClearEventLock(wait);
            await runtime.UpdateEventWaitAsync(wait, ct);
            return false;
        }

        var definition = await definitions.GetAsync(instance.DefinitionId, ct)
                         ?? throw new DomainException(WorkflowMessages.DefinitionNotFound);
        var nodes = await definitions.GetNodesAsync(definition.Id, ct);
        var skips = await definitions.GetSkipsAsync(definition.Id, ct);
        var boundaryNode = nodes.FirstOrDefault(node => node.NodeCode == wait.NodeCode)
                           ?? throw new DomainException($"边界事件节点【{wait.NodeCode}】不存在");

        if (wait.EventType == WorkflowEventType.MessageBoundary && !string.IsNullOrWhiteSpace(payload))
        {
            wait.Payload = payload;
        }

        var variableMap = WorkflowVariables.ToMap(instance.Variable);
        var nextNode = WorkflowPath.ResolveNextNode(nodes, skips, boundaryNode.NodeCode, WorkflowSkipType.Pass, null);
        var nextNodes = WorkflowPath.ExpandGateway(nodes, skips, nextNode, variableMap, spelBeans).ToList();
        var betweenNodes = nextNodes.Where(node => node.NodeType == WorkflowNodeType.Between).ToList();
        var targetNode = nextNodes.FirstOrDefault() ?? nextNode;
        var eventLabel = WorkflowEventNames.EventTypeName(wait.EventType);

        if (IsInterrupting(boundaryNode))
        {
            await CloseTasksAsync([task], WorkflowSkipType.Pass, WorkflowTaskStatus.AutoPass, targetNode, "system",
                $"边界事件[{eventLabel}]触发", instance.Variable, ct);
        }

        var plan = new NextTaskPlan();
        if (betweenNodes.Count == 0)
        {
            var remaining = await runtime.GetTasksAsync(instance.Id, ct);
            if (remaining.Count == 0)
            {
                var endNode = nextNodes.FirstOrDefault(node => node.NodeType == WorkflowNodeType.End) ?? nextNode;
                instance.FlowStatus = WorkflowStatus.Finish;
                instance.NodeType = endNode.NodeType;
                instance.NodeCode = endNode.NodeCode;
                instance.NodeName = endNode.NodeName;
                await InvalidateRemainingTasksAsync(instance.Id, WorkflowTaskStatus.Invalid, ct);
            }
        }
        else
        {
            plan = await CreateNextTasksAsync(instance, definition, betweenNodes, nodes, lastHis: null, reject: false, variableMap, ct);
            instance.FlowStatus = WorkflowStatus.Waiting;
            instance.NodeType = betweenNodes[0].NodeType;
            instance.NodeCode = betweenNodes[0].NodeCode;
            instance.NodeName = betweenNodes[0].NodeName;
        }

        var applyNodeCode = WorkflowPath.ResolveApplyNode(nodes, skips).NodeCode;
        var desiredApprovers = new Dictionary<long, List<long>>(plan.Approvers);
        var context = new WorkflowListenerContext
        {
            Definition = definition,
            Instance = instance,
            Node = boundaryNode,
            Task = task,
            NextNodes = betweenNodes,
            NextTasks = plan.Tasks,
            Variables = variableMap,
            Approvers = desiredApprovers,
            ApplyNodeCode = applyNodeCode,
            Handler = "system",
            SkipType = WorkflowSkipType.Pass
        };
        await listeners.NotifyAsync(WorkflowListenerTypes.Assignment, context, ct);
        await ApplyApproverOverridesAsync(plan.Approvers, desiredApprovers, plan.CatchEventTasks, ct);
        EnsureApprovers(plan);
        await listeners.NotifyAsync(WorkflowListenerTypes.Finish, context, ct);
        await DispatchCreateAsync(definition, instance, betweenNodes, plan.Tasks, variableMap, applyNodeCode,
            "system", null, WorkflowSkipType.Pass, ct);

        instance.Variable = WorkflowVariables.Serialize(variableMap);
        await runtime.UpdateInstanceAsync(instance, ct);

        wait.RepeatCount = (wait.RepeatCount ?? 0) + 1;
        wait.NextTriggerAt = null;
        wait.Status = WorkflowEventWaitStatus.Dead;
        ClearEventLock(wait);
        await runtime.UpdateEventWaitAsync(wait, ct);

        await NotifyListenersAsync(instance, ct);
        return true;
    }

    /// <summary>为新建待办登记边界事件等待行（<c>attached_to_node_code</c> 指向本节点）</summary>
    private async Task AddBoundaryWaitsAsync(IReadOnlyList<FlowNode> nodes, FlowNode node, FlowInstance instance,
        long taskId, CancellationToken ct)
    {
        foreach (var boundary in nodes.Where(item => item.AttachedToNodeCode == node.NodeCode))
        {
            if (WorkflowNodeEventConfig.Parse(boundary) is not { IsBoundaryEvent: true } config)
            {
                continue;
            }

            await runtime.AddEventWaitAsync(
                config.ToWait(instance.DefinitionId, instance.Id, boundary.NodeCode, taskId,
                    timeProvider.GetUtcNow().UtcDateTime, defaultZone: displayOptions.Value.Resolve()), ct);
        }
    }

    /// <summary>为新建待办登记任务超时等待行（节点 ext 配置 timeout 时启用，到点自动审批）</summary>
    private async Task AddTaskTimeoutWaitAsync(FlowNode node, FlowInstance instance, long taskId,
        CancellationToken ct)
    {
        if (WorkflowNodeTimeout.CreateWait(node, instance.DefinitionId, instance.Id, taskId, timeProvider.GetUtcNow().UtcDateTime)
            is { } wait)
        {
            await runtime.AddEventWaitAsync(wait, ct);
        }
    }
    /// <summary>边界事件是否中断（interrupting 为空默认中断，兼容 Y/N、true/false、1/0）</summary>
    private static bool IsInterrupting(FlowNode node)
    {
        var text = node.Interrupting?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return true;
        }
        if (text.Equals("N", StringComparison.OrdinalIgnoreCase) || text == "0")
        {
            return false;
        }
        return !bool.TryParse(text, out var flag) || flag;
    }

    /// <summary>
    /// 启动事件触发（对应源 <c>InsService.startByTimer</c>，定时启动与消息启动共用）：按等待行定位开始节点 →
    /// 生成实例与申请节点待办 → 申请节点自动通过（AUTO_PASS，启动事件没有人工申请人）→ 按跳转线生成后续待办。
    /// <para>
    /// <paramref name="advanceWait"/> 为 true 时由到期扫描/消息投递驱动：定时启动按触发策略推进或终结等待行，
    /// 消息启动订阅常驻（只累加触发次数、状态保持 WAITING）；为 false 时为运维手动补发，不读写等待行，
    /// 定时任务的下次触发时间与消息订阅均不受影响（源端同为「补发不推进」语义）。
    /// </para>
    /// 返回新建实例 id；扫描路径下定义/节点已不可用（等待行被置 DEAD）时返回 null。
    /// </summary>
    public async Task<long?> TryStartFromWaitAsync(long eventWaitId, string? businessId,
        IReadOnlyDictionary<string, object?>? extraVariables, bool advanceWait, CancellationToken ct)
    {
        var wait = await runtime.GetEventWaitAsync(eventWaitId, ct)
                   ?? throw new DomainException("事件等待记录不存在!");
        if (wait.EventType is not (WorkflowEventType.TimerStart or WorkflowEventType.MessageStart))
        {
            throw new DomainException($"只有启动类事件（定时启动/消息启动）支持触发，当前事件类型为 {wait.EventType}");
        }

        // 消息启动订阅常驻：只累加触发次数；定时启动触发后按策略推进或终结
        var isMessageStart = wait.EventType == WorkflowEventType.MessageStart;
        if (wait.Status is not (WorkflowEventWaitStatus.Waiting or WorkflowEventWaitStatus.Retry
            or WorkflowEventWaitStatus.Running))
        {
            if (advanceWait)
            {
                return null;
            }
            throw new DomainException(
                $"等待记录状态为[{WorkflowEventNames.StatusName(wait.Status)}]，只有待触发的记录可以补发!");
        }

        var definition = wait.DefinitionId is { } definitionId
            ? await definitions.GetAsync(definitionId, ct)
            : null;
        if (definition is null
            || definition.IsPublish != WorkflowPublishStatus.Published
            || definition.ActivityStatus != WorkflowActivityStatus.Active)
        {
            if (!advanceWait)
            {
                throw new DomainException(definition is null
                    ? WorkflowMessages.DefinitionNotFound
                    : "流程定义未发布或已挂起，无法执行定时启动!");
            }
            wait.Status = WorkflowEventWaitStatus.Dead;
            wait.NextTriggerAt = null;
            wait.LastError = "流程定义未发布或已挂起，停止定时启动";
            ClearEventLock(wait);
            await runtime.UpdateEventWaitAsync(wait, ct);
            return null;
        }

        var nodes = await definitions.GetNodesAsync(definition.Id, ct);
        var skips = await definitions.GetSkipsAsync(definition.Id, ct);
        var startNode = nodes.FirstOrDefault(node => node.NodeCode == wait.NodeCode
                                                     && node.NodeType == WorkflowNodeType.Start);
        if (startNode is null)
        {
            if (!advanceWait)
            {
                throw new DomainException($"事件节点【{wait.NodeCode}】不是开始节点，无法执行定时启动!");
            }
            wait.Status = WorkflowEventWaitStatus.Dead;
            wait.NextTriggerAt = null;
            wait.LastError = $"事件节点【{wait.NodeCode}】不是开始节点";
            ClearEventLock(wait);
            await runtime.UpdateEventWaitAsync(wait, ct);
            return null;
        }

        // 启动事件没有登录用户：手动补发取当前用户，扫描/消息投递回退到定义创建人（审核留痕与 ${initiator} 解析都需要）
        var operatorId = currentUser.UserId ?? definition.CreateBy ?? 0;
        if (operatorId <= 0)
        {
            throw new DomainException("启动事件缺少发起人：请手动补发，或为流程定义保留创建人");
        }

        var plannedAt = wait.NextTriggerAt ?? timeProvider.GetUtcNow().UtcDateTime;
        var instanceBusinessId = string.IsNullOrWhiteSpace(businessId)
            ? isMessageStart
                ? $"M{wait.Id}_{plannedAt:yyyyMMddHHmmssfff}"
                : $"T{wait.Id}_{plannedAt:yyyyMMddHHmmss}"
            : businessId.Trim();

        var existing = await runtime.GetInstanceByBusinessIdAsync(instanceBusinessId, ct);
        if (existing is not null
            && existing.FlowStatus is not (WorkflowStatus.Finish or WorkflowStatus.Invalid
                or WorkflowStatus.Termination or WorkflowStatus.Cancel))
        {
            throw new DomainException($"业务【{instanceBusinessId}】已存在进行中的流程实例，请勿重复启动!");
        }

        // 变量顺序：开始节点默认变量 → 调用方补发变量 → 引擎内置变量
        var variables = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in WorkflowNodeEventConfig.ReadVariables(startNode.Ext))
        {
            variables[item.Key] = item.Value;
        }
        if (extraVariables is not null)
        {
            foreach (var item in extraVariables)
            {
                variables[item.Key] = item.Value;
            }
        }
        variables[WorkflowConstants.Initiator] = operatorId;
        variables[WorkflowConstants.BusinessId] = instanceBusinessId;
        if (currentUser.DeptId is { } deptId)
        {
            variables.TryAdd(WorkflowConstants.InitiatorDeptId, deptId);
        }

        var applyNode = WorkflowPath.ResolveApplyNode(nodes, skips);
        var instance = new FlowInstance
        {
            DefinitionId = definition.Id,
            BusinessId = instanceBusinessId,
            NodeType = applyNode.NodeType,
            NodeCode = applyNode.NodeCode,
            NodeName = applyNode.NodeName,
            Variable = WorkflowVariables.Merge(null, variables),
            FlowStatus = WorkflowStatus.Waiting,
            ActivityStatus = WorkflowActivityStatus.Active,
            DefJson = BuildSnapshot(definition, nodes, skips),
            CreateBy = operatorId
        };
        await runtime.AddInstanceAsync(instance, ct);

        var applyTask = NewTask(instance, applyNode, definition);
        await runtime.AddTasksAsync([applyTask], ct);
        await runtime.AddUsersAsync([NewUser(applyTask.Id, operatorId)], ct);

        // 申请节点自动通过：定时启动无人工申请人，按源 TaskStatus.AUTO_PASS 留痕后继续流转
        await CloseTasksAsync([applyTask], WorkflowSkipType.Pass, WorkflowTaskStatus.AutoPass, null, "system",
            $"定时启动[{wait.NodeCode}]自动通过申请节点", instance.Variable, ct);
        await AdvanceAfterAutoPassAsync(instance, definition, nodes, skips, applyTask, ct);

        if (advanceWait)
        {
            wait.RepeatCount = (wait.RepeatCount ?? 0) + 1;
            wait.LastError = null;
            if (isMessageStart)
            {
                // 消息启动是常驻订阅：每次投递都新建实例，等待行保持待触发、无排期时间
                wait.NextTriggerAt = null;
                wait.Status = WorkflowEventWaitStatus.Waiting;
            }
            else
            {
                var next = wait.TriggerType is null
                    ? null
                    : WorkflowEventTriggers.ComputeFollowingTrigger(wait.TriggerType, wait.TriggerInterval ?? string.Empty,
                        plannedAt, wait.RepeatCount.Value, wait.MaxRepeatCount);
                wait.NextTriggerAt = next;
                wait.Status = next is null ? WorkflowEventWaitStatus.Dead : WorkflowEventWaitStatus.Waiting;
            }
            ClearEventLock(wait);
            await runtime.UpdateEventWaitAsync(wait, ct);
        }

        await NotifyListenersAsync(instance, ct);
        return instance.Id;
    }

    /// <summary>
    /// 复活已死的等待行（对应源 ReviveEventCommand）：只处理 DEAD 行，重算排期并回到 WAITING。
    /// 定时类按触发策略从当前时间重算；消息类只恢复订阅（无触发时间）。
    /// </summary>
    public async Task<bool> ReviveEventAsync(long eventWaitId, CancellationToken ct)
    {
        var wait = await runtime.GetEventWaitAsync(eventWaitId, ct)
                   ?? throw new DomainException("事件等待记录不存在!");
        if (wait.Status != WorkflowEventWaitStatus.Dead)
        {
            throw new DomainException(
                $"只有已死(DEAD)的等待记录可以复活，当前状态为[{WorkflowEventNames.StatusName(wait.Status)}]");
        }

        if (wait.EventType is WorkflowEventType.TimerCatch or WorkflowEventType.TimerBoundary)
        {
            if (wait.AttachedTaskId is { } attachedTaskId && await runtime.GetTaskAsync(attachedTaskId, ct) is null)
            {
                throw new DomainException("等待任务已不存在，无法复活；请重新发起流程");
            }
            wait.NextTriggerAt = WorkflowEventTriggers.ComputeNextTrigger(wait.TriggerType, wait.TriggerInterval,
                timeProvider.GetUtcNow().UtcDateTime, wait.MaxRepeatCount, ResolveWaitZone(wait));
        }
        else if (wait.EventType is WorkflowEventType.TimerStart)
        {
            wait.NextTriggerAt = WorkflowEventTriggers.ComputeNextTrigger(wait.TriggerType, wait.TriggerInterval,
                timeProvider.GetUtcNow().UtcDateTime, wait.MaxRepeatCount, ResolveWaitZone(wait));
        }
        else
        {
            wait.NextTriggerAt = null;
        }

        wait.Status = WorkflowEventWaitStatus.Waiting;
        wait.RetryAt = null;
        wait.LastError = null;
        return await runtime.UpdateEventWaitAsync(wait, ct);
    }

    /// <summary>等待行时区：节点时区优先，未配置回退 Display:TimeZone（与创建时一致）</summary>
    private TimeZoneInfo? ResolveWaitZone(FlowEventWait wait)
        => WorkflowNodeEventConfig.ResolveZone(wait.Timezone, displayOptions.Value.Resolve());

    /// <summary>删除已结束的流程实例（对应源 DELETE /workflow/instance/deleteHisByInstanceIds：仅清理已结束实例）</summary>
    public async Task<bool> DeleteFinishedByInstanceIdsAsync(IReadOnlyCollection<long> instanceIds, CancellationToken ct)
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

    /// <summary>
    /// 自动通过（或事件触发）后的统一推进：按 PASS 定位下一节点 → 网关展开 → 生成待办/事件等待行与办理人 → 更新实例。
    /// <paramref name="closedTask"/> 为已关闭并留痕的待办；<paramref name="instance"/> 的变量须已合并完成。
    /// </summary>
    private async Task AdvanceAfterAutoPassAsync(FlowInstance instance, FlowDefinition definition,
        IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips, FlowTask closedTask, CancellationToken ct)
    {
        var variableMap = WorkflowVariables.ToMap(instance.Variable);
        var nextNode = WorkflowPath.ResolveNextNode(nodes, skips, closedTask.NodeCode, WorkflowSkipType.Pass, null);
        // 自动推进同样穿透抄送/自动化节点，保证与人工办理路径一致
        var nextNodes = await ResolveBlockingNodesAsync(definition, instance, nodes, skips,
            WorkflowPath.ExpandGateway(nodes, skips, nextNode, variableMap, spelBeans).ToList(),
            variableMap, ct);
        var betweenNodes = nextNodes.Where(node => node.NodeType == WorkflowNodeType.Between).ToList();
        var applyNodeCode = WorkflowPath.ResolveApplyNode(nodes, skips).NodeCode;

        var plan = new NextTaskPlan();
        if (betweenNodes.Count == 0)
        {
            var remaining = await runtime.GetTasksAsync(instance.Id, ct);
            if (remaining.Count == 0)
            {
                var endNode = nextNodes.FirstOrDefault(node => node.NodeType == WorkflowNodeType.End) ?? nextNode;
                instance.FlowStatus = WorkflowStatus.Finish;
                instance.NodeType = endNode.NodeType;
                instance.NodeCode = endNode.NodeCode;
                instance.NodeName = endNode.NodeName;
            }
        }
        else
        {
            plan = await CreateNextTasksAsync(instance, definition, betweenNodes, nodes, lastHis: null, reject: false, variableMap, ct);

            instance.FlowStatus = WorkflowStatus.Waiting;
            instance.NodeType = betweenNodes[0].NodeType;
            instance.NodeCode = betweenNodes[0].NodeCode;
            instance.NodeName = betweenNodes[0].NodeName;
        }

        // 系统自动推进同样经过分派/完成/创建监听器（抄送、消息等扩展不区分人工/自动办理）
        var desiredApprovers = new Dictionary<long, List<long>>(plan.Approvers);
        var context = new WorkflowListenerContext
        {
            Definition = definition,
            Instance = instance,
            Node = nodes.FirstOrDefault(node => node.NodeCode == closedTask.NodeCode),
            Task = closedTask,
            NextNodes = betweenNodes,
            NextTasks = plan.Tasks,
            Variables = variableMap,
            Approvers = desiredApprovers,
            ApplyNodeCode = applyNodeCode,
            Handler = "system",
            SkipType = WorkflowSkipType.Pass
        };
        await listeners.NotifyAsync(WorkflowListenerTypes.Assignment, context, ct);
        await ApplyApproverOverridesAsync(plan.Approvers, desiredApprovers, plan.CatchEventTasks, ct);
        EnsureApprovers(plan);
        await listeners.NotifyAsync(WorkflowListenerTypes.Finish, context, ct);
        await DispatchCreateAsync(definition, instance, betweenNodes, plan.Tasks, variableMap, applyNodeCode,
            "system", null, WorkflowSkipType.Pass, ct);

        instance.Variable = WorkflowVariables.Serialize(variableMap);
        await runtime.UpdateInstanceAsync(instance, ct);
    }

    /// <summary>一次流转新建的待办与办理人计划（监听器改写的落库依据）</summary>
    private sealed class NextTaskPlan
    {
        /// <summary>新建待办</summary>
        public List<FlowTask> Tasks { get; } = [];

        /// <summary>待办 id → 办理人 id</summary>
        public Dictionary<long, List<long>> Approvers { get; } = [];

        /// <summary>定时/消息捕获节点对应的待办（无办理人，由事件唤醒）</summary>
        public HashSet<long> CatchEventTasks { get; } = [];
    }

    /// <summary>
    /// 生成下一节点待办（源 <c>TaskServiceImpl.addTask</c> + <c>userService.taskAddUsers</c>）：
    /// 捕获事件节点只落等待行不派办理人；办理人解析失败先留空，留给分派监听器补齐。
    /// </summary>
    private async Task<NextTaskPlan> CreateNextTasksAsync(FlowInstance instance, FlowDefinition definition,
        IReadOnlyList<FlowNode> betweenNodes, IReadOnlyList<FlowNode> allNodes, FlowHisTask? lastHis, bool reject,
        IReadOnlyDictionary<string, object?>? variables, CancellationToken ct)
    {
        var plan = new NextTaskPlan();
        foreach (var node in betweenNodes)
        {
            var newTask = NewTask(instance, node, definition);
            await runtime.AddTasksAsync([newTask], ct);
            plan.Tasks.Add(newTask);

            // 定时/消息捕获节点：不派办理人，落一条事件等待行（由扫描/消息投递唤醒）
            if (WorkflowNodeEventConfig.Parse(node) is { IsCatchEvent: true } eventConfig)
            {
                await runtime.AddEventWaitAsync(eventConfig.ToWait(definition.Id, instance.Id, node.NodeCode,
                    newTask.Id, timeProvider.GetUtcNow().UtcDateTime,
                    defaultZone: displayOptions.Value.Resolve()), ct);
                plan.CatchEventTasks.Add(newTask.Id);
                continue;
            }

            IReadOnlyList<long> approvers;
            try
            {
                approvers = await ResolveNextApproversAsync(node, instance, lastHis, reject, variables, ct);
            }
            catch (DomainException)
            {
                // 源端 permissionList 允许由分派监听器写入；此处留空，派发后仍为空再拒绝
                approvers = [];
            }

            plan.Approvers[newTask.Id] = approvers.ToList();
            await runtime.AddUsersAsync(approvers.Select(id => NewUser(newTask.Id, id)).ToList(), ct);

            // 边界事件：挂载在本节点上的定时/消息边界为这条待办登记等待行
            await AddBoundaryWaitsAsync(allNodes, node, instance, newTask.Id, ct);
            await AddTaskTimeoutWaitAsync(node, instance, newTask.Id, ct);
        }
        return plan;
    }

    /// <summary>按监听器改写后的办理人重建待办权限（仅在与计划不同时才落库）</summary>
    private async Task ApplyApproverOverridesAsync(IDictionary<long, List<long>> planned,
        IDictionary<long, List<long>> desired, IReadOnlySet<long> catchEventTasks, CancellationToken ct)
    {
        foreach (var (taskId, users) in desired)
        {
            if (catchEventTasks.Contains(taskId))
            {
                continue;
            }
            var origin = planned.TryGetValue(taskId, out var value) ? value : null;
            if (!WorkflowListenerConfig.NeedsOverride(origin, users))
            {
                continue;
            }

            await runtime.DeleteUsersAsync([taskId], ct);
            await runtime.AddUsersAsync(users.Select(id => NewUser(taskId, id)).ToList(), ct);
            planned[taskId] = users;
        }
    }

    /// <summary>落库前校验：普通待办必须有办理人（源端节点未配置办理人时的失败语义）</summary>
    private static void EnsureApprovers(NextTaskPlan plan)
    {
        foreach (var task in plan.Tasks)
        {
            if (plan.CatchEventTasks.Contains(task.Id))
            {
                continue;
            }
            if (plan.Approvers.GetValueOrDefault(task.Id) is { Count: > 0 })
            {
                continue;
            }
            throw new DomainException($"节点【{task.NodeName ?? task.NodeCode}】未配置办理人，无法流转!");
        }
    }

    /// <summary>逐节点派发创建监听器（源 <c>ListenerUtil.endCreateListener</c>：node/task 指向新节点）</summary>
    private async Task DispatchCreateAsync(FlowDefinition definition, FlowInstance instance,
        IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowTask> tasks, IDictionary<string, object?> variables,
        string? applyNodeCode, string handler, string? message, string? skipType, CancellationToken ct)
    {
        foreach (var nextTask in tasks)
        {
            var context = new WorkflowListenerContext
            {
                Definition = definition,
                Instance = instance,
                Node = nodes.FirstOrDefault(node => node.NodeCode == nextTask.NodeCode),
                Task = nextTask,
                Variables = variables,
                Approvers = new Dictionary<long, List<long>>(),
                ApplyNodeCode = applyNodeCode,
                Handler = handler,
                Message = message,
                SkipType = skipType
            };
            await listeners.NotifyAsync(WorkflowListenerTypes.Create, context, ct);
        }
    }

    /// <summary>
    /// 驳回到申请人（对应源 POST /workflow/task/backProcess）：以 REJECT 跳到申请人节点；
    /// 当前已是申请人节点时拒绝。
    /// </summary>
    /// <summary>
    /// 驳回（源 warm-flow backProcess）：默认退到申请人节点；显式指定 <paramref name="targetNodeCode"/> 时
    /// 由办理链按落点白名单校验（仅允许已办理过或图中的上游节点），避免借驳回向前跳审批。
    /// </summary>
    public async Task<bool> BackProcessAsync(long taskId, string? targetNodeCode, string? message, string? fileId,
        CancellationToken ct)
    {
        var task = await runtime.GetTaskAsync(taskId, ct)
                   ?? throw new DomainException("任务不存在或已办理!");
        var nodes = await definitions.GetNodesAsync(task.DefinitionId, ct);
        var skips = await definitions.GetSkipsAsync(task.DefinitionId, ct);
        var applyNodeCode = WorkflowPath.ResolveApplyNode(nodes, skips).NodeCode;
        if (string.Equals(applyNodeCode, task.NodeCode, StringComparison.Ordinal))
        {
            throw new DomainException("当前已是申请人节点，无法退回!");
        }

        return await CompleteAsync(new FlowCompleteBo
        {
            TaskId = taskId,
            SkipType = WorkflowSkipType.Reject,
            TargetNodeCode = string.IsNullOrWhiteSpace(targetNodeCode) ? applyNodeCode : targetNodeCode.Trim(),
            Message = message,
            FileId = fileId
        }, ct);
    }

    /// <summary>
    /// 拿回（源 warm-flow <c>TaskServiceImpl.revoke</c> 语义的本端实现）：
    /// 办理人把自己刚办结的任务拿回，流程回到该节点重新待办。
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

        var userId = currentUser.UserId ?? throw new ServiceException("当前用户未登录");
        var isSuperAdmin = currentUser.LoginUser?.IsSuperAdmin == true;
        if (!isSuperAdmin && !string.Equals(his.Approver, userId.ToString(CultureInfo.CurrentCulture), StringComparison.Ordinal))
        {
            throw new ServiceException("只有原办理人可以拿回该任务!");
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

        // 该次办理之后若已有人继续办理，拿回会覆盖他人结论，直接拒绝
        // （比较基准取完成时刻 UpdateTime，历史数据缺失时回退任务创建时刻）
        var handledAfter = await runtime.CountApprovalHisTasksAfterAsync(instance.Id, his.Id,
            his.UpdateTime ?? his.CreateTime ?? timeProvider.GetUtcNow().UtcDateTime, ct);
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

        // 1) 当前待办全部失效（take_back 留痕；CloseTasks 内部同步取消边界/超时等待行）
        var pending = await runtime.GetTasksAsync(instance.Id, ct);
        await CloseTasksAsync(pending, WorkflowSkipType.None, WorkflowTaskStatus.TakeBack, node,
            userId.ToString(CultureInfo.CurrentCulture), message, instance.Variable, ct);

        // 2) 原节点重建待办 + 办理人权限（优先还原原任务办理人，缺失时回退历史办理人）
        var task = NewTask(instance, node, definition);
        await runtime.AddTasksAsync([task], ct);

        var restored = (await runtime.GetUsersAsync([his.TaskId], ct))
            .Select(user => user.ProcessedBy)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id!)
            .Distinct()
            .ToList();
        if (restored.Count == 0 && !string.IsNullOrWhiteSpace(his.Approver))
        {
            restored.Add(his.Approver!);
        }

        var restoredUsers = restored
            .Select(id => long.TryParse(id, out var parsed) && parsed > 0 ? (long?)parsed : null)
            .Where(id => id.HasValue)
            .Select(id => NewUser(task.Id, id!.Value))
            .ToList();
        if (restoredUsers.Count == 0)
        {
            throw new DomainException("原任务办理人已失效，无法拿回!");
        }
        await runtime.AddUsersAsync(restoredUsers, ct);

        await AddBoundaryWaitsAsync(nodes, node, instance, task.Id, ct);
        await AddTaskTimeoutWaitAsync(node, instance, task.Id, ct);

        // 3) 实例回到原节点待办态
        instance.NodeType = node.NodeType;
        instance.NodeCode = node.NodeCode;
        instance.NodeName = node.NodeName;
        instance.FlowStatus = WorkflowStatus.Waiting;
        await runtime.UpdateInstanceAsync(instance, ct);

        // 4) create 监听器 + 业务状态回写
        var variables = WorkflowVariables.ToMap(instance.Variable);
        await DispatchCreateAsync(definition, instance, [node], [task], variables, applyNodeCode,
            userId.ToString(CultureInfo.CurrentCulture), message, WorkflowSkipType.None, ct);
        await NotifyListenersAsync(instance, ct);
        return true;
    }

    /// <summary>
    /// 批量改派（对应源 FlwTaskServiceImpl.updateAssignee）：
    /// 删除任务现有办理人记录，按新用户重建 type=1 待办权限，并写一条协作留痕；
    /// 任务不存在或目标用户非法时抛业务异常，不再静默返回 false。
    /// </summary>
    public async Task<bool> UpdateAssigneeAsync(IReadOnlyCollection<long> taskIds, string userId,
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
            await runtime.DeleteUsersAsync([taskId], ct);
            await runtime.AddUsersAsync([new FlowUser
            {
                Type = WorkflowUserType.Approver,
                ProcessedBy = assignee.ToString(CultureInfo.CurrentCulture),
                Associated = taskId,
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
                FormCustom = task.FormCustom,
                FormPath = task.FormPath,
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

    /// <summary>转办（源 transfer）：任务转给他人，原办理人失去待办</summary>
    public Task<bool> TransferAsync(long taskId, IReadOnlyList<string> handlers, string? message, CancellationToken ct)
        => ChangeHandlersAsync(taskId, WorkflowUserType.Transfer, "transfer", handlers, [], message, ct);

    /// <summary>委派（源 depute）：委托人失去待办，受托人处理后回到委托人</summary>
    public Task<bool> DeputeAsync(long taskId, IReadOnlyList<string> handlers, string? message, CancellationToken ct)
        => ChangeHandlersAsync(taskId, WorkflowUserType.Depute, "delegate", handlers, [], message, ct);

    /// <summary>加签（源 addSignature）：追加同节点办理人，原办理人保留</summary>
    public Task<bool> AddSignatureAsync(long taskId, IReadOnlyList<string> handlers, string? message,
        CancellationToken ct)
        => ChangeHandlersAsync(taskId, WorkflowUserType.Approver, "add_signer", handlers, [], message, ct);

    /// <summary>减签（源 reductionSignature）：移除指定办理人，至少保留一位</summary>
    public Task<bool> ReduceSignatureAsync(long taskId, IReadOnlyList<string> handlers, string? message,
        CancellationToken ct)
        => ChangeHandlersAsync(taskId, null, "remove_signer", [], handlers, message, ct);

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
        var userId = currentUser.UserId ?? throw new ServiceException("当前用户未登录");
        await EnsureAssigneeAsync(taskId, userId, ct);

        var users = await runtime.GetUsersAsync([taskId], ct);
        var todoUsers = users
            .Where(user => user.Type is WorkflowUserType.Approver or WorkflowUserType.Transfer or WorkflowUserType.Depute)
            .ToList();
        if (todoUsers.Count == 0)
        {
            throw new DomainException("该任务没有待办办理人!");
        }

        var add = addHandlers.Where(handler => !string.IsNullOrWhiteSpace(handler))
            .Select(handler => handler.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var reduce = reduceHandlers.Where(handler => !string.IsNullOrWhiteSpace(handler))
            .Select(handler => handler.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();

        switch (cooperateType)
        {
            case "transfer":
            case "delegate":
                if (add.Count == 0)
                {
                    throw new DomainException("请选择转办/委派的目标用户!");
                }
                if (users.Any(user => user.Type == addUserType && add.Contains(user.ProcessedBy ?? string.Empty)))
                {
                    throw new DomainException("该用户已在此任务中，请勿重复操作!");
                }
                reduce.Add(userId.ToString(CultureInfo.CurrentCulture));
                break;
            case "add_signer":
                if (add.Count == 0)
                {
                    throw new DomainException("请选择加签用户!");
                }
                if (users.Any(user => user.Type == WorkflowUserType.Approver
                                      && add.Contains(user.ProcessedBy ?? string.Empty)))
                {
                    throw new DomainException("该用户已是该任务的办理人!");
                }
                break;
            case "remove_signer":
                if (reduce.Count == 0)
                {
                    throw new DomainException("请选择减签用户!");
                }
                var remains = todoUsers.Count(user => !reduce.Contains(user.ProcessedBy ?? string.Empty));
                if (remains < 1)
                {
                    throw new DomainException("减签后至少保留一位办理人!");
                }
                break;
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
            Collaborator = string.Join(",", cooperateType == "remove_signer" ? reduce : add),
            SkipType = WorkflowSkipType.None,
            FlowStatus = WorkflowTaskStatus.Approval,
            FormCustom = task.FormCustom,
            FormPath = task.FormPath,
            Message = message,
            Variable = instance.Variable,
            CreateTime = task.CreateTime,
            UpdateTime = timeProvider.GetUtcNow().UtcDateTime
        }], ct);

        foreach (var handler in reduce)
        {
            await runtime.DeleteUserAsync(taskId, handler, ct);
        }
        if (add.Count > 0 && addUserType is not null)
        {
            await runtime.AddUsersAsync(add.Select(handler => new FlowUser
            {
                Type = addUserType,
                ProcessedBy = handler,
                Associated = taskId,
                CreateBy = userId
            }).ToList(), ct);
        }
        return true;
    }

    /// <summary>
    /// 委派办理（源 <c>TaskServiceImpl.handleDepute</c>）：受托人处理完成后回到委托人，流程不推进。
    /// </summary>
    private async Task<bool> HandleDeputeAsync(FlowTask task, long userId, string? message, CancellationToken ct)
    {
        var users = await runtime.GetUsersAsync([task.Id], ct);
        var text = userId.ToString(CultureInfo.CurrentCulture);
        // 同时是审批人（含转办接手人）与受托人时按"审批"处理，避免误走委派回退分支
        if (users.Any(user => user.ProcessedBy == text
                              && user.Type is WorkflowUserType.Approver or WorkflowUserType.Transfer))
        {
            return false;
        }

        var myDepute = users.FirstOrDefault(user => user.Type == WorkflowUserType.Depute
                                                    && user.ProcessedBy == text);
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
            FormCustom = task.FormCustom,
            FormPath = task.FormPath,
            Message = message,
            CreateTime = task.CreateTime,
            UpdateTime = timeProvider.GetUtcNow().UtcDateTime
        }], ct);
        await runtime.DeleteUserAsync(task.Id, userId.ToString(CultureInfo.CurrentCulture), ct);

        if (myDepute.CreateBy is { } originalId && originalId > 0)
        {
            var original = originalId.ToString(CultureInfo.CurrentCulture);
            if (!users.Any(user => user.Type == WorkflowUserType.Approver && user.ProcessedBy == original))
            {
                await runtime.AddUsersAsync([new FlowUser
                {
                    Type = WorkflowUserType.Approver,
                    ProcessedBy = original,
                    Associated = task.Id,
                    CreateBy = userId
                }], ct);
            }
        }
        return true;
    }

    /// <summary>
    /// 会签/票签协作判定（源 <c>TaskServiceImpl.cooperate</c>）：返回 true 表示本节点未办结、流程不推进。
    /// 达阈值或或签时返回 false，由主流程关闭任务并流转；表达式策略（spel/default）暂按或签处理。
    /// </summary>
    private async Task<bool> HandleCooperateAsync(FlowTask task, long userId, bool reject, string? message,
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

        var users = await runtime.GetUsersAsync([task.Id], ct);
        var todoUsers = users
            .Where(user => user.Type is WorkflowUserType.Approver or WorkflowUserType.Transfer or WorkflowUserType.Depute)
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
            FormCustom = task.FormCustom,
            FormPath = task.FormPath,
            Message = message,
            CreateTime = task.CreateTime,
            UpdateTime = timeProvider.GetUtcNow().UtcDateTime
        }], ct);
        await runtime.DeleteUserAsync(task.Id, userId.ToString(CultureInfo.CurrentCulture), ct);
        return true;
    }

    private async Task<IReadOnlyList<long>> ResolveNextApproversAsync(FlowNode nextNode, FlowInstance instance,
        FlowHisTask? lastHis, bool reject, IReadOnlyDictionary<string, object?>? variables, CancellationToken ct)
    {
        var initiatorId = instance.CreateBy ?? currentUser.UserId ?? throw new ServiceException("流程发起人缺失");

        // 退回：优先回到上一节点原办理人（源 taskBack 沿用历史审批人）
        if (reject && lastHis is not null && lastHis.NodeCode == nextNode.NodeCode
                   && !string.IsNullOrWhiteSpace(lastHis.Approver))
        {
            var originals = lastHis.Approver!.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(text => long.TryParse(text, out var id) ? id : 0L)
                .Where(id => id > 0)
                .ToArray();
            if (originals.Length > 0)
            {
                return originals;
            }
        }

        return await assignees.ResolveAsync(nextNode.PermissionFlag, initiatorId, variables, ct);
    }

    private async Task EnsureAssigneeAsync(long taskId, long userId, CancellationToken ct)
    {
        if (!await IsAssigneeAsync(taskId, userId, ct))
        {
            throw new ServiceException("当前用户不是该任务的办理人!");
        }
    }

    private async Task<bool> IsAssigneeAsync(long taskId, long userId, CancellationToken ct)
    {
        var users = await runtime.GetUsersAsync([taskId], ct);
        var text = userId.ToString(CultureInfo.CurrentCulture);
        return users.Any(user => user.ProcessedBy == text);
    }

    /// <summary>实例当前任一待办的办理人（作废/挂起类操作的权限判定）</summary>
    private async Task<bool> IsInstanceAssigneeAsync(long instanceId, long userId, CancellationToken ct)
    {
        var tasks = await runtime.GetTasksAsync(instanceId, ct);
        if (tasks.Count == 0)
        {
            return false;
        }

        var users = await runtime.GetUsersAsync(tasks.Select(task => task.Id).ToArray(), ct);
        var text = userId.ToString(CultureInfo.CurrentCulture);
        return users.Any(user => user.ProcessedBy == text);
    }

    /// <summary>
    /// 抄送落库（源 FlwTaskServiceImpl.setCopy / WorkflowGlobalListener）：
    /// 一条抄送历史（flow_status=copy、collaborator 汇总）+ 每个抄送人一条 flow_user(type=4)，
    /// 并向抄送人推送站内消息（落 sys_message + 跨节点推送）。
    /// </summary>
    private async Task AddCopyRecordsAsync(FlowTask task, IReadOnlyList<FlowCopyUserBo>? copyUsers,
        CancellationToken ct)
    {
        var users = (copyUsers ?? [])
            .Select(item => item.UserId?.Trim())
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id!)
            .Distinct()
            .ToArray();
        if (users.Length == 0)
        {
            return;
        }

        var names = string.Join('、', copyUsers!
            .Where(item => !string.IsNullOrWhiteSpace(item.UserId))
            .Select(item => item.NickName ?? item.UserName ?? item.UserId)
            .Distinct());
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var copyHis = new FlowHisTask
        {
            DefinitionId = task.DefinitionId,
            InstanceId = task.InstanceId,
            TaskId = task.Id,
            NodeCode = task.NodeCode,
            NodeName = task.NodeName,
            NodeType = task.NodeType,
            Approver = currentUser.UserId?.ToString(CultureInfo.CurrentCulture),
            CooperateType = "none",
            SkipType = WorkflowSkipType.None,
            FlowStatus = WorkflowTaskStatus.Copy,
            Message = $"【抄送给】{names}",
            Collaborator = string.Join(',', users),
            CreateTime = now,
            UpdateTime = now
        };
        await runtime.AddHisTasksAsync([copyHis], ct);
        await runtime.AddUsersAsync(users
            .Select(userId => new FlowUser
            {
                Type = WorkflowUserType.Copy,
                ProcessedBy = userId,
                Associated = copyHis.Id,
                CreateTime = now
            })
            .ToList(), ct);

        var receivers = users
            .Select(userId => long.TryParse(userId, out var parsed) ? parsed : 0L)
            .Where(userId => userId > 0)
            .ToArray();
        if (receivers.Length == 0)
        {
            return;
        }

        var payload = PushPayload.Of(PushType.Message, PushSource.Workflow,
            "您收到一条新的流程抄送，请及时查看。", null, WorkflowConstants.TaskCopyPath);
        await messages.PublishMessageAsync(receivers, payload, ct);
    }

    /// <summary>
    /// 把抄送/自动化节点就地执行并继续向后解析，返回真正需要阻塞的节点
    /// （审批人/办理人/事件/结束）。抄送解析失败只记日志，不阻断主流程。
    /// </summary>
    private async Task<IReadOnlyList<FlowNode>> ResolveBlockingNodesAsync(FlowDefinition definition,
        FlowInstance instance, IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips,
        IReadOnlyList<FlowNode> candidates, Dictionary<string, object?> variables, CancellationToken ct)
    {
        if (skips.Count == 0 || candidates.Count == 0)
        {
            return candidates;
        }

        var result = new List<FlowNode>();
        var queue = new Queue<FlowNode>(candidates);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var steps = 0;
        while (queue.Count > 0)
        {
            if (++steps > 200)
            {
                throw new DomainException("流程存在环路，无法解析下一节点");
            }

            var node = queue.Dequeue();
            if (!visited.Add(node.NodeCode))
            {
                continue;
            }

            var kind = WorkflowNodeKindConfig.Parse(node);
            if (kind.IsCc)
            {
                await AddNodeCopyRecordsAsync(definition, instance, node, variables, ct);
                EnqueueNext(node.NodeCode);
                continue;
            }
            if (kind.IsAutomation)
            {
                await automation.ExecuteAsync(node, variables, ct);
                EnqueueNext(node.NodeCode);
                continue;
            }
            result.Add(node);
        }
        return result;

        void EnqueueNext(string nodeCode)
        {
            var next = WorkflowPath.ResolveNextNode(nodes, skips, nodeCode, WorkflowSkipType.Pass, null);
            foreach (var item in WorkflowPath.ExpandGateway(nodes, skips, next, variables, spelBeans))
            {
                queue.Enqueue(item);
            }
        }
    }

    /// <summary>
    /// 设计期抄送节点落库（与运行态抄送同一数据形状）：
    /// 一条 flow_status=copy 的历史记录 + 每个抄送人一条 flow_user(type=4) + 站内消息。
    /// 节点未配置抄送人或解析失败时跳过，不影响流程流转。
    /// </summary>
    private async Task AddNodeCopyRecordsAsync(FlowDefinition definition, FlowInstance instance, FlowNode node,
        IReadOnlyDictionary<string, object?> variables, CancellationToken ct)
    {
        var initiatorId = instance.CreateBy ?? currentUser.UserId ?? 0;
        IReadOnlyList<long> users;
        try
        {
            users = await assignees.ResolveAsync(node.PermissionFlag, initiatorId, variables, ct);
        }
        catch (DomainException ex)
        {
            Log.LogWarning3(logger, ex, node.NodeCode);
            return;
        }

        var namesMap = await directory.GetUserNamesAsync(users, ct);
        var names = string.Join('、', users.Select(id => namesMap.GetValueOrDefault(id, id.ToString(CultureInfo.CurrentCulture))));
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var copyHis = new FlowHisTask
        {
            DefinitionId = definition.Id,
            InstanceId = instance.Id,
            TaskId = 0,
            NodeCode = node.NodeCode,
            NodeName = node.NodeName,
            NodeType = node.NodeType,
            CooperateType = "none",
            SkipType = WorkflowSkipType.None,
            FlowStatus = WorkflowTaskStatus.Copy,
            Message = $"【抄送给】{names}",
            Collaborator = string.Join(',', users),
            CreateTime = now,
            UpdateTime = now
        };
        await runtime.AddHisTasksAsync([copyHis], ct);
        await runtime.AddUsersAsync(users.Select(userId => new FlowUser
        {
            Type = WorkflowUserType.Copy,
            ProcessedBy = userId.ToString(CultureInfo.CurrentCulture),
            Associated = copyHis.Id,
            CreateTime = now
        }).ToList(), ct);

        var payload = PushPayload.Of(PushType.Message, PushSource.Workflow,
            "您收到一条新的流程抄送，请及时查看。", null, WorkflowConstants.TaskCopyPath);
        await messages.PublishMessageAsync(users, payload, ct);
    }
    /// <summary>
    /// 退回申请人的结果消息：待办列表可见（W-01）之外再给发起人一条站内信，
    /// 通知方式沿用办理入参的 messageType（前端默认勾选站内信）。
    /// </summary>
    private async Task NotifyBackToApplyAsync(FlowInstance instance, FlowDefinition definition, FlowCompleteBo bo,
        CancellationToken ct)
    {
        if (instance.CreateBy is not { } initiator || initiator <= 0)
        {
            return;
        }
        if (bo.MessageType is not { Count: > 0 }
            || !bo.MessageType.Contains(WorkflowConstants.MessageTypeSystem))
        {
            return;
        }

        var message = string.IsNullOrWhiteSpace(bo.Notice)
            ? $"您的【{definition.FlowName}】单据已被退回，请修改后重新提交。"
            : bo.Notice;
        var payload = PushPayload.Of(PushType.Message, PushSource.Workflow, message, null,
            WorkflowConstants.TaskWaitingPath);
        await messages.PublishMessageAsync([initiator], payload, ct);
    }

    /// <summary>
    /// 待办站内信通知（源 WorkflowTaskMessageEvent → FlwCommonService.sendMessage）：
    /// 仅处理站内信通道（messageType 含 "1"；邮件/短信属平台 P3 能力，未接入时忽略而不是误报），
    /// 接收人为本次新生成的待办办理人；内容优先取通知文本，否则用默认模板。
    /// </summary>
    private async Task NotifyNextHandlersAsync(FlowInstance instance, FlowDefinition definition,
        NextTaskPlan plan, FlowCompleteBo bo, CancellationToken ct)
    {
        if (bo.MessageType is not { Count: > 0 }
            || !bo.MessageType.Contains(WorkflowConstants.MessageTypeSystem))
        {
            return;
        }

        var receivers = plan.Approvers.Values
            .SelectMany(userIds => userIds)
            .Distinct()
            .ToArray();
        if (receivers.Length == 0)
        {
            return;
        }

        var message = string.IsNullOrWhiteSpace(bo.Notice)
            ? $"有新的【{definition.FlowName}】单据已经提交至您，请您及时处理。"
            : bo.Notice;
        var payload = PushPayload.Of(PushType.Message, PushSource.Workflow, message, null,
            WorkflowConstants.TaskWaitingPath);
        await messages.PublishMessageAsync(receivers, payload, ct);
    }

    /// <summary>
    /// 关闭待办：删除任务与办理人，并写历史留痕（源 updateFlowInfo + hisTask 落库）。
    /// <paramref name="requireAllClosed"/> 为 true 时按条件更新逐条关闭并要求恰好影响 1 行，
    /// 后到者拿到业务异常并整体回滚（并发办理幂等）；批量结束场景（终止/撤销/作废/失效）保持幂等。
    /// </summary>
    private async Task CloseTasksAsync(IReadOnlyList<FlowTask> tasks, string skipType, string taskStatus,
        FlowNode? targetNode, string approver, string? message, string? variable, CancellationToken ct,
        string? ext = null, bool requireAllClosed = false)
    {
        if (tasks.Count == 0)
        {
            return;
        }

        var taskIds = tasks.Select(task => task.Id).ToArray();
        if (requireAllClosed)
        {
            foreach (var taskId in taskIds)
            {
                if (!await runtime.CloseTaskAsync(taskId, ct))
                {
                    throw new DomainException(WorkflowMessages.TaskAlreadyDone);
                }
            }
        }
        else
        {
            await runtime.DeleteTasksAsync(taskIds, ct);
        }
        await runtime.DeleteUsersAsync(taskIds, ct);

        // 待办关闭后挂载其上的边界事件不再生效（已触发的当前行随后由调用方置 DEAD）
        await runtime.CancelBoundaryWaitsAsync(taskIds, ct);

        var hisTasks = tasks.Select(task => new FlowHisTask
        {
            DefinitionId = task.DefinitionId,
            InstanceId = task.InstanceId,
            TaskId = task.Id,
            NodeCode = task.NodeCode,
            NodeName = task.NodeName,
            NodeType = task.NodeType,
            TargetNodeCode = targetNode?.NodeCode,
            TargetNodeName = targetNode?.NodeName,
            Approver = approver,
            CooperateType = "none",
            SkipType = skipType,
            FlowStatus = taskStatus,
            FormCustom = task.FormCustom,
            FormPath = task.FormPath,
            Message = message,
            Variable = variable,
            Ext = ext,
            CreateTime = task.CreateTime,
            UpdateTime = timeProvider.GetUtcNow().UtcDateTime
        }).ToList();
        await runtime.AddHisTasksAsync(hisTasks, ct);
    }

    /// <summary>将剩余待办置为失效/终止（源 handUndoneTask / oneVoteVeto）</summary>
    private async Task InvalidateRemainingTasksAsync(long instanceId, string taskStatus,
        CancellationToken ct, long? exceptTaskId = null)
    {
        var remaining = (await runtime.GetTasksAsync(instanceId, ct))
            .Where(task => task.Id != exceptTaskId)
            .ToList();
        if (remaining.Count == 0)
        {
            return;
        }

        var approver = currentUser.UserId?.ToString(CultureInfo.CurrentCulture) ?? string.Empty;
        await CloseTasksAsync(remaining, WorkflowSkipType.None, taskStatus, null, approver, null, null, ct);
    }

    private static FlowTask NewTask(FlowInstance instance, FlowNode node, FlowDefinition definition) => new()
    {
        DefinitionId = instance.DefinitionId,
        InstanceId = instance.Id,
        NodeCode = node.NodeCode,
        NodeName = node.NodeName,
        NodeType = node.NodeType,
        FlowStatus = WorkflowTaskStatus.Pending,
        FormCustom = string.IsNullOrWhiteSpace(node.FormCustom) ? definition.FormCustom : node.FormCustom,
        FormPath = string.IsNullOrWhiteSpace(node.FormPath) ? definition.FormPath : node.FormPath
    };

    private static FlowUser NewUser(long associated, long userId)
        => new() { Type = WorkflowUserType.Approver, ProcessedBy = userId.ToString(CultureInfo.CurrentCulture), Associated = associated };

    private static string BuildSnapshot(FlowDefinition definition, IReadOnlyList<FlowNode> nodes,
        IReadOnlyList<FlowSkip> skips)
    {
        var snapshot = FlowDefinitionJson.FromEntities(definition, nodes, skips);
        snapshot.IsPublish = null;
        return FlowDefinitionJson.Serialize(snapshot);
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "流程挂起状态变更：instanceId={InstanceId} active={Active} operator={Operator}")]
        public static partial void LogInformation1(ILogger logger, long instanceId, bool active, long @operator);

        [LoggerMessage(Level = LogLevel.Information, Message = "流程已挂起，事件顺延：instanceId={InstanceId} eventType={EventType} nodeCode={NodeCode}")]
        public static partial void LogInformation2(ILogger logger, long instanceId, string eventType, string nodeCode);

        [LoggerMessage(Level = LogLevel.Warning, Message = "抄送节点[{Node}]未解析到抄送人，已跳过")]
        public static partial void LogWarning3(ILogger logger, RuoYi.SharedKernel.Exceptions.DomainException exception, string node);

    }
}
