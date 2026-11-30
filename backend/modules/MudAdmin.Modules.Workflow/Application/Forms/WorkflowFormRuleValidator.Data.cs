using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using MudAdmin.Api.Contracts.Workflow;

using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application;

// 规则器分块：提交数据校验（必填/类型/规则/附件）与字段元数据投影。
public static partial class WorkflowFormRuleValidator
{
    /// <summary>单据编号字段（field + 规则编码），供发布校验与发起取号使用</summary>
    public sealed record BillCodeField(string Field, string? RuleCode);

    /// <summary>提取单据编号字段；ruleCode 草稿可空，发布时再校验可用性</summary>
    public static IReadOnlyList<BillCodeField> ExtractBillCodeFields(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        using var document = ParseDocument(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty("rule", out var rule)
            || rule.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var result = new List<BillCodeField>();
        CollectBillCodeFields(rule, result);
        return result;
    }

    private static void CollectBillCodeFields(JsonElement nodes, List<BillCodeField> target)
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
                target.Add(new BillCodeField(fieldElement.GetString()!, ruleCode));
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
        using var document = ParseDocument(json);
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

    private static string JoinPath(string? parent, string name)
        => parent is null ? name : $"{parent}.{name}";

    /// <summary>剩余路径段拼成的完整目标路径（用于行级联动约束定位）</summary>
    private static string TargetPath(string? parentPath, string[] segments, int index)
    {
        var tail = string.Join('.', segments, index, segments.Length - index);
        return parentPath is null ? tail : $"{parentPath}.{tail}";
    }

    /// <summary>追加一层 group 行号（subForm 单对象不占行号）</summary>
    private static string AppendRowPath(string rowPath, int index)
        => rowPath.Length == 0
            ? index.ToString(CultureInfo.InvariantCulture)
            : $"{rowPath}.{index.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>
    /// 路径在数据中存在且非空；数组（子表单行）逐行检查，行内联动隐藏的行跳过。
    /// <paramref name="parentPath"/> 为当前值对应的完整路径（根层为 null），
    /// <paramref name="rowPath"/> 为当前行上下文（与 <see cref="RowControlRule.RowPath"/> 同口径）。
    /// </summary>
    private static bool IsPathPresent(object? value, string[] segments, int index, string? parentPath,
        IReadOnlyList<RowControlRule>? rowControls, string rowPath)
    {
        if (index >= segments.Length)
        {
            return !IsEmpty(value);
        }
        switch (value)
        {
            case JsonElement element when element.ValueKind == JsonValueKind.Object:
                var elementPath = JoinPath(parentPath, segments[index]);
                return element.TryGetProperty(segments[index], out var property)
                       && IsPathPresent(property, segments, index + 1, elementPath, rowControls, rowPath);
            case JsonElement element when element.ValueKind == JsonValueKind.Array:
                var elementTarget = TargetPath(parentPath, segments, index);
                for (var elementRow = 0; elementRow < element.GetArrayLength(); elementRow++)
                {
                    var context = AppendRowPath(rowPath, elementRow);
                    if (IsRowHidden(rowControls, elementTarget, context))
                    {
                        continue;
                    }
                    if (!IsPathPresent(element[elementRow], segments, index, parentPath, rowControls, context))
                    {
                        return false;
                    }
                }
                return true;
            case IReadOnlyDictionary<string, object?> map:
                var mapPath = JoinPath(parentPath, segments[index]);
                return map.TryGetValue(segments[index], out var next)
                       && IsPathPresent(next, segments, index + 1, mapPath, rowControls, rowPath);
            case IDictionary<string, object?> dictionary:
                var dictionaryPath = JoinPath(parentPath, segments[index]);
                return dictionary.TryGetValue(segments[index], out var nextValue)
                       && IsPathPresent(nextValue, segments, index + 1, dictionaryPath, rowControls, rowPath);
            case System.Collections.IEnumerable items when value is not string:
                var enumerableTarget = TargetPath(parentPath, segments, index);
                var itemRow = 0;
                foreach (var item in items)
                {
                    var context = AppendRowPath(rowPath, itemRow);
                    if (!IsRowHidden(rowControls, enumerableTarget, context)
                        && !IsPathPresent(item, segments, index, parentPath, rowControls, context))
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
            if (ToArrayValues(current) is { } rows)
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
                return ToObjectValues(current) is { } map && map.TryGetValue(segments[index], out var value)
                       && !IsEmpty(value);
            }
            current = ToObjectValues(current) is { } nextMap && nextMap.TryGetValue(segments[index], out var next)
                ? next
                : null;
            if (current is null)
            {
                return false;
            }
        }
        return false;
    }

    private static IReadOnlyDictionary<string, object?>? ToObjectValues(object? value)
        => value switch
        {
            IReadOnlyDictionary<string, object?> map => map,
            IDictionary<string, object?> dictionary
                => new Dictionary<string, object?>(dictionary, StringComparer.Ordinal),
            JsonElement element when element.ValueKind == JsonValueKind.Object => element.EnumerateObject()
                .ToDictionary(property => property.Name, property => (object?)property.Value, StringComparer.Ordinal),
            _ => null
        };

    private static IReadOnlyList<object?>? ToArrayValues(object? value)
        => value switch
        {
            JsonElement element when element.ValueKind == JsonValueKind.Array =>
                element.EnumerateArray().Select(item => (object?)item).ToList(),
            IReadOnlyList<object?> list => list,
            // Dictionary 同样实现 ICollection，必须先排除，否则会被误当成键值对数组
            System.Collections.ICollection collection when value is not string
                                                            && value is not System.Collections.IDictionary
                                                            && value is not IReadOnlyDictionary<string, object?>
                => collection.Cast<object?>().ToList(),
            _ => null
        };

    /// <summary>附件字段：数组，每项为 {ossId,name,url} 对象；ossId 必填，拒绝未允许的键</summary>
    private static void ValidateAttachmentRows(string path, object? value)
    {
        if (ToArrayValues(value) is not { } rows)
        {
            return;
        }
        foreach (var row in rows)
        {
            if (ToObjectValues(row) is not { } item)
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

    private static bool TryGetInt(JsonElement element, string name, out int value)
    {
        value = 0;
        return element.TryGetProperty(name, out var property)
               && property.ValueKind == JsonValueKind.Number
               && property.TryGetInt32(out value);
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
                        TimeSpan.FromMilliseconds(PatternTimeoutMs));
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

    private static bool IsEmpty(object? value)
    {
        return value switch
        {
            null => true,
            string text => string.IsNullOrWhiteSpace(text),
            JsonElement element => element.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined
                || (element.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(element.GetString()))
                || (element.ValueKind == JsonValueKind.Array && element.GetArrayLength() == 0),
            System.Collections.ICollection collection => collection.Count == 0,
            _ => false
        };
    }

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

    private sealed record FieldNode(string Name, string Type, bool Required, IReadOnlyList<ValidationRule> Rules,
        IReadOnlyList<FieldNode> Children, bool ServerOwned);
}
