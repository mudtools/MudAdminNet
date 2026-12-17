using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Forms.Validation;

/// <summary>
/// 表单值规则：路径读写（含子表行号）、值归一与空值判定、JSON 文档解析、
/// 字段校验条目形状白名单（required/pattern/min/max/mode 等）。
/// </summary>
public static class WorkflowFormValueRules
{
    /// <summary>字段校验条目允许的键（词表见共享清单 validate 段）</summary>
    internal static readonly HashSet<string> ValidationKeys = new(StringComparer.Ordinal)
    {
        "required", "pattern", "min", "max", "message", "trigger", "type", "mode", "adapter"
    };

    /// <summary>字段校验 mode 白名单</summary>
    internal static readonly HashSet<string> ValidateModes = new(StringComparer.Ordinal)
    {
        "required", "notRequired", "pattern", "min", "max"
    };

    /// <summary>字段校验 type 提示白名单（async-validator 类型名）</summary>
    internal static readonly HashSet<string> ValidateTypes = new(StringComparer.Ordinal)
    {
        "string", "number", "integer", "float", "boolean", "array"
    };

    /// <summary>字段校验触发时机白名单</summary>
    internal static readonly HashSet<string> ValidateTriggers = new(StringComparer.Ordinal)
    {
        "blur", "change", "submit"
    };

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

