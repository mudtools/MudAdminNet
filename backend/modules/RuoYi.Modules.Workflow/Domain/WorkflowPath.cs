namespace RuoYi.Modules.Workflow.Domain;

/// <summary>
/// 流程图路径解析（对应源 warm-flow NodeService.getNextNode / getFirstBetweenNode 的核心语义）。
/// 网关出线按条件求值展开；非网关节点的多条同类跳转线取第一条（结构校验已禁止中间节点多路同类型跳转）。
/// </summary>
public static class WorkflowPath
{
    /// <summary>开始节点经 PASS 跳转到达的申请人节点</summary>
    public static FlowNode ResolveApplyNode(IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips)
    {
        var startNode = nodes.FirstOrDefault(node => node.NodeType == WorkflowNodeType.START)
                        ?? throw new DomainException(WorkflowMessages.LOST_APPLY_NODE);
        var skip = skips.FirstOrDefault(item => item.NowNodeCode == startNode.NodeCode
                                                && item.SkipType == WorkflowSkipType.PASS)
                   ?? throw new DomainException(WorkflowMessages.LOST_APPLY_NODE);
        return FindNode(nodes, skip.NextNodeCode);
    }

    /// <summary>
    /// 解析下一节点：指定 nodeCode 时按其跳转（任意跳转/退回指定节点），
    /// 否则取当前节点同类型跳转线的第一条（缺省回退 PASS）。
    /// </summary>
    public static FlowNode ResolveNextNode(IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips,
        string nowNodeCode, string skipType, string? targetNodeCode)
    {
        if (!string.IsNullOrWhiteSpace(targetNodeCode))
        {
            return FindNode(nodes, targetNodeCode!);
        }

        var skip = skips.FirstOrDefault(item => item.NowNodeCode == nowNodeCode && item.SkipType == skipType)
                   ?? skips.FirstOrDefault(item => item.NowNodeCode == nowNodeCode
                                                   && item.SkipType == WorkflowSkipType.PASS)
                   ?? throw new DomainException($"节点【{nowNodeCode}】未找到可用的跳转线");
        return FindNode(nodes, skip.NextNodeCode);
    }

    /// <summary>是否网关节点（互斥/并行/包容）</summary>
    public static bool IsGateway(int nodeType)
        => nodeType is WorkflowNodeType.SERIAL or WorkflowNodeType.PARALLEL or WorkflowNodeType.INCLUSIVE;

    /// <summary>
    /// 展开网关分支（对应源 <c>NodeServiceImpl.getNextByCheckGateway</c>）：
    /// 互斥网关取首个条件命中的分支（无命中时取首个空条件分支），并行网关取全部分支，
    /// 包容网关取"空条件 + 条件命中"的分支；嵌套网关递归展开并防环。
    /// </summary>
    public static IReadOnlyList<FlowNode> ExpandGateway(IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips,
        FlowNode node, IReadOnlyDictionary<string, object?>? variables, IWorkflowSpelBeanResolver? beans = null)
        => ExpandGateway(nodes, skips, node, variables, beans, new HashSet<string>(StringComparer.Ordinal));

    private static List<FlowNode> ExpandGateway(IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips,
        FlowNode node, IReadOnlyDictionary<string, object?>? variables, IWorkflowSpelBeanResolver? beans,
        HashSet<string> visited)
    {
        if (!IsGateway(node.NodeType))
        {
            return [node];
        }
        if (!visited.Add(node.NodeCode))
        {
            return [];
        }

        var outgoing = skips.Where(skip => skip.NowNodeCode == node.NodeCode).ToList();
        var nodeLabel = node.NodeName ?? node.NodeCode;
        if (outgoing.Count == 0)
        {
            throw new DomainException($"网关节点【{nodeLabel}】未配置跳转线");
        }

        List<FlowSkip> matched;
        switch (node.NodeType)
        {
            case WorkflowNodeType.SERIAL:
            {
                // 源端语义：顺序扫描，空条件分支作为兜底候选，命中条件的立即采用
                FlowSkip? picked = null;
                foreach (var skip in outgoing)
                {
                    if (string.IsNullOrWhiteSpace(skip.SkipCondition))
                    {
                        picked = skip;
                        continue;
                    }
                    if (WorkflowCondition.Evaluate(skip.SkipCondition, variables, beans))
                    {
                        picked = skip;
                        break;
                    }
                }
                matched = picked is null ? [] : [picked];
                break;
            }
            case WorkflowNodeType.INCLUSIVE:
                matched = outgoing
                    .Where(skip => string.IsNullOrWhiteSpace(skip.SkipCondition)
                                   || WorkflowCondition.Evaluate(skip.SkipCondition, variables, beans))
                    .ToList();
                break;
            default:
                matched = outgoing;
                break;
        }

        if (matched.Count == 0)
        {
            throw new DomainException($"网关节点【{nodeLabel}】未匹配到跳转条件，请检查流程变量!");
        }

        var result = new List<FlowNode>();
        foreach (var skip in matched)
        {
            result.AddRange(ExpandGateway(nodes, skips, FindNode(nodes, skip.NextNodeCode), variables, beans, visited));
        }
        return result;
    }

