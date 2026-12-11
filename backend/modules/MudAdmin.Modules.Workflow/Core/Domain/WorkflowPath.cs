namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>
/// 流程图路径解析（对应源 warm-flow NodeService.getNextNode / getFirstBetweenNode 的核心语义）。
/// 网关出线按条件求值展开；非网关节点的多条同类跳转线取第一条（结构校验已禁止中间节点多路同类型跳转）。
/// </summary>
public static class WorkflowPath
{
    /// <summary>开始节点经 PASS 跳转到达的申请人节点</summary>
    public static FlowNode ResolveApplyNode(IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips)
    {
        var startNode = nodes.FirstOrDefault(node => node.NodeType == WorkflowNodeType.Start)
                        ?? throw new DomainException(WorkflowMessages.LostApplyNode);
        var skip = skips.FirstOrDefault(item => item.NowNodeCode == startNode.NodeCode
                                                && item.SkipType == WorkflowSkipType.Pass)
                   ?? throw new DomainException(WorkflowMessages.LostApplyNode);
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
                                                   && item.SkipType == WorkflowSkipType.Pass)
                   ?? throw new DomainException($"节点【{nowNodeCode}】未找到可用的跳转线");
        return FindNode(nodes, skip.NextNodeCode);
    }

    /// <summary>是否网关节点（互斥/并行/包容）</summary>
    public static bool IsGateway(int nodeType)
        => nodeType is WorkflowNodeType.Serial or WorkflowNodeType.Parallel or WorkflowNodeType.Inclusive;

    /// <summary>是否汇聚网关：并行/包容网关且有多条 PASS 入边（互斥网关是排他选择，无需等待）</summary>
    public static bool IsJoinGateway(FlowNode node, IReadOnlyList<FlowSkip> skips)
        => node.NodeType is WorkflowNodeType.Parallel or WorkflowNodeType.Inclusive
           && skips.Count(skip => skip.NextNodeCode == node.NodeCode
                                  && skip.SkipType == WorkflowSkipType.Pass) > 1;

    /// <summary>按运行期条件求值，返回本次分裂实际命中的分支起点（并行=全部，包容=空条件或命中）</summary>
    public static IReadOnlyList<string> MatchedBranchTargets(IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips,
        FlowNode gateway, IReadOnlyDictionary<string, object?>? variables, IWorkflowSpelBeanResolver? beans = null)
    {
        var outgoing = skips
            .Where(skip => skip.NowNodeCode == gateway.NodeCode && skip.SkipType == WorkflowSkipType.Pass)
            .ToList();
        var matched = gateway.NodeType == WorkflowNodeType.Inclusive
            ? outgoing.Where(skip => string.IsNullOrWhiteSpace(skip.SkipCondition)
                                     || WorkflowCondition.Evaluate(skip.SkipCondition, variables, beans))
            : outgoing;
        return matched
            .Select(skip => skip.NextNodeCode)
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// 分裂网关的静态汇聚点：各分支沿 PASS 前进首次交汇的同一个并行/包容网关。
    /// 分支直接汇入结束、各分支汇聚点不一致或成环时返回 null（不启用等待，保持原推进语义）。
    /// </summary>
    public static FlowNode? ResolveSplitJoin(IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips,
        FlowNode split)
    {
        if (split.NodeType is not (WorkflowNodeType.Parallel or WorkflowNodeType.Inclusive))
        {
            return null;
        }

        var branchStarts = skips
            .Where(skip => skip.NowNodeCode == split.NodeCode && skip.SkipType == WorkflowSkipType.Pass)
            .Select(skip => skip.NextNodeCode)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (branchStarts.Count < 2)
        {
            return null;
        }

        var sharedMerge = SharedMergeNodes(nodes, skips, branchStarts);
        sharedMerge.Remove(split.NodeCode);
        string? joinCode = null;
        foreach (var branchStart in branchStarts)
        {
            var convergence = FirstConvergence(nodes, skips, branchStart, sharedMerge);
            // 空分支（分支起点即汇聚点）没有待办，计入期望值会导致永久等待
            if (convergence is null || convergence == branchStart
                || (joinCode is not null && joinCode != convergence))
            {
                return null;
            }
            joinCode = convergence;
        }

        var joinNode = nodes.FirstOrDefault(node => node.NodeCode == joinCode);
        return joinNode is { NodeType: WorkflowNodeType.Parallel or WorkflowNodeType.Inclusive }
            && !string.Equals(joinNode.NodeCode, split.NodeCode, StringComparison.Ordinal)
            ? joinNode
            : null;
    }

    /// <summary>
    /// 分裂各分支的交汇节点集合：同时被 ≥2 条分支到达且入度 ≥2 的节点。
    /// 单条分支内部的互斥小菱形（如分支内的条件网关结束点）只被该分支到达，不在此列。
    /// </summary>
    public static HashSet<string> SharedMergeNodes(IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips,
        IReadOnlyList<string> branchStarts)
    {
        var inDegree = skips
            .Where(skip => skip.SkipType == WorkflowSkipType.Pass)
            .GroupBy(skip => skip.NextNodeCode, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Select(skip => skip.NowNodeCode)
                .Distinct(StringComparer.Ordinal).Count(), StringComparer.Ordinal);

        var hitCount = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var branchStart in branchStarts)
        {
            foreach (var code in ReachableNodes(skips, branchStart))
            {
                hitCount[code] = hitCount.GetValueOrDefault(code) + 1;
            }
        }

        return hitCount
            .Where(pair => pair.Value > 1 && inDegree.GetValueOrDefault(pair.Key) > 1)
            .Select(pair => pair.Key)
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>沿 PASS 跳转可达的节点编码（含起点，防环；忽略定义外目标）</summary>
    public static HashSet<string> ReachableNodes(IReadOnlyList<FlowSkip> skips, string startCode)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>();
        queue.Enqueue(startCode);
        while (queue.Count > 0)
        {
            var code = queue.Dequeue();
            if (!visited.Add(code))
            {
                continue;
            }
            foreach (var next in skips
                         .Where(skip => skip.NowNodeCode == code && skip.SkipType == WorkflowSkipType.Pass)
                         .Select(skip => skip.NextNodeCode))
            {
                queue.Enqueue(next);
            }
        }
        return visited;
    }

    /// <summary>
    /// 从分支起点沿 PASS 前进，首次遇到的结束节点或 <paramref name="sharedMergeCodes"/> 交汇节点。
    /// 与 <see cref="ResolveSplitJoin"/> 共用同一遍历口径，保证规则校验与运行期判定一致。
    /// </summary>
    public static string? FirstConvergence(IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips,
        string branchStartCode, IReadOnlySet<string> sharedMergeCodes)
    {
        var nodeTypeByCode = nodes.ToDictionary(node => node.NodeCode, node => node.NodeType, StringComparer.Ordinal);

        var visited = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>();
        queue.Enqueue(branchStartCode);
        while (queue.Count > 0)
        {
            var code = queue.Dequeue();
            if (!visited.Add(code) || !nodeTypeByCode.TryGetValue(code, out var nodeType))
            {
                continue;
            }
            if (nodeType == WorkflowNodeType.End || sharedMergeCodes.Contains(code))
            {
                return code;
            }
            foreach (var next in skips
                         .Where(skip => skip.NowNodeCode == code && skip.SkipType == WorkflowSkipType.Pass)
                         .Select(skip => skip.NextNodeCode))
            {
                queue.Enqueue(next);
            }
        }
        return null;
    }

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

        var result = new List<FlowNode>();
        foreach (var next in ResolveGatewayTargets(nodes, skips, node, variables, beans))
        {
            result.AddRange(ExpandGateway(nodes, skips, next, variables, beans, visited));
        }
        return result;
    }

    /// <summary>
    /// 展开网关链，但在首个汇聚网关（并行/包容且多入边）处停下：
    /// 分支内的互斥小菱形会继续穿透，汇聚到达由调用方登记，避免每条分支各自展开一次汇聚点。
    /// </summary>
    public static IReadOnlyList<FlowNode> ExpandUntilJoin(IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips,
        FlowNode node, IReadOnlyDictionary<string, object?>? variables, IWorkflowSpelBeanResolver? beans = null)
        => ExpandUntilJoin(nodes, skips, node, variables, beans, new HashSet<string>(StringComparer.Ordinal));

    private static List<FlowNode> ExpandUntilJoin(IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips,
        FlowNode node, IReadOnlyDictionary<string, object?>? variables, IWorkflowSpelBeanResolver? beans,
        HashSet<string> visited)
    {
        if (IsJoinGateway(node, skips) || !IsGateway(node.NodeType))
        {
            return [node];
        }
        if (!visited.Add(node.NodeCode))
        {
            return [];
        }

        var result = new List<FlowNode>();
        foreach (var next in ResolveGatewayTargets(nodes, skips, node, variables, beans))
        {
            result.AddRange(ExpandUntilJoin(nodes, skips, next, variables, beans, visited));
        }
        return result;
    }

    /// <summary>网关出线按类型求值：互斥取首个命中（空条件兜底）、并行全取、包容取空条件+命中</summary>
    private static List<FlowNode> ResolveGatewayTargets(IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips,
        FlowNode node, IReadOnlyDictionary<string, object?>? variables, IWorkflowSpelBeanResolver? beans)
    {
        var outgoing = skips.Where(skip => skip.NowNodeCode == node.NodeCode
                                           && skip.SkipType == WorkflowSkipType.Pass).ToList();
        var nodeLabel = node.NodeName ?? node.NodeCode;
        if (outgoing.Count == 0)
        {
            throw new DomainException($"网关节点【{nodeLabel}】未配置跳转线");
        }

        List<FlowSkip> matched;
        switch (node.NodeType)
        {
            case WorkflowNodeType.Serial:
            {
                // 条件分支优先于默认分支，默认线仅在没有任何条件命中时使用
                FlowSkip? picked = null;
                FlowSkip? fallback = null;
                foreach (var skip in outgoing)
                {
                    if (string.IsNullOrWhiteSpace(skip.SkipCondition))
                    {
                        fallback ??= skip;
                        continue;
                    }
                    if (WorkflowCondition.Evaluate(skip.SkipCondition, variables, beans))
                    {
                        picked = skip;
                        break;
                    }
                }
                matched = picked is not null ? [picked] : fallback is not null ? [fallback] : [];
                break;
            }
            case WorkflowNodeType.Inclusive:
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

        return matched.Select(skip => FindNode(nodes, skip.NextNodeCode)).ToList();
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
                           && item.SkipType == WorkflowSkipType.Pass
                           && item.NowNodeCode != nowNodeCode)
            .Select(item => item.NowNodeCode)
            .FirstOrDefault();
        if (previousCode is null)
        {
            return null;
        }

        var previous = nodes.FirstOrDefault(node => node.NodeCode == previousCode);
        // 上一节点是网关时继续向前追溯，避免退回落到网关节点（网关无办理人）
        return previous is { NodeType: WorkflowNodeType.Serial or WorkflowNodeType.Parallel or WorkflowNodeType.Inclusive }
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
                              && skip.SkipType == WorkflowSkipType.Pass
                              && string.Equals(skip.NextNodeCode, targetNodeCode, StringComparison.Ordinal)))
        {
            return;
        }
        throw new DomainException(WorkflowMessages.TargetNodeNotAllowed);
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
            throw new DomainException(WorkflowMessages.BackTargetNotAllowed);
        }
        if (visitedNodeCodes.Contains(targetNodeCode)
            || CollectAncestors(skips, nowNodeCode).Contains(targetNodeCode))
        {
            return;
        }
        throw new DomainException(WorkflowMessages.BackTargetNotAllowed);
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
                                                     && item.SkipType == WorkflowSkipType.Pass))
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
        => nodes.FirstOrDefault(node => node.NodeType == WorkflowNodeType.End);

    private static FlowNode FindNode(IReadOnlyList<FlowNode> nodes, string nodeCode)
        => nodes.FirstOrDefault(node => node.NodeCode == nodeCode)
           ?? throw new DomainException($"目标节点【{nodeCode}】不存在");
}
