using System.Text.Json;
using System.Text.RegularExpressions;

using RuoYi.Modules.Workflow.Dtos;

namespace RuoYi.Modules.Workflow.Application;

/// <summary>
/// 在线表单 rule JSON 校验器（唯一服务端入口）：
/// 1) <see cref="ValidateSchema"/>：保存/发布时校验包装结构与白名单（类型、键、字段名、体积、深度、节点数）；
/// 2) <see cref="ValidateData"/>：发起/办理时校验提交数据（必填、未知字段、类型）；
/// 3) <see cref="ExtractFields"/>：从 rule 中提取字段元数据供设计器字段权限下拉；
/// 4) <see cref="ApplyFieldPermissions"/>：办理时按节点字段权限剥离 hidden、覆盖 readonly。
///
/// 契约与前端 <c>rule-schema.ts</c> 共用 <c>workflow-rule-fixture.json</c> 样例，两侧各自锁定。
/// 本类不执行任何表达式、脚本或动态类型，纯结构校验。
/// </summary>
public static class WorkflowFormRuleValidator
{
    /// <summary>包装版本</summary>
    public const int SchemaVersion = 1;

    /// <summary>引擎标识</summary>
    public const string Engine = "form-create";

    /// <summary>rule JSON 最大字节数</summary>
    public const int MaxBytes = 256 * 1024;

    /// <summary>最大嵌套深度</summary>
    public const int MaxDepth = 20;

    /// <summary>最大节点数</summary>
    public const int MaxNodes = 500;

    private static readonly Regex FieldPattern = new("^[A-Za-z_][A-Za-z0-9_]{0,63}$", RegexOptions.Compiled);

    /// <summary>
    /// 允许的控件/布局类型：取自设计器实际产物类型（见 docs/contracts/workflow-form-controls.json），
    /// 由 <c>FormControlManifestTests</c> 锁定与清单一致；不再保留设计器不产出的别名类型。
    /// </summary>
    private static readonly HashSet<string> AllowedTypes = new(StringComparer.Ordinal)
    {
        "input", "inputNumber", "radio", "checkbox", "select", "switch", "slider", "rate",
        "datePicker", "timePicker", "cascader", "aTreeSelect",
        "fcRow", "col", "div", "fcTitle", "aDivider", "aAlert"
    };

    /// <summary>清单中的开放类型（供契约测试比对）</summary>
    public static IReadOnlySet<string> AllowedControlTypes => AllowedTypes;

    /// <summary>
    /// 允许的 rule 键（其余键一律拒绝，防止 future 引擎特性被动放行）。
    /// <c>class</c>/<c>id</c> 是 form-create 的原生键；<c>native</c>/<c>wrap</c> 由设计器
    /// 「文字/间距」面板产出（native 表示原生 DOM 渲染，wrap 控制栅格换行）。
    /// </summary>
    private static readonly HashSet<string> AllowedKeys = new(StringComparer.Ordinal)
    {
        "type", "field", "title", "value", "props", "validate", "options", "children",
        "col", "class", "className", "id", "style", "display", "hidden", "control", "prefix",
        "suffix", "info", "native", "wrap"
    };

