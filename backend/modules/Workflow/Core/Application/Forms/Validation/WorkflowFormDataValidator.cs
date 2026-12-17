using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application.Forms.Validation;

/// <summary>
/// 表单提交数据校验：必填、未知字段、类型匹配、子表行结构、附件行结构与字段校验规则兜底。
/// </summary>
public static class WorkflowFormDataValidator
{
    /// <summary>
    /// 校验提交数据：未知字段拒绝、必填校验、基础类型匹配。
    /// <paramref name="context"/> 汇总节点隐藏字段、追加必填字段与子表单行级联动约束（都可为空）。
    /// </summary>
    public static void ValidateData(string? json, IReadOnlyDictionary<string, object?>? data,
        WorkflowFormRuleValidator.FormValidationContext? context = null)
    {
        if (string.IsNullOrEmpty(json))
        {
            return;
        }

        using var document = WorkflowFormValueRules.ParseDocument(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty("rule", out var rule)
            || rule.ValueKind != JsonValueKind.Array)
        {
            throw new DomainException("表单内容格式非法，无法校验表单数据");
        }

        var level = new List<FieldNode>();
        CollectFieldNodes(rule, level);

        var submitted = data ?? new Dictionary<string, object?>();
        var resolved = ResolveContext(context);
        ValidateLevel(level, submitted, null, resolved);

        foreach (var path in context?.RequiredFields ?? [])
        {
            if (resolved.Hidden.Contains(path))
            {
                continue; // 同一节点既隐藏又必填时隐藏优先
            }
            // 子表单按行展开：行内联动隐藏的行跳过，其余任一行缺值即视为必填未满足
            if (!IsPathPresent(submitted, path.Split('.', StringSplitOptions.RemoveEmptyEntries), 0, null, resolved,
                    string.Empty))
            {
                throw new DomainException($"字段 {path} 为必填项");
            }
        }

        foreach (var rowRule in resolved.Rows ?? [])
        {
            if (!rowRule.Required || rowRule.Hidden || resolved.Hidden.Contains(rowRule.Path))
            {
                continue;
            }
            if (!IsRowPathPresent(submitted, rowRule.Path, rowRule.RowPath))
            {
                throw new DomainException($"字段 {rowRule.Path} 为必填项");
            }
        }
    }

    /// <summary>把公开上下文解析成递归共用的形态：隐藏字段集合 + 生效的行级联动约束</summary>
    private static ResolvedValidationContext ResolveContext(WorkflowFormRuleValidator.FormValidationContext? context)
        => new(new HashSet<string>(context?.HiddenFields ?? [], StringComparer.OrdinalIgnoreCase),
            context?.RowControls is { Count: > 0 } ? context.RowControls : null);

    /// <summary>按声明层级校验一层数据（根层与子表单行共用；子表嵌套由节点 Children 递进）</summary>
    /// <param name="rowPath">当前行上下文（自上而下的 group 行号，形如 "0.2"；根层为空）</param>
    private static void ValidateLevel(IReadOnlyList<FieldNode> nodes, object? data, string? parentPath,
        ResolvedValidationContext context, string rowPath = "")
    {
        if (WorkflowFormValueRules.ToObjectValues(data) is not { } values)
        {
            throw new DomainException($"字段 {parentPath ?? "表单"} 的值必须是对象");
        }

        foreach (var key in values.Keys)
        {
            if (!nodes.Any(node => string.Equals(node.Name, key, StringComparison.Ordinal)))
            {
                throw new DomainException($"字段 {WorkflowFormFieldAccessor.JoinPath(parentPath, key)} 未在表单中声明，拒绝提交");
            }
        }

        foreach (var node in nodes)
        {
            var path = WorkflowFormFieldAccessor.JoinPath(parentPath, node.Name);
            var hiddenHere = context.Hidden.Contains(path) || IsRowHidden(context.Rows, path, rowPath);
            var exists = values.TryGetValue(node.Name, out var value) && !WorkflowFormValueRules.IsEmpty(value);
            // 服务端托管字段（单据编号）由取号流程填充，缺值不按必填拦截，校验规则也不适用
            if (!exists && node.ServerOwned)
            {
                continue;
            }
            if (node.Required && !exists && !hiddenHere)
            {
                throw new DomainException($"字段 {path} 为必填项");
            }
            if (!exists)
            {
                continue;
            }
            if (!TypeMatches(node.Type, value))
            {
                throw new DomainException($"字段 {path} 的值类型与控件 {node.Type} 不匹配");
            }
            if (node.ServerOwned)
            {
                continue;
            }
            ApplyValidationRules(path, value, node.Rules);
            if (string.Equals(node.Type, "upload", StringComparison.Ordinal))
            {
                ValidateAttachmentRows(path, value);
                continue;
            }
            if (node.Children.Count == 0)
            {
                continue;
            }
            if (string.Equals(node.Type, "group", StringComparison.Ordinal))
            {
                var rows = WorkflowFormValueRules.ToArrayValues(value)
                           ?? throw new DomainException($"字段 {path} 的值必须是数组");
                for (var index = 0; index < rows.Count; index++)
                {
                    if (WorkflowFormValueRules.ToObjectValues(rows[index]) is not { } rowValues)
                    {
                        throw new DomainException($"字段 {path} 的每一行必须是对象");
                    }
                    ValidateLevel(node.Children, rowValues, path, context,
                        WorkflowFormFieldAccessor.AppendRowPath(rowPath, index));
                }
            }
            else
            {
                ValidateLevel(node.Children, value, path, context, rowPath);
            }
        }
    }

