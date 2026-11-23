using System.Globalization;

namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>
/// 流程定义结构规则（移植源 warm-flow <c>FlowConfigUtil</c> + <c>DefServiceImpl.checkFlowLegal</c>）：
/// 单开始节点、节点编码唯一、非结束节点必须画跳转线、网关/中间节点的跳转唯一性、目标节点必须存在、
/// 以及"同一节点不可同时通过或退回到多个中间节点"的流转约束。
/// 纯函数：不触达数据库，便于单测（导入/发布/复制均复用）。
/// </summary>
public static class FlowDefinitionRules
{
    /// <summary>
    /// 校验并补全节点跳转结构：为每个跳转回填 NowNodeType/NextNodeType。
    /// 校验失败抛 <see cref="DomainException"/>（文案与源端 ExceptionCons 对齐）。
    /// </summary>
    public static void Structure(FlowDefinition definition, IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips)
    {
        var flowName = definition.FlowName;

        // 经典画布已移除：这里同时归一（空值 → MIMIC）与拒绝（其它值），
        // 覆盖设计器保存、导入、发布、复制四条写入路径，避免落库一个前端无法打开的定义。
        if (!string.IsNullOrWhiteSpace(definition.ModelValue)
            && !string.Equals(definition.ModelValue, WorkflowConstants.DesignerModelMimic,
                StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainException($"[{flowName}]{WorkflowMessages.DesignerModelUnsupported}");
        }

        definition.ModelValue = WorkflowConstants.DesignerModelMimic;

        if (string.IsNullOrWhiteSpace(definition.FlowCode))
        {
            throw new DomainException($"【{flowName}】流程flowCode为空!");
        }
        if (nodes.Count == 0)
        {
            throw new DomainException(WorkflowMessages.NotDrawFlow);
        }

        var skipByNow = skips.GroupBy(skip => skip.NowNodeCode)
            .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.Ordinal);
        var nodeCodes = new HashSet<string>(StringComparer.Ordinal);
        var nodeTypeByCode = new Dictionary<string, int>(StringComparer.Ordinal);
        var startCount = 0;

        foreach (var node in nodes)
        {
            if (string.IsNullOrWhiteSpace(node.NodeCode))
            {
                throw new DomainException($"[{node.NodeName}]{WorkflowMessages.LostNodeCode}");
            }

            var nodeSkips = skipByNow.TryGetValue(node.NodeCode, out var list) ? list : [];
            if (node.NodeType != WorkflowNodeType.End && nodeSkips.Count == 0)
            {
                throw new DomainException(WorkflowMessages.MustSkip);
            }
            if (WorkflowCooperate.IsSequence(node.NodeRatio))
            {
                throw new DomainException($"[{node.NodeName ?? node.NodeCode}]{WorkflowMessages.SequenceUnsupported}");
            }

            var betweenSet = new HashSet<string>(StringComparer.Ordinal);
            var gatewaySet = new HashSet<string>(StringComparer.Ordinal);
            var startSkipCount = 0;

            foreach (var skip in nodeSkips)
            {
                if (node.NodeType == WorkflowNodeType.Start && ++startSkipCount > 1)
                {
                    throw new DomainException($"[{node.NodeName}]{WorkflowMessages.MultiStartSkip}");
                }
                if (string.IsNullOrWhiteSpace(skip.NextNodeCode))
                {
                    throw new DomainException($"【{node.NodeName}】{WorkflowMessages.LostDestNode}");
                }

                skip.NowNodeType = node.NodeType;

                switch (node.NodeType)
                {
                    case WorkflowNodeType.Serial:
                        if (!gatewaySet.Add($"{skip.SkipCondition}:{skip.NextNodeCode}"))
                        {
                            throw new DomainException($"[{node.NodeName}]{WorkflowMessages.SameConditionNode}");
                        }
                        break;
                    case WorkflowNodeType.Parallel:
                        if (!gatewaySet.Add(skip.NextNodeCode))
                        {
                            throw new DomainException($"[{node.NodeName}]{WorkflowMessages.SameDestNode}");
                        }
                        break;
                    default:
                        if (!betweenSet.Add($"{skip.SkipType}:{skip.NextNodeCode}"))
                        {
                            throw new DomainException($"[{node.NodeName}]{WorkflowMessages.SameConditionValue}");
                        }
                        break;
                }
            }

            if (node.NodeType == WorkflowNodeType.Start && ++startCount > 1)
            {
                throw new DomainException($"[{flowName}]{WorkflowMessages.MultiStartNode}");
            }
            if (!nodeCodes.Add(node.NodeCode))
            {
                throw new DomainException($"【{flowName}】{WorkflowMessages.SameNodeCode}");
            }
            nodeTypeByCode[node.NodeCode] = node.NodeType;
        }

        if (startCount == 0)
        {
            throw new DomainException($"[{flowName}]{WorkflowMessages.LostStartNode}");
        }

        // 事件节点校验：消息类必须有事件名；边界事件必须挂载到本流程内的其它节点上
        // （定时/消息节点不参与办理人校验，事件由扫描或消息投递唤醒）
        foreach (var node in nodes)
        {
            if (string.IsNullOrWhiteSpace(node.EventType))
            {
                continue;
            }

            var eventType = node.EventType.Trim().ToUpperInvariant();
            var isMessageEvent = eventType is WorkflowEventType.MessageStart or WorkflowEventType.MessageCatch
                or WorkflowEventType.MessageBoundary;
            if (isMessageEvent && string.IsNullOrWhiteSpace(node.EventName))
            {
                throw new DomainException($"【{node.NodeName}】消息事件必须配置事件名称!");
            }

            if (eventType is WorkflowEventType.TimerBoundary or WorkflowEventType.MessageBoundary)
            {
                if (string.IsNullOrWhiteSpace(node.AttachedToNodeCode)
                    || !nodeCodes.Contains(node.AttachedToNodeCode)
                    || string.Equals(node.AttachedToNodeCode, node.NodeCode, StringComparison.Ordinal))
                {
                    throw new DomainException($"【{node.NodeName}】边界事件必须挂载到流程内的其它节点上!");
                }
            }
        }

        // 同一节点不可同时通过/退回到多个中间节点（必须先流转到网关节点）
        foreach (var (nowNodeCode, group) in skipByNow)
        {
            if (!nodeTypeByCode.TryGetValue(nowNodeCode, out var nowType) || nowType != WorkflowNodeType.Between)
            {
                continue;
            }
            var passCount = 0;
            var rejectCount = 0;
            foreach (var skip in group)
            {
                if (!nodeTypeByCode.TryGetValue(skip.NextNodeCode, out var nextType)
                    || nextType != WorkflowNodeType.Between)
                {
                    continue;
                }
                if (skip.SkipType == WorkflowSkipType.Pass)
                {
                    passCount++;
                }
                else
                {
                    rejectCount++;
                }
            }
            if (passCount > 1 || rejectCount > 1)
            {
                throw new DomainException(WorkflowMessages.MultiSkipBetween);
            }
        }

        // 目标节点必须存在；回填下一节点类型
        foreach (var skip in skips)
        {
            if (!nodeTypeByCode.TryGetValue(skip.NextNodeCode, out var nextType))
            {
                throw new DomainException($"【{skip.NextNodeCode}】{WorkflowMessages.NullNodeCode}");
            }
            skip.NextNodeType = nextType;
        }

        // 无用跳转：跳转的当前节点不在节点集合中
        var useless = skips.FirstOrDefault(skip => !nodeCodes.Contains(skip.NowNodeCode));
        if (useless is not null)
        {
            throw new DomainException($"[{flowName}]{WorkflowMessages.UselessSkip}");
        }

        EnsureParallelSplitOnly(nodes, skips, nodeTypeByCode);
        EnsureExpressionsValid(nodes, skips);
    }

