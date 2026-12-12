using MudAdmin.Modules.Workflow.Application.Listeners;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Engine;

/// <summary>
/// 流转推进协作者：从某个已办结节点按 PASS 展开下游，处理网关分裂/汇聚、穿透抄送与自动化节点，
/// 生成下一批待办并广播分派/完成/创建监听器。
/// <para>
/// 它是"关闭待办 → 生成下一节点"这条链的后半段，被办理、自动通过、事件触发、边界事件、子流程恢复共用，
/// 因此比发起/办理主链更早抽出：抽完之后事件等待与子流程恢复才有可依赖的稳定能力。
/// 子流程恢复经 <see cref="IWorkflowSubProcessLauncher"/> 端口回调，避免本类反向依赖引擎。
/// </para>
/// </summary>
public sealed class WorkflowAdvancementService(
    IFlowEngineRepository runtime,
    WorkflowTaskWriter taskWriter,
    WorkflowNextTaskPlanner planner,
    WorkflowNotifier notifier,
    WorkflowListenerDispatcher listeners,
    WorkflowNodeHandlerRegistry nodeHandlers,
    IWorkflowSpelBeanResolver spelBeans,
    IWorkflowSubProcessLauncher subProcesses)
{
    /// <summary>
    /// 自动通过（或事件触发）后的统一推进：按 PASS 定位下一节点 → 网关展开 → 生成待办/事件等待行与办理人 → 更新实例。
    /// <paramref name="closedTask"/> 为已关闭并留痕的待办；<paramref name="instance"/> 的变量须已合并完成。
    /// </summary>
    internal async Task AdvanceAfterAutoPassAsync(FlowInstance instance, FlowDefinition definition,
        IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips, FlowTask closedTask, CancellationToken ct)
        => await AdvanceAfterCloseAsync(instance, definition, nodes, skips, closedTask.NodeCode,
            await taskWriter.GetTokenAsync(closedTask, ct), closedTask, ct);

    /// <summary>
    /// 统一推进（自动通过/事件触发/子流程恢复）：从 <paramref name="fromNodeCode"/> 按 PASS 展开下游并生成待办/等待行。
    /// 子流程恢复时没有已关闭待办（<paramref name="closedTask"/> 为空），令牌即父流程的 WAITING_SUB 令牌。
    /// </summary>
    internal async Task AdvanceAfterCloseAsync(FlowInstance instance, FlowDefinition definition,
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
            await notifier.NotifyBusinessStatusAsync(instance, ct);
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
                await taskWriter.InvalidateRemainingAsync(instance.Id, WorkflowTaskStatus.Invalid, ct);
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

            plan = await planner.CreateAsync(instance, definition, betweenNodes, nodes, lastHis: null, reject: false,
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
        await planner.ApplyApproverOverridesAsync(plan, desiredApprovers, ct);
        WorkflowNextTaskPlanner.EnsureApprovers(plan);
        await listeners.NotifyAsync(WorkflowListenerTypes.Finish, context, ct);
        await planner.DispatchCreateAsync(definition, instance, betweenNodes, plan.Tasks, variableMap, applyNodeCode,
            "system", null, WorkflowSkipType.Pass, ct);

        instance.Variable = WorkflowVariables.Serialize(variableMap);
        await runtime.UpdateInstanceAsync(instance, ct);
        await subProcesses.ResumeParentAsync(instance, ct);
    }

    /// <summary>并行/包容分裂网关（一次展开多条分支）</summary>
    internal static bool IsConcurrentSplit(FlowNode? node)
        => node is { NodeType: WorkflowNodeType.Parallel or WorkflowNodeType.Inclusive };

    /// <summary>
    /// 分裂时登记汇聚作用域令牌：期望值取本次实际命中的分支数（并行=全部分支，包容=空条件或命中分支），
    /// 分支直接汇入结束节点或汇聚点不唯一时不登记，保持逐分支独立推进的原语义。
    /// 作用域令牌同时是分裂网关的令牌（分支令牌以它为父令牌）。
    /// 同一实例同一汇聚点重复分裂（退回后重走）先取消旧作用域，避免期望值叠加。
    /// </summary>
    internal async Task<FlowToken?> RegisterJoinScopeAsync(FlowInstance instance, IReadOnlyList<FlowNode> nodes,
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
        var scope = taskWriter.NewToken(instance, splitNode!, branchKey, parentTokenId);
        scope.JoinGroup = join.NodeCode;
        scope.JoinExpect = matched.Count;
        await runtime.AddTokensAsync([scope], ct);
        return scope;
    }

    /// <summary>
    /// 到达汇聚网关：无作用域令牌（非分裂路径进入）直接放行；有作用域则登记等待令牌并原子累计，
    /// 集齐时仅最后到达的一方返回 true，并把该汇聚组的等待令牌一并完成。
    /// </summary>
    internal async Task<bool> TryArriveJoinAsync(FlowInstance instance, FlowNode joinNode, FlowToken? token,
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
            var parked = taskWriter.NewToken(instance, joinNode, token.BranchKey, token.Id,
                WorkflowTokenStatus.WaitingJoin);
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
    /// 把抄送/自动化节点就地执行并继续向后解析，返回真正需要阻塞的节点
    /// （审批人/办理人/事件/结束）。抄送解析失败只记日志，不阻断主流程。
    /// </summary>
    internal async Task<IReadOnlyList<FlowNode>> ResolveBlockingNodesAsync(FlowDefinition definition,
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
}
