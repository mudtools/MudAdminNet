using System.Text.Json;

using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.Workflow.Application.Forms.Validation;

/// <summary>
/// 表单声明式联动规则：control 形状校验与运行期兜底求值（隐藏/必填/禁用、行级与子表单）。
/// </summary>
public static class WorkflowFormControlRules
{
    /// <summary>声明式联动条目允许的键（词表见 docs/contracts/workflow-form-controls.json 的 control 段）</summary>
    internal static readonly HashSet<string> ControlKeys = new(StringComparer.Ordinal)
    {
        "value", "rule", "method", "condition"
    };

    /// <summary>声明式联动 method 白名单：缺省表示显隐切换，其余为显式效果</summary>
    internal static readonly HashSet<string> ControlMethods = new(StringComparer.Ordinal)
    {
        "disabled", "display", "required"
    };

    /// <summary>声明式联动 condition 白名单（只支持可静态求值的比较）</summary>
    internal static readonly HashSet<string> ControlConditions = new(StringComparer.Ordinal)
    {
        "==", "!=", ">", ">=", "<", "<=", "in", "notIn", "empty", "notEmpty"
    };

    private static readonly JsonSerializerOptions JsonOptions = JsonDefaults.Web;

    /// <summary>
    /// 声明式联动服务端兜底（只认声明式条目，不执行任何函数）：
    /// 按控制字段当前值求值——缺省/display 条目条件不满足即剥离目标字段（hidden 优先于 required），
    /// required 匹配时返回追加必填，disabled 匹配时用历史值覆盖目标字段。
    /// 根层字段（布局容器 children 同层展开）与子表单行（group 数组逐行 / subForm 对象）同样处理；
    /// 行内条件先取本行字段，缺省时回退根层字段。
    /// </summary>
    public static WorkflowFormRuleValidator.ControlApplication ApplyDeclarativeControls(string? json,
        Dictionary<string, object?>? data, IReadOnlyDictionary<string, object?>? previous)
    {
        if (data is null || string.IsNullOrWhiteSpace(json))
        {
            return new WorkflowFormRuleValidator.ControlApplication([], []);
        }

        using var document = WorkflowFormValueRules.ParseDocument(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty("rule", out var rule)
            || rule.ValueKind != JsonValueKind.Array)
        {
            return new WorkflowFormRuleValidator.ControlApplication([], []);
        }

        var nodes = new List<(string Name, JsonElement Control)>();
        CollectControlNodes(rule, nodes);

        var submitted = CloneContainer(data);
        var working = CloneContainer(data);
        var maxPasses = Math.Max(4, nodes.Count + 1);
        for (var pass = 0; pass < maxPasses; pass++)
        {
            var before = JsonSerializer.Serialize(working, JsonOptions);
            var state = ApplyDeclarativeControlPass(rule, nodes, working, previous);
            if (JsonSerializer.Serialize(working, JsonOptions) != before)
            {
                continue;
            }

            var result = MergePreservingSnapshot(submitted, working);
            foreach (var field in state.ReadOnly)
            {
                WorkflowFormFieldAccessor.SetByPath(result, working, field);
            }
            foreach (var row in state.ReadOnlyRows)
            {
                WorkflowFormFieldAccessor.RemoveRowField(result, row.Path, row.RowPath);
            }
            foreach (var field in state.Application.Hidden)
            {
                WorkflowFormFieldAccessor.RemoveByPath(result, field);
            }
            foreach (var row in state.RowControls.Where(item => item.Hidden))
            {
                WorkflowFormFieldAccessor.RemoveRowField(result, row.Path, row.RowPath);
            }
            data.Clear();
            foreach (var (key, value) in result)
            {
                data[key] = value;
            }
            return state.Application;
        }
        // 隐藏/禁用会改写后续判断值，必须迭代到不动点；循环规则不能带病提交。
        throw new DomainException("表单联动规则未收敛，请检查循环显隐配置");
    }