    private static bool IsRowHidden(IReadOnlyList<WorkflowFormRuleValidator.RowControlRule>? rowControls,
        string path, string rowPath)
        => rowControls is not null
           && rowControls.Any(rule => rule.Hidden
                                      && string.Equals(rule.Path, path, StringComparison.Ordinal)
                                      && string.Equals(rule.RowPath, rowPath, StringComparison.Ordinal));

    /// <summary>
    /// 收集同一数据层级的字段：布局容器的 children 不产生数据层级，展开到当前层级；
    /// 子表单/分组的 props.rule 归属父字段，形成嵌套层级。
    /// </summary>
    private static void CollectFieldNodes(JsonElement nodes, List<FieldNode> target)
    {
        foreach (var node in nodes.EnumerateArray())
        {
            if (node.ValueKind != JsonValueKind.Object)
            {
                continue;
            }
            if (node.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
            {
                CollectFieldNodes(children, target);
            }
            if (!node.TryGetProperty("field", out var fieldElement)
                || fieldElement.ValueKind != JsonValueKind.String)
            {
                continue;
            }
            var type = node.TryGetProperty("type", out var typeElement) ? typeElement.GetString() ?? "input" : "input";
            var nested = new List<FieldNode>();
            if (node.TryGetProperty("props", out var props) && props.ValueKind == JsonValueKind.Object
                && props.TryGetProperty("rule", out var subRules) && subRules.ValueKind == JsonValueKind.Array)
            {
                CollectFieldNodes(subRules, nested);
            }
            target.Add(new FieldNode(fieldElement.GetString()!, type, NodeRequired(node), ValidationRulesOf(node),
                nested, string.Equals(type, "billCode", StringComparison.Ordinal)));
        }
    }

    private static bool NodeRequired(JsonElement node)
    {
        if (!node.TryGetProperty("validate", out var validate) || validate.ValueKind != JsonValueKind.Array)
        {
            return false;
        }
        foreach (var item in validate.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }
            if (item.TryGetProperty("required", out var requiredElement)
                && requiredElement.ValueKind == JsonValueKind.True)
            {
                return true;
            }
            if (item.TryGetProperty("mode", out var mode) && mode.ValueKind == JsonValueKind.String
                && string.Equals(mode.GetString(), "required", StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>解析可服务端兜底的校验规则（required 由 NodeRequired 单独处理，模式写法同样识别）</summary>
    private static List<ValidationRule> ValidationRulesOf(JsonElement node)
    {
        if (!node.TryGetProperty("validate", out var validate) || validate.ValueKind != JsonValueKind.Array)
        {
            return [];
        }
        var rules = new List<ValidationRule>();
        foreach (var item in validate.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }
            var pattern = item.TryGetProperty("pattern", out var patternElement)
                          && patternElement.ValueKind == JsonValueKind.String
                ? patternElement.GetString()
                : null;
            var min = item.TryGetProperty("min", out var minElement)
                      && minElement.ValueKind == JsonValueKind.Number
                      && minElement.TryGetDecimal(out var low)
                ? low
                : (decimal?)null;
            var max = item.TryGetProperty("max", out var maxElement)
                      && maxElement.ValueKind == JsonValueKind.Number
                      && maxElement.TryGetDecimal(out var high)
                ? high
                : (decimal?)null;
            var message = item.TryGetProperty("message", out var messageElement)
                          && messageElement.ValueKind == JsonValueKind.String
                          && !string.IsNullOrWhiteSpace(messageElement.GetString())
                ? messageElement.GetString()
                : null;
            if (pattern is null && min is null && max is null)
            {
                continue;
            }
            rules.Add(new ValidationRule(pattern, min, max, message));
        }
        return rules;
    }

    /// <summary>剩余路径段拼成的完整目标路径（用于行级联动约束定位）</summary>
    private static string TargetPath(string? parentPath, string[] segments, int index)
    {
        var tail = string.Join('.', segments, index, segments.Length - index);
        return parentPath is null ? tail : $"{parentPath}.{tail}";
    }

    /// <summary>
    /// 路径在数据中存在且非空；数组（子表单行）逐行检查，行内联动隐藏的行跳过。
    /// <paramref name="parentPath"/> 为当前值对应的完整路径（根层为 null），
    /// <paramref name="rowPath"/> 为当前行上下文（与 <see cref="WorkflowFormRuleValidator.RowControlRule.RowPath"/> 同口径）。
    /// </summary>
    private static bool IsPathPresent(object? value, string[] segments, int index, string? parentPath,
        ResolvedValidationContext context, string rowPath)
    {
        if (index >= segments.Length)
        {
            return !WorkflowFormValueRules.IsEmpty(value);
        }
        switch (value)
        {
            case JsonElement element when element.ValueKind == JsonValueKind.Object:
                var elementPath = WorkflowFormFieldAccessor.JoinPath(parentPath, segments[index]);
                return element.TryGetProperty(segments[index], out var property)
                       && IsPathPresent(property, segments, index + 1, elementPath, context, rowPath);
            case JsonElement element when element.ValueKind == JsonValueKind.Array:
                var elementTarget = TargetPath(parentPath, segments, index);
                for (var elementRow = 0; elementRow < element.GetArrayLength(); elementRow++)
                {
                    var rowContext = WorkflowFormFieldAccessor.AppendRowPath(rowPath, elementRow);
                    if (IsRowHidden(context.Rows, elementTarget, rowContext))
                    {
                        continue;
                    }
                    if (!IsPathPresent(element[elementRow], segments, index, parentPath, context, rowContext))
                    {
                        return false;
                    }
                }
                return true;
            case IReadOnlyDictionary<string, object?> map:
                var mapPath = WorkflowFormFieldAccessor.JoinPath(parentPath, segments[index]);
                return map.TryGetValue(segments[index], out var next)
                       && IsPathPresent(next, segments, index + 1, mapPath, context, rowPath);
            case IDictionary<string, object?> dictionary:
                var dictionaryPath = WorkflowFormFieldAccessor.JoinPath(parentPath, segments[index]);
                return dictionary.TryGetValue(segments[index], out var nextValue)
                       && IsPathPresent(nextValue, segments, index + 1, dictionaryPath, context, rowPath);
            case System.Collections.IEnumerable items when value is not string:
                var enumerableTarget = TargetPath(parentPath, segments, index);
                var itemRow = 0;
                foreach (var item in items)
                {
                    var rowContext = WorkflowFormFieldAccessor.AppendRowPath(rowPath, itemRow);
                    if (!IsRowHidden(context.Rows, enumerableTarget, rowContext)
                        && !IsPathPresent(item, segments, index, parentPath, context, rowContext))
                    {
                        return false;
                    }
                    itemRow++;
                }
                return true;
            default:
                return false;
        }
    }

    /// <summary>指定行内路径存在且非空（行不存在或行内联动隐藏视为满足）</summary>
    private static bool IsRowPathPresent(IReadOnlyDictionary<string, object?> data, string path, string rowPath)
    {
        var segments = path.Split('.', StringSplitOptions.RemoveEmptyEntries);
        var rowIndexes = rowPath.Length == 0
            ? Array.Empty<int>()
            : rowPath.Split('.', StringSplitOptions.RemoveEmptyEntries)
                .Select(item => int.TryParse(item, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                    ? parsed
                    : -1)
                .ToArray();
        var position = 0;
        object? current = data;
        for (var index = 0; index < segments.Length; index++)
        {
            if (WorkflowFormValueRules.ToArrayValues(current) is { } rows)
            {
                var rowIndex = position < rowIndexes.Length ? rowIndexes[position++] : -1;
                if (rowIndex < 0 || rowIndex >= rows.Count)
                {
                    return true;
                }
                current = rows[rowIndex];
            }
            if (index == segments.Length - 1)
            {
                return WorkflowFormValueRules.ToObjectValues(current) is { } map
                       && map.TryGetValue(segments[index], out var value)
                       && !WorkflowFormValueRules.IsEmpty(value);
            }
            current = WorkflowFormValueRules.ToObjectValues(current) is { } nextMap
                       && nextMap.TryGetValue(segments[index], out var next)
                ? next
                : null;
            if (current is null)
            {
                return false;
            }
        }
        return false;
    }

    /// <summary>附件字段：数组，每项为 {ossId,name,url} 对象；ossId 必填，拒绝未允许的键</summary>
    private static void ValidateAttachmentRows(string path, object? value)
    {
        if (WorkflowFormValueRules.ToArrayValues(value) is not { } rows)
        {
            return;
        }
        foreach (var row in rows)
        {
            if (WorkflowFormValueRules.ToObjectValues(row) is not { } item)
            {
                throw new DomainException($"字段 {path} 的附件数据格式非法");
            }
            foreach (var key in item.Keys)
            {
                if (key is not ("ossId" or "name" or "url"))
                {
                    throw new DomainException($"字段 {path} 的附件数据包含未允许的键 {key}");
                }
            }
            if (!item.TryGetValue("ossId", out var rawId) || !TryReadOssId(rawId, out var ossId) || ossId <= 0)
            {
                throw new DomainException($"字段 {path} 的附件缺少有效的 ossId");
            }
            if (item.TryGetValue("name", out var name) && !IsAttachmentText(name))
            {
                throw new DomainException($"字段 {path} 的附件名称必须是字符串");
            }
            if (item.TryGetValue("url", out var url) && !IsAttachmentText(url))
            {
                throw new DomainException($"字段 {path} 的附件地址必须是字符串");
            }
        }
    }

    private static bool IsAttachmentText(object? value)
        => value switch
        {
            null => true,
            string => true,
            JsonElement element => element.ValueKind is JsonValueKind.String or JsonValueKind.Null,
            _ => false
        };

    /// <summary>ossId 兼容数字与数字字符串（历史值回填可能是字符串）</summary>
    internal static bool TryReadOssId(object? value, out long ossId)
    {
        ossId = 0;
        return value switch
        {
            JsonElement element when element.ValueKind == JsonValueKind.Number => element.TryGetInt64(out ossId),
            JsonElement element when element.ValueKind == JsonValueKind.String
                => long.TryParse(element.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out ossId),
            string text => long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out ossId),
            int number => (ossId = number) == number,
            long number => (ossId = number) == number,
            decimal number when number == decimal.Truncate(number) && number is >= long.MinValue and <= long.MaxValue
                => (ossId = (long)number) == (long)number,
            _ => false
        };
    }

    /// <summary>
    /// 应用字段校验规则：pattern 只作用于文本值；min/max 对数字按数值、文本按长度、数组按元素数比较。
    /// 值缺失或为空由必填规则处理，这里只校验已填值；规则自带 message 时优先使用。
    /// </summary>
    private static void ApplyValidationRules(string path, object? value, IReadOnlyList<ValidationRule> rules)
    {
        foreach (var rule in rules)
        {
            if (rule.Pattern is { } pattern && TextValueOf(value) is { } text)
            {
                bool matched;
                try
                {
                    matched = Regex.IsMatch(text, pattern, RegexOptions.None,
                        TimeSpan.FromMilliseconds(WorkflowFormSchemaValidator.PatternTimeoutMs));
                }
                catch (RegexMatchTimeoutException)
                {
                    throw new DomainException($"字段 {path} 的校验规则执行超时");
                }
                if (!matched)
                {
                    throw new DomainException(rule.Message ?? $"字段 {path} 格式不正确");
                }
            }
            if ((rule.Min is null && rule.Max is null) || MeasureValue(value) is not { } measure)
            {
                continue;
            }
            if (rule.Min is { } min && measure < min)
            {
                throw new DomainException(rule.Message
                                          ?? $"字段 {path} 不能小于 {min.ToString(CultureInfo.InvariantCulture)}");
            }
            if (rule.Max is { } max && measure > max)
            {
                throw new DomainException(rule.Message
                                          ?? $"字段 {path} 不能大于 {max.ToString(CultureInfo.InvariantCulture)}");
            }
        }
    }

    private static string? TextValueOf(object? value) => value switch
    {
        string text => text,
        JsonElement { ValueKind: JsonValueKind.String } element => element.GetString(),
        _ => null
    };

    /// <summary>规则可比较的度量：数字取值、文本取长度、数组取元素数；其余类型不参与 min/max</summary>
    private static decimal? MeasureValue(object? value) => value switch
    {
        null => null,
        JsonElement element => element.ValueKind switch
        {
            JsonValueKind.Number => element.TryGetDecimal(out var number) ? number : null,
            JsonValueKind.String => element.GetString()!.Length,
            JsonValueKind.Array => element.GetArrayLength(),
            _ => null
        },
        string text => text.Length,
        decimal number => number,
        int number => number,
        long number => number,
        short number => number,
        byte number => number,
        double number when double.IsFinite(number) => Convert.ToDecimal(number, CultureInfo.InvariantCulture),
        float number when float.IsFinite(number) => Convert.ToDecimal(number, CultureInfo.InvariantCulture),
        System.Collections.ICollection collection => collection.Count,
        _ => null
    };

    private static bool TypeMatches(string type, object? value)
    {
        if (value is null)
        {
            return true;
        }
        var element = value as JsonElement? ?? null;
        var kind = element?.ValueKind;

        return type switch
        {
            "input" or "select" or "radio" or "cascader" or "aTreeSelect"
                or "userSelect" or "deptSelect" or "dictSelect" or "billCode"
                => kind is null or JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False
                   or JsonValueKind.Array
                   || value is string or int or long or decimal or double or bool or System.Collections.ICollection,
            // 远程选择只提交标量（值来自受控数据源的 value 字段）
            "remoteSelect" => kind is JsonValueKind.String or JsonValueKind.Number
                                   or JsonValueKind.True or JsonValueKind.False
                               || value is string or int or long or decimal or double or bool,
            "inputNumber" or "rate" => kind is JsonValueKind.Number || value is int or long or decimal or double,
            "slider" => kind is JsonValueKind.Number or JsonValueKind.Array
                        || value is int or long or decimal or double or System.Collections.ICollection,
            "switch" => kind is JsonValueKind.True or JsonValueKind.False || value is bool,
            "checkbox" => kind is JsonValueKind.Array || value is System.Collections.ICollection,
            // 日期/时间归一化时补了 valueFormat，提交必须是字符串（区间为字符串数组）
            "datePicker" or "timePicker"
                => kind is JsonValueKind.String or JsonValueKind.Array || value is string or System.Collections.ICollection,
            // 附件为文件引用数组（逐项结构由 ValidateAttachmentRows 校验）
            "upload" => kind is JsonValueKind.Array || value is System.Collections.ICollection,
            // 子表单为行数组，分组为对象
            "group" => kind is JsonValueKind.Array || value is System.Collections.ICollection,
            "subForm" => kind is JsonValueKind.Object
                         || value is IReadOnlyDictionary<string, object?> or IDictionary<string, object?>,
            _ => true
        };
    }

    private sealed record ValidationRule(string? Pattern, decimal? Min, decimal? Max, string? Message);

    private sealed record ResolvedValidationContext(HashSet<string> Hidden,
        IReadOnlyList<WorkflowFormRuleValidator.RowControlRule>? Rows);

    private sealed record FieldNode(string Name, string Type, bool Required, IReadOnlyList<ValidationRule> Rules,
        IReadOnlyList<FieldNode> Children, bool ServerOwned);
}