    /// <summary>
    /// 并行/包容网关只支持"分裂后各自收敛到结束节点"：两条分支若在结束节点之前还有公共下游节点，
    /// 引擎会为同一节点重复派办（静默多次审批），因此在保存/发布期直接拒绝。
    /// </summary>
    private static void EnsureParallelSplitOnly(IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips,
        IReadOnlyDictionary<string, int> nodeTypeByCode)
    {
        foreach (var gateway in nodes.Where(node =>
                     node.NodeType is WorkflowNodeType.Parallel or WorkflowNodeType.Inclusive))
        {
            var branches = skips
                .Where(skip => skip.NowNodeCode == gateway.NodeCode && skip.SkipType == WorkflowSkipType.Pass)
                .Select(skip => skip.NextNodeCode)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            if (branches.Count < 2)
            {
                continue;
            }

            var reachable = branches.Select(branch => ReachableFrom(skips, branch)).ToList();
            for (var i = 0; i < reachable.Count; i++)
            {
                for (var j = i + 1; j < reachable.Count; j++)
                {
                    var converged = reachable[i].Intersect(reachable[j], StringComparer.Ordinal)
                        .Any(code => nodeTypeByCode.GetValueOrDefault(code) != WorkflowNodeType.End);
                    if (converged)
                    {
                        throw new DomainException(
                            $"[{gateway.NodeName ?? gateway.NodeCode}]{WorkflowMessages.ParallelJoinUnsupported}");
                    }
                }
            }
        }
    }