    /// <summary>
    /// 声明式联动形状校验：条目键、目标字段、method/condition 词表；
    /// handle/prepend/child 等运行期回调与未登记词表一律拒绝（只认可静态求值的声明）。
    /// </summary>
    internal static void ValidateControl(JsonElement control, string label)
    {
        if (control.ValueKind != JsonValueKind.Array)
        {
            throw new DomainException($"字段 {label} 的 control 必须是数组");
        }
        foreach (var entry in control.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
            {
                throw new DomainException($"字段 {label} 的 control 条目必须是对象");
            }
            foreach (var property in entry.EnumerateObject())
            {
                if (!ControlKeys.Contains(property.Name))
                {
                    throw new DomainException($"字段 {label} 的 control 条目包含未允许的键 {property.Name}");
                }
            }
            if (!entry.TryGetProperty("rule", out var targets) || targets.ValueKind != JsonValueKind.Array
                || targets.GetArrayLength() == 0)
            {
                throw new DomainException($"字段 {label} 的 control 条目 rule 必须是非空字段数组");
            }
            foreach (var target in targets.EnumerateArray())
            {
                if (target.ValueKind != JsonValueKind.String || !WorkflowFormSchemaValidator.FieldPattern.IsMatch(target.GetString()!))
                {
                    throw new DomainException($"字段 {label} 的 control 目标字段名非法");
                }
            }
            if (entry.TryGetProperty("method", out var method)
                && (method.ValueKind != JsonValueKind.String || !ControlMethods.Contains(method.GetString()!)))
            {
                throw new DomainException($"字段 {label} 的 control method 不支持：{method}");
            }
            if (entry.TryGetProperty("condition", out var condition)
                && (condition.ValueKind != JsonValueKind.String
                    || !ControlConditions.Contains(condition.GetString()!)))
            {
                throw new DomainException($"字段 {label} 的 control condition 不支持：{condition}");
            }
        }
    }

    private static (WorkflowFormRuleValidator.ControlApplication Application, IReadOnlyList<string> ReadOnly,
        IReadOnlyList<WorkflowFormRuleValidator.RowControlRule> RowControls,
        IReadOnlyList<WorkflowFormRuleValidator.RowControlRule> ReadOnlyRows)
        ApplyDeclarativeControlPass(JsonElement rule, List<(string Name, JsonElement Control)> nodes,
            Dictionary<string, object?> data, IReadOnlyDictionary<string, object?>? previous)
    {
        var (hidden, visible, required, readOnly) = EvaluateEntries(nodes,
            name => data.TryGetValue(name, out var current) ? current : null);

        var hiddenFields = hidden.Where(field => !visible.Contains(field)).ToArray();
        var hiddenSet = new HashSet<string>(hiddenFields, StringComparer.Ordinal);
        foreach (var field in readOnly.Where(field => !WorkflowFormFieldAccessor.IsPathHidden(field, hiddenSet)))
        {
            WorkflowFormFieldAccessor.SetByPath(data, previous, field);
        }
        foreach (var field in hiddenFields)
        {
            WorkflowFormFieldAccessor.RemoveByPath(data, field);
        }
        var requiredFields = required.Where(field => !hiddenSet.Contains(field)).ToArray();
        var (rowControls, readOnlyRows) = ApplyRowControls(rule, data, previous);
        return (
            new WorkflowFormRuleValidator.ControlApplication(hiddenFields, requiredFields, rowControls),
            readOnly.Where(field => !WorkflowFormFieldAccessor.IsPathHidden(field, hiddenSet)).ToArray(),
            rowControls, readOnlyRows);
    }

    private static Dictionary<string, object?> CloneContainer(Dictionary<string, object?> source)
        => new(source.ToDictionary(item => item.Key, item => CloneValue(item.Value)), StringComparer.Ordinal);