    /// <summary>
    /// 退回目标节点：优先取"上一个把流程流转到当前节点的中间节点"，
    /// 无历史时回退到图中指向当前节点的中间节点；都没有则返回 null。
    /// 落点不得等于当前节点（否则会退回到自己，流程原地打转）。
    /// </summary>
    public static FlowNode? ResolveBackNode(IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips,
        string nowNodeCode, string? lastNodeCode)
    {
        if (!string.IsNullOrWhiteSpace(lastNodeCode)
            && !string.Equals(lastNodeCode, nowNodeCode, StringComparison.Ordinal))
        {
            var last = nodes.FirstOrDefault(node => node.NodeCode == lastNodeCode);
            if (last is not null)
            {
                return last;
            }
        }

        var previousCode = skips
            .Where(item => item.NextNodeCode == nowNodeCode
                           && item.SkipType == WorkflowSkipType.PASS
                           && item.NowNodeCode != nowNodeCode)
            .Select(item => item.NowNodeCode)
            .FirstOrDefault();
        if (previousCode is null)
        {
            return null;
        }

        var previous = nodes.FirstOrDefault(node => node.NodeCode == previousCode);
        // 上一节点是网关时继续向前追溯，避免退回落到网关节点（网关无办理人）
        return previous is { NodeType: WorkflowNodeType.SERIAL or WorkflowNodeType.PARALLEL or WorkflowNodeType.INCLUSIVE }
            ? ResolveBackNode(nodes, skips, previous.NodeCode, null)
            : previous;
    }

    /// <summary>
    /// 任意跳转白名单（源端 anyNodeSkip 语义）：仅允许跳到当前节点的直接 PASS 后继，
    /// 或等于节点上显式配置的 <see cref="FlowNode.AnyNodeSkip"/>；否则抛业务异常，
    /// 避免"有办理权限即可越过全部审批"。
    /// </summary>
    public static void EnsureSkipTargetAllowed(IReadOnlyList<FlowSkip> skips, FlowNode currentNode,
        string targetNodeCode)
    {
        if (string.Equals(currentNode.AnyNodeSkip?.Trim(), targetNodeCode, StringComparison.Ordinal))
        {
            return;
        }
        if (skips.Any(skip => string.Equals(skip.NowNodeCode, currentNode.NodeCode, StringComparison.Ordinal)
                              && skip.SkipType == WorkflowSkipType.PASS
                              && string.Equals(skip.NextNodeCode, targetNodeCode, StringComparison.Ordinal)))
        {
            return;
        }
        throw new DomainException(WorkflowMessages.TARGET_NODE_NOT_ALLOWED);
    }

    /// <summary>
    /// 退回白名单：目标必须是"已办理过的节点"或"图中位于当前节点之前的节点"，
    /// 防止借退回接口向前跳过未办理的审批节点。
    /// </summary>
    public static void EnsureBackTargetAllowed(IReadOnlyList<FlowSkip> skips, string nowNodeCode,
        string targetNodeCode, IReadOnlySet<string> visitedNodeCodes)
    {
        if (string.Equals(targetNodeCode, nowNodeCode, StringComparison.Ordinal))
        {
            throw new DomainException(WorkflowMessages.BACK_TARGET_NOT_ALLOWED);
        }
        if (visitedNodeCodes.Contains(targetNodeCode)
            || CollectAncestors(skips, nowNodeCode).Contains(targetNodeCode))
        {
            return;
        }
        throw new DomainException(WorkflowMessages.BACK_TARGET_NOT_ALLOWED);
    }

    /// <summary>沿 PASS 跳转反向收集全部上游节点编码（含网关，防环）</summary>
    public static HashSet<string> CollectAncestors(IReadOnlyList<FlowSkip> skips, string nodeCode)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>();
        queue.Enqueue(nodeCode);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            foreach (var skip in skips.Where(item => item.NextNodeCode == current
                                                     && item.SkipType == WorkflowSkipType.PASS))
            {
                if (skip.NowNodeCode != nodeCode && result.Add(skip.NowNodeCode))
                {
                    queue.Enqueue(skip.NowNodeCode);
                }
            }
        }
        return result;
    }

    /// <summary>结束节点（引擎判定流程完成）</summary>
    public static FlowNode? ResolveEndNode(IReadOnlyList<FlowNode> nodes)
        => nodes.FirstOrDefault(node => node.NodeType == WorkflowNodeType.END);

    private static FlowNode FindNode(IReadOnlyList<FlowNode> nodes, string nodeCode)
        => nodes.FirstOrDefault(node => node.NodeCode == nodeCode)
           ?? throw new DomainException($"目标节点【{nodeCode}】不存在");
}