    /// <summary>把流程变量中的 formData（JsonElement）转为可变字典，供权限处理后回写</summary>
    public static Dictionary<string, object?>? ToDataDictionary(object? formData)
    {
        if (formData is null)
        {
            return null;
        }
        if (formData is Dictionary<string, object?> dictionary)
        {
            return new Dictionary<string, object?>(
                dictionary.ToDictionary(item => item.Key, item => ConvertDataValue(item.Value)),
                StringComparer.Ordinal);
        }
        if (formData is JsonElement element && element.ValueKind == JsonValueKind.Object)
        {
            var result = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                result[property.Name] = ConvertJsonValue(property.Value);
            }
            return result;
        }
        return null;
    }

    private static object? ConvertDataValue(object? value)
        => value is JsonElement element ? ConvertJsonValue(element) : value;

    private static object? ConvertJsonValue(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().ToDictionary(
            property => property.Name, property => ConvertJsonValue(property.Value), StringComparer.Ordinal),
        JsonValueKind.Array => element.EnumerateArray().Select(ConvertJsonValue).ToList(),
        JsonValueKind.String => element.GetString(),
        JsonValueKind.Number when element.TryGetInt64(out var integer) => integer,
        JsonValueKind.Number when element.TryGetDecimal(out var number) => number,
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Null => null,
        _ => element.Clone()
    };

    internal static JsonDocument ParseDocument(string json)
    {
        if (Encoding.UTF8.GetByteCount(json) > WorkflowFormRuleValidator.MaxRuntimeJsonBytes)
        {
            throw new DomainException($"表单 JSON 超过 {WorkflowFormRuleValidator.MaxRuntimeJsonBytes / 1024 / 1024}MB 限制");
        }
        try
        {
            return JsonDocument.Parse(json);
        }
        catch (JsonException error)
        {
            throw new DomainException($"表单内容不是合法 JSON：{error.Message}");
        }
    }

    internal static IReadOnlyDictionary<string, object?>? ToObjectValues(object? value)
        => value switch
        {
            IReadOnlyDictionary<string, object?> map => map,
            IDictionary<string, object?> dictionary
                => new Dictionary<string, object?>(dictionary, StringComparer.Ordinal),
            JsonElement element when element.ValueKind == JsonValueKind.Object => element.EnumerateObject()
                .ToDictionary(property => property.Name, property => (object?)property.Value, StringComparer.Ordinal),
            _ => null
        };

    internal static IReadOnlyList<object?>? ToArrayValues(object? value)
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

    internal static bool IsEmpty(object? value)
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

    /// <summary>联动比较用的标量归一化：JsonElement/数字/布尔/字符串互认，数组对象按原始文本比较</summary>
    internal static object? NormalizeControlValue(object? value) => value switch
    {
        null => null,
        JsonElement element => element.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number when element.TryGetDecimal(out var number) => number,
            JsonValueKind.String => element.GetString(),
            _ => element.GetRawText()
        },
        int number => (decimal)number,
        long number => (decimal)number,
        decimal number => number,
        double number => (decimal)number,
        float number => (decimal)number,
        bool flag => flag,
        string text => text,
        _ => value.ToString()
    };

    /// <summary>
    /// 字段校验规则形状白名单：条目键、required/pattern/min/max 的类型与范围。
    /// 设计器 mode 写法同样接受（前端保存前归一化为对应键，JSON 直填不强制）；
    /// email/validator 等未登记 mode 一律拒绝，避免运行期与服务端口径分叉。
    /// </summary>
    internal static void ValidateValidation(JsonElement validate, string label)
    {
        if (validate.ValueKind != JsonValueKind.Array)
        {
            throw new DomainException($"字段 {label} 的 validate 必须是数组");
        }

        foreach (var entry in validate.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
            {
                throw new DomainException($"字段 {label} 的校验规则条目必须是对象");
            }
            foreach (var property in entry.EnumerateObject())
            {
                if (!ValidationKeys.Contains(property.Name))
                {
                    throw new DomainException($"字段 {label} 的校验规则条目包含未允许的键 {property.Name}");
                }
            }
            if (!entry.TryGetProperty("required", out _) && !entry.TryGetProperty("pattern", out _)
                && !entry.TryGetProperty("min", out _) && !entry.TryGetProperty("max", out _)
                && !entry.TryGetProperty("mode", out _))
            {
                throw new DomainException($"字段 {label} 的校验规则条目不能为空");
            }
            if (entry.TryGetProperty("mode", out var mode)
                && (mode.ValueKind != JsonValueKind.String || !ValidateModes.Contains(mode.GetString()!)))
            {
                throw new DomainException($"字段 {label} 的校验方式不支持：{mode}");
            }
            if (entry.TryGetProperty("required", out var required)
                && required.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                throw new DomainException($"字段 {label} 的 required 必须是布尔值");
            }
            if (entry.TryGetProperty("message", out var message)
                && (message.ValueKind != JsonValueKind.String || message.GetString()!.Length > 256))
            {
                throw new DomainException($"字段 {label} 的校验提示必须是 256 字以内的字符串");
            }
            if (entry.TryGetProperty("type", out var type)
                && (type.ValueKind != JsonValueKind.String || !ValidateTypes.Contains(type.GetString()!)))
            {
                throw new DomainException($"字段 {label} 的校验类型不支持：{type}");
            }
            if (entry.TryGetProperty("trigger", out var trigger) && !IsValidTrigger(trigger))
            {
                throw new DomainException($"字段 {label} 的校验触发方式不支持：{trigger}");
            }
            if (entry.TryGetProperty("adapter", out var adapter)
                && adapter.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                throw new DomainException($"字段 {label} 的校验器适配标记必须是布尔值");
            }
            if (entry.TryGetProperty("pattern", out var pattern))
            {
                if (pattern.ValueKind != JsonValueKind.String)
                {
                    throw new DomainException($"字段 {label} 的正则必须是字符串");
                }
                var text = pattern.GetString()!;
                if (text.Length == 0 || text.Length > WorkflowFormSchemaValidator.MaxPatternLength)
                {
                    throw new DomainException(
                        $"字段 {label} 的正则长度必须在 1~{WorkflowFormSchemaValidator.MaxPatternLength} 之间");
                }
                try
                {
                    _ = new Regex(text, RegexOptions.None,
                        TimeSpan.FromMilliseconds(WorkflowFormSchemaValidator.PatternTimeoutMs));
                }
                catch (ArgumentException)
                {
                    throw new DomainException($"字段 {label} 的正则表达式非法");
                }
            }

            var min = ReadNumber(entry, "min", label);
            var max = ReadNumber(entry, "max", label);
            if (min is { } low && max is { } high && low > high)
            {
                throw new DomainException($"字段 {label} 的校验最小值不能大于最大值");
            }
        }
    }

    internal static bool IsValidTrigger(JsonElement trigger) => trigger.ValueKind switch
    {
        JsonValueKind.String => ValidateTriggers.Contains(trigger.GetString()!),
        JsonValueKind.Array => trigger.GetArrayLength() > 0 && trigger.EnumerateArray().All(item =>
            item.ValueKind == JsonValueKind.String && ValidateTriggers.Contains(item.GetString()!)),
        _ => false
    };

    internal static decimal? ReadNumber(JsonElement entry, string name, string label)
    {
        if (!entry.TryGetProperty(name, out var element))
        {
            return null;
        }
        if (element.ValueKind != JsonValueKind.Number || !element.TryGetDecimal(out var value))
        {
            throw new DomainException($"字段 {label} 的校验 {name} 必须是数字");
        }
        return value;
    }
}
