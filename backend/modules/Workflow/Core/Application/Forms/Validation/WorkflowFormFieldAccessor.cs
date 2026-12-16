using System.Text.Json;

using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application.Forms.Validation;

/// <summary>
/// 表单字段访问：Schema 字段元数据投影（描述符/单据编号）、节点字段权限处理与路径拼接工具。
/// </summary>
public static class WorkflowFormFieldAccessor
{
    /// <summary>提取表单字段描述符；附件、条件与字段权限共用同一目录。</summary>
    public static IReadOnlyList<WorkflowFieldDescriptor> ExtractFields(string? json)
        => BuildFieldDescriptors(json);

    /// <summary>提取单据编号字段；ruleCode 草稿可空，发布时再校验可用性</summary>
    public static IReadOnlyList<WorkflowFormRuleValidator.BillCodeField> ExtractBillCodeFields(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        using var document = WorkflowFormValueRules.ParseDocument(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty("rule", out var rule)
            || rule.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var result = new List<WorkflowFormRuleValidator.BillCodeField>();
        CollectBillCodeFields(rule, result);
        return result;
    }

    private static void CollectBillCodeFields(JsonElement nodes,
        List<WorkflowFormRuleValidator.BillCodeField> target)
    {
        foreach (var node in nodes.EnumerateArray())
        {
            if (node.ValueKind != JsonValueKind.Object)
            {
                continue;
            }
            if (node.TryGetProperty("type", out var typeElement)
                && typeElement.ValueKind == JsonValueKind.String
                && string.Equals(typeElement.GetString(), "billCode", StringComparison.Ordinal)
                && node.TryGetProperty("field", out var fieldElement)
                && fieldElement.ValueKind == JsonValueKind.String)
            {
                string? ruleCode = null;
                if (node.TryGetProperty("props", out var props) && props.ValueKind == JsonValueKind.Object
                    && props.TryGetProperty("ruleCode", out var codeElement)
                    && codeElement.ValueKind == JsonValueKind.String)
                {
                    ruleCode = codeElement.GetString();
                }
                target.Add(new WorkflowFormRuleValidator.BillCodeField(fieldElement.GetString()!, ruleCode));
            }
            if (node.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
            {
                CollectBillCodeFields(children, target);
            }
            if (node.TryGetProperty("props", out var propsElement) && propsElement.ValueKind == JsonValueKind.Object
                && propsElement.TryGetProperty("rule", out var subRules) && subRules.ValueKind == JsonValueKind.Array)
            {
                CollectBillCodeFields(subRules, target);
            }
        }
    }

    /// <summary>唯一在线 Schema 描述符遍历：布局 children 不产生数据层级，props.rule 进入子表单。</summary>
    private static void WalkFields(JsonElement nodes, string? parent, bool insideSubForm,
        List<WorkflowFieldDescriptor> result)
    {
        foreach (var node in nodes.EnumerateArray())
        {
            if (node.ValueKind != JsonValueKind.Object)
            {
                continue;
            }
            string? currentPath = parent;
            if (node.TryGetProperty("field", out var fieldElement)
                && fieldElement.ValueKind == JsonValueKind.String)
            {
                var field = fieldElement.GetString()!;
                currentPath = parent is null ? field : $"{parent}.{field}";
                result.Add(WorkflowFormFieldDescriptorBuilder.Create(node, currentPath, insideSubForm));
            }
            if (node.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
            {
                WalkFields(children, currentPath, insideSubForm, result);
            }
            if (node.TryGetProperty("props", out var props) && props.ValueKind == JsonValueKind.Object
                && props.TryGetProperty("rule", out var subRules) && subRules.ValueKind == JsonValueKind.Array)
            {
                WalkFields(subRules, currentPath, true, result);
            }
        }
    }

    internal static IReadOnlyList<WorkflowFieldDescriptor> BuildFieldDescriptors(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }
        using var document = WorkflowFormValueRules.ParseDocument(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty("rule", out var rule)
            || rule.ValueKind != JsonValueKind.Array)
        {
            return [];
        }
        return BuildFieldDescriptors(rule);
    }

    internal static IReadOnlyList<WorkflowFieldDescriptor> BuildFieldDescriptors(JsonElement rule)
    {
        var result = new List<WorkflowFieldDescriptor>();
        WalkFields(rule, null, false, result);
        return result;
    }

    internal static void ValidateFieldDescriptors(JsonElement rule)
    {
        foreach (var descriptor in BuildFieldDescriptors(rule))
        {
            var error = WorkflowFormFieldDescriptorBuilder.ValidateDescriptor(descriptor);
            if (error is not null)
            {
                throw new DomainException($"字段 {descriptor.Path} {error}");
            }
        }
    }

    /// <summary>
    /// 按节点字段权限处理提交数据：
    /// <c>hidden</c> 剥离；<c>readonly</c> 有历史值覆盖、无历史值剥离（包括子表新增行）；
    /// 键按 <see cref="ExtractFields"/> 的 Path 解析，嵌套对象按需转为可变字典。
    /// </summary>
    public static Dictionary<string, object?> ApplyFieldPermissions(
        IReadOnlyDictionary<string, object?>? submitted,
        IReadOnlyDictionary<string, string> permissions,
        IReadOnlyDictionary<string, object?>? previous)
    {
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (submitted is not null)
        {
            foreach (var (key, value) in submitted)
            {
                result[key] = value;
            }
        }
        if (permissions.Count == 0)
        {
            return result;
        }

        var hiddenPaths = permissions
            .Where(item => string.Equals(item.Value, WorkflowFormFieldPermissionConfig.Hidden,
                StringComparison.OrdinalIgnoreCase))
            .Select(item => item.Key)
            .ToArray();
        // 先回填只读字段，最后统一剥离隐藏字段；隐藏父级优先于任何后代只读配置，
        // 只读父级回填的历史对象也不能重新带回已隐藏的后代。
        foreach (var (field, mode) in permissions)
        {
            if (string.Equals(mode, WorkflowFormFieldPermissionConfig.Readonly, StringComparison.OrdinalIgnoreCase)
                && !IsPathHidden(field, hiddenPaths))
            {
                SetByPath(result, previous, field);
            }
        }
        foreach (var field in hiddenPaths)
        {
            RemoveByPath(result, field);
        }
        return result;
    }

    /// <summary>按路径剥离字段；数组（子表单行）不消耗路径段，逐行处理</summary>
    internal static void RemoveByPath(Dictionary<string, object?> data, string path)
        => RemoveByPath(data, path.Split('.', StringSplitOptions.RemoveEmptyEntries), 0);

    private static bool RemoveByPath(object? container, string[] segments, int index)
    {
        if (index >= segments.Length)
        {
            return false;
        }
        switch (container)
        {
            case Dictionary<string, object?> map:
                if (index == segments.Length - 1)
                {
                    return map.Remove(segments[index]);
                }
                if (!map.TryGetValue(segments[index], out var child)
                    || ToMutableContainer(child) is not { } nested)
                {
                    return false;
                }
                map[segments[index]] = nested;
                return RemoveByPath(nested, segments, index + 1);
            case List<object?> rows:
                var removed = false;
                for (var row = 0; row < rows.Count; row++)
                {
                    if (ToMutableContainer(rows[row]) is not { } item)
                    {
                        continue;
                    }
                    rows[row] = item;
                    removed |= RemoveByPath(item, segments, index);
                }
                return removed;
            default:
                return false;
        }
    }

    internal static void RemoveRowField(Dictionary<string, object?> data, string path, string rowPath)
        => RemoveRowField(data, path.Split('.', StringSplitOptions.RemoveEmptyEntries), 0,
            rowPath.Split('.', StringSplitOptions.RemoveEmptyEntries), 0);

    private static bool RemoveRowField(object? container, string[] segments, int segmentIndex,
        string[] rowSegments, int rowIndex)
    {
        if (segmentIndex >= segments.Length)
        {
            return false;
        }
        if (container is List<object?> rows)
        {
            if (rowIndex >= rowSegments.Length || !int.TryParse(rowSegments[rowIndex], out var index)
                || index < 0 || index >= rows.Count || ToMutableContainer(rows[index]) is not { } row)
            {
                return false;
            }
            rows[index] = row;
            return RemoveRowField(row, segments, segmentIndex, rowSegments, rowIndex + 1);
        }
        if (container is not Dictionary<string, object?> map)
        {
            return false;
        }
        if (segmentIndex == segments.Length - 1)
        {
            return map.Remove(segments[segmentIndex]);
        }
        if (!map.TryGetValue(segments[segmentIndex], out var child)
            || ToMutableContainer(child) is not { } nested)
        {
            return false;
        }
        map[segments[segmentIndex]] = nested;
        return RemoveRowField(nested, segments, segmentIndex + 1, rowSegments, rowIndex);
    }

    /// <summary>按路径从历史值覆盖；数组按行号与历史数组对齐（行级只读）</summary>
    internal static void SetByPath(Dictionary<string, object?> data, IReadOnlyDictionary<string, object?>? previous,
        string path)
        => SetByPath(data, previous, path.Split('.', StringSplitOptions.RemoveEmptyEntries), 0);

    private static void SetByPath(object? container, object? previous, string[] segments, int index)
    {
        if (index >= segments.Length)
        {
            return;
        }
        var segment = segments[index];
        if (container is List<object?> rows)
        {
            var previousRows = WorkflowFormValueRules.ToArrayValues(previous);
            for (var row = 0; row < rows.Count; row++)
            {
                if (ToMutableContainer(rows[row]) is not { } item)
                {
                    continue;
                }
                rows[row] = item;
                var previousRow = previousRows is not null && row < previousRows.Count ? previousRows[row] : null;
                if (index == segments.Length - 1)
                {
                    if (item is Dictionary<string, object?> itemMap)
                    {
                        if (TryReadProperty(previousRow, segment, out var previousValue))
                        {
                            itemMap[segment] = previousValue;
                        }
                        else
                        {
                            itemMap.Remove(segment);
                        }
                    }
                }
                else
                {
                    SetByPath(item, previousRow, segments, index);
                }
            }
            return;
        }
        if (container is not Dictionary<string, object?> map)
        {
            return;
        }
        if (index == segments.Length - 1)
        {
            if (TryReadProperty(previous, segment, out var value))
            {
                map[segment] = value;
            }
            else
            {
                map.Remove(segment);
            }
            return;
        }
        object? nested;
        if (map.TryGetValue(segment, out var child) && ToMutableContainer(child) is { } mutable)
        {
            nested = mutable;
        }
        else
        {
            // 提交遗漏父容器时，只按历史结构创建空骨架，再由后续路径回填只读字段；
            // 不能整份复制历史对象，否则会把用户遗漏的可写字段一并带回。
            if (!TryReadProperty(previous, segment, out var previousChild)
                || CreateContainerSkeleton(previousChild) is not { } skeleton)
            {
                return;
            }
            nested = skeleton;
        }
        map[segment] = nested;
        TryReadProperty(previous, segment, out var historicalChild);
        SetByPath(nested, historicalChild, segments, index + 1);
    }

    private static object? CreateContainerSkeleton(object? value)
    {
        if (WorkflowFormValueRules.ToObjectValues(value) is not null)
        {
            return new Dictionary<string, object?>(StringComparer.Ordinal);
        }
        if (WorkflowFormValueRules.ToArrayValues(value) is { } rows)
        {
            // null/非法行保留位置，避免子表历史行号错位。
            return rows.Select(row => WorkflowFormValueRules.ToObjectValues(row) is not null
                ? (object?)new Dictionary<string, object?>(StringComparer.Ordinal)
                : null).ToList();
        }
        return null;
    }

    /// <summary>把 JsonElement/字典/集合转换为可写容器（字典与列表，复制一层避免修改调用方数据），其余返回 null</summary>
    internal static object? ToMutableContainer(object? value)
        => value switch
        {
            IReadOnlyDictionary<string, object?> map => new Dictionary<string, object?>(map, StringComparer.Ordinal),
            IDictionary<string, object?> dictionary => new Dictionary<string, object?>(dictionary, StringComparer.Ordinal),
            JsonElement element when element.ValueKind == JsonValueKind.Object => element.EnumerateObject()
                .ToDictionary(property => property.Name, property => (object?)property.Value.Clone(),
                    StringComparer.Ordinal),
            JsonElement element when element.ValueKind == JsonValueKind.Array =>
                element.EnumerateArray().Select(item => (object?)item.Clone()).ToList(),
            System.Collections.ICollection collection when value is not string => collection.Cast<object?>().ToList(),
            _ => null
        };

    private static bool TryReadProperty(object? source, string name, out object? value)
    {
        switch (source)
        {
            case IReadOnlyDictionary<string, object?> map when map.TryGetValue(name, out var next):
                value = next;
                return true;
            case JsonElement element when element.ValueKind == JsonValueKind.Object
                                          && element.TryGetProperty(name, out var property):
                value = property;
                return true;
            default:
                value = null;
                return false;
        }
    }

    internal static bool IsPathHidden(string path, IEnumerable<string> hiddenPaths)
        => hiddenPaths.Any(hidden => string.Equals(path, hidden, StringComparison.OrdinalIgnoreCase)
                                     || path.StartsWith(hidden + ".", StringComparison.OrdinalIgnoreCase));

    internal static string JoinPath(string? parent, string name)
        => parent is null ? name : $"{parent}.{name}";

    /// <summary>追加一层 group 行号（subForm 单对象不占行号）</summary>
    internal static string AppendRowPath(string rowPath, int index)
        => rowPath.Length == 0
            ? index.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : $"{rowPath}.{index.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
}