    /// <summary>显式禁止的键（即使出现在允许键的子树内也不放行）</summary>
    private static readonly HashSet<string> ForbiddenKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "html", "raw", "v-html", "script", "iframe", "hook", "computed", "update", "emit",
        "innerHTML", "dangerouslySetInnerHTML"
    };

    /// <summary>校验包装结构与白名单；失败抛 <see cref="DomainException"/>（中文文案带字段路径）</summary>
    public static void ValidateSchema(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new DomainException("表单内容不能为空");
        }
        if (System.Text.Encoding.UTF8.GetByteCount(json) > MaxBytes)
        {
            throw new DomainException($"表单内容超过 {MaxBytes / 1024}KB 限制");
        }

        using var document = ParseDocument(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new DomainException("表单内容必须是 JSON 对象");
        }
        if (!TryGetInt(root, "schemaVersion", out var schemaVersion) || schemaVersion != SchemaVersion)
        {
            throw new DomainException($"表单内容 schemaVersion 必须为 {SchemaVersion}");
        }
        if (!root.TryGetProperty("engine", out var engine) || engine.ValueKind != JsonValueKind.String
            || !string.Equals(engine.GetString(), Engine, StringComparison.Ordinal))
        {
            throw new DomainException($"表单内容 engine 必须为 {Engine}");
        }
        if (!root.TryGetProperty("rule", out var rule) || rule.ValueKind != JsonValueKind.Array)
        {
            throw new DomainException("表单内容 rule 必须是数组");
        }

        var nodes = 0;
        var fields = new HashSet<string>(StringComparer.Ordinal);
        ValidateNodes(rule, 1, ref nodes, fields);
    }

    /// <summary>
    /// 校验提交数据：未知字段拒绝、必填校验、基础类型匹配。
    /// <paramref name="hiddenFields"/> 中的字段跳过表单自身必填（节点隐藏优先）；
    /// <paramref name="requiredFields"/> 为节点追加的必填字段（四态权限 required），按路径取值。
    /// </summary>
    public static void ValidateData(string? json, IReadOnlyDictionary<string, object?>? data,
        IReadOnlyCollection<string>? hiddenFields = null, IReadOnlyCollection<string>? requiredFields = null)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return;
        }

        using var document = ParseDocument(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty("rule", out var rule)
            || rule.ValueKind != JsonValueKind.Array)
        {
            throw new DomainException("表单内容格式非法，无法校验表单数据");
        }

        var fields = new Dictionary<string, FieldRule>(StringComparer.Ordinal);
        CollectFieldRules(rule, null, fields);

        var submitted = data ?? new Dictionary<string, object?>();
        foreach (var key in submitted.Keys)
        {
            if (!fields.ContainsKey(key))
            {
                throw new DomainException($"字段 {key} 未在表单中声明，拒绝提交");
            }
        }

        var hidden = new HashSet<string>(hiddenFields ?? [], StringComparer.OrdinalIgnoreCase);
        foreach (var (name, field) in fields)
        {
            var exists = submitted.TryGetValue(name, out var value) && !IsEmpty(value);
            if (field.Required && !exists && !hidden.Contains(name))
            {
                throw new DomainException($"字段 {name} 为必填项");
            }
            if (exists && !TypeMatches(field.Type, value))
            {
                throw new DomainException($"字段 {name} 的值类型与控件 {field.Type} 不匹配");
            }
        }

        foreach (var path in requiredFields ?? [])
        {
            if (hidden.Contains(path))
            {
                continue; // 同一节点既隐藏又必填时隐藏优先
            }
            if (!TryGetValueByPath(submitted, path, out var value) || IsEmpty(value))
            {
                throw new DomainException($"字段 {path} 为必填项");
            }
        }
    }

    /// <summary>提取字段元数据（递归 children，路径用 parent.child）</summary>
    public static IReadOnlyList<FlowFormFieldVo> ExtractFields(string? json)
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

        var result = new List<FlowFormFieldVo>();
        WalkFields(rule, null, result);
        return result;
    }

    /// <summary>
    /// 按节点字段权限处理提交数据：
    /// <c>hidden</c> 剥离；<c>readonly</c> 有历史值覆盖、无历史值放行（发起/首次办理）；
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

        foreach (var (field, mode) in permissions)
        {
            if (string.Equals(mode, WorkflowFormFieldPermissionConfig.Hidden, StringComparison.OrdinalIgnoreCase))
            {
                RemoveByPath(result, field);
                continue;
            }
            if (string.Equals(mode, WorkflowFormFieldPermissionConfig.Readonly, StringComparison.OrdinalIgnoreCase)
                && TryGetValueByPath(previous, field, out var oldValue))
            {
                SetByPath(result, field, oldValue);
            }
        }
        return result;
    }

    /// <summary>按 parent.child 路径从数据字典取值（数据值可能是 JSON 元素或嵌套字典）</summary>
    public static bool TryGetValueByPath(IReadOnlyDictionary<string, object?>? data, string path, out object? value)
    {
        value = null;
        if (data is null || string.IsNullOrWhiteSpace(path))
        {
            return false;
        }
        var segments = path.Split('.', StringSplitOptions.RemoveEmptyEntries);
        object? current = data;
        foreach (var segment in segments)
        {
            switch (current)
            {
                case IReadOnlyDictionary<string, object?> map when map.TryGetValue(segment, out var next):
                    current = next;
                    continue;
                case JsonElement element when element.ValueKind == JsonValueKind.Object
                                              && element.TryGetProperty(segment, out var property):
                    current = property;
                    continue;
                default:
                    return false;
            }
        }
        value = current;
        return true;
    }

    private static void RemoveByPath(Dictionary<string, object?> data, string path)
    {
        var segments = path.Split('.', StringSplitOptions.RemoveEmptyEntries);
        var current = data;
        for (var index = 0; index < segments.Length - 1; index++)
        {
            if (!current.TryGetValue(segments[index], out var child)
                || ToMutableObject(child) is not { } nested)
            {
                return;
            }
            current[segments[index]] = nested;
            current = nested;
        }
        current.Remove(segments[^1]);
    }

    private static void SetByPath(Dictionary<string, object?> data, string path, object? value)
    {
        var segments = path.Split('.', StringSplitOptions.RemoveEmptyEntries);
        var current = data;
        for (var index = 0; index < segments.Length - 1; index++)
        {
            if (!current.TryGetValue(segments[index], out var child)
                || ToMutableObject(child) is not { } nested)
            {
                return;
            }
            current[segments[index]] = nested;
            current = nested;
        }
        current[segments[^1]] = value;
    }

    private static Dictionary<string, object?>? ToMutableObject(object? value)
        => value switch
        {
            Dictionary<string, object?> map => map,
            JsonElement element when element.ValueKind == JsonValueKind.Object => element.EnumerateObject()
                .ToDictionary(property => property.Name, property => (object?)property.Value.Clone(),
                    StringComparer.Ordinal),
            _ => null
        };

    /// <summary>把流程变量中的 formData（JsonElement）转为可变字典，供权限处理后回写</summary>
    public static Dictionary<string, object?>? ToDataDictionary(object? formData)
    {
        if (formData is null)
        {
            return null;
        }
        if (formData is Dictionary<string, object?> dictionary)
        {
            return new Dictionary<string, object?>(dictionary, StringComparer.Ordinal);
        }
        if (formData is JsonElement element && element.ValueKind == JsonValueKind.Object)
        {
            var result = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                result[property.Name] = property.Value.Clone();
            }
            return result;
        }
        return null;
    }

    private static JsonDocument ParseDocument(string json)
    {
        try
        {
            return JsonDocument.Parse(json);
        }
        catch (JsonException error)
        {
            throw new DomainException($"表单内容不是合法 JSON：{error.Message}");
        }
    }

    private static void ValidateNodes(JsonElement nodes, int depth, ref int count, HashSet<string> fields)
    {
        if (depth > MaxDepth)
        {
            throw new DomainException($"表单嵌套层级超过 {MaxDepth} 层限制");
        }
        foreach (var node in nodes.EnumerateArray())
        {
            // 展示型控件（aDivider 等）的 children 允许纯文本
            if (node.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True
                or JsonValueKind.False)
            {
                continue;
            }
            if (++count > MaxNodes)
            {
                throw new DomainException($"表单控件数量超过 {MaxNodes} 个限制");
            }
            if (node.ValueKind != JsonValueKind.Object)
            {
                throw new DomainException("表单控件节点必须是 JSON 对象");
            }

            ValidateKeys(node, "rule");

            if (!node.TryGetProperty("type", out var typeElement) || typeElement.ValueKind != JsonValueKind.String)
            {
                throw new DomainException("表单控件缺少 type");
            }
            var type = typeElement.GetString()!;
            if (!AllowedTypes.Contains(type))
            {
                throw new DomainException($"字段 {FieldOf(node)} 不允许使用 {type} 类型");
            }

            if (node.TryGetProperty("field", out var fieldElement))
            {
                if (fieldElement.ValueKind != JsonValueKind.String)
                {
                    throw new DomainException($"字段 {FieldOf(node)} 的 field 必须是字符串");
                }
                var field = fieldElement.GetString()!;
                if (!FieldPattern.IsMatch(field))
                {
                    throw new DomainException($"字段 {field} 名称非法：仅允许字母/数字/下划线，且以字母或下划线开头");
                }
                if (!fields.Add(field))
                {
                    throw new DomainException($"字段 {field} 在同一层级重复");
                }
            }

            if (node.TryGetProperty("children", out var children))
            {
                if (children.ValueKind == JsonValueKind.String)
                {
                    continue; // 动态子表单以字符串引用，交给运行时渲染器处理
                }
                if (children.ValueKind != JsonValueKind.Array)
                {
                    throw new DomainException($"字段 {FieldOf(node)} 的 children 必须是数组");
                }
                ValidateNodes(children, depth + 1, ref count, new HashSet<string>(StringComparer.Ordinal));
            }
        }
    }

    private static void ValidateKeys(JsonElement node, string path)
    {
        foreach (var property in node.EnumerateObject())
        {
            if (IsForbidden(property.Name))
            {
                throw new DomainException($"字段 {FieldOf(node)} 不允许使用 {property.Name} 属性");
            }
            if (property.Name == "props")
            {
                // 控件属性允许任意业务键（placeholder/disabled/options 等），只做禁用键扫描
                ValidateForbiddenDeep(property.Value);
                continue;
            }
            if (property.Name == "validate" || property.Name == "control" || property.Name == "info")
            {
                continue; // 声明式配置，内部不承载 DOM/脚本属性
            }
            if (!AllowedKeys.Contains(property.Name))
            {
                throw new DomainException($"字段 {FieldOf(node)} 包含未允许的键 {property.Name}");
            }
        }
    }

    private static bool IsForbidden(string key)
        => ForbiddenKeys.Contains(key) || key.StartsWith("on", StringComparison.OrdinalIgnoreCase);

    private static void ValidateForbiddenDeep(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    if (IsForbidden(property.Name))
                    {
                        throw new DomainException($"控件属性不允许使用 {property.Name}");
                    }
                    ValidateForbiddenDeep(property.Value);
                }
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    ValidateForbiddenDeep(item);
                }
                break;
        }
    }

    private static string FieldOf(JsonElement node)
        => node.TryGetProperty("field", out var field) && field.ValueKind == JsonValueKind.String
            ? field.GetString()!
            : node.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String
                ? type.GetString()!
                : "unknown";

    private static void WalkFields(JsonElement nodes, string? parent, List<FlowFormFieldVo> result)
    {
        foreach (var node in nodes.EnumerateArray())
        {
            if (node.ValueKind != JsonValueKind.Object)
            {
                continue;
            }
            var type = node.TryGetProperty("type", out var typeElement) ? typeElement.GetString() : null;
            if (node.TryGetProperty("field", out var fieldElement)
                && fieldElement.ValueKind == JsonValueKind.String)
            {
                var field = fieldElement.GetString()!;
                var path = parent is null ? field : $"{parent}.{field}";
                result.Add(new FlowFormFieldVo
                {
                    Field = field,
                    Path = path,
                    Title = node.TryGetProperty("title", out var title) && title.ValueKind == JsonValueKind.String
                        ? title.GetString()
                        : field,
                    Type = type
                });
            }
            if (node.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
            {
                WalkFields(children, node.TryGetProperty("field", out var parentField)
                    && parentField.ValueKind == JsonValueKind.String
                    ? parentField.GetString()
                    : parent, result);
            }
        }
    }

    private static void CollectFieldRules(JsonElement nodes, string? parent, Dictionary<string, FieldRule> fields)
    {
        foreach (var node in nodes.EnumerateArray())
        {
            if (node.ValueKind != JsonValueKind.Object
                || !node.TryGetProperty("field", out var fieldElement)
                || fieldElement.ValueKind != JsonValueKind.String)
            {
                continue;
            }
            var type = node.TryGetProperty("type", out var typeElement) ? typeElement.GetString() ?? "input" : "input";
            var required = false;
            if (node.TryGetProperty("validate", out var validate) && validate.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in validate.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Object
                        && item.TryGetProperty("required", out var requiredElement)
                        && requiredElement.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    {
                        required = requiredElement.GetBoolean();
                    }
                }
            }
            var field = fieldElement.GetString()!;
            fields[field] = new FieldRule(type, required);
        }
    }

    private static bool TryGetInt(JsonElement element, string name, out int value)
    {
        value = 0;
        return element.TryGetProperty(name, out var property)
               && property.ValueKind == JsonValueKind.Number
               && property.TryGetInt32(out value);
    }

    private static bool IsEmpty(object? value)
    {
        return value switch
        {
            null => true,
            string text => string.IsNullOrWhiteSpace(text),
            JsonElement element => element.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined
                || (element.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(element.GetString())),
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
                => kind is null or JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False
                   or JsonValueKind.Array
                   || value is string or int or long or decimal or double or bool or System.Collections.ICollection,
            "inputNumber" or "rate" => kind is JsonValueKind.Number || value is int or long or decimal or double,
            "slider" => kind is JsonValueKind.Number or JsonValueKind.Array
                        || value is int or long or decimal or double or System.Collections.ICollection,
            "switch" => kind is JsonValueKind.True or JsonValueKind.False || value is bool,
            "checkbox" => kind is JsonValueKind.Array || value is System.Collections.ICollection,
            // 日期/时间归一化时补了 valueFormat，提交必须是字符串（区间为字符串数组）
            "datePicker" or "timePicker"
                => kind is JsonValueKind.String or JsonValueKind.Array || value is string or System.Collections.ICollection,
            _ => true
        };
    }

    private readonly record struct FieldRule(string Type, bool Required);
}
