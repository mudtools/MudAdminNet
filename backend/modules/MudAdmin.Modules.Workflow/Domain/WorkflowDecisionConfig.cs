using System.Text.Json;

namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>规则集命中后的变量赋值（对应源端「赋值」动作：变量 = 表达式）</summary>
public readonly record struct WorkflowDecisionAssignment(string Variable, string Expression);

/// <summary>规则集单条规则：条件为空即 else；命中后写变量并路由到目标节点</summary>
public readonly record struct WorkflowDecisionRule(
    string? When,
    string Target,
    IReadOnlyList<WorkflowDecisionAssignment> Assignments)
{
    /// <summary>是否 else 规则（条件留空）</summary>
    public bool IsElse => string.IsNullOrWhiteSpace(When);
}

/// <summary>
/// 规则集节点配置（node.ext 的 <c>DecisionEnum</c>，值为 JSON 数组）：
/// <c>[{when, target, then:[{variable, expression}]}]</c>，按下标顺序匹配首条命中规则，
/// 命中即写变量并路由到 <c>target</c>；无命中走 else（条件留空，必须且只能一条、位于最后）。
/// 保存/发布期做静态校验，运行期同一套解析与求值口径。
/// </summary>
public readonly record struct WorkflowDecisionConfig(
    IReadOnlyList<WorkflowDecisionRule> Rules)
{
    /// <summary>规则集配置在 node.ext 中的编码</summary>
    public const string ExtCode = "DecisionEnum";

    /// <summary>解析规则集节点配置；非规则集节点返回 null</summary>
    public static WorkflowDecisionConfig? Parse(FlowNode node)
        => WorkflowNodeKind.IsDecision(node.Ext) ? Parse(node.Ext, node.NodeCode) : null;

    /// <summary>解析 ext 中的规则定义；缺失或格式非法直接报错（不静默降级）</summary>
    public static WorkflowDecisionConfig Parse(string? ext, string nodeLabel)
    {
        var raw = WorkflowNodeExt.ReadValue(ext, ExtCode);
        if (string.IsNullOrWhiteSpace(raw))
        {
            throw new DomainException($"规则集节点【{nodeLabel}】未配置规则({ExtCode})");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(raw);
        }
        catch (JsonException)
        {
            throw new DomainException($"规则集节点【{nodeLabel}】规则格式无效：应为 JSON 数组");
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                throw new DomainException($"规则集节点【{nodeLabel}】规则格式无效：应为 JSON 数组");
            }

            var rules = new List<WorkflowDecisionRule>();
            foreach (var item in document.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    throw new DomainException($"规则集节点【{nodeLabel}】规则项格式无效：应为对象");
                }

                var assignments = new List<WorkflowDecisionAssignment>();
                if (item.TryGetProperty("then", out var then) && then.ValueKind == JsonValueKind.Array)
                {
                    foreach (var entry in then.EnumerateArray())
                    {
                        if (entry.ValueKind != JsonValueKind.Object)
                        {
                            throw new DomainException($"规则集节点【{nodeLabel}】赋值项格式无效：应为对象");
                        }
                        assignments.Add(new WorkflowDecisionAssignment(
                            ReadString(entry, "variable")?.Trim() ?? string.Empty,
                            ReadString(entry, "expression") ?? string.Empty));
                    }
                }

                rules.Add(new WorkflowDecisionRule(
                    ReadString(item, "when")?.Trim(),
                    ReadString(item, "target")?.Trim() ?? string.Empty,
                    assignments));
            }

            if (rules.Count == 0)
            {
                throw new DomainException($"规则集节点【{nodeLabel}】规则列表为空");
            }

            return new WorkflowDecisionConfig(rules);
        }
    }

    /// <summary>保存/发布期静态校验：规则语法、else 位置、目标与赋值完整性（不含图拓扑）</summary>
    public void Validate(string nodeLabel)
    {
        if (Rules.Count < 2)
        {
            throw new DomainException($"规则集节点【{nodeLabel}】至少需要一条条件规则与一条 else 规则");
        }

        var elseIndex = -1;
        var targets = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < Rules.Count; index++)
        {
            var rule = Rules[index];
            var position = index + 1;
            if (rule.IsElse)
            {
                if (elseIndex >= 0)
                {
                    throw new DomainException($"规则集节点【{nodeLabel}】只能配置一条 else 规则");
                }
                elseIndex = index;
            }
            else
            {
                try
                {
                    WorkflowCondition.Validate(rule.When);
                }
                catch (DomainException ex)
                {
                    throw new DomainException(
                        $"规则集节点【{nodeLabel}】第{position}条规则条件校验失败：{ex.Message}");
                }
            }

            if (string.IsNullOrWhiteSpace(rule.Target))
            {
                throw new DomainException($"规则集节点【{nodeLabel}】第{position}条规则未配置目标节点");
            }
            if (!targets.Add(rule.Target))
            {
                throw new DomainException($"规则集节点【{nodeLabel}】目标节点[{rule.Target}]重复出现");
            }

            foreach (var assignment in rule.Assignments)
            {
                ValidateAssignment(nodeLabel, position, assignment);
            }
        }

        if (elseIndex < 0)
        {
            throw new DomainException($"规则集节点【{nodeLabel}】必须配置 else 规则（条件留空、放在最后）");
        }
        if (elseIndex != Rules.Count - 1)
        {
            throw new DomainException($"规则集节点【{nodeLabel}】else 规则必须位于最后");
        }
    }

    /// <summary>按顺序匹配首条命中规则（else 恒命中）；无任何命中直接报错</summary>
    public WorkflowDecisionRule Match(IReadOnlyDictionary<string, object?>? variables,
        IWorkflowSpelBeanResolver? beans = null)
    {
        foreach (var rule in Rules)
        {
            if (rule.IsElse || WorkflowCondition.Evaluate(rule.When, variables, beans))
            {
                return rule;
            }
        }
        throw new DomainException("规则集未命中任何规则，请检查 else 规则是否配置在最后");
    }

    /// <summary>按命中规则写变量（表达式支持 ${变量} / #{表达式} / 纯值）</summary>
    public static void ApplyAssignments(WorkflowDecisionRule rule, Dictionary<string, object?> variables,
        IWorkflowSpelBeanResolver? beans = null)
    {
        foreach (var assignment in rule.Assignments)
        {
            variables[assignment.Variable] = WorkflowCondition.EvaluateTemplate(assignment.Expression, variables, beans);
        }
    }

    private static void ValidateAssignment(string nodeLabel, int position, WorkflowDecisionAssignment assignment)
    {
        if (string.IsNullOrWhiteSpace(assignment.Variable))
        {
            throw new DomainException($"规则集节点【{nodeLabel}】第{position}条规则的赋值缺少变量名");
        }
        try
        {
            WorkflowCondition.ValidateTemplate(assignment.Expression);
        }
        catch (DomainException ex)
        {
            throw new DomainException(
                $"规则集节点【{nodeLabel}】第{position}条规则赋值[{assignment.Variable}]校验失败：{ex.Message}");
        }
    }

    private static string? ReadString(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