    /// <summary>沿 PASS 跳转可达的节点编码集合（含起点，防环）</summary>
    private static HashSet<string> ReachableFrom(IReadOnlyList<FlowSkip> skips, string startCode)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>();
        queue.Enqueue(startCode);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!result.Add(current))
            {
                continue;
            }
            foreach (var skip in skips.Where(item => item.NowNodeCode == current
                                                     && item.SkipType == WorkflowSkipType.Pass))
            {
                queue.Enqueue(skip.NextNodeCode);
            }
        }
        return result;
    }

    /// <summary>跳转条件与票签表达式在保存期做语法试解析（不要求变量齐全），把运行期异常前移</summary>
    private static void EnsureExpressionsValid(IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips)
    {
        foreach (var skip in skips)
        {
            if (string.IsNullOrWhiteSpace(skip.SkipCondition))
            {
                continue;
            }
            try
            {
                WorkflowCondition.Validate(skip.SkipCondition);
            }
            catch (DomainException ex)
            {
                throw new DomainException(
                    $"跳转线[{skip.NowNodeCode}→{skip.NextNodeCode}]条件校验失败：{ex.Message}");
            }
        }

        foreach (var node in nodes)
        {
            if (string.IsNullOrWhiteSpace(node.NodeRatio)
                || WorkflowCooperate.Parse(node.NodeRatio) != WorkflowCooperateMode.Expression)
            {
                continue;
            }
            try
            {
                WorkflowCondition.ValidateExpression(WorkflowCooperate.ExtractExpression(node.NodeRatio));
            }
            catch (DomainException ex)
            {
                throw new DomainException(
                    $"节点[{node.NodeName ?? node.NodeCode}]票签表达式校验失败：{ex.Message}");
            }
        }
    }

    /// <summary>
    /// 申请人节点编码（源 FlwCommonServiceImpl.applyNodeCode → NodeService.getFirstBetweenNode）：
    /// 开始节点经 PASS 跳转到达的第一个节点。
    /// </summary>
    public static string ResolveApplyNodeCode(IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips)
        => WorkflowPath.ResolveApplyNode(nodes, skips).NodeCode;

    /// <summary>
    /// 发布前办理人检查（源 FlwDefinitionServiceImpl.publish）：中间节点（申请人节点除外）必须配置办理人。
    /// 定时/消息事件节点（含边界事件）由扫描或消息投递唤醒，不要求办理人。
    /// 返回未配置办理人的节点名称列表。
    /// </summary>
    public static IReadOnlyList<string> FindNodesMissingAssignee(IReadOnlyList<FlowNode> nodes, string applyNodeCode)
        => nodes
            .Where(node => node.NodeType == WorkflowNodeType.Between
                           && node.NodeCode != applyNodeCode
                           && string.IsNullOrWhiteSpace(node.EventType)
                           && !WorkflowNodeKind.IsAutomation(node.Ext)
                           && string.IsNullOrWhiteSpace(node.PermissionFlag))
            .Select(node => string.IsNullOrWhiteSpace(node.NodeName) ? node.NodeCode : node.NodeName!)
            .ToList();

    /// <summary>
    /// 计算下一个版本号（源 DefServiceImpl.getNewVersion）：同 flowCode 的整数版本取最大值 +1；
    /// 无整数版本时，取最近创建的非整数版本追加 "_1"；都没有则为 "1"。
    /// </summary>
    public static string NextVersion(IEnumerable<(string? Version, DateTime? CreateTime)> existing)
    {
        var highest = 0;
        string? latestNonNumeric = null;
        var latestTimestamp = long.MinValue;

        foreach (var (version, createTime) in existing)
        {
            if (string.IsNullOrWhiteSpace(version))
            {
                continue;
            }
            if (int.TryParse(version, out var parsed))
            {
                if (parsed > highest)
                {
                    highest = parsed;
                }
                continue;
            }

            var timestamp = createTime?.Ticks ?? long.MinValue;
            if (timestamp > latestTimestamp)
            {
                latestTimestamp = timestamp;
                latestNonNumeric = version;
            }
        }

        if (highest > 0)
        {
            return (highest + 1).ToString(CultureInfo.CurrentCulture);
        }
        return latestNonNumeric is null ? WorkflowConstants.InitialVersion : latestNonNumeric + "_1";
    }
}