    private static object? CloneValue(object? value)
    {
        if (WorkflowFormValueRules.ToObjectValues(value) is { } map)
        {
            return map.ToDictionary(item => item.Key, item => CloneValue(item.Value), StringComparer.Ordinal);
        }
        if (WorkflowFormValueRules.ToArrayValues(value) is { } rows)
        {
            return rows.Select(CloneValue).ToList();
        }
        return value;
    }

    private static Dictionary<string, object?> MergePreservingSnapshot(
        IReadOnlyDictionary<string, object?> submitted, IReadOnlyDictionary<string, object?> normalized)
    {
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (key, original) in submitted)
        {
            result[key] = CloneValue(original);
        }
        foreach (var (key, current) in normalized)
        {
            result[key] = result.TryGetValue(key, out var original)
                ? MergeValue(original, current)
                : CloneValue(current);
        }
        return result;
    }

    private static object? MergeValue(object? original, object? normalized)
    {
        if (WorkflowFormValueRules.ToObjectValues(original) is { } originalMap
            && WorkflowFormValueRules.ToObjectValues(normalized) is { } normalizedMap)
        {
            return MergePreservingSnapshot(originalMap, normalizedMap);
        }
        if (WorkflowFormValueRules.ToArrayValues(original) is { } originalRows
            && WorkflowFormValueRules.ToArrayValues(normalized) is { } normalizedRows)
        {
            return originalRows.Select((row, index) => index < normalizedRows.Count
                ? MergeValue(row, normalizedRows[index])
                : CloneValue(row)).ToList();
        }
        return CloneValue(normalized);
    }

    /// <summary>
    /// 子表单行内联动：group 按数组逐行、subForm 按对象单行求值；嵌套子表逐层递归。
    /// 与根层一致——display 不满足剥离、required 匹配追加、disabled 匹配回填历史行值；
    /// 行内条件优先取本行字段，缺省时回退根层字段。
    /// </summary>
    private static (IReadOnlyList<WorkflowFormRuleValidator.RowControlRule> Controls,
        IReadOnlyList<WorkflowFormRuleValidator.RowControlRule> ReadOnly)
        ApplyRowControls(JsonElement rule, Dictionary<string, object?> data,
            IReadOnlyDictionary<string, object?>? previous)
    {
        var result = new List<WorkflowFormRuleValidator.RowControlRule>();
        var readOnly = new List<WorkflowFormRuleValidator.RowControlRule>();
        ApplyRowControlLevel(rule, data, previous, data, null, string.Empty, result, readOnly);
        return (result, readOnly);
    }

    private static void ApplyRowControlLevel(JsonElement nodes, Dictionary<string, object?> data,
        IReadOnlyDictionary<string, object?>? previous, Dictionary<string, object?> root, string? parentPath,
        string rowPath, List<WorkflowFormRuleValidator.RowControlRule> result,
        List<WorkflowFormRuleValidator.RowControlRule> readOnlyResult)
    {
        var containers = new List<(string Field, JsonElement Rules,
            List<(string Name, JsonElement Control)> Controls)>();
        CollectRowControlContainers(nodes, containers);
        foreach (var (field, rules, controls) in containers)
        {
            var rowSet = GetMutableRowSet(data, field);
            if (rowSet is null)
            {
                continue;
            }
            var rows = rowSet.Rows;
            var previousRows = GetPreviousRowSet(previous, field, rowSet.Single);
            var containerPath = WorkflowFormFieldAccessor.JoinPath(parentPath, field);
            for (var index = 0; index < rows.Count; index++)
            {
                var row = rows[index];
                var previousRow = previousRows is not null && index < previousRows.Count
                    ? previousRows[index]
                    : null;
                // group 每行追加行号；subForm 单对象不占行号，行内约束沿用父级行上下文
                var context = rowSet.Single
                    ? rowPath
                    : WorkflowFormFieldAccessor.AppendRowPath(rowPath, index);
                ApplyRowControlsToRow(controls, row, root, previousRow, containerPath, context, result,
                    readOnlyResult);
                ApplyRowControlLevel(rules, row, previousRow, root, containerPath, context, result,
                    readOnlyResult);
            }
            if (rowSet.Single && rows.Count == 1)
            {
                data[field] = rows[0];
            }
        }
    }

    /// <summary>对单行求值行内 display/required/disabled（visible 覆盖 hidden，hidden 优先于 required）</summary>
    private static void ApplyRowControlsToRow(List<(string Name, JsonElement Control)> controls,
        Dictionary<string, object?> row, Dictionary<string, object?> root,
        Dictionary<string, object?>? previousRow, string containerPath, string rowPath,
        List<WorkflowFormRuleValidator.RowControlRule> result,
        List<WorkflowFormRuleValidator.RowControlRule> readOnlyResult)
    {
        // 行内条件优先取本行字段，缺省时回退根层字段
        var (hidden, visible, required, readOnly) = EvaluateEntries(controls, name =>
            row.TryGetValue(name, out var rowValue)
                ? rowValue
                : root.TryGetValue(name, out var rootValue)
                    ? rootValue
                    : null);

        var hiddenFields = hidden.Where(field => !visible.Contains(field)).ToArray();
        var hiddenSet = new HashSet<string>(hiddenFields, StringComparer.Ordinal);
        foreach (var field in readOnly.Where(field => !WorkflowFormFieldAccessor.IsPathHidden(field, hiddenSet)))
        {
            var path = WorkflowFormFieldAccessor.JoinPath(containerPath, field);
            if (previousRow is not null && previousRow.TryGetValue(field, out var previousValue))
            {
                row[field] = previousValue;
            }
            else
            {
                // 新增行或历史行缺少该字段时，客户端提交值一律不可信
                row.Remove(field);
                readOnlyResult.Add(new WorkflowFormRuleValidator.RowControlRule(path, rowPath, false, false));
            }
        }
        foreach (var field in hiddenFields)
        {
            // 与根层同口径：命中即登记隐藏（字段缺省时静态必填同样跳过）
            row.Remove(field);
            result.Add(new WorkflowFormRuleValidator.RowControlRule(
                WorkflowFormFieldAccessor.JoinPath(containerPath, field), rowPath, true, false));
        }
        foreach (var field in required.Where(field => !hiddenSet.Contains(field)))
        {
            result.Add(new WorkflowFormRuleValidator.RowControlRule(
                WorkflowFormFieldAccessor.JoinPath(containerPath, field), rowPath, false, true));
        }
    }

    /// <summary>
    /// 求值一组声明式条目：display（缺省）决定显隐、required/disabled 仅在命中时生效；
    /// 返回四个集合——隐藏、可见、追加必填、只读。
    /// </summary>
    private static (HashSet<string> Hidden, HashSet<string> Visible, HashSet<string> Required,
        HashSet<string> ReadOnly) EvaluateEntries(List<(string Name, JsonElement Control)> controls,
        Func<string, object?> valueOf)
    {
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        var visible = new HashSet<string>(StringComparer.Ordinal);
        var required = new HashSet<string>(StringComparer.Ordinal);
        var readOnly = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, control) in controls)
        {
            var value = valueOf(name);
            foreach (var entry in control.EnumerateArray())
            {
                if (!entry.TryGetProperty("rule", out var targets) || targets.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }
                var matches = EvaluateControlEntry(entry, value);
                var method = entry.TryGetProperty("method", out var methodElement)
                             && methodElement.ValueKind == JsonValueKind.String
                    ? methodElement.GetString()
                    : null;
                foreach (var target in targets.EnumerateArray())
                {
                    if (target.ValueKind != JsonValueKind.String)
                    {
                        continue;
                    }
                    var field = target.GetString()!;
                    if (method is null or "display")
                    {
                        if (matches)
                        {
                            visible.Add(field);
                        }
                        else
                        {
                            hidden.Add(field);
                        }
                    }
                    else if (matches && method == "required")
                    {
                        required.Add(field);
                    }
                    else if (matches && method == "disabled")
                    {
                        readOnly.Add(field);
                    }
                }
            }
        }
        return (hidden, visible, required, readOnly);
    }

    private sealed record MutableRowSet(List<Dictionary<string, object?>> Rows, bool Single);

    /// <summary>取可写的子表行集合：group 数组转换后回写为列表，subForm 对象单行处理</summary>
    private static MutableRowSet? GetMutableRowSet(Dictionary<string, object?> data, string field)
    {
        if (!data.TryGetValue(field, out var raw))
        {
            return null;
        }
        // 先判对象：Dictionary 同时实现 ICollection，直接按数组判断会误把 subForm 拆成键值对行
        if (WorkflowFormValueRules.ToObjectValues(raw) is { } single)
        {
            var map = WorkflowFormFieldAccessor.ToMutableContainer(single) as Dictionary<string, object?>
                      ?? new Dictionary<string, object?>(single, StringComparer.Ordinal);
            return new MutableRowSet([map], true);
        }
        if (WorkflowFormValueRules.ToArrayValues(raw) is { } rows)
        {
            var mutable = new List<Dictionary<string, object?>>(rows.Count);
            var output = new List<object?>(rows.Count);
            foreach (var row in rows)
            {
                if (WorkflowFormValueRules.ToObjectValues(row) is { } map)
                {
                    var converted = WorkflowFormFieldAccessor.ToMutableContainer(map) as Dictionary<string, object?>
                                    ?? new Dictionary<string, object?>(map, StringComparer.Ordinal);
                    mutable.Add(converted);
                    output.Add(converted);
                }
                else
                {
                    // 非对象行原样保留，交给 ValidateData 报「每一行必须是对象」
                    output.Add(row);
                }
            }
            data[field] = output;
            return new MutableRowSet(mutable, false);
        }
        return null;
    }

    /// <summary>历史值中的子表行（与当前行按索引对齐；subForm 只有一行）</summary>
    private static List<Dictionary<string, object?>?>? GetPreviousRowSet(
        IReadOnlyDictionary<string, object?>? previous, string field, bool single)
    {
        if (previous is null || !previous.TryGetValue(field, out var raw))
        {
            return null;
        }
        if (single)
        {
            return WorkflowFormValueRules.ToObjectValues(raw) is { } map
                ? [new Dictionary<string, object?>(map, StringComparer.Ordinal)]
                : null;
        }
        // 非法/空历史行必须保留 null 占位，不能压缩索引后把后续行历史值回填到错误行。
        return WorkflowFormValueRules.ToArrayValues(raw)?
            .Select(row => WorkflowFormValueRules.ToObjectValues(row) is { } map
                ? new Dictionary<string, object?>(map, StringComparer.Ordinal)
                : null)
            .ToList();
    }

    /// <summary>收集本层子表单容器（group/subForm 的 props.rule）中含 control 的字段节点</summary>
    private static void CollectRowControlContainers(JsonElement nodes,
        List<(string Field, JsonElement Rules, List<(string Name, JsonElement Control)> Controls)> target)
    {
        foreach (var node in nodes.EnumerateArray())
        {
            if (node.ValueKind != JsonValueKind.Object)
            {
                continue;
            }
            if (node.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
            {
                CollectRowControlContainers(children, target);
            }
            if (!node.TryGetProperty("type", out var typeElement) || typeElement.ValueKind != JsonValueKind.String
                || !WorkflowFormSchemaValidator.SubFormTypes.Contains(typeElement.GetString()!)
                || !node.TryGetProperty("field", out var fieldElement) || fieldElement.ValueKind != JsonValueKind.String
                || !node.TryGetProperty("props", out var propsElement) || propsElement.ValueKind != JsonValueKind.Object
                || !propsElement.TryGetProperty("rule", out var rules) || rules.ValueKind != JsonValueKind.Array)
            {
                continue;
            }
            var nodesWithControl = new List<(string Name, JsonElement Control)>();
            CollectControlNodes(rules, nodesWithControl);
            // 无直接 control 的容器也要登记：嵌套子表的联动约束由下一层递归发现
            target.Add((fieldElement.GetString()!, rules, nodesWithControl));
        }
    }

    /// <summary>收集根层带 control 的字段节点（布局容器 children 同层展开；子表单 props.rule 属下一层）</summary>
    private static void CollectControlNodes(JsonElement nodes, List<(string Name, JsonElement Control)> target)
    {
        foreach (var node in nodes.EnumerateArray())
        {
            if (node.ValueKind != JsonValueKind.Object)
            {
                continue;
            }
            if (node.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
            {
                CollectControlNodes(children, target);
            }
            if (node.TryGetProperty("field", out var fieldElement) && fieldElement.ValueKind == JsonValueKind.String
                && node.TryGetProperty("control", out var control) && control.ValueKind == JsonValueKind.Array)
            {
                target.Add((fieldElement.GetString()!, control));
            }
        }
    }

    private static bool EvaluateControlEntry(JsonElement entry, object? value)
    {
        var condition = entry.TryGetProperty("condition", out var conditionElement)
                        && conditionElement.ValueKind == JsonValueKind.String
            ? conditionElement.GetString()!
            : "==";
        var expected = entry.TryGetProperty("value", out var expectedElement)
            ? (object?)expectedElement
            : null;
        return condition switch
        {
            "==" => ControlEquals(value, expected),
            "!=" => !ControlEquals(value, expected),
            ">" => ControlCompare(value, expected) is { } gt && gt > 0,
            ">=" => ControlCompare(value, expected) is { } ge && ge >= 0,
            "<" => ControlCompare(value, expected) is { } lt && lt < 0,
            "<=" => ControlCompare(value, expected) is { } le && le <= 0,
            "in" => ControlContains(expected, value),
            "notIn" => !ControlContains(expected, value),
            "empty" => WorkflowFormValueRules.IsEmpty(value),
            "notEmpty" => !WorkflowFormValueRules.IsEmpty(value),
            _ => false
        };
    }

    private static bool ControlEquals(object? left, object? right)
    {
        var leftValue = WorkflowFormValueRules.NormalizeControlValue(left);
        var rightValue = WorkflowFormValueRules.NormalizeControlValue(right);
        if (leftValue is null || rightValue is null)
        {
            return leftValue is null && rightValue is null;
        }
        if (leftValue is decimal leftNumber && rightValue is decimal rightNumber)
        {
            return leftNumber == rightNumber;
        }
        if (leftValue is bool leftFlag && rightValue is bool rightFlag)
        {
            return leftFlag == rightFlag;
        }
        return string.Equals(leftValue as string, rightValue as string, StringComparison.Ordinal);
    }

    private static int? ControlCompare(object? left, object? right)
    {
        var leftValue = WorkflowFormValueRules.NormalizeControlValue(left);
        var rightValue = WorkflowFormValueRules.NormalizeControlValue(right);
        if (leftValue is decimal leftNumber && rightValue is decimal rightNumber)
        {
            return leftNumber.CompareTo(rightNumber);
        }
        if (leftValue is string leftText && rightValue is string rightText)
        {
            return string.CompareOrdinal(leftText, rightText);
        }
        return null;
    }

    private static bool ControlContains(object? expected, object? value)
    {
        if (expected is not JsonElement array || array.ValueKind != JsonValueKind.Array)
        {
            return false;
        }
        foreach (var item in array.EnumerateArray())
        {
            if (ControlEquals(value, item))
            {
                return true;
            }
        }
        return false;
    }
}
