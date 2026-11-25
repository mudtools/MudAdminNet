using System.Globalization;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.Workflow.Application.Completion;
using MudAdmin.Modules.Workflow.Application.Listeners;
using MudAdmin.Modules.Workflow.Application.Observability;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application.Engine;

/// <summary>
/// 办理主链协作者（源 warm-flow <c>TaskService.skip</c> / <c>backProcess</c> / <c>revoke</c>）：
/// 办理、退回申请人、拿回。
/// <para>
/// 与自动推进（<see cref="WorkflowAdvancementService"/>）的分工：本类处理人工办理的多分支语义
/// （委派回退、会签阈值、顺签放行、退回废止并行作用域、退回走 REJECT 落点白名单），
/// 复用推进协作者的四个原语但不复用其编排——两条路径语义不同，硬合并会引入缺陷。
/// </para>
/// </summary>
public sealed class WorkflowTaskCompletionService(
    IFlowDefinitionRepository definitions,
    IFlowEngineRepository runtime,
    WorkflowTaskWriter taskWriter,
    WorkflowTaskMutationService mutations,
    WorkflowAdvancementService advancement,
    WorkflowNextTaskPlanner planner,
    WorkflowNotifier notifier,
    WorkflowListenerDispatcher listeners,
    WorkflowCompletionChain completionChain,
    IWorkflowSpelBeanResolver spelBeans,
    IWorkflowSubProcessLauncher subProcesses,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    ILogger<WorkflowTaskCompletionService> logger)
{
    /// <summary>办理任务（源 TaskService.skip）：关闭当前待办 → 写历史 → 生成下一节点待办/结束流程。</summary>
    public async Task<bool> CompleteAsync(FlowCompleteBo bo, CancellationToken ct)
    {
        using var activity = WorkflowTelemetry.StartActivity("workflow.task.complete",
            bo.TaskId?.ToString(CultureInfo.InvariantCulture));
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
        if (await mutations.TryHandleDeputeAsync(task, userId, bo.Message, ct))
        {
            instance.Variable = variableJson;
            await runtime.UpdateInstanceAsync(instance, ct);
            return true;
        }

        // 顺签：队列未空时只放行下一位，任务保持待办、流程不推进
        if (await mutations.TryHandleSequenceAsync(task, userId, reject, bo, instance, definition, variableJson, ct))
        {
            instance.Variable = variableJson;
            await runtime.UpdateInstanceAsync(instance, ct);
            return true;
        }

        // 会签/票签：未达阈值时仅记录当前人并保留任务，不推进流程（源 TaskServiceImpl.cooperate）
        if (await mutations.TryHandleCooperateAsync(task, userId, reject, bo.Message, variableJson, ct))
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
        var token = await taskWriter.GetTokenAsync(task, ct);
        string? branchKey = token?.BranchKey;

        // 抄送/自动化节点就地执行并继续解析，返回真正需要阻塞的节点（退回不穿透）
        if (!reject && nextNodes.Count > 0)
        {
            nextNodes = (await advancement.ResolveBlockingNodesAsync(definition, instance, nodes, completion.Skips,
                nextNodes, variableMap, ct)).ToList();
            targetNode = nextNodes.Count == 0 ? completion.TargetNode : nextNodes[0];
        }

        // 关闭当前待办并留痕（并发办理时后到者在此失败并整体回滚）
        await taskWriter.CloseAsync([task], skipType,
            reject ? WorkflowTaskStatus.Back : WorkflowTaskStatus.Pass,
            targetNode, userId.ToString(CultureInfo.CurrentCulture), bo.Message, variableJson, ct, bo.FileId,
            requireAllClosed: true);

        if (reject)
        {
            // 退回会废弃整个并行作用域：未完成的令牌（含汇聚作用域）一并取消，重走时由分裂重新登记
            await runtime.CancelInstanceTokensAsync(instance.Id, ct);
            // 尚未完成的本轮子流程一并终止，避免父流程重走时出现孤儿子实例
            await subProcesses.TerminateChildrenAsync(instance.Id, "父流程退回，子流程终止", ct);
            branchKey = null;
        }

        // 并行/包容汇聚：登记到达；未集齐时保持实例运行中，最后一条分支到达后才展开下游
        if (!reject && joinNode is not null)
        {
            if (!await advancement.TryArriveJoinAsync(instance, joinNode, token, ct))
            {
                instance.TransitionTo(WorkflowStatus.Waiting);
                instance.NodeType = joinNode.NodeType;
                instance.NodeCode = joinNode.NodeCode;
                instance.NodeName = joinNode.NodeName;
                instance.Variable = WorkflowVariables.Serialize(variableMap);
                await runtime.UpdateInstanceAsync(instance, ct);
                await notifier.NotifyBusinessStatusAsync(instance, ct);
                return true;
            }

            nextNodes = (await advancement.ResolveBlockingNodesAsync(definition, instance, nodes, completion.Skips,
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
                await taskWriter.InvalidateRemainingAsync(instance.Id, WorkflowTaskStatus.Invalid, ct);
                // 实例结束：未闭合的汇聚作用域一并取消，避免残留活跃令牌
                await runtime.CancelInstanceTokensAsync(instance.Id, ct);
            }
        }
        else
        {
            // 分裂登记：并行/包容网关展开出多条分支时，先登记汇聚作用域（同一事务，先于分支待办可见）
            var scopeToken = !reject && joinNode is null
                ? await advancement.RegisterJoinScopeAsync(instance, nodes, completion.Skips, completion.NextNode,
                    betweenNodes, variableMap, branchKey, token?.Id, ct)
                : null;

            // 并行/包容网关会一次生成多条待办（每个分支一条）
            plan = await planner.CreateAsync(instance, definition, betweenNodes, nodes, lastHis, reject, variableMap,
                ct, branchKey,
                splitNodeCode: joinNode is null && WorkflowAdvancementService.IsConcurrentSplit(completion.NextNode)
                    ? completion.NextNode!.NodeCode
                    : null,
                parentTokenId: scopeToken?.Id ?? (reject ? null : token?.Id));

            instance.TransitionTo(reject ? WorkflowStatus.Back : WorkflowStatus.Waiting);
            instance.NodeType = betweenNodes[0].NodeType;
            instance.NodeCode = betweenNodes[0].NodeCode;
            instance.NodeName = betweenNodes[0].NodeName;

            // 退回：其余并行待办失效（源 oneVoteVeto）
            if (reject)
            {
                await taskWriter.InvalidateRemainingAsync(instance.Id, WorkflowTaskStatus.Invalid, ct,
                    plan.Tasks[0].Id);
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
        await planner.ApplyApproverOverridesAsync(plan, desiredApprovers, ct);
        WorkflowNextTaskPlanner.EnsureApprovers(plan);
        await listeners.NotifyAsync(WorkflowListenerTypes.Finish, finishContext, ct);
        await planner.DispatchCreateAsync(definition, instance, betweenNodes, plan.Tasks, variableMap, applyNodeCode,
            userId.ToString(CultureInfo.CurrentCulture), bo.Message, skipType, ct);

        // 抄送/通知配置是一次性办理上下文（源 finish 结束后 removeVariables），不随实例长期保存
        variableMap.Remove(WorkflowVariables.FlowCopyList);
        variableMap.Remove(WorkflowVariables.MessageType);
        variableMap.Remove(WorkflowVariables.MessageNotice);
        instance.Variable = WorkflowVariables.Serialize(variableMap);
        await runtime.UpdateInstanceAsync(instance, ct);
        // 子实例办结后恢复父流程（非子实例直接返回）
        await subProcesses.ResumeParentAsync(instance, ct);

        // 抄送落库（源 WorkflowGlobalListener：办理与退回都写抄送历史与 flow_cc 接收行，并推送站内消息）
        await notifier.AddCopyRecordsAsync(task, bo.FlowCopyList, ct);

        // 待办通知（源 finish：回退到申请人时只保留「已退回」结果消息，不重复催办）
        var backToApply = reject
                          && string.Equals(targetNode.NodeCode, applyNodeCode, StringComparison.Ordinal);
        if (backToApply)
        {
            await notifier.NotifyBackToApplyAsync(instance, definition, bo, ct);
        }
        else
        {
            await notifier.NotifyNextHandlersAsync(instance, definition, plan, bo, ct);
        }

        await notifier.NotifyBusinessStatusAsync(instance, ct);
        if (instance.FlowStatus == WorkflowStatus.Finish)
        {
            WorkflowTelemetry.RecordInstanceFinished(WorkflowStatus.Finish, instance.CreateTime,
                timeProvider.GetUtcNow().UtcDateTime);
        }
        return true;
    }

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
        if (!isSuperAdmin
            && !string.Equals(his.Approver, userId.ToString(CultureInfo.CurrentCulture), StringComparison.Ordinal))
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
