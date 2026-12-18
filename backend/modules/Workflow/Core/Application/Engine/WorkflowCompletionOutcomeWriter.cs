using System.Globalization;

using MudAdmin.Modules.Workflow.Application.Listeners;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application.Engine;

/// <summary>
/// 办理后段落库协作者：完成链 fromOrder:300 之后的关闭待办、分支/终态处理、派发、通知与子流程恢复。
/// <para>
/// 只按门面传入的上下文推进，不重新判定会签/退回/汇聚语义，不开启事务。
/// </para>
/// </summary>
public sealed class WorkflowCompletionOutcomeWriter(
    IFlowEngineRepository runtime,
    WorkflowTaskWriter taskWriter,
    WorkflowAdvancementService advancement,
    WorkflowNextTaskPlanner planner,
    WorkflowNotifier notifier,
    WorkflowListenerDispatcher listeners,
    IWorkflowSpelBeanResolver spelBeans,
    IWorkflowSubProcessLauncher subProcesses)
{
    /// <summary>执行办理后段并返回实例是否进入终态。</summary>
    internal async Task<WorkflowCompletionOutcomeResult> CompleteAsync(WorkflowCompletionOutcome outcome,
        CancellationToken ct)
    {
        var completion = outcome.Completion;
        var instance = outcome.Instance;
        var definition = outcome.Definition;
        var nodes = outcome.Nodes;
        var task = outcome.Task;
        var userId = outcome.UserId;
        var reject = outcome.Reject;
        var skipType = outcome.SkipType;
        var variableMap = outcome.VariableMap;
        var variableJson = outcome.VariableJson;
        var applyNodeCode = outcome.ApplyNodeCode;

        // 完成链 fromOrder:300（下一节点解析 + 落点白名单 + 网关展开）已由门面在短路判定后执行
        var nextNodes = completion.NextNodes;
        var targetNode = completion.TargetNode;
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
            targetNode, userId.ToString(CultureInfo.CurrentCulture), outcome.Request.Message, variableJson, ct,
            outcome.Request.FileId, requireAllClosed: true);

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
                return new WorkflowCompletionOutcomeResult(false);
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
            plan = await planner.CreateAsync(
                new NextTaskContext(instance, definition, variableMap, branchKey,
                    joinNode is null && WorkflowAdvancementService.IsConcurrentSplit(completion.NextNode)
                        ? completion.NextNode!.NodeCode
                        : null,
                    scopeToken?.Id ?? (reject ? null : token?.Id)),
                betweenNodes, nodes, completion.LastHis, reject, ct);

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
        await WorkflowTaskDispatch.ExecuteAsync(planner, listeners, definition, instance, outcome.CurrentNode, task,
            betweenNodes, plan, variableMap, applyNodeCode, userId.ToString(CultureInfo.CurrentCulture),
            outcome.Request.Message, skipType, ct);

        // 抄送/通知配置是一次性办理上下文（源 finish 结束后 removeVariables），不随实例长期保存
        variableMap.Remove(WorkflowVariables.FlowCopyList);
        variableMap.Remove(WorkflowVariables.MessageType);
        variableMap.Remove(WorkflowVariables.MessageNotice);
        instance.Variable = WorkflowVariables.Serialize(variableMap);
        await runtime.UpdateInstanceAsync(instance, ct);
        // 子实例办结后恢复父流程（非子实例直接返回）
        await subProcesses.ResumeParentAsync(instance, ct);

        // 抄送落库（源 WorkflowGlobalListener：办理与退回都写抄送历史与 flow_cc 接收行，并推送站内消息）
        await notifier.AddCopyRecordsAsync(task, outcome.Request.FlowCopyList, ct);

        // 待办通知（源 finish：回退到申请人时只保留「已退回」结果消息，不重复催办）
        var backToApply = reject
                          && string.Equals(targetNode.NodeCode, applyNodeCode, StringComparison.Ordinal);
        if (backToApply)
        {
            await notifier.NotifyBackToApplyAsync(instance, definition, outcome.Request, ct);
        }
        else
        {
            await notifier.NotifyNextHandlersAsync(instance, definition, plan, outcome.Request, ct);
        }

        await notifier.NotifyBusinessStatusAsync(instance, ct);
        return new WorkflowCompletionOutcomeResult(instance.FlowStatus == WorkflowStatus.Finish);
    }
}
