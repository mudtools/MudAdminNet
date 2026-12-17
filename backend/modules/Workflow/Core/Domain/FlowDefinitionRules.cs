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

        NormalizeDesignerModel(definition, flowName);
        EnsureHeaderValid(definition, nodes);

        var index = BuildNodeIndex(nodes, skips, flowName);
        if (index.StartCount == 0)
        {
            throw new DomainException($"[{flowName}]{WorkflowMessages.LostStartNode}");
        }

        ValidateEventNodes(nodes, index.NodeCodes);
        ValidateBetweenSkipConstraints(index);
        BackfillSkipTargets(skips, index, flowName);

        EnsureJoinTopology(nodes, skips);
        EnsureDecisionConfigsValid(nodes, skips);
        EnsureExpressionsValid(nodes, skips);
        EnsureAssigneesValid(nodes);
        WorkflowFormBinding.EnsureDefinitionOnlineForm(nodes, skips);
    }

    /// <summary>
    /// 经典画布已移除：这里同时归一（空值 → MIMIC）与拒绝（其它值），
    /// 覆盖设计器保存、导入、发布、复制四条写入路径，避免落库一个前端无法打开的定义。
    /// </summary>
    private static void NormalizeDesignerModel(FlowDefinition definition, string flowName)
    {
        if (!string.IsNullOrWhiteSpace(definition.ModelValue)
            && !string.Equals(definition.ModelValue, WorkflowConstants.DesignerModelMimic,
                StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainException($"[{flowName}]{WorkflowMessages.DesignerModelUnsupported}");
        }

        definition.ModelValue = WorkflowConstants.DesignerModelMimic;
    }

    private static void EnsureHeaderValid(FlowDefinition definition, IReadOnlyList<FlowNode> nodes)
    {
        if (string.IsNullOrWhiteSpace(definition.FlowCode))
        {
            throw new DomainException($"【{definition.FlowName}】流程flowCode为空!");
        }
        if (nodes.Count == 0)
        {
            throw new DomainException(WorkflowMessages.NotDrawFlow);
        }
    }

    /// <summary>结构登记结果：跳转分组与节点索引，供后续事件/流转/回填校验复用。</summary>
    private readonly record struct FlowStructureIndex(
        Dictionary<string, List<FlowSkip>> SkipByNow,
        HashSet<string> NodeCodes,
        Dictionary<string, FlowNode> NodeByCode,
        Dictionary<string, int> NodeTypeByCode,
        int StartCount);

    /// <summary>逐节点登记：编码必填/唯一、非结束必须有出线、顺签只属审批节点、同节点出线唯一。</summary>
    private static FlowStructureIndex BuildNodeIndex(IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips,
        string flowName)
    {
        var skipByNow = skips.GroupBy(skip => skip.NowNodeCode)
            .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.Ordinal);
        var nodeCodes = new HashSet<string>(StringComparer.Ordinal);
        var nodeByCode = new Dictionary<string, FlowNode>(StringComparer.Ordinal);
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
            // 顺签后缀只对审批节点有意义：网关/开始/结束节点没有办理人队列，配了会被静默忽略
            if (WorkflowCooperate.IsSequence(node.NodeRatio) && node.NodeType != WorkflowNodeType.Between)
            {
                throw new DomainException($"[{node.NodeName ?? node.NodeCode}]{WorkflowMessages.SequenceNodeUnsupported}");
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
            nodeByCode[node.NodeCode] = node;
            nodeTypeByCode[node.NodeCode] = node.NodeType;
        }

        return new FlowStructureIndex(skipByNow, nodeCodes, nodeByCode, nodeTypeByCode, startCount);
    }

    /// <summary>
    /// 事件节点校验：消息类必须有事件名；边界事件必须挂载到本流程内的其它节点上
    /// （定时/消息节点不参与办理人校验，事件由扫描或消息投递唤醒）。
    /// </summary>
    private static void ValidateEventNodes(IReadOnlyList<FlowNode> nodes, HashSet<string> nodeCodes)
    {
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
    }

    /// <summary>
    /// 同一节点不可同时通过/退回到多个中间节点（必须先流转到网关节点）；
    /// 规则集本身按规则路由，出线天然一对一映射到目标，不受该约束。
    /// </summary>
    private static void ValidateBetweenSkipConstraints(FlowStructureIndex index)
    {
        foreach (var (nowNodeCode, group) in index.SkipByNow)
        {
            if (!index.NodeByCode.TryGetValue(nowNodeCode, out var nowNode)
                || nowNode.NodeType != WorkflowNodeType.Between
                || WorkflowNodeKind.IsDecision(nowNode.Ext))
            {
                continue;
            }
            var passCount = 0;
            var rejectCount = 0;
            foreach (var skip in group)
            {
                if (!index.NodeTypeByCode.TryGetValue(skip.NextNodeCode, out var nextType)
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
    }

    /// <summary>目标节点必须存在并回填下一节点类型；随后拒绝「当前节点不在节点集合中」的无用跳转。</summary>
    private static void BackfillSkipTargets(IReadOnlyList<FlowSkip> skips, FlowStructureIndex index, string flowName)
    {
        foreach (var skip in skips)
        {
            if (!index.NodeTypeByCode.TryGetValue(skip.NextNodeCode, out var nextType))
            {
                throw new DomainException($"【{skip.NextNodeCode}】{WorkflowMessages.NullNodeCode}");
            }
            skip.NextNodeType = nextType;
        }

        var useless = skips.FirstOrDefault(skip => !index.NodeCodes.Contains(skip.NowNodeCode));
        if (useless is not null)
        {
            throw new DomainException($"[{flowName}]{WorkflowMessages.UselessSkip}");
        }
    }

    /// <summary>
    /// 发布期门禁：互斥网关必须恰好有一条无条件默认出线。
    /// 运行期只把首条空条件出线当兜底，缺失会在变量未命中时直接失败，多条则静默忽略后配置项。
    /// </summary>
    public static void EnsureSerialGatewaysHaveDefaultBranch(IReadOnlyList<FlowNode> nodes,
        IReadOnlyList<FlowSkip> skips)
    {
        foreach (var node in nodes.Where(node => node.NodeType == WorkflowNodeType.Serial))
        {
            var defaults = skips
                .Where(skip => skip.NowNodeCode == node.NodeCode
                               && skip.SkipType == WorkflowSkipType.Pass
                               && string.IsNullOrWhiteSpace(skip.SkipCondition))
                .ToList();
            if (defaults.Count == 1)
            {
                continue;
            }

            var label = string.IsNullOrWhiteSpace(node.NodeName) ? node.NodeCode : node.NodeName;
            throw new DomainException(defaults.Count == 0
                ? $"互斥网关【{label}】必须配置一条默认分支（其他情况），否则条件未命中时无法流转"
                : $"互斥网关【{label}】存在 {defaults.Count} 条默认分支，只允许保留一条");
        }
    }

    /// <summary>
    /// 规则集配置保存期校验：规则语法、else 位置、目标节点存在且与 PASS 出线一一对应。
    /// 规则即路由，缺少出线或多出未声明出线都会在运行期选错分支，故一并前移。
    /// </summary>
    private static void EnsureDecisionConfigsValid(IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips)
    {
        var nodeCodes = nodes.Select(node => node.NodeCode).ToHashSet(StringComparer.Ordinal);
        foreach (var node in nodes)
        {
            if (!WorkflowNodeKind.IsDecision(node.Ext))
            {
                continue;
            }

            var label = string.IsNullOrWhiteSpace(node.NodeName) ? node.NodeCode : node.NodeName!;
            if (node.NodeType != WorkflowNodeType.Between)
            {
                throw new DomainException($"规则集节点【{label}】必须是普通流转节点，不能放在网关/开始/结束节点上");
            }

            var config = WorkflowDecisionConfig.Parse(node) ?? throw new DomainException(
                $"规则集节点【{label}】未配置规则({WorkflowDecisionConfig.ExtCode})");
            config.Validate(label);

            var passTargets = skips
                .Where(skip => skip.NowNodeCode == node.NodeCode && skip.SkipType == WorkflowSkipType.Pass)
                .Select(skip => skip.NextNodeCode)
                .ToList();
            foreach (var rule in config.Rules)
            {
                if (string.Equals(rule.Target, node.NodeCode, StringComparison.Ordinal))
                {
                    throw new DomainException($"规则集节点【{label}】目标节点不能指向自身");
                }
                if (!nodeCodes.Contains(rule.Target))
                {
                    throw new DomainException($"规则集节点【{label}】目标节点[{rule.Target}]不存在");
                }
                var edges = passTargets.Count(target => string.Equals(target, rule.Target, StringComparison.Ordinal));
                if (edges == 0)
                {
                    throw new DomainException($"规则集节点【{label}】目标节点[{rule.Target}]缺少通过跳转线");
                }
                if (edges > 1)
                {
                    throw new DomainException($"规则集节点【{label}】目标节点[{rule.Target}]存在重复通过跳转线");
                }
            }

            var undeclared = passTargets
                .Where(target => !config.Rules.Any(rule =>
                    string.Equals(rule.Target, target, StringComparison.Ordinal)))
                .Distinct(StringComparer.Ordinal)
                .FirstOrDefault();
            if (undeclared is not null)
            {
                throw new DomainException($"规则集节点【{label}】通过跳转线目标[{undeclared}]未在规则中声明");
            }
        }
    }

    /// <summary>办理人语法保存期校验：非法 ID/未知标识/逐级范围错误在保存时前移，避免运行期才暴露</summary>
    private static void EnsureAssigneesValid(IReadOnlyList<FlowNode> nodes)
    {
        foreach (var node in nodes)
        {
            if (string.IsNullOrWhiteSpace(node.PermissionFlag))
            {
                continue;
            }
            try
            {
                WorkflowAssigneeStorage.Validate(node.PermissionFlag);
            }
            catch (DomainException ex)
            {
                throw new DomainException($"节点[{node.NodeName ?? node.NodeCode}]办理人校验失败：{ex.Message}");
            }
        }
    }

    /// <summary>
    /// 并行/包容分支的汇聚拓扑（替代原「只允许各自收敛到结束节点」的硬阻断）：
    /// 各分支必须汇聚到同一个节点，且汇聚点只能是结束节点或同族的并行/包容网关；
    /// 分散汇聚、汇入互斥/普通节点或成环都会导致下游重复派办或永久等待，保存/发布期直接拒绝。
    /// 只在被 ≥2 条分支共同到达的节点处判汇聚，分支内部的互斥小菱形与嵌套分裂不受影响。
    /// </summary>
    private static void EnsureJoinTopology(IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips)
    {
        var nodeTypeByCode = nodes.ToDictionary(node => node.NodeCode, node => node.NodeType, StringComparer.Ordinal);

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

            var label = $"[{gateway.NodeName ?? gateway.NodeCode}]";
            var sharedMerge = WorkflowPath.SharedMergeNodes(nodes, skips, branches);
            sharedMerge.Remove(gateway.NodeCode);
            string? convergence = null;
            foreach (var branchStart in branches)
            {
                var current = WorkflowPath.FirstConvergence(nodes, skips, branchStart, sharedMerge)
                              ?? throw new DomainException($"{label}{WorkflowMessages.JoinCycleUnsupported}");
                if (string.Equals(current, branchStart, StringComparison.Ordinal))
                {
                    throw new DomainException($"{label}{WorkflowMessages.EmptyBranchUnsupported}");
                }
                if (convergence is not null && !string.Equals(convergence, current, StringComparison.Ordinal))
                {
                    throw new DomainException($"{label}{WorkflowMessages.ParallelJoinUnsupported}");
                }
                convergence = current;
            }

            var convergenceType = nodeTypeByCode.GetValueOrDefault(convergence!);
            if (convergenceType != WorkflowNodeType.End
                && convergenceType is not (WorkflowNodeType.Parallel or WorkflowNodeType.Inclusive))
            {
                throw new DomainException($"{label}{WorkflowMessages.ParallelJoinUnsupported}");
            }
        }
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
                           && !WorkflowNodeKind.IsSubProcess(node.Ext)
                           && !WorkflowNodeKind.IsDecision(node.Ext)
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
