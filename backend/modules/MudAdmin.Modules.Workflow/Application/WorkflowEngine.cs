using System.Globalization;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Push;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Modules.Workflow.Application.Completion;
using MudAdmin.Modules.Workflow.Application.Engine;
using MudAdmin.Modules.Workflow.Application.Listeners;
using MudAdmin.Modules.Workflow.Application.Observability;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>
/// 流程引擎（对应源 warm-flow TaskServiceImpl / InsServiceImpl 的核心流转语义，去掉 LiteFlow 编排）。
/// 已实现：发起、通过、退回、任意跳转、终止、撤销、作废、挂起/激活、变量合并、
/// 会签/票签/或签、委派/转办/加减签、跳转条件求值、事件等待、定时启动、节点/定义/全局监听器。
/// 并发安全：待办关闭为条件更新（后到者失败），事件等待行由扫描侧抢占后串行处理。
/// </summary>
public sealed partial class WorkflowEngine(
    IFlowDefinitionRepository definitions,
    IFlowEngineRepository runtime,
    IFlowDelegateRepository delegations,
    WorkflowAssigneeService assignees,
    IWorkflowSpelBeanResolver spelBeans,
    ICurrentUser currentUser,
    IEnumerable<IBusinessStatusSink> statusSinks,
    WorkflowListenerDispatcher listeners,
    IMessageService messages,
    WorkflowCompletionChain completionChain,
    WorkflowNodeHandlerRegistry nodeHandlers,
    TimeProvider timeProvider,
    IOptions<DisplayOptions> displayOptions,
    WorkflowFormStartService formStarts,
    WorkflowTriggerInitiatorDirectory initiatorDirectory,
    IFlowFormDataRepository formData,
    ILogger<WorkflowEngine> logger)
{
    /// <summary>业务表单发起入口；在线表单必须先经过共享表单准备管线。</summary>
    public Task<long> StartAsync(FlowStartBo bo, CancellationToken ct)
        => StartCoreAsync(bo, null, ct);

    internal Task<long> StartPreparedAsync(FlowStartBo bo, WorkflowFormStartPreparation preparation,
        CancellationToken ct)
        => StartCoreAsync(bo, preparation, ct);

    private async Task<long> StartCoreAsync(FlowStartBo bo, WorkflowFormStartPreparation? preparation,
        CancellationToken ct)
    {
        using var activity = WorkflowTelemetry.StartActivity("workflow.instance.start", bo.BusinessId);
        if (string.IsNullOrWhiteSpace(bo.BusinessId))
        {
            throw new DomainException("业务id不能为空");
        }

        var definition = await ResolveDefinitionAsync(bo, ct);
        if (definition.IsPublish != WorkflowPublishStatus.Published)
        {
            throw new DomainException("流程定义未发布，不能发起!");
        }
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
        WorkflowFormBinding.EnsureDefinitionOnlineForm(nodes, skips);
        var applyNode = WorkflowPath.ResolveApplyNode(nodes, skips);
        var binding = WorkflowFormBinding.ResolveForStart(applyNode);
        if (binding.IsOnline)
        {
            if (preparation is null
                || preparation.Form.Id != binding.FormId
                || preparation.Version.FormId != binding.FormId
                || preparation.Version.IsPublish != FlowFormVersionRecord.Published)
            {
                throw new DomainException("在线表单流程必须通过在线表单发起接口提交");
            }
        }
        var startNode = nodes.FirstOrDefault(node => node.NodeType == WorkflowNodeType.Start)
                        ?? throw new DomainException(WorkflowMessages.LostStartNode);
        var initiatorId = currentUser.UserId ?? throw new ServiceException("当前用户未登录");

        // 在线表单只采用准备管线归一化后的变量；业务表单沿用调用方变量。
        var variables = WorkflowVariables.CopyMap(preparation?.Variables ?? bo.Variables);
        WorkflowVariables.SetBuiltIn(variables, WorkflowConstants.Initiator, initiatorId);
        WorkflowVariables.SetBuiltIn(variables, WorkflowConstants.BusinessId, bo.BusinessId);
        if (currentUser.DeptId is { } deptId)
        {
            WorkflowVariables.SetBuiltIn(variables, WorkflowConstants.InitiatorDeptId, deptId);
        }
        else
        {
            variables.Remove(WorkflowConstants.InitiatorDeptId);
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
            DefinitionVersion = definition.Version,
            BusinessId = bo.BusinessId!,
            BusinessCode = bo.BusinessCode,
            BusinessTitle = bo.BusinessTitle,
            NodeType = applyNode.NodeType,
            NodeCode = applyNode.NodeCode,
            NodeName = applyNode.NodeName,
            Variable = WorkflowVariables.Serialize(variables),
            FlowStatus = WorkflowStatus.Waiting,
            ActivityStatus = WorkflowActivityStatus.Active,
            FormBinding = binding.ToStorageJson(),
            // 发起人显式落库：撤销/挂起/作废的权限判定与 ${initiator} 回退都依赖它
            CreateBy = initiatorId
        };
        await runtime.AddInstanceAsync(instance, ct);

        var token = NewToken(instance, applyNode, null, null);
        await runtime.AddTokensAsync([token], ct);
        var task = NewTask(instance, applyNode);
        task.TokenId = token.Id;
        task.ApproverSnapshot = initiatorId.ToString(CultureInfo.InvariantCulture);
        await runtime.AddTasksAsync([task], ct);
        await runtime.AddTaskUsersAsync([NewUser(task.Id, initiatorId)], ct);
        await AddBoundaryWaitsAsync(nodes, applyNode, instance, task.Id, ct);
        await AddTaskTimeoutWaitAsync(applyNode, instance, task.Id, ct);

        // 分派 → 落实办理人 → 创建（源 InsServiceImpl.start 的 assignment/endCreateListener 两段）
        var startPlan = new NextTaskPlan();
        startPlan.Tasks.Add(task);
        startPlan.Approvers[task.Id] = [initiatorId];
        var desiredApprovers = new Dictionary<long, List<long>>(startPlan.Approvers);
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
        await ApplyApproverOverridesAsync(startPlan, desiredApprovers, ct);
        await DispatchCreateAsync(definition, instance, [applyNode], [task], variables, applyNode.NodeCode,
            initiatorId.ToString(CultureInfo.CurrentCulture), null, WorkflowSkipType.Pass, ct);

        instance.Variable = WorkflowVariables.Serialize(variables);
        await runtime.UpdateInstanceAsync(instance, ct);

        await NotifyBusinessStatusAsync(instance, ct);
        WorkflowTelemetry.RecordInstanceStarted();
        return instance.Id;
    }

    /// <summary>按业务 id 删除流程实例（对应源 workflowService.deleteInstance：业务单据删除时联动清理）</summary>
    public Task<bool> DeleteByBusinessIdsAsync(IReadOnlyCollection<string> businessIds, CancellationToken ct)
        => DeleteByBusinessIdsCoreAsync(businessIds, null, ct);

    /// <summary>业务模块级联删除时限定流程编码，避免相同业务号误删其它模块实例。</summary>
    public async Task<bool> DeleteByBusinessIdsAsync(IReadOnlyCollection<string> businessIds, string flowCode,
        CancellationToken ct)
        => await DeleteByBusinessIdsCoreAsync(businessIds, flowCode, ct);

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
    /// 广播流程状态变化：业务回写端口在流程事务内同步执行（如请假单状态），
    /// 任一实现失败都会回滚本次流转。
    /// </summary>
    private async Task NotifyBusinessStatusAsync(FlowInstance instance, CancellationToken ct)
    {
        var change = new BusinessStatusChange(
            instance.Id,
            instance.DefinitionId,
            instance.DefinitionVersion,
            instance.BusinessId,
            instance.FlowStatus,
            instance.NodeCode,
            instance.NodeName,
            instance.ActivityStatus,
            currentUser.UserId);
        foreach (var sink in statusSinks)
        {
            await sink.OnStatusChangedAsync(change, ct);
        }
    }

    /// <summary>办理任务（源 TaskService.skip）：关闭当前待办 → 写历史 → 生成下一节点待办/结束流程</summary>
    public async Task<bool> CompleteAsync(FlowCompleteBo bo, CancellationToken ct)
    {
        using var activity = WorkflowTelemetry.StartActivity("workflow.task.complete", bo.TaskId?.ToString(CultureInfo.InvariantCulture));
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

        if (!await runtime.TryReserveTaskAsync(task, ct))
        {
            throw new DomainException(WorkflowMessages.TaskAlreadyDone);
        }

        // 委派办理：受托人处理完成后回到委托人，流程不推进（源 TaskServiceImpl.handleDepute）
        if (await HandleDeputeAsync(task, userId, bo.Message, ct))
        {
            instance.Variable = variableJson;
            await runtime.UpdateInstanceAsync(instance, ct);
            return true;
        }

        // 顺签：队列未空时只放行下一位，任务保持待办、流程不推进
        if (await HandleSequenceAsync(task, userId, reject, bo, instance, definition, variableJson, ct))
        {
            instance.Variable = variableJson;
            await runtime.UpdateInstanceAsync(instance, ct);
            return true;
        }

        // 会签/票签：未达阈值时仅记录当前人并保留任务，不推进流程（源 TaskServiceImpl.cooperate）
        if (await HandleCooperateAsync(task, userId, reject, bo.Message, variableJson, ct))
        {
            instance.Variable = variableJson;
            await runtime.UpdateInstanceAsync(instance, ct);
            return true;
        }

        // 步骤 3：下一节点解析 + 落点白名单校验 + 网关分支展开
        await completionChain.ExecuteAsync(completion, ct, fromOrder: 300);
        var nextNodes = completion.NextNodes;
        var targetNode = completion.TargetNode;
        var lastHis = completion.LastHis;
        var joinNode = completion.JoinNode;
        var token = await GetTaskTokenAsync(task, ct);
        string? branchKey = token?.BranchKey;

        // 抄送/自动化节点就地执行并继续解析，返回真正需要阻塞的节点（退回不穿透）
        if (!reject && nextNodes.Count > 0)
        {
            nextNodes = (await ResolveBlockingNodesAsync(definition, instance, nodes, completion.Skips,
                nextNodes, variableMap, ct)).ToList();
            targetNode = nextNodes.Count == 0 ? completion.TargetNode : nextNodes[0];
        }

        // 关闭当前待办并留痕（并发办理时后到者在此失败并整体回滚）
        await CloseTasksAsync([task], skipType,
            reject ? WorkflowTaskStatus.Back : WorkflowTaskStatus.Pass,
            targetNode, userId.ToString(CultureInfo.CurrentCulture), bo.Message, variableJson, ct, bo.FileId, requireAllClosed: true);

        if (reject)
        {
            // 退回会废弃整个并行作用域：未完成的令牌（含汇聚作用域）一并取消，重走时由分裂重新登记
            await runtime.CancelInstanceTokensAsync(instance.Id, ct);
            // 尚未完成的本轮子流程一并终止，避免父流程重走时出现孤儿子实例
            await TerminateChildInstancesAsync(instance.Id, "父流程退回，子流程终止", ct);
            branchKey = null;
        }

        // 并行/包容汇聚：登记到达；未集齐时保持实例运行中，最后一条分支到达后才展开下游
        if (!reject && joinNode is not null)
        {
            if (!await TryArriveJoinAsync(instance, joinNode, token, ct))
            {
                instance.TransitionTo(WorkflowStatus.Waiting);
                instance.NodeType = joinNode.NodeType;
                instance.NodeCode = joinNode.NodeCode;
                instance.NodeName = joinNode.NodeName;
                instance.Variable = WorkflowVariables.Serialize(variableMap);
                await runtime.UpdateInstanceAsync(instance, ct);
                await NotifyBusinessStatusAsync(instance, ct);
                return true;
            }

            nextNodes = (await ResolveBlockingNodesAsync(definition, instance, nodes, completion.Skips,
                WorkflowPath.ExpandGateway(nodes, completion.Skips, joinNode, variableMap, spelBeans).ToList(),
                variableMap, ct)).ToList();
            targetNode = nextNodes.Count == 0 ? joinNode : nextNodes[0];
            branchKey = WorkflowBranchKey.Parent(branchKey);
        }

        var betweenNodes = nextNodes.Where(node => node.NodeType == WorkflowNodeType.Between).ToList();
        var plan = new NextTaskPlan();
        if (betweenNodes.Count == 0)
        {
            // 并行/包容分支汇合：仍有其它分支待办时保持运行中，等最后一条分支办结才结束实例
            var remaining = await runtime.GetTasksAsync(instance.Id, ct);
            if (remaining.Count > 0)
            {
                instance.TransitionTo(reject ? WorkflowStatus.Back : WorkflowStatus.Waiting);
            }
            else
            {
                var endNode = nextNodes.FirstOrDefault(node => node.NodeType == WorkflowNodeType.End) ?? targetNode;
                instance.TransitionTo(WorkflowStatus.Finish);
                instance.NodeType = endNode.NodeType;
                instance.NodeCode = endNode.NodeCode;
                instance.NodeName = endNode.NodeName;
                await InvalidateRemainingTasksAsync(instance.Id, WorkflowTaskStatus.Invalid, ct);
                // 实例结束：未闭合的汇聚作用域一并取消，避免残留活跃令牌
                await runtime.CancelInstanceTokensAsync(instance.Id, ct);
            }
        }
        else
        {
            // 分裂登记：并行/包容网关展开出多条分支时，先登记汇聚作用域（同一事务，先于分支待办可见）
            var scopeToken = !reject && joinNode is null
                ? await RegisterJoinScopeAsync(instance, nodes, completion.Skips, completion.NextNode, betweenNodes,
                    variableMap, branchKey, token?.Id, ct)
                : null;

            // 并行/包容网关会一次生成多条待办（每个分支一条）
            plan = await CreateNextTasksAsync(instance, definition, betweenNodes, nodes, lastHis, reject, variableMap, ct,
                branchKey,
                splitNodeCode: joinNode is null && IsConcurrentSplit(completion.NextNode) ? completion.NextNode!.NodeCode : null,
                parentTokenId: scopeToken?.Id ?? (reject ? null : token?.Id));

            instance.TransitionTo(reject ? WorkflowStatus.Back : WorkflowStatus.Waiting);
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
        await ApplyApproverOverridesAsync(plan, desiredApprovers, ct);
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
        // 子实例办结后恢复父流程（非子实例直接返回）
        await ResumeParentSubProcessAsync(instance, ct);

        // 抄送落库（源 WorkflowGlobalListener：办理与退回都写抄送历史与 flow_cc 接收行，并推送站内消息）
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

        await NotifyBusinessStatusAsync(instance, ct);
        if (instance.FlowStatus == WorkflowStatus.Finish)
        {
            WorkflowTelemetry.RecordInstanceFinished(WorkflowStatus.Finish, instance.CreateTime);
        }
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
            null, userId.ToString(CultureInfo.CurrentCulture), bo.Comment, variableJson, ct,
            tokenStatus: WorkflowTokenStatus.Cancelled);
        await runtime.CancelInstanceTokensAsync(instance.Id, ct);
        await TerminateChildInstancesAsync(instance.Id, "父流程终止，子流程终止", ct);
        instance.Variable = variableJson;

        instance.TransitionTo(WorkflowStatus.Termination);
        await runtime.UpdateInstanceAsync(instance, ct);
        WorkflowTelemetry.RecordInstanceFinished(WorkflowStatus.Termination, instance.CreateTime);
        await NotifyBusinessStatusAsync(instance, ct);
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
            null, userId.ToString(CultureInfo.CurrentCulture), bo.Message, instance.Variable, ct,
            tokenStatus: WorkflowTokenStatus.Cancelled);
        await runtime.CancelInstanceTokensAsync(instance.Id, ct);
        await TerminateChildInstancesAsync(instance.Id, "父流程撤销，子流程终止", ct);

        instance.TransitionTo(WorkflowStatus.Cancel);
        await runtime.UpdateInstanceAsync(instance, ct);
        WorkflowTelemetry.RecordInstanceFinished(WorkflowStatus.Cancel, instance.CreateTime);
        await NotifyBusinessStatusAsync(instance, ct);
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
            null, userId.ToString(CultureInfo.CurrentCulture), bo.Comment, instance.Variable, ct,
            tokenStatus: WorkflowTokenStatus.Cancelled);
        await runtime.CancelInstanceTokensAsync(instance.Id, ct);
        await TerminateChildInstancesAsync(instance.Id, "父流程作废，子流程终止", ct);

        instance.TransitionTo(WorkflowStatus.Invalid);
        await runtime.UpdateInstanceAsync(instance, ct);
        WorkflowTelemetry.RecordInstanceFinished(WorkflowStatus.Invalid, instance.CreateTime);
        await NotifyBusinessStatusAsync(instance, ct);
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

        instance.SetActivityStatus(target);
        var updated = await runtime.UpdateInstanceAsync(instance, ct);
        await NotifyBusinessStatusAsync(instance, ct);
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

        if (!WorkflowInstanceState.CanRun(instance.FlowStatus))
        {
            throw new DomainException(WorkflowMessages.InstanceFinished);
        }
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
        using var activity = WorkflowTelemetry.StartActivity("workflow.event.fire");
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

        if (!WorkflowInstanceState.CanRun(instance.FlowStatus))
        {
            wait.Status = WorkflowEventWaitStatus.Dead;
            wait.LastError = "流程实例已结束，事件不再执行";
            ClearEventLock(wait);
            await runtime.UpdateEventWaitAsync(wait, ct);
            return false;
        }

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

        // 任务超时：提前提醒行只发提醒不流转；最终行按节点 timeoutAction 处理（autoPass/transferTo/suspend）
        if (wait.EventType == WorkflowEventType.TimerTask)
        {
            return await FireTaskTimeoutAsync(wait, instance, task, definition, nodes, skips, payload, ct);
        }

        if (!await CloseTasksAsync([task], WorkflowSkipType.Pass, WorkflowTaskStatus.AutoPass, null, "system",
                $"事件触发[{wait.EventType}]", instance.Variable, ct))
        {
            return false;
        }

        await AdvanceAfterAutoPassAsync(instance, definition, nodes, skips, task, ct);

        // 等待行一次性消耗：任务已关闭，后续重复触发无对应待办（重复型定时事件应在节点再次进入时重新建行）
        await ConsumeEventWaitAsync(wait, payload, ct);

        await NotifyBusinessStatusAsync(instance, ct);
        return true;
    }

    /// <summary>
    /// 任务超时到点处理：REMIND 行仅提醒办理人；最终行按节点 timeoutAction 执行
    /// （autoPass 自动通过 / transferTo 系统转办、解析失败走审批人兜底 / suspend 挂起实例）。
    /// </summary>
    private async Task<bool> FireTaskTimeoutAsync(FlowEventWait wait, FlowInstance instance, FlowTask task,
        FlowDefinition definition, IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips, string? payload,
        CancellationToken ct)
    {
        var node = nodes.FirstOrDefault(item => item.NodeCode == task.NodeCode);
        if (node is null)
        {
            wait.Status = WorkflowEventWaitStatus.Dead;
            wait.LastError = $"超时节点[{task.NodeCode}]已不在流程定义中";
            ClearEventLock(wait);
            await runtime.UpdateEventWaitAsync(wait, ct);
            return false;
        }

        if (wait.TriggerType == WorkflowEventTriggerType.Remind)
        {
            await NotifyTimeoutReminderAsync(task, node, instance, ct);
            await ConsumeEventWaitAsync(wait, payload, ct);
            return true;
        }

        var plan = WorkflowNodeTimeout.ParsePlan(node);
        switch (plan?.Action ?? WorkflowTimeoutAction.AutoPass)
        {
            case WorkflowTimeoutAction.TransferTo:
                if (await TransferOnTimeoutAsync(task, instance, node, plan!.TransferFlag!, ct))
                {
                    await ConsumeEventWaitAsync(wait, payload, ct);
                    await NotifyBusinessStatusAsync(instance, ct);
                    return true;
                }
                // 转办找人失败：按节点审批人兜底处理（静态人员改派 / 候选池留空 / 挂起实例）
                await ApplyTimeoutFallbackAsync(task, instance, node, ct);
                break;
            case WorkflowTimeoutAction.Suspend:
                await SuspendOnTimeoutAsync(task, instance, node, ct);
                break;
            default:
                if (!await CloseTasksAsync([task], WorkflowSkipType.Pass, WorkflowTaskStatus.AutoPass, null, "system",
                        $"任务超时自动通过[{node.NodeName}]", instance.Variable, ct))
                {
                    return false;
                }
                await AdvanceAfterAutoPassAsync(instance, definition, nodes, skips, task, ct);
                break;
        }

        await ConsumeEventWaitAsync(wait, payload, ct);
        await NotifyBusinessStatusAsync(instance, ct);
        return true;
    }

    /// <summary>提前提醒：向任务当前办理人发站内信（失败不影响流转，提醒行照常消耗）</summary>
    private async Task NotifyTimeoutReminderAsync(FlowTask task, FlowNode node, FlowInstance instance,
        CancellationToken ct)
    {
        var userIds = await GetTodoUserIdsAsync(task.Id, ct);
        if (userIds.Length == 0)
        {
            return;
        }

        var text = $"任务超时提醒：流程【{instance.BusinessId}】节点【{node.NodeName}】待办已接近处理时限，请尽快办理";
        await messages.PublishMessageAsync(userIds,
            PushPayload.Of(PushType.Message, PushSource.Workflow, text, null, WorkflowConstants.TaskWaitingPath), ct);
        Log.LogTimeoutRemind(logger, instance.Id, node.NodeCode, userIds.Length);
    }

    /// <summary>超时转办：按 transferTo 标识解析办理人并系统改派；找人失败返回 false（由调用方走兜底）</summary>
    private async Task<bool> TransferOnTimeoutAsync(FlowTask task, FlowInstance instance, FlowNode node,
        string flag, CancellationToken ct)
    {
        var variables = WorkflowVariables.ToMap(instance.Variable);
        var initiatorId = WorkflowVariables.ToUserId(variables.GetValueOrDefault(WorkflowConstants.Initiator))
                          ?? instance.CreateBy ?? 0;
        IReadOnlyList<long> users;
        try
        {
            users = await assignees.ResolveAsync(flag, initiatorId, variables, ct);
        }
        catch (DomainException ex)
        {
            Log.LogTimeoutTransferFailed(logger, task.Id, flag, ex.Message);
            return false;
        }

        if (users.Count == 0)
        {
            return false;
        }

        await SystemTransferTaskAsync(task, instance, users, $"任务超时自动转办[{node.NodeName}]", ct);
        await messages.PublishMessageAsync(users,
            PushPayload.Of(PushType.Message, PushSource.Workflow,
                $"任务已超时转办给您：流程【{instance.BusinessId}】节点【{node.NodeName}】", null,
                WorkflowConstants.TaskWaitingPath), ct);
        if (logger.IsEnabled(LogLevel.Information))
        {
            var usersText = string.Join(',', users);
            Log.LogTimeoutTransfer(logger, task.Id, usersText);
        }
        return true;
    }

    /// <summary>
    /// 超时转办失败后的兜底（与审批人兜底同一套节点配置）：
    /// 静态人员 → 改派给指定人；候选池 → 清空办理人转为可认领；挂起 → 直接挂起实例；不兜底 → 保持原待办。
    /// </summary>
    private async Task ApplyTimeoutFallbackAsync(FlowTask task, FlowInstance instance, FlowNode node,
        CancellationToken ct)
    {
        var fallback = WorkflowApproverFallback.Parse(node);
        switch (fallback.Mode)
        {
            case WorkflowFallbackMode.Static:
                var variables = WorkflowVariables.ToMap(instance.Variable);
                var initiatorId = WorkflowVariables.ToUserId(variables.GetValueOrDefault(WorkflowConstants.Initiator))
                                  ?? instance.CreateBy ?? 0;
                try
                {
                    var users = await assignees.ResolveAsync(fallback.Flag, initiatorId, variables, ct);
                    await SystemTransferTaskAsync(task, instance, users, $"任务超时转办兜底[{node.NodeName}]", ct);
                    Log.LogTimeoutFallback(logger, task.Id, "static");
                    return;
                }
                catch (DomainException ex)
                {
                    Log.LogTimeoutTransferFailed(logger, task.Id, fallback.Flag ?? string.Empty, ex.Message);
                    return;
                }
            case WorkflowFallbackMode.Candidate:
                // 清空办理人转为候选池：流程监控「全部待办」显示认领按钮
                await runtime.DeleteTaskUsersAsync([task.Id], ct);
                task.ClaimedBy = null;
                task.PendingHandlers = null;
                task.ApproverSnapshot = null;
                await runtime.UpdateTaskAsync(task, ct);
                Log.LogTimeoutFallback(logger, task.Id, "candidate");
                return;
            case WorkflowFallbackMode.Suspend:
                await SuspendInstanceAsync(instance, task, node, "任务超时转办失败，按兜底配置挂起", ct);
                Log.LogTimeoutFallback(logger, task.Id, "suspend");
                return;
            default:
                Log.LogTimeoutFallback(logger, task.Id, "none");
                return;
        }
    }

    /// <summary>超时挂起：实例置挂起并通知发起人与办理人（后续定时/消息事件自动顺延）</summary>
    private async Task SuspendOnTimeoutAsync(FlowTask task, FlowInstance instance, FlowNode node,
        CancellationToken ct)
        => await SuspendInstanceAsync(instance, task, node, $"任务超时挂起[{node.NodeName}]", ct);

    private async Task SuspendInstanceAsync(FlowInstance instance, FlowTask task, FlowNode node, string reason,
        CancellationToken ct)
    {
        instance.SetActivityStatus(WorkflowActivityStatus.Suspended);
        await runtime.UpdateInstanceAsync(instance, ct);

        var userIds = await GetTodoUserIdsAsync(task.Id, ct);
        if (instance.CreateBy is { } creator && !userIds.Contains(creator))
        {
            userIds = [.. userIds, creator];
        }
        if (userIds.Length > 0)
        {
            await messages.PublishMessageAsync(userIds,
                PushPayload.Of(PushType.Message, PushSource.Workflow,
                    $"流程【{instance.BusinessId}】节点【{node.NodeName}】{reason}，请管理员处理后激活", null,
                    WorkflowConstants.TaskWaitingPath), ct);
        }
        Log.LogTimeoutSuspend(logger, instance.Id, node.NodeCode);
    }

    /// <summary>系统改派（超时转办无登录用户）：重建审批人权限并写转办留痕</summary>
    private async Task SystemTransferTaskAsync(FlowTask task, FlowInstance instance, IReadOnlyList<long> userIds,
        string reason, CancellationToken ct)
    {
        var node = (await definitions.GetNodesAsync(task.DefinitionId, ct))
            .FirstOrDefault(item => item.NodeCode == task.NodeCode);
        var sequence = WorkflowCooperate.IsSequence(node?.NodeRatio);
        task.ClaimedBy = null;
        task.ApproverSnapshot = WorkflowTaskSequence.Serialize(userIds);
        task.PendingHandlers = sequence && userIds.Count > 1
            ? WorkflowTaskSequence.Serialize(userIds.Skip(1))
            : null;
        await runtime.UpdateTaskAsync(task, ct);
        await runtime.DeleteTaskUsersAsync([task.Id], ct);
        await runtime.AddTaskUsersAsync((sequence && userIds.Count > 1
            ? userIds.Take(1)
            : userIds).Select(id => NewUser(task.Id, id)).ToList(), ct);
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
            Approver = "system",
            CooperateType = "transfer",
            Collaborator = string.Join(',', userIds),
            SkipType = WorkflowSkipType.None,
            FlowStatus = WorkflowTaskStatus.Approval,
            FormBinding = task.FormBinding,
            ApproverSnapshot = task.ApproverSnapshot,
            Message = reason,
            Variable = instance.Variable,
            CreateTime = task.CreateTime,
            UpdateTime = timeProvider.GetUtcNow().UtcDateTime
        }], ct);
    }

    private async Task SyncApproverSnapshotAsync(FlowTask task, CancellationToken ct)
    {
        var active = await GetTodoUserIdsAsync(task.Id, ct);
        var owners = active.Concat(WorkflowTaskSequence.Parse(task.PendingHandlers)
                .Where(id => !active.Contains(id)))
            .Distinct()
            .ToList();
        task.ApproverSnapshot = WorkflowTaskSequence.Serialize(owners);
        await runtime.UpdateTaskAsync(task, ct);
    }

    private async Task<long[]> GetTodoUserIdsAsync(long taskId, CancellationToken ct)
        => (await runtime.GetTaskUsersAsync([taskId], ct))
            .Where(user => user.Type is WorkflowUserType.Approver or WorkflowUserType.Transfer
                or WorkflowUserType.Delegate)
            .Select(user => user.UserId)
            .Where(id => id > 0)
            .Distinct()
            .ToArray();

    /// <summary>一次性等待行消耗：累加触发次数、清空下次触发时间并置 DEAD（保留抢占释放）</summary>
    private async Task ConsumeEventWaitAsync(FlowEventWait wait, string? payload, CancellationToken ct)
    {
        wait.RepeatCount = (wait.RepeatCount ?? 0) + 1;
        if (!string.IsNullOrWhiteSpace(payload))
        {
            wait.Payload = payload;
        }
        wait.NextTriggerAt = null;
        wait.Status = WorkflowEventWaitStatus.Dead;
        ClearEventLock(wait);
        await runtime.UpdateEventWaitAsync(wait, ct);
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
        if (!WorkflowInstanceState.CanRun(instance.FlowStatus))
        {
            wait.Status = WorkflowEventWaitStatus.Dead;
            wait.LastError = "流程实例已结束，边界事件不再执行";
            ClearEventLock(wait);
            await runtime.UpdateEventWaitAsync(wait, ct);
            return false;
        }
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
        // 边界事件落点同样穿透抄送/自动化/规则集，避免把穿透节点当待办创建
        var nextNodes = (await ResolveBlockingNodesAsync(definition, instance, nodes, skips,
            WorkflowPath.ExpandGateway(nodes, skips, nextNode, variableMap, spelBeans).ToList(),
            variableMap, ct)).ToList();
        var betweenNodes = nextNodes.Where(node => node.NodeType == WorkflowNodeType.Between).ToList();
        var targetNode = nextNodes.FirstOrDefault() ?? nextNode;
        var eventLabel = WorkflowEventNames.EventTypeName(wait.EventType);
        var taskToken = await GetTaskTokenAsync(task, ct);
        var interrupting = IsInterrupting(boundaryNode);

        if (interrupting
            && !await CloseTasksAsync([task], WorkflowSkipType.Pass, WorkflowTaskStatus.AutoPass, targetNode, "system",
                $"边界事件[{eventLabel}]触发", instance.Variable, ct))
        {
            return false;
        }

        var plan = new NextTaskPlan();
        if (betweenNodes.Count == 0)
        {
            var remaining = await runtime.GetTasksAsync(instance.Id, ct);
            if (remaining.Count == 0)
            {
                var endNode = nextNodes.FirstOrDefault(node => node.NodeType == WorkflowNodeType.End) ?? nextNode;
                instance.TransitionTo(WorkflowStatus.Finish);
                instance.NodeType = endNode.NodeType;
                instance.NodeCode = endNode.NodeCode;
                instance.NodeName = endNode.NodeName;
                await InvalidateRemainingTasksAsync(instance.Id, WorkflowTaskStatus.Invalid, ct);
                await runtime.CancelInstanceTokensAsync(instance.Id, ct);
            }
        }
        else
        {
            plan = await CreateNextTasksAsync(instance, definition, betweenNodes, nodes, lastHis: null, reject: false,
                variableMap, ct, parentTokenId: taskToken?.Id);
            instance.TransitionTo(WorkflowStatus.Waiting);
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
        await ApplyApproverOverridesAsync(plan, desiredApprovers, ct);
        EnsureApprovers(plan);
        await listeners.NotifyAsync(WorkflowListenerTypes.Finish, context, ct);
        await DispatchCreateAsync(definition, instance, betweenNodes, plan.Tasks, variableMap, applyNodeCode,
            "system", null, WorkflowSkipType.Pass, ct);

        instance.Variable = WorkflowVariables.Serialize(variableMap);
        await runtime.UpdateInstanceAsync(instance, ct);
        await ResumeParentSubProcessAsync(instance, ct);

        wait.RepeatCount = (wait.RepeatCount ?? 0) + 1;
        wait.NextTriggerAt = null;
        wait.Status = WorkflowEventWaitStatus.Dead;
        ClearEventLock(wait);
        await runtime.UpdateEventWaitAsync(wait, ct);

        await NotifyBusinessStatusAsync(instance, ct);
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

    /// <summary>为新建待办登记任务超时等待行（节点 ext 配置 timeout 时启用：提前提醒行 + 最终超时行）</summary>
    private async Task AddTaskTimeoutWaitAsync(FlowNode node, FlowInstance instance, long taskId,
        CancellationToken ct)
    {
        foreach (var wait in WorkflowNodeTimeout.CreateWaits(node, instance.DefinitionId, instance.Id, taskId,
                     timeProvider.GetUtcNow().UtcDateTime))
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
        var initiatorDeptId = await initiatorDirectory.GetDeptIdAsync(operatorId, ct);

        var plannedAt = wait.NextTriggerAt ?? timeProvider.GetUtcNow().UtcDateTime;
        var instanceBusinessId = string.IsNullOrWhiteSpace(businessId)
            ? isMessageStart
                ? $"M{wait.Id}_{plannedAt:yyyyMMddHHmmssfff}"
                : $"T{wait.Id}_{plannedAt:yyyyMMddHHmmss}"
            : businessId.Trim();

        var sourceLabel = $"{(isMessageStart ? "消息启动" : "定时启动")}[{wait.NodeCode}]";
        var inputVariables = BuildAutoStartVariables(startNode, extraVariables, operatorId, instanceBusinessId,
            initiatorDeptId);
        var preparation = await formStarts.PrepareAsync(definition, WorkflowPath.ResolveApplyNode(nodes, skips),
            inputVariables, operatorId, !advanceWait && currentUser.IsAdmin, ct);
        var instanceId = await StartAutoPassInstanceAsync(definition, nodes, skips, instanceBusinessId,
            preparation?.Variables ?? inputVariables, operatorId, initiatorDeptId, sourceLabel, ct);
        if (preparation is not null)
        {
            await formStarts.ProjectAsync(definition, instanceId, instanceBusinessId, preparation, ct);
        }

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

        return instanceId;
    }

    /// <summary>
    /// 触发器发起（Webhook / 事件观察 / 定时触发共用）：外部触发没有登录申请人，
    /// 申请节点按 AUTO_PASS 留痕后直接流转到首个审批节点；发起人由触发器配置人（回退定义创建人）承担。
    /// </summary>
    public async Task<long> StartFromTriggerAsync(FlowDefinition definition, string businessId,
        IReadOnlyDictionary<string, object?>? variables, long initiatorId, string sourceLabel, CancellationToken ct)
    {
        using var activity = WorkflowTelemetry.StartActivity("workflow.instance.trigger_start", businessId);
        if (string.IsNullOrWhiteSpace(businessId))
        {
            throw new DomainException("业务id不能为空");
        }
        if (initiatorId <= 0)
        {
            throw new DomainException("触发器发起人无效，请检查触发器配置");
        }
        if (definition.IsPublish != WorkflowPublishStatus.Published
            || definition.ActivityStatus != WorkflowActivityStatus.Active)
        {
            throw new DomainException("流程定义未发布或已挂起，无法由触发器发起!");
        }

        var nodes = await definitions.GetNodesAsync(definition.Id, ct);
        var skips = await definitions.GetSkipsAsync(definition.Id, ct);
        var initiatorDeptId = await initiatorDirectory.GetDeptIdAsync(initiatorId, ct);
        var startNode = nodes.FirstOrDefault(node => node.NodeType == WorkflowNodeType.Start)
                        ?? throw new DomainException(WorkflowMessages.LostStartNode);
        var inputVariables = BuildAutoStartVariables(startNode, variables, initiatorId, businessId, initiatorDeptId);
        var preparation = await formStarts.PrepareAsync(definition, WorkflowPath.ResolveApplyNode(nodes, skips),
            inputVariables, initiatorId, attachmentUserIsAdmin: false, ct: ct);
        var instanceId = await StartAutoPassInstanceAsync(definition, nodes, skips, businessId,
            preparation?.Variables ?? inputVariables, initiatorId, initiatorDeptId, sourceLabel, ct);
        if (preparation is not null)
        {
            await formStarts.ProjectAsync(definition, instanceId, businessId, preparation, ct);
        }
        return instanceId;
    }

    private static Dictionary<string, object?> BuildAutoStartVariables(FlowNode startNode,
        IReadOnlyDictionary<string, object?>? extraVariables, long operatorId, string businessId, long? initiatorDeptId)
    {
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
        WorkflowVariables.SetBuiltIn(variables, WorkflowConstants.Initiator, operatorId);
        WorkflowVariables.SetBuiltIn(variables, WorkflowConstants.BusinessId, businessId);
        if (initiatorDeptId is { } deptId)
        {
            WorkflowVariables.SetBuiltIn(variables, WorkflowConstants.InitiatorDeptId, deptId);
        }
        else
        {
            variables.Remove(WorkflowConstants.InitiatorDeptId);
        }
        return variables;
    }

    /// <summary>
    /// 无人工申请人的发起核心（定时/消息启动与触发器共用）：
    /// 业务号查重 → 实例 + 申请节点待办 + 办理人 → 申请节点 AUTO_PASS → 按跳转线生成后续待办。
    /// </summary>
    private async Task<long> StartAutoPassInstanceAsync(FlowDefinition definition, IReadOnlyList<FlowNode> nodes,
        IReadOnlyList<FlowSkip> skips, string instanceBusinessId, IReadOnlyDictionary<string, object?>? extraVariables,
        long operatorId, long? initiatorDeptId, string sourceLabel, CancellationToken ct)
    {
        WorkflowFormBinding.EnsureDefinitionOnlineForm(nodes, skips);
        var existing = await runtime.GetInstanceByBusinessIdAsync(instanceBusinessId, ct);
        if (existing is not null
            && existing.FlowStatus is not (WorkflowStatus.Finish or WorkflowStatus.Invalid
                or WorkflowStatus.Termination or WorkflowStatus.Cancel))
        {
            throw new DomainException($"业务【{instanceBusinessId}】已存在进行中的流程实例，请勿重复启动!");
        }

        var startNode = nodes.FirstOrDefault(node => node.NodeType == WorkflowNodeType.Start)
                        ?? throw new DomainException(WorkflowMessages.LostStartNode);

        // 变量顺序：开始节点默认变量 → 调用方补发变量 → 引擎内置变量
        var variables = BuildAutoStartVariables(startNode, extraVariables, operatorId, instanceBusinessId,
            initiatorDeptId);

        await listeners.NotifyAsync(WorkflowListenerTypes.Start, new WorkflowListenerContext
        {
            Definition = definition,
            Node = startNode,
            Variables = variables,
            Approvers = new Dictionary<long, List<long>>(),
            ApplyNodeCode = WorkflowPath.ResolveApplyNode(nodes, skips).NodeCode,
            Handler = operatorId.ToString(CultureInfo.CurrentCulture),
            SkipType = WorkflowSkipType.Pass
        }, ct);

        var applyNode = WorkflowPath.ResolveApplyNode(nodes, skips);
        var variableJson = WorkflowVariables.Serialize(variables);
        var instance = new FlowInstance
        {
            DefinitionId = definition.Id,
            DefinitionVersion = definition.Version,
            BusinessId = instanceBusinessId,
            BusinessCode = WorkflowVariables.ReadString(variableJson, "businessCode"),
            BusinessTitle = WorkflowVariables.ReadString(variableJson, "businessTitle"),
            NodeType = applyNode.NodeType,
            NodeCode = applyNode.NodeCode,
            NodeName = applyNode.NodeName,
            Variable = variableJson,
            FlowStatus = WorkflowStatus.Waiting,
            ActivityStatus = WorkflowActivityStatus.Active,
            FormBinding = WorkflowFormBinding.ResolveForStart(applyNode).ToStorageJson(),
            CreateBy = operatorId
        };
        await runtime.AddInstanceAsync(instance, ct);

        var applyToken = NewToken(instance, applyNode, null, null);
        await runtime.AddTokensAsync([applyToken], ct);
        var applyTask = NewTask(instance, applyNode);
        applyTask.TokenId = applyToken.Id;
        applyTask.ApproverSnapshot = operatorId.ToString(CultureInfo.InvariantCulture);
        await runtime.AddTasksAsync([applyTask], ct);
        await runtime.AddTaskUsersAsync([NewUser(applyTask.Id, operatorId)], ct);

        // 申请节点自动通过：无人工申请人，按源 TaskStatus.AUTO_PASS 留痕后继续流转
        await CloseTasksAsync([applyTask], WorkflowSkipType.Pass, WorkflowTaskStatus.AutoPass, null, "system",
            $"{sourceLabel}自动通过申请节点", instance.Variable, ct);
        await AdvanceAfterAutoPassAsync(instance, definition, nodes, skips, applyTask, ct);

        await NotifyBusinessStatusAsync(instance, ct);
        WorkflowTelemetry.RecordInstanceStarted();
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
        => await AdvanceAfterCloseAsync(instance, definition, nodes, skips, closedTask.NodeCode,
            await GetTaskTokenAsync(closedTask, ct), closedTask, ct);

    /// <summary>
    /// 统一推进（自动通过/事件触发/子流程恢复）：从 <paramref name="fromNodeCode"/> 按 PASS 展开下游并生成待办/等待行。
    /// 子流程恢复时没有已关闭待办（<paramref name="closedTask"/> 为空），令牌即父流程的 WAITING_SUB 令牌。
    /// </summary>
    private async Task AdvanceAfterCloseAsync(FlowInstance instance, FlowDefinition definition,
        IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips, string fromNodeCode, FlowToken? token,
        FlowTask? closedTask, CancellationToken ct)
    {
        var variableMap = WorkflowVariables.ToMap(instance.Variable);
        var nextNode = WorkflowPath.ResolveNextNode(nodes, skips, fromNodeCode, WorkflowSkipType.Pass, null);
        // 先展开到首个汇聚网关为止：分支内互斥小菱形穿透，汇聚到达统一登记
        var untilJoin = WorkflowPath.ExpandUntilJoin(nodes, skips, nextNode, variableMap, spelBeans).ToList();
        var joinNode = untilJoin.Count == 1 && WorkflowPath.IsJoinGateway(untilJoin[0], skips)
            ? untilJoin[0]
            : null;
        if (joinNode is not null && !await TryArriveJoinAsync(instance, joinNode, token, ct))
        {
            // 并行/包容分支自动通过后到达汇聚点：等待其它分支，实例保持在汇聚网关
            instance.TransitionTo(WorkflowStatus.Waiting);
            instance.NodeType = joinNode.NodeType;
            instance.NodeCode = joinNode.NodeCode;
            instance.NodeName = joinNode.NodeName;
            instance.Variable = WorkflowVariables.Serialize(variableMap);
            await runtime.UpdateInstanceAsync(instance, ct);
            await NotifyBusinessStatusAsync(instance, ct);
            return;
        }

        // 自动推进同样穿透抄送/自动化节点，保证与人工办理路径一致
        var expanded = joinNode is null
            ? untilJoin
            : WorkflowPath.ExpandGateway(nodes, skips, joinNode, variableMap, spelBeans).ToList();
        var nextNodes = await ResolveBlockingNodesAsync(definition, instance, nodes, skips, expanded, variableMap, ct);
        var betweenNodes = nextNodes.Where(node => node.NodeType == WorkflowNodeType.Between).ToList();
        var applyNodeCode = WorkflowPath.ResolveApplyNode(nodes, skips).NodeCode;
        string? branchKey = joinNode is null
            ? token?.BranchKey
            : WorkflowBranchKey.Parent(token?.BranchKey);

        var plan = new NextTaskPlan();
        if (betweenNodes.Count == 0)
        {
            var remaining = await runtime.GetTasksAsync(instance.Id, ct);
            if (remaining.Count == 0)
            {
                var endNode = nextNodes.FirstOrDefault(node => node.NodeType == WorkflowNodeType.End) ?? nextNode;
                instance.TransitionTo(WorkflowStatus.Finish);
                instance.NodeType = endNode.NodeType;
                instance.NodeCode = endNode.NodeCode;
                instance.NodeName = endNode.NodeName;
                await InvalidateRemainingTasksAsync(instance.Id, WorkflowTaskStatus.Invalid, ct);
                await runtime.CancelInstanceTokensAsync(instance.Id, ct);
            }
        }
        else
        {
            // 分裂登记：并行/包容网关展开出多条分支时，先登记汇聚作用域（同一事务，先于分支待办可见）
            var scopeToken = joinNode is null
                ? await RegisterJoinScopeAsync(instance, nodes, skips, nextNode, betweenNodes, variableMap,
                    branchKey, token?.Id, ct)
                : null;

            plan = await CreateNextTasksAsync(instance, definition, betweenNodes, nodes, lastHis: null, reject: false,
                variableMap, ct, branchKey,
                splitNodeCode: joinNode is null && IsConcurrentSplit(nextNode) ? nextNode.NodeCode : null,
                parentTokenId: scopeToken?.Id ?? token?.Id);

            instance.TransitionTo(WorkflowStatus.Waiting);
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
            Node = nodes.FirstOrDefault(node => node.NodeCode == fromNodeCode),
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
        await ApplyApproverOverridesAsync(plan, desiredApprovers, ct);
        EnsureApprovers(plan);
        await listeners.NotifyAsync(WorkflowListenerTypes.Finish, context, ct);
        await DispatchCreateAsync(definition, instance, betweenNodes, plan.Tasks, variableMap, applyNodeCode,
            "system", null, WorkflowSkipType.Pass, ct);

        instance.Variable = WorkflowVariables.Serialize(variableMap);
        await runtime.UpdateInstanceAsync(instance, ct);
        await ResumeParentSubProcessAsync(instance, ct);
    }

    /// <summary>子流程最大嵌套深度（父链路层数，超过即拒绝启动）</summary>
    private const int MaxSubProcessDepth = 5;

    /// <summary>
    /// 子流程节点启动子实例：解析子定义（latest/fixed）→ 按输入映射派生变量 → 落子实例与首节点待办。
    /// 申请人节点只作为发起人语义（子实例 CreateBy 沿用父实例），不生成申请人待办。
    /// </summary>
    private async Task StartSubProcessAsync(FlowInstance parent, FlowNode node,
        WorkflowSubProcessConfig config, FlowToken parentToken, IReadOnlyDictionary<string, object?>? parentVariables,
        CancellationToken ct)
    {
        var label = string.IsNullOrWhiteSpace(node.NodeName) ? node.NodeCode : node.NodeName!;
        config.Validate(label);

        // 深度防环：沿父实例链计数，达到上限直接拒绝（保存期还有引用图环检测）
        var depth = 0;
        var cursor = parent;
        while (cursor.ParentInstanceId is { } parentId)
        {
            if (++depth >= MaxSubProcessDepth)
            {
                throw new DomainException($"子流程层级超过 {MaxSubProcessDepth} 层，已拒绝启动【{label}】");
            }
            var ancestor = await runtime.GetInstanceAsync(parentId, ct);
            if (ancestor is null)
            {
                break;
            }
            cursor = ancestor;
        }

        var candidates = await definitions.GetByFlowCodeAsync(config.DefinitionCode, ct);
        var childDefinition = config.VersionPolicy == WorkflowSubProcessConfig.VersionPolicyFixed
            ? candidates.FirstOrDefault(item => item.IsPublish == WorkflowPublishStatus.Published
                                               && string.Equals(item.Version, config.Version,
                                                   StringComparison.Ordinal))
            : candidates.Where(item => item.IsPublish == WorkflowPublishStatus.Published)
                .OrderByDescending(item => item.Id)
                .FirstOrDefault();
        if (childDefinition is null)
        {
            throw new DomainException(config.VersionPolicy == WorkflowSubProcessConfig.VersionPolicyFixed
                ? $"子流程【{label}】引用的流程【{config.DefinitionCode}】版本[{config.Version}]未发布"
                : $"子流程【{label}】引用的流程【{config.DefinitionCode}】未发布");
        }
        if (childDefinition.ActivityStatus != WorkflowActivityStatus.Active)
        {
            throw new DomainException($"子流程【{label}】引用的流程【{config.DefinitionCode}】已挂起，无法启动");
        }

        var childNodes = await definitions.GetNodesAsync(childDefinition.Id, ct);
        var childSkips = await definitions.GetSkipsAsync(childDefinition.Id, ct);
        WorkflowFormBinding.EnsureDefinitionOnlineForm(childNodes, childSkips);
        var applyNode = WorkflowPath.ResolveApplyNode(childNodes, childSkips);
        var startNode = childNodes.First(node => node.NodeType == WorkflowNodeType.Start);
        var operatorId = parent.CreateBy ?? throw new DomainException("父流程发起人缺失，无法启动子流程");
        var variables = WorkflowVariables.CopyMap(config.BuildInputVariables(
            parentVariables ?? new Dictionary<string, object?>()));
        WorkflowVariables.SetBuiltIn(variables, WorkflowConstants.Initiator, operatorId);
        // 业务上下文沿用父实例的业务 id；子实例自身的 business_id 用派生值保证唯一
        WorkflowVariables.SetBuiltIn(variables, WorkflowConstants.BusinessId, parent.BusinessId);
        var initiatorDeptId = await initiatorDirectory.GetDeptIdAsync(operatorId, ct);
        if (initiatorDeptId is { } deptId)
        {
            WorkflowVariables.SetBuiltIn(variables, WorkflowConstants.InitiatorDeptId, deptId);
        }
        else
        {
            variables.Remove(WorkflowConstants.InitiatorDeptId);
        }

        var preparation = await formStarts.PrepareAsync(childDefinition, applyNode, variables,
            operatorId, attachmentUserIsAdmin: false, ct: ct);
        if (preparation is not null)
        {
            variables = preparation.Variables;
        }
        await listeners.NotifyAsync(WorkflowListenerTypes.Start, new WorkflowListenerContext
        {
            Definition = childDefinition,
            Node = startNode,
            Variables = variables,
            Approvers = new Dictionary<long, List<long>>(),
            ApplyNodeCode = applyNode.NodeCode,
            Handler = operatorId.ToString(CultureInfo.CurrentCulture),
            SkipType = WorkflowSkipType.Pass
        }, ct);

        var child = new FlowInstance
        {
            DefinitionId = childDefinition.Id,
            DefinitionVersion = childDefinition.Version,
            BusinessId = BuildChildBusinessId(parent, node.NodeCode, parentToken.Id),
            BusinessCode = parent.BusinessCode,
            BusinessTitle = parent.BusinessTitle,
            NodeType = applyNode.NodeType,
            NodeCode = applyNode.NodeCode,
            NodeName = applyNode.NodeName,
            Variable = WorkflowVariables.Serialize(variables),
            FlowStatus = WorkflowStatus.Waiting,
            ActivityStatus = WorkflowActivityStatus.Active,
            FormBinding = WorkflowFormBinding.ResolveForStart(applyNode).ToStorageJson(),
            CreateBy = operatorId,
            ParentInstanceId = parent.Id,
            ParentTokenId = parentToken.Id
        };
        await runtime.AddInstanceAsync(child, ct);

        var applyToken = NewToken(child, applyNode, null, null);
        await runtime.AddTokensAsync([applyToken], ct);
        var applyTask = NewTask(child, applyNode);
        applyTask.TokenId = applyToken.Id;
        await runtime.AddTasksAsync([applyTask], ct);
        await runtime.AddTaskUsersAsync([NewUser(applyTask.Id, operatorId)], ct);
        await CloseTasksAsync([applyTask], WorkflowSkipType.Pass, WorkflowTaskStatus.AutoPass, null, "system",
            $"子流程【{label}】自动通过申请节点", child.Variable, ct, requireAllClosed: true);
        await AdvanceAfterCloseAsync(child, childDefinition, childNodes, childSkips, applyNode.NodeCode,
            applyToken, applyTask, ct);
        await NotifyBusinessStatusAsync(child, ct);
        if (preparation is not null)
        {
            await formStarts.ProjectAsync(childDefinition, child.Id, child.BusinessId, preparation, ct);
        }
        Log.LogSubProcessStarted(logger, parent.Id, child.Id, node.NodeCode, config.DefinitionCode);
    }

    /// <summary>子实例 business_id 派生值（列长 64；带父令牌保证同一父实例多次进入该节点也不撞号）</summary>
    private static string BuildChildBusinessId(FlowInstance parent, string nodeCode, long parentTokenId)
    {
        var text = $"{parent.BusinessId}:{parent.Id}:{nodeCode}:{parentTokenId}";
        if (text.Length <= 64)
        {
            return text;
        }
        // 超长时保留尾部（父实例/令牌/节点编码唯一性所在），去掉业务号前缀
        var tail = $":{parent.Id}:{nodeCode}:{parentTokenId}";
        return tail.Length <= 64 ? tail : tail[^64..];
    }

    /// <summary>
    /// 子实例结束（finish）后的父流程恢复：按输出映射回写变量、置父令牌 ACTIVE 并继续推进。
    /// 子实例被终止/作废/撤销时不恢复（父流程保持等待，需人工干预）。
    /// </summary>
    private async Task ResumeParentSubProcessAsync(FlowInstance child, CancellationToken ct)
    {
        if (child.ParentInstanceId is not { } parentInstanceId
            || child.ParentTokenId is not { } parentTokenId)
        {
            return;
        }

        if (child.FlowStatus != WorkflowStatus.Finish)
        {
            // 子实例被终止/作废：父流程保持等待在当前节点，仅留日志提示人工干预
            if (WorkflowStatus.Finished.Contains(child.FlowStatus))
            {
                Log.LogSubProcessNotResumed(logger, child.Id, parentInstanceId, child.FlowStatus);
            }
            return;
        }

        var parent = await runtime.GetInstanceAsync(parentInstanceId, ct);
        var token = await runtime.GetTokenAsync(parentTokenId, ct);
        if (parent is null || token is null || token.Status != WorkflowTokenStatus.WaitingSub
            || !WorkflowInstanceState.CanRun(parent.FlowStatus))
        {
            return;
        }

        var parentDefinition = await definitions.GetAsync(parent.DefinitionId, ct);
        IReadOnlyList<FlowNode> nodes = parentDefinition is null
            ? []
            : await definitions.GetNodesAsync(parentDefinition.Id, ct);
        var node = nodes.FirstOrDefault(item => item.NodeCode == token.NodeCode);
        var config = node is null ? null : WorkflowSubProcessConfig.Parse(node);
        if (parentDefinition is null || node is null || config is null)
        {
            Log.LogSubProcessResumeAborted(logger, child.Id, parent.Id, token.NodeCode);
            return;
        }

        var parentVariables = WorkflowVariables.ToMap(parent.Variable);
        config.ApplyOutput(parentVariables, WorkflowVariables.ToMap(child.Variable));
        parent.Variable = WorkflowVariables.Serialize(parentVariables);

        token.Status = WorkflowTokenStatus.Active;
        token.JoinGroup = null;
        if (!await runtime.UpdateTokenAsync(token, ct))
        {
            // 并发完成时只有一方拿到令牌版本推进，其余分支直接结束
            return;
        }

        var skips = await definitions.GetSkipsAsync(parentDefinition.Id, ct);
        Log.LogSubProcessResumed(logger, parent.Id, child.Id, token.NodeCode);
        await AdvanceAfterCloseAsync(parent, parentDefinition, nodes, skips, node.NodeCode, token,
            closedTask: null, ct);
        await NotifyBusinessStatusAsync(parent, ct);
    }

    /// <summary>父流程退回/终止/撤销/作废/跳转时递归终止仍在运行的子实例（防止孤儿实例继续派办）</summary>
    private async Task TerminateChildInstancesAsync(long parentInstanceId, string reason, CancellationToken ct)
    {
        foreach (var child in await runtime.GetChildInstancesAsync(parentInstanceId, ct))
        {
            if (WorkflowStatus.Finished.Contains(child.FlowStatus))
            {
                continue;
            }
            var tasks = await runtime.GetTasksAsync(child.Id, ct);
            await CloseTasksAsync(tasks, WorkflowSkipType.None, WorkflowTaskStatus.Invalid, null, "system",
                reason, child.Variable, ct, tokenStatus: WorkflowTokenStatus.Cancelled);
            await runtime.CancelInstanceTokensAsync(child.Id, ct);
            child.TransitionTo(WorkflowStatus.Termination);
            await runtime.UpdateInstanceAsync(child, ct);
            await NotifyBusinessStatusAsync(child, ct);
            Log.LogSubProcessTerminated(logger, child.Id, parentInstanceId, reason);
            await TerminateChildInstancesAsync(child.Id, reason, ct);
        }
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

        /// <summary>顺签节点的待办（同一时刻只有首位办理人持有 flow_task_user 权限）</summary>
        public HashSet<long> SequenceTasks { get; } = [];

        /// <summary>无人可审兜底（candidate/suspend）生成的待办：允许没有办理人，不走落库前校验</summary>
        public HashSet<long> UnassignedTasks { get; } = [];
    }

    /// <summary>并行/包容分裂网关（一次展开多条分支）</summary>
    private static bool IsConcurrentSplit(FlowNode? node)
        => node is { NodeType: WorkflowNodeType.Parallel or WorkflowNodeType.Inclusive };

    /// <summary>
    /// 分裂时登记汇聚作用域令牌：期望值取本次实际命中的分支数（并行=全部分支，包容=空条件或命中分支），
    /// 分支直接汇入结束节点或汇聚点不唯一时不登记，保持逐分支独立推进的原语义。
    /// 作用域令牌同时是分裂网关的令牌（分支令牌以它为父令牌）。
    /// 同一实例同一汇聚点重复分裂（退回后重走）先取消旧作用域，避免期望值叠加。
    /// </summary>
    private async Task<FlowToken?> RegisterJoinScopeAsync(FlowInstance instance, IReadOnlyList<FlowNode> nodes,
        IReadOnlyList<FlowSkip> skips, FlowNode? splitNode, List<FlowNode> betweenNodes,
        IReadOnlyDictionary<string, object?> variables, string? branchKey, long? parentTokenId,
        CancellationToken ct)
    {
        if (!IsConcurrentSplit(splitNode) || betweenNodes.Count < 2)
        {
            return null;
        }

        var join = WorkflowPath.ResolveSplitJoin(nodes, skips, splitNode!);
        if (join is null)
        {
            return null;
        }

        var matched = WorkflowPath.MatchedBranchTargets(nodes, skips, splitNode!, variables, spelBeans);
        if (matched.Count < 2)
        {
            return null;
        }

        await runtime.CancelJoinTokensAsync(instance.Id, join.NodeCode, ct);
        var scope = NewToken(instance, splitNode!, branchKey, parentTokenId);
        scope.JoinGroup = join.NodeCode;
        scope.JoinExpect = matched.Count;
        await runtime.AddTokensAsync([scope], ct);
        return scope;
    }

    /// <summary>
    /// 到达汇聚网关：无作用域令牌（非分裂路径进入）直接放行；有作用域则登记等待令牌并原子累计，
    /// 集齐时仅最后到达的一方返回 true，并把该汇聚组的等待令牌一并完成。
    /// </summary>
    private async Task<bool> TryArriveJoinAsync(FlowInstance instance, FlowNode joinNode, FlowToken? token,
        CancellationToken ct)
    {
        var scope = await runtime.GetJoinScopeTokenAsync(instance.Id, joinNode.NodeCode, ct);
        if (scope is null)
        {
            return true;
        }

        // 分支令牌在汇聚点停靠：分支谱系作唯一键，重复到达由唯一索引拦截
        if (token is not null)
        {
            var parked = NewToken(instance, joinNode, token.BranchKey, token.Id, WorkflowTokenStatus.WaitingJoin);
            parked.JoinGroup = joinNode.NodeCode;
            await runtime.AddTokensAsync([parked], ct);
        }

        if (!await runtime.ArriveJoinTokenAsync(scope.Id, ct))
        {
            return false;
        }

        await runtime.CompleteJoinWaitTokensAsync(instance.Id, joinNode.NodeCode, ct);
        return true;
    }

    /// <summary>
    /// 生成下一节点待办（源 <c>TaskServiceImpl.addTask</c> + <c>userService.taskAddUsers</c>）：
    /// 捕获事件节点只落等待行不派办理人；办理人解析失败先留空，留给分派监听器补齐；
    /// 顺签节点只把首位办理人落成待办权限，其余进 pending_handlers 队列依次放行。
    /// </summary>
    private async Task<NextTaskPlan> CreateNextTasksAsync(FlowInstance instance, FlowDefinition definition,
        List<FlowNode> betweenNodes, IReadOnlyList<FlowNode> allNodes, FlowHisTask? lastHis, bool reject,
        IReadOnlyDictionary<string, object?>? variables, CancellationToken ct,
        string? branchKey = null, string? splitNodeCode = null, long? parentTokenId = null)
    {
        var plan = new NextTaskPlan();
        for (var index = 0; index < betweenNodes.Count; index++)
        {
            var node = betweenNodes[index];
            var nodeBranchKey = splitNodeCode is not null && betweenNodes.Count > 1
                ? WorkflowBranchKey.Combine(branchKey, splitNodeCode, index)
                : branchKey;

            // 子流程节点：不产生待办，令牌等待子实例完成（子实例结束 → 恢复父令牌并继续推进）
            if (WorkflowSubProcessConfig.Parse(node) is { } subConfig)
            {
                var subToken = NewToken(instance, node, nodeBranchKey, parentTokenId,
                    WorkflowTokenStatus.WaitingSub);
                await runtime.AddTokensAsync([subToken], ct);
                await StartSubProcessAsync(instance, node, subConfig, subToken, variables, ct);
                continue;
            }

            var newTask = NewTask(instance, node);
            // 每个待办一条令牌：分裂时打上分支谱系，捕获事件节点的令牌处于等待事件态
            var eventConfig = WorkflowNodeEventConfig.Parse(node);
            var newToken = NewToken(instance, node, nodeBranchKey, parentTokenId,
                eventConfig is { IsCatchEvent: true } ? WorkflowTokenStatus.WaitingEvent : null);
            await runtime.AddTokensAsync([newToken], ct);
            newTask.TokenId = newToken.Id;

            // 定时/消息捕获节点：不派办理人，落一条事件等待行（由扫描/消息投递唤醒）
            if (eventConfig is { IsCatchEvent: true })
            {
                await runtime.AddTasksAsync([newTask], ct);
                plan.Tasks.Add(newTask);
                await runtime.AddEventWaitAsync(eventConfig.ToWait(definition.Id, instance.Id, node.NodeCode,
                    newTask.Id, timeProvider.GetUtcNow().UtcDateTime,
                    defaultZone: displayOptions.Value.Resolve()), ct);
                plan.CatchEventTasks.Add(newTask.Id);
                continue;
            }

            var fallback = WorkflowApproverFallback.Parse(node);
            IReadOnlyList<long> approvers;
            try
            {
                approvers = await ResolveNextApproversAsync(node, instance, lastHis, reject, variables, ct);
            }
            catch (DomainException) when (fallback.Mode == WorkflowFallbackMode.Static)
            {
                approvers = await TryResolveStaticFallbackAsync(fallback.Flag!, instance, variables, ct);
            }
            catch (DomainException)
            {
                // 源端 permissionList 允许由分派监听器写入；此处留空，派发后仍为空再拒绝
                approvers = [];
            }

            // 候选池/挂起：允许生成无办理人待办，由用户认领或管理员改派接手
            var unassigned = approvers.Count == 0
                             && fallback.Mode is WorkflowFallbackMode.Candidate or WorkflowFallbackMode.Suspend;

            // 委托代理：有效期内把委托人收到的待办替换为代理人（退回原办理人不替换，避免回退错位）
            approvers = await ApplyDelegationAsync(approvers, definition, reject, ct);

            var sequence = WorkflowCooperate.IsSequence(node.NodeRatio);
            newTask.ApproverSnapshot = WorkflowTaskSequence.Serialize(approvers);
            if (sequence && approvers.Count > 1)
            {
                newTask.PendingHandlers = WorkflowTaskSequence.Serialize(approvers.Skip(1));
            }

            await runtime.AddTasksAsync([newTask], ct);
            plan.Tasks.Add(newTask);
            plan.Approvers[newTask.Id] = approvers.ToList();
            if (unassigned)
            {
                plan.UnassignedTasks.Add(newTask.Id);
            }
            if (sequence)
            {
                plan.SequenceTasks.Add(newTask.Id);
            }

            await runtime.AddTaskUsersAsync(sequence && approvers.Count > 1
                ? [NewUser(newTask.Id, approvers[0])]
                : approvers.Select(id => NewUser(newTask.Id, id)).ToList(), ct);

            // 边界事件：挂载在本节点上的定时/消息边界为这条待办登记等待行
            await AddBoundaryWaitsAsync(allNodes, node, instance, newTask.Id, ct);
            await AddTaskTimeoutWaitAsync(node, instance, newTask.Id, ct);
        }
        WorkflowTelemetry.RecordTasksCreated(plan.Tasks.Count);
        return plan;
    }

    /// <summary>
    /// 按监听器改写后的办理人重建待办权限（仅在与计划不同时才落库）；
    /// 顺签待办改写后重新切分：首位进 flow_task_user，其余回 pending_handlers。
    /// </summary>
    private async Task ApplyApproverOverridesAsync(NextTaskPlan plan, IDictionary<long, List<long>> desired,
        CancellationToken ct)
    {
        foreach (var (taskId, users) in desired)
        {
            if (plan.CatchEventTasks.Contains(taskId))
            {
                continue;
            }
            var origin = plan.Approvers.TryGetValue(taskId, out var value) ? value : null;
            if (!WorkflowListenerConfig.NeedsOverride(origin, users))
            {
                continue;
            }

            var task = plan.Tasks.First(item => item.Id == taskId);
            var sequence = plan.SequenceTasks.Contains(taskId);
            task.ApproverSnapshot = WorkflowTaskSequence.Serialize(users);
            task.PendingHandlers = sequence && users.Count > 1
                ? WorkflowTaskSequence.Serialize(users.Skip(1))
                : null;
            await runtime.UpdateTaskAsync(task, ct);

            await runtime.DeleteTaskUsersAsync([taskId], ct);
            await runtime.AddTaskUsersAsync(sequence
                ? [NewUser(taskId, users[0])]
                : users.Select(id => NewUser(taskId, id)).ToList(), ct);
            plan.Approvers[taskId] = users;
        }
    }

    private static void EnsureApprovalTarget(FlowNode node, string action)
    {
        var kind = WorkflowNodeKindConfig.Parse(node);
        if (node.NodeType != WorkflowNodeType.Between
            || (!kind.IsApproval && !kind.IsRecipient)
            || WorkflowSubProcessConfig.Parse(node) is not null
            || WorkflowNodeEventConfig.Parse(node) is { IsCatchEvent: true })
        {
            throw new DomainException($"{action}目标节点不是可产生待办的审批/办理节点");
        }
    }

    /// <summary>落库前校验：普通待办必须有办理人（源端节点未配置办理人时的失败语义）</summary>
    private static void EnsureApprovers(NextTaskPlan plan)
    {
        foreach (var task in plan.Tasks)
        {
            if (plan.CatchEventTasks.Contains(task.Id) || plan.UnassignedTasks.Contains(task.Id))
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

        // 1) 当前待办全部失效（take_back 留痕；CloseTasks 内部同步取消边界/超时等待行）
        var pending = await runtime.GetTasksAsync(instance.Id, ct);
        if (pending.Count > 0
            && !await CloseTasksAsync(pending, WorkflowSkipType.None, WorkflowTaskStatus.TakeBack, node,
                userId.ToString(CultureInfo.CurrentCulture), message, instance.Variable, ct,
                requireAllClosed: true, tokenStatus: WorkflowTokenStatus.Cancelled))
        {
            throw new DomainException(WorkflowMessages.TaskAlreadyDone);
        }
        // 未集齐的汇聚作用域随本次办理一起作废，重走分裂时重新登记
        await runtime.CancelInstanceTokensAsync(instance.Id, ct);
        await TerminateChildInstancesAsync(instance.Id, "父流程拿回，子流程终止", ct);

        // 2) 原节点重建待办 + 办理人权限：按办理时的完整快照恢复会签/票签/顺签范围
        var task = NewTask(instance, node);
        var restoredToken = NewToken(instance, node, null, null);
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
        if (restored.Count == 0 && ToUserId(his.Approver ?? string.Empty) is { } approverId)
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
            ? [NewUser(task.Id, restored[0])]
            : restored.Select(id => NewUser(task.Id, id)).ToList(), ct);

        await AddBoundaryWaitsAsync(nodes, node, instance, task.Id, ct);
        await AddTaskTimeoutWaitAsync(node, instance, task.Id, ct);

        // 3) 实例回到原节点待办态
        instance.NodeType = node.NodeType;
        instance.NodeCode = node.NodeCode;
        instance.NodeName = node.NodeName;
        instance.TransitionTo(WorkflowStatus.Waiting);
        await runtime.UpdateInstanceAsync(instance, ct);

        // 4) create 监听器 + 业务状态回写
        var variables = WorkflowVariables.ToMap(instance.Variable);
        await DispatchCreateAsync(definition, instance, [node], [task], variables, applyNodeCode,
            userId.ToString(CultureInfo.CurrentCulture), message, WorkflowSkipType.None, ct);
        await NotifyBusinessStatusAsync(instance, ct);
        return true;
    }

    /// <summary>
    /// 强制跳转（管理员干预）：跳过当前全部待办，直接落到指定中间节点重新生成待办。
    /// 白名单：目标必须是当前定义中的中间节点（Between），且不能等于待办所在节点；
    /// 当前待办以 JUMP 留痕失效，汇聚等待行一并作废，目标节点按 create 监听器重新派发。
    /// </summary>
    public async Task<bool> JumpAsync(long taskId, string targetNodeCode, string? message, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(targetNodeCode))
        {
            throw new DomainException("跳转目标节点不能为空");
        }

        var task = await runtime.GetTaskAsync(taskId, ct)
                   ?? throw new DomainException("任务不存在或已办理!");
        var instance = await runtime.GetInstanceAsync(task.InstanceId, ct)
                       ?? throw new DomainException(WorkflowMessages.InstanceNotFound);
        if (instance.FlowStatus is not (WorkflowStatus.Waiting or WorkflowStatus.Back))
        {
            throw new DomainException(WorkflowMessages.InstanceFinished);
        }
        if (instance.ActivityStatus == WorkflowActivityStatus.Suspended)
        {
            throw new DomainException("流程已挂起，请先激活后再跳转!");
        }

        var definition = await definitions.GetAsync(instance.DefinitionId, ct)
                         ?? throw new DomainException(WorkflowMessages.DefinitionNotFound);
        var nodes = await definitions.GetNodesAsync(definition.Id, ct);
        var skips = await definitions.GetSkipsAsync(definition.Id, ct);
        var target = nodes.FirstOrDefault(item => item.NodeCode == targetNodeCode.Trim())
                     ?? throw new DomainException($"目标节点[{targetNodeCode}]不存在，流程定义可能已被修改");
        EnsureApprovalTarget(target, "跳转");
        if (string.Equals(target.NodeCode, task.NodeCode, StringComparison.Ordinal))
        {
            throw new DomainException("目标节点与当前节点相同，无需跳转");
        }

        var operatorId = currentUser.UserId ?? throw new ServiceException("当前用户未登录");
        var operatorText = operatorId.ToString(CultureInfo.CurrentCulture);

        // 1) 当前待办全部失效（JUMP 留痕；同步取消挂载其上的边界/超时等待行）
        var pending = await runtime.GetTasksAsync(instance.Id, ct);
        if (!await CloseTasksAsync(pending, WorkflowSkipType.Jump, WorkflowTaskStatus.Jump, target,
                operatorText, message, instance.Variable, ct, requireAllClosed: true,
                tokenStatus: WorkflowTokenStatus.Cancelled))
        {
            throw new DomainException(WorkflowMessages.TaskAlreadyDone);
        }
        await runtime.CancelInstanceTokensAsync(instance.Id, ct);
        await TerminateChildInstancesAsync(instance.Id, "父流程强制跳转，子流程终止", ct);

        // 2) 目标节点重新生成待办（含事件节点等待行、审批人兜底、边界/超时等待行）
        var variables = WorkflowVariables.ToMap(instance.Variable);
        var applyNodeCode = WorkflowPath.ResolveApplyNode(nodes, skips).NodeCode;
        var plan = await CreateNextTasksAsync(instance, definition, [target], nodes, null, false, variables, ct);
        EnsureApprovers(plan);
        if (plan.Tasks.Count == 0)
        {
            throw new DomainException("跳转目标节点不会产生待办，请选择审批/办理节点");
        }

        instance.TransitionTo(WorkflowStatus.Waiting);
        instance.NodeType = target.NodeType;
        instance.NodeCode = target.NodeCode;
        instance.NodeName = target.NodeName;
        await runtime.UpdateInstanceAsync(instance, ct);

        var listenerTasks = plan.Tasks.Where(item => !plan.CatchEventTasks.Contains(item.Id)).ToList();
        if (listenerTasks.Count > 0)
        {
            await DispatchCreateAsync(definition, instance, [target], listenerTasks, variables, applyNodeCode,
                operatorText, message, WorkflowSkipType.Jump, ct);
        }
        await NotifyBusinessStatusAsync(instance, ct);
        Log.LogJumped(logger, instance.Id, taskId, target.NodeCode);
        return true;
    }

    /// <summary>
    /// 复活已结束流程（finish/termination/invalid）：按指定节点或原节点重建待办，实例回到运行中。
    /// 缺失待办按 create 监听器重新派发，原历史轨迹保留。
    /// </summary>
    public async Task<bool> ReviveInstanceAsync(long instanceId, string? targetNodeCode, string? message,
        CancellationToken ct)
    {
        var instance = await runtime.GetInstanceAsync(instanceId, ct)
                       ?? throw new DomainException(WorkflowMessages.InstanceNotFound);
        if (instance.FlowStatus is not (WorkflowStatus.Finish or WorkflowStatus.Termination
            or WorkflowStatus.Invalid))
        {
            throw new DomainException("仅已结束的流程支持复活!");
        }

        var definition = await definitions.GetAsync(instance.DefinitionId, ct)
                         ?? throw new DomainException(WorkflowMessages.DefinitionNotFound);
        var nodes = await definitions.GetNodesAsync(definition.Id, ct);
        var skips = await definitions.GetSkipsAsync(definition.Id, ct);
        var applyNodeCode = WorkflowPath.ResolveApplyNode(nodes, skips).NodeCode;

        var nodeCode = string.IsNullOrWhiteSpace(targetNodeCode) ? instance.NodeCode : targetNodeCode.Trim();
        var node = nodes.FirstOrDefault(item => item.NodeCode == nodeCode)
                   ?? nodes.FirstOrDefault(item => item.NodeCode == applyNodeCode)
                   ?? throw new DomainException("流程定义缺少可复活的审批节点，请检查流程定义");
        EnsureApprovalTarget(node, "复活");

        // 已结束实例理论上无待办；异常残留一并失效，避免复活后出现双份待办
        var stale = await runtime.GetTasksAsync(instance.Id, ct);
        if (stale.Count > 0)
        {
            await CloseTasksAsync(stale, WorkflowSkipType.None, WorkflowTaskStatus.Invalid, node, "system",
                "复活已结束流程，清理残留待办", instance.Variable, ct, tokenStatus: WorkflowTokenStatus.Cancelled);
        }
        await runtime.CancelInstanceTokensAsync(instance.Id, ct);

        var variables = WorkflowVariables.ToMap(instance.Variable);
        var plan = await CreateNextTasksAsync(instance, definition, [node], nodes, null, false, variables, ct);
        EnsureApprovers(plan);
        if (plan.Tasks.Count == 0)
        {
            throw new DomainException("复活目标节点不会产生待办，请选择审批/办理节点");
        }

        instance.TransitionTo(WorkflowStatus.Waiting);
        instance.SetActivityStatus(WorkflowActivityStatus.Active);
        instance.NodeType = node.NodeType;
        instance.NodeCode = node.NodeCode;
        instance.NodeName = node.NodeName;
        await runtime.UpdateInstanceAsync(instance, ct);

        var operatorText = currentUser.UserId?.ToString(CultureInfo.CurrentCulture) ?? "system";
        var listenerTasks = plan.Tasks.Where(item => !plan.CatchEventTasks.Contains(item.Id)).ToList();
        if (listenerTasks.Count > 0)
        {
            await DispatchCreateAsync(definition, instance, [node], listenerTasks, variables, applyNodeCode,
                operatorText, message, WorkflowSkipType.None, ct);
        }
        await NotifyBusinessStatusAsync(instance, ct);
        Log.LogRevived(logger, instance.Id, node.NodeCode);
        return true;
    }

    /// <summary>
    /// 实例版本迁移（E16）：把在途待办从当前定义版本迁到同一流程编码的另一个已发布版本。
    /// 仅允许运行态且无汇聚/事件/子流程等待、待办不在顺签队列中的实例；节点按同编码或显式映射改写，
    /// 校验全部先于写入，命令事务保证失败回滚，迁移后可继续办理并按目标版本的跳转推进。
    /// </summary>
    public async Task<bool> MigrateInstanceAsync(long instanceId, long targetDefinitionId,
        IReadOnlyDictionary<string, string>? nodeMapping, CancellationToken ct)
    {
        var instance = await runtime.GetInstanceAsync(instanceId, ct)
                       ?? throw new DomainException(WorkflowMessages.InstanceNotFound);
        if (instance.FlowStatus is not (WorkflowStatus.Waiting or WorkflowStatus.Back))
        {
            throw new DomainException("仅运行中或已退回的流程支持版本迁移");
        }

        var current = await definitions.GetAsync(instance.DefinitionId, ct)
                      ?? throw new DomainException(WorkflowMessages.DefinitionNotFound);
        var target = await definitions.GetAsync(targetDefinitionId, ct)
                     ?? throw new DomainException(WorkflowMessages.DefinitionNotFound);
        if (!string.Equals(current.FlowCode, target.FlowCode, StringComparison.Ordinal))
        {
            throw new DomainException("只能迁移到同一流程编码的版本");
        }
        if (target.Id == current.Id)
        {
            throw new DomainException("目标版本与当前版本相同，无需迁移");
        }
        if (target.IsPublish != WorkflowPublishStatus.Published)
        {
            throw new DomainException("目标版本未发布，不能迁移");
        }

        var tasks = await runtime.GetTasksAsync(instance.Id, ct);
        if (tasks.Count == 0)
        {
            throw new DomainException("当前没有可迁移的待办任务");
        }
        if (tasks.Any(task => !string.IsNullOrWhiteSpace(task.PendingHandlers)))
        {
            throw new DomainException("存在顺签队列中的待办，暂不支持版本迁移");
        }

        var tokens = await runtime.GetTokensAsync(instance.Id, ct);
        var runningTokens = tokens
            .Where(token => token.Status is not (WorkflowTokenStatus.Completed or WorkflowTokenStatus.Cancelled))
            .ToList();
        var taskTokenIds = tasks.Where(task => task.TokenId is > 0)
            .Select(task => task.TokenId!.Value)
            .ToHashSet();
        if (runningTokens.Count == 0
            || runningTokens.Any(token => token.Status != WorkflowTokenStatus.Active
                                          || !taskTokenIds.Contains(token.Id)))
        {
            throw new DomainException("流程存在汇聚、事件、子流程或未关联待办的执行令牌，暂不支持版本迁移");
        }

        var targetNodes = await definitions.GetNodesAsync(target.Id, ct);
        var targetSkips = await definitions.GetSkipsAsync(target.Id, ct);
        WorkflowFormBinding.EnsureDefinitionOnlineForm(targetNodes, targetSkips);
        var targetDefaultBinding = WorkflowFormBinding.ResolveForStart(
            WorkflowPath.ResolveApplyNode(targetNodes, targetSkips));
        var taskIds = tasks.Select(task => task.Id).ToHashSet();
        var attachedWaits = (await runtime.GetEventWaitsByInstanceAsync(instance.Id, ct))
            .Where(wait => wait.AttachedTaskId is { } taskId && taskIds.Contains(taskId))
            .ToList();
        if (attachedWaits.Any(wait => wait.Status == WorkflowEventWaitStatus.Running))
        {
            throw new DomainException("待办边界或超时事件正在执行，暂不支持版本迁移");
        }

        var mapped = new Dictionary<string, FlowNode>(StringComparer.Ordinal);
        foreach (var task in tasks)
        {
            if (mapped.ContainsKey(task.NodeCode))
            {
                continue;
            }

            var targetCode = nodeMapping is not null && nodeMapping.TryGetValue(task.NodeCode, out var mappingValue)
                ? mappingValue?.Trim()
                : task.NodeCode;
            if (string.IsNullOrWhiteSpace(targetCode))
            {
                throw new DomainException($"节点【{task.NodeName ?? task.NodeCode}】未指定迁移目标");
            }

            var targetNode = targetNodes.FirstOrDefault(node =>
                                 string.Equals(node.NodeCode, targetCode, StringComparison.Ordinal))
                             ?? throw new DomainException(
                                 $"节点【{task.NodeName ?? task.NodeCode}】在目标版本中不存在，请补充节点映射");
            if (targetNode.NodeType != WorkflowNodeType.Between)
            {
                throw new DomainException(
                    $"节点【{targetNode.NodeName ?? targetNode.NodeCode}】不是审批/办理节点，不能作为迁移落点");
            }
            var kind = WorkflowNodeKindConfig.Parse(targetNode);
            if ((!kind.IsApproval && !kind.IsRecipient)
                || WorkflowSubProcessConfig.Parse(targetNode) is not null
                || WorkflowNodeEventConfig.Parse(targetNode) is { IsCatchEvent: true })
            {
                throw new DomainException(
                    $"节点【{targetNode.NodeName ?? targetNode.NodeCode}】不是审批/办理节点，不能作为迁移落点");
            }
            if (mapped.Values.Any(existing => existing.NodeCode == targetNode.NodeCode))
            {
                throw new DomainException(
                    $"多个待办节点映射到了同一目标节点【{targetNode.NodeName ?? targetNode.NodeCode}】，请调整映射");
            }
            mapped[task.NodeCode] = targetNode;
        }

        var targetBindings = tasks
            .Select(task => WorkflowFormBinding.ResolveForNode(mapped[task.NodeCode], targetDefaultBinding))
            .Append(targetDefaultBinding)
            .ToList();
        if (targetBindings.Any(binding => binding.IsOnline && binding.FormId is null))
        {
            throw new DomainException("目标版本存在未指定在线表单的节点，不能迁移");
        }
        var targetOnlineFormIds = targetBindings
            .Where(binding => binding.IsOnline && binding.FormId is { })
            .Select(binding => binding.FormId!.Value)
            .Distinct()
            .ToList();
        FlowFormData? formProjection = null;
        if (targetOnlineFormIds.Count > 0)
        {
            formProjection = await formData.GetByInstanceAsync(instance.Id, ct);
            if (targetOnlineFormIds.Any(formId => formProjection?.FormId != formId))
            {
                throw new DomainException("目标版本在线表单与实例固化表单不一致，不支持在途切换表单");
            }
        }

        // 改写前先按令牌记录落点：任务节点编码随后会被改写，不能再用它反查映射
        var tokenTargets = runningTokens.ToDictionary(
            token => token.Id,
            token => mapped[tasks.First(task => task.TokenId == token.Id).NodeCode]);
        var taskTargets = tasks.ToDictionary(task => task.Id, task => mapped[task.NodeCode]);

        foreach (var task in tasks)
        {
            var targetNode = mapped[task.NodeCode];
            task.DefinitionId = target.Id;
            task.NodeCode = targetNode.NodeCode;
            task.NodeName = targetNode.NodeName;
            task.NodeType = targetNode.NodeType;
            task.FormBinding = WorkflowFormBinding.ResolveForNode(targetNode, targetDefaultBinding).ToStorageJson();
            await runtime.UpdateTaskAsync(task, ct);
        }

        instance.DefinitionId = target.Id;
        instance.DefinitionVersion = target.Version;
        instance.FormBinding = targetDefaultBinding.ToStorageJson();

        foreach (var wait in attachedWaits.Where(wait => wait.Status is WorkflowEventWaitStatus.Waiting
                         or WorkflowEventWaitStatus.Retry))
        {
            wait.Status = WorkflowEventWaitStatus.Cancelled;
            wait.NextTriggerAt = null;
            wait.RetryAt = null;
            wait.LockOwner = null;
            wait.LockUntil = null;
            wait.LastError = "实例版本迁移，旧事件等待已取消";
            await runtime.UpdateEventWaitAsync(wait, ct);
        }

        foreach (var task in tasks)
        {
            var targetNode = taskTargets[task.Id];
            await AddBoundaryWaitsAsync(targetNodes, targetNode, instance, task.Id, ct);
            await AddTaskTimeoutWaitAsync(targetNode, instance, task.Id, ct);
        }

        foreach (var token in runningTokens)
        {
            var targetNode = tokenTargets[token.Id];
            token.NodeCode = targetNode.NodeCode;
            token.NodeType = targetNode.NodeType;
            token.NodeKind = WorkflowNodeKindConfig.Parse(targetNode).Kind;
            if (!await runtime.UpdateTokenAsync(token, ct))
            {
                throw new ServiceException("流程令牌状态已变化，请刷新后重试迁移");
            }
        }

        var currentNodeCode = mapped.TryGetValue(instance.NodeCode, out var mappedCurrent)
            ? mappedCurrent.NodeCode
            : tasks[0].NodeCode;
        var currentNode = targetNodes.First(node => node.NodeCode == currentNodeCode);
        instance.NodeCode = currentNode.NodeCode;
        instance.NodeName = currentNode.NodeName;
        instance.NodeType = currentNode.NodeType;
        await runtime.UpdateInstanceAsync(instance, ct);
        if (formProjection is not null)
        {
            formProjection.DefinitionId = target.Id;
            formProjection.BusinessId = instance.BusinessId;
            formProjection.BusinessTitle = instance.BusinessTitle;
            formProjection.Data = WorkflowVariables.SerializeFormData(instance.Variable);
            await formData.UpsertAsync(formProjection, ct);
        }

        var operatorId = currentUser.UserId;
        await runtime.AddHisTasksAsync(tasks.Select(task => new FlowHisTask
        {
            DefinitionId = target.Id,
            InstanceId = instance.Id,
            TaskId = task.Id,
            NodeCode = taskTargets[task.Id].NodeCode,
            NodeName = taskTargets[task.Id].NodeName,
            NodeType = taskTargets[task.Id].NodeType,
            TargetNodeCode = taskTargets[task.Id].NodeCode,
            TargetNodeName = taskTargets[task.Id].NodeName,
            Approver = operatorId?.ToString(CultureInfo.CurrentCulture),
            CooperateType = "migrate",
            SkipType = WorkflowSkipType.None,
            FlowStatus = WorkflowTaskStatus.Approval,
            FormBinding = task.FormBinding,
            ApproverSnapshot = task.ApproverSnapshot,
            Message = $"实例版本从 {current.Version} 迁移到 {target.Version}",
            Variable = instance.Variable,
            CreateTime = task.CreateTime,
            UpdateTime = timeProvider.GetUtcNow().UtcDateTime
        }).ToList(), ct);
        await NotifyBusinessStatusAsync(instance, ct);

        Log.LogMigrated(logger, instance.Id, current.Version, target.Version, tasks.Count);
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

    /// <summary>转办（源 transfer）：任务转给他人，原办理人失去待办</summary>
    public Task<bool> TransferAsync(long taskId, IReadOnlyList<string> handlers, string? message, CancellationToken ct)
        => ChangeHandlersAsync(taskId, WorkflowUserType.Transfer, "transfer", handlers, [], message, ct);

    /// <summary>委派（源 depute）：委托人失去待办，受托人处理后回到委托人</summary>
    public Task<bool> DeputeAsync(long taskId, IReadOnlyList<string> handlers, string? message, CancellationToken ct)
        => ChangeHandlersAsync(taskId, WorkflowUserType.Delegate, "delegate", handlers, [], message, ct);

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
        if (!await runtime.TryReserveTaskAsync(task, ct))
        {
            throw new DomainException(WorkflowMessages.TaskAlreadyDone);
        }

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
            .Select(ToUserId).OfType<long>()
            .Distinct()
            .ToList();
        var reduce = reduceHandlers.Where(handler => !string.IsNullOrWhiteSpace(handler))
            .Select(handler => handler.Trim())
            .Select(ToUserId).OfType<long>()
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
        await SyncApproverSnapshotAsync(task, ct);
        return true;
    }

    /// <summary>
    /// 委派办理（源 <c>TaskServiceImpl.handleDepute</c>）：受托人处理完成后回到委托人，流程不推进。
    /// </summary>
    private async Task<bool> HandleDeputeAsync(FlowTask task, long userId, string? message, CancellationToken ct)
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
        await SyncApproverSnapshotAsync(task, ct);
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
    private async Task<bool> HandleSequenceAsync(FlowTask task, long userId, bool reject, FlowCompleteBo bo,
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
        await runtime.AddTaskUsersAsync([NewUser(task.Id, next)], ct);

        // 只通知接手的下一位（队列中其余用户暂不推送，避免提前催办）
        var plan = new NextTaskPlan();
        plan.Tasks.Add(task);
        plan.Approvers[task.Id] = [next];
        await NotifyNextHandlersAsync(instance, definition, plan, bo, ct);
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

        return await assignees.ResolveAsync(nextNode.PermissionFlag, initiatorId, variables,
            WorkflowNodeEventConfig.AllowsSelfApproval(nextNode), ct);
    }


    /// <summary>
    /// 委托代理替换：把当前时刻生效的委托人替换为代理人（只替换一跳，不递归代理人的委托）。
    /// 退回原办理人不替换，避免「退回给申请人却落到代理人」的错位。
    /// </summary>
    private async Task<IReadOnlyList<long>> ApplyDelegationAsync(IReadOnlyList<long> approvers,
        FlowDefinition definition, bool reject, CancellationToken ct)
    {
        if (reject || approvers.Count == 0)
        {
            return approvers;
        }

        var categoryId = long.TryParse(definition.Category, out var parsed) ? parsed : (long?)null;
        var mappings = await delegations.GetActiveMappingsAsync(approvers, definition.Id, categoryId,
            timeProvider.GetUtcNow().UtcDateTime, ct);
        if (mappings.Count == 0)
        {
            return approvers;
        }

        var replaced = approvers.Select(userId => mappings.GetValueOrDefault(userId, userId)).Distinct().ToArray();
        Log.LogDelegationApplied(logger, definition.FlowCode, approvers.Count, replaced.Length);
        return replaced;
    }

    /// <summary>静态兜底：按 ext.ApproverFallback 的标识再解析一次；仍为空则留给落库前校验拒绝</summary>
    private async Task<IReadOnlyList<long>> TryResolveStaticFallbackAsync(string flag, FlowInstance instance,
        IReadOnlyDictionary<string, object?>? variables, CancellationToken ct)
    {
        var initiatorId = instance.CreateBy ?? currentUser.UserId ?? 0;
        try
        {
            return await assignees.ResolveAsync(flag, initiatorId, variables, ct);
        }
        catch (DomainException ex)
        {
            Log.LogWarning3(logger, ex, flag);
            return [];
        }
    }

    /// <summary>
    /// 候选池任务认领：仅 candidate 兜底且尚无办理人的待办可认领；
    /// 认领以条件更新抢占（claimed_by 为空才成功），成功后写入办理人，之后按普通待办办理。
    /// </summary>
    public async Task<bool> ClaimTaskAsync(long taskId, CancellationToken ct)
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

        var userId = currentUser.UserId ?? throw new ServiceException("当前用户未登录");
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

        await runtime.AddTaskUsersAsync([NewUser(taskId, userId)], ct);
        Log.LogClaimed(logger, task.Id, text);
        return true;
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
        var users = await runtime.GetTaskUsersAsync([taskId], ct);
        return users.Any(user => user.UserId == userId);
    }

    /// <summary>实例当前任一待办的办理人（作废/挂起类操作的权限判定）</summary>
    private async Task<bool> IsInstanceAssigneeAsync(long instanceId, long userId, CancellationToken ct)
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
    /// 抄送落库（源 FlwTaskServiceImpl.setCopy / WorkflowGlobalListener）：
    /// 一条抄送历史（flow_status=copy、collaborator 汇总）+ 每个抄送人一条 flow_cc 接收行，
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

        var receivers = users
            .Select(userId => long.TryParse(userId, out var parsed) ? parsed : 0L)
            .Where(userId => userId > 0)
            .Distinct()
            .ToArray();
        await runtime.AddCcsAsync(receivers
            .Select(userId => new FlowCc
            {
                InstanceId = task.InstanceId,
                HisTaskId = copyHis.Id,
                UserId = userId,
                CreateTime = now
            })
            .ToList(), ct);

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

            var handler = nodeHandlers.Resolve(WorkflowNodeKindConfig.Parse(node).Kind);
            if (handler is not null)
            {
                var outcome = await handler.TryExecuteAsync(
                    new WorkflowNodeContext(definition, instance, node, variables), ct);
                if (outcome.Consumed)
                {
                    EnqueueNext(node.NodeCode, outcome.NextNodeCode);
                    continue;
                }
            }
            result.Add(node);
        }
        return result;

        void EnqueueNext(string nodeCode, string? nextNodeCode)
        {
            var next = nextNodeCode is null
                ? WorkflowPath.ResolveNextNode(nodes, skips, nodeCode, WorkflowSkipType.Pass, null)
                : WorkflowPath.ResolveNextNode(nodes, skips, nodeCode, WorkflowSkipType.Pass, nextNodeCode);
            foreach (var item in WorkflowPath.ExpandGateway(nodes, skips, next, variables, spelBeans))
            {
                queue.Enqueue(item);
            }
        }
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

        // 顺签节点只催当前持办人：队列里排队的用户还没拿到待办权限
        var receivers = plan.Tasks
            .SelectMany(task =>
            {
                var ids = plan.Approvers.GetValueOrDefault(task.Id) ?? [];
                return plan.SequenceTasks.Contains(task.Id) ? ids.Take(1) : ids;
            })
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
    /// 条件关闭待办并仅对实际关闭的任务留痕；人工办理要求全部关闭，自动路径至少关闭一条才继续推进。
    /// </summary>
    private async Task<bool> CloseTasksAsync(IReadOnlyList<FlowTask> tasks, string skipType, string taskStatus,
        FlowNode? targetNode, string approver, string? message, string? variable, CancellationToken ct,
        string? ext = null, bool requireAllClosed = false, string tokenStatus = WorkflowTokenStatus.Completed)
    {
        if (tasks.Count == 0)
        {
            return !requireAllClosed;
        }

        var closed = new List<FlowTask>(tasks.Count);
        foreach (var task in tasks)
        {
            if (await runtime.CloseTaskAsync(task.Id, ct))
            {
                closed.Add(task);
            }
            else if (requireAllClosed)
            {
                throw new DomainException(WorkflowMessages.TaskAlreadyDone);
            }
        }
        if (closed.Count == 0)
        {
            return false;
        }

        WorkflowTelemetry.RecordTasksCompleted(closed.Count,
            taskStatus == WorkflowTaskStatus.AutoPass ? closed.Count : 0);
        var taskIds = closed.Select(task => task.Id).ToArray();
        await runtime.DeleteTaskUsersAsync(taskIds, ct);

        // 待办关闭后挂载其上的边界事件不再生效（已触发的当前行随后由调用方置 DEAD）
        await runtime.CancelBoundaryWaitsAsync(taskIds, ct);

        var hisTasks = closed.Select(task => new FlowHisTask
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
            FormBinding = task.FormBinding,
            ApproverSnapshot = task.ApproverSnapshot,
            Message = message,
            Variable = variable,
            Ext = ext,
            CreateTime = task.CreateTime,
            UpdateTime = timeProvider.GetUtcNow().UtcDateTime
        }).ToList();
        await runtime.AddHisTasksAsync(hisTasks, ct);

        // 令牌随待办一同消费：完成/取消由关闭语义决定，未完成的多分支作用域由调用方另行取消
        foreach (var tokenId in closed.Where(task => task.TokenId is not null)
                     .Select(task => task.TokenId!.Value).Distinct())
        {
            var token = await runtime.GetTokenAsync(tokenId, ct);
            if (token is null || token.Status is WorkflowTokenStatus.Completed or WorkflowTokenStatus.Cancelled)
            {
                continue;
            }
            token.Status = tokenStatus;
            token.JoinGroup = null;
            if (!await runtime.UpdateTokenAsync(token, ct))
            {
                throw new ConcurrencyConflictException("流程令牌已被其他操作消费，请刷新后重试");
            }
        }
        return true;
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
        await CloseTasksAsync(remaining, WorkflowSkipType.None, taskStatus, null, approver, null, null, ct,
            tokenStatus: WorkflowTokenStatus.Cancelled);
    }

    private static FlowTask NewTask(FlowInstance instance, FlowNode node)
    {
        var instanceBinding = WorkflowFormBinding.FromStorage(instance.FormBinding);
        var binding = WorkflowFormBinding.ResolveForNode(node, instanceBinding);
        binding.EnsureMatchesInstance(instanceBinding);
        return new FlowTask
        {
            DefinitionId = instance.DefinitionId,
            InstanceId = instance.Id,
            NodeCode = node.NodeCode,
            NodeName = node.NodeName,
            NodeType = node.NodeType,
            FlowStatus = WorkflowTaskStatus.Pending,
            // 节点未单独配置绑定即沿用实例的默认绑定快照（定义级默认绑定落在开始节点）
            FormBinding = string.IsNullOrWhiteSpace(node.FormBinding) ? instance.FormBinding : binding.ToStorageJson()
        };
    }

    /// <summary>新建令牌（主键由插入 AOP 的雪花算法回填；时间按业务时钟写入）</summary>
    private FlowToken NewToken(FlowInstance instance, FlowNode node, string? branchKey, long? parentTokenId,
        string? status = null)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        return new FlowToken
        {
            InstanceId = instance.Id,
            NodeCode = node.NodeCode,
            NodeType = node.NodeType,
            NodeKind = ResolveTokenKind(node),
            Status = status ?? WorkflowTokenStatus.Active,
            ParentTokenId = parentTokenId,
            BranchKey = branchKey,
            CreateTime = now,
            UpdateTime = now
        };
    }

    /// <summary>令牌的节点种类：事件捕获 / 结构节点 / 审批类（沿用 node.ext 的 NodeKindEnum）</summary>
    private static string ResolveTokenKind(FlowNode node)
    {
        if (WorkflowNodeEventConfig.Parse(node) is { IsCatchEvent: true })
        {
            return WorkflowTokenKind.Event;
        }
        if (node.NodeType == WorkflowNodeType.Start)
        {
            return WorkflowTokenKind.Start;
        }
        if (node.NodeType == WorkflowNodeType.End)
        {
            return WorkflowTokenKind.End;
        }
        if (WorkflowPath.IsGateway(node.NodeType))
        {
            return WorkflowTokenKind.Gateway;
        }
        return WorkflowNodeKindConfig.Parse(node).Kind;
    }

    /// <summary>待办所属令牌（引擎新建的待办必定有令牌；历史遗留的空值按无分支谱系处理）</summary>
    private async Task<FlowToken?> GetTaskTokenAsync(FlowTask task, CancellationToken ct)
        => task.TokenId is { } tokenId ? await runtime.GetTokenAsync(tokenId, ct) : null;

    private static FlowTaskUser NewUser(long taskId, long userId)
        => new() { Type = WorkflowUserType.Approver, UserId = userId, TaskId = taskId };

    private static long? ToUserId(string text)
        => long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "流程挂起状态变更：instanceId={InstanceId} active={Active} operator={Operator}")]
        public static partial void LogInformation1(ILogger logger, long instanceId, bool active, long @operator);

        [LoggerMessage(Level = LogLevel.Information, Message = "流程已挂起，事件顺延：instanceId={InstanceId} eventType={EventType} nodeCode={NodeCode}")]
        public static partial void LogInformation2(ILogger logger, long instanceId, string eventType, string? nodeCode);

        [LoggerMessage(Level = LogLevel.Warning, Message = "抄送节点[{Node}]未解析到抄送人，已跳过")]
        public static partial void LogWarning3(ILogger logger, MudAdmin.SharedKernel.Exceptions.DomainException exception, string node);

        [LoggerMessage(Level = LogLevel.Information, Message = "候选任务认领：taskId={TaskId} user={User}")]
        public static partial void LogClaimed(ILogger logger, long taskId, string user);

        [LoggerMessage(Level = LogLevel.Information, Message = "任务超时提醒：instanceId={InstanceId} nodeCode={NodeCode} 已提醒 {Count} 人")]
        public static partial void LogTimeoutRemind(ILogger logger, long instanceId, string nodeCode, int count);

        [LoggerMessage(Level = LogLevel.Information, Message = "任务超时转办：taskId={TaskId} 转给 {Users}")]
        public static partial void LogTimeoutTransfer(ILogger logger, long taskId, string users);

        [LoggerMessage(Level = LogLevel.Warning, Message = "任务超时转办找人失败：taskId={TaskId} flag={Flag} 原因={Reason}")]
        public static partial void LogTimeoutTransferFailed(ILogger logger, long taskId, string flag, string reason);

        [LoggerMessage(Level = LogLevel.Information, Message = "任务超时兜底处理：taskId={TaskId} mode={Mode}")]
        public static partial void LogTimeoutFallback(ILogger logger, long taskId, string mode);

        [LoggerMessage(Level = LogLevel.Warning, Message = "任务超时挂起实例：instanceId={InstanceId} nodeCode={NodeCode}")]
        public static partial void LogTimeoutSuspend(ILogger logger, long instanceId, string nodeCode);

        [LoggerMessage(Level = LogLevel.Information, Message = "流程强制跳转：instanceId={InstanceId} taskId={TaskId} target={TargetNode}")]
        public static partial void LogJumped(ILogger logger, long instanceId, long taskId, string targetNode);

        [LoggerMessage(Level = LogLevel.Information, Message = "已结束流程复活：instanceId={InstanceId} nodeCode={NodeCode}")]
        public static partial void LogRevived(ILogger logger, long instanceId, string nodeCode);

        [LoggerMessage(Level = LogLevel.Information, Message = "流程实例版本迁移：instanceId={InstanceId} fromVersion={FromVersion} toVersion={ToVersion} taskCount={TaskCount}")]
        public static partial void LogMigrated(ILogger logger, long instanceId, string? fromVersion, string? toVersion,
            int taskCount);

        [LoggerMessage(Level = LogLevel.Information, Message = "子流程启动：parentInstanceId={ParentInstanceId} childInstanceId={ChildInstanceId} nodeCode={NodeCode} flowCode={FlowCode}")]
        public static partial void LogSubProcessStarted(ILogger logger, long parentInstanceId, long childInstanceId,
            string nodeCode, string flowCode);

        [LoggerMessage(Level = LogLevel.Information, Message = "子流程完成恢复父流程：parentInstanceId={ParentInstanceId} childInstanceId={ChildInstanceId} nodeCode={NodeCode}")]
        public static partial void LogSubProcessResumed(ILogger logger, long parentInstanceId, long childInstanceId,
            string nodeCode);

        [LoggerMessage(Level = LogLevel.Warning, Message = "子流程恢复被跳过（父定义/节点配置缺失）：childInstanceId={ChildInstanceId} parentInstanceId={ParentInstanceId} nodeCode={NodeCode}")]
        public static partial void LogSubProcessResumeAborted(ILogger logger, long childInstanceId,
            long parentInstanceId, string nodeCode);

        [LoggerMessage(Level = LogLevel.Warning, Message = "子流程随父流程终止：childInstanceId={ChildInstanceId} parentInstanceId={ParentInstanceId} reason={Reason}")]
        public static partial void LogSubProcessTerminated(ILogger logger, long childInstanceId,
            long parentInstanceId, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "子流程非正常结束，父流程保持等待：childInstanceId={ChildInstanceId} parentInstanceId={ParentInstanceId} status={Status}")]
        public static partial void LogSubProcessNotResumed(ILogger logger, long childInstanceId,
            long parentInstanceId, string status);

        [LoggerMessage(Level = LogLevel.Information, Message = "委托代理替换办理人：flowCode={FlowCode} 原 {OriginCount} 人，替换后 {FinalCount} 人")]
        public static partial void LogDelegationApplied(ILogger logger, string flowCode, int originCount,
            int finalCount);
    }
}
