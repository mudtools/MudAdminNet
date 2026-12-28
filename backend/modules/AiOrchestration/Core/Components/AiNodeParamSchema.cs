using System.Globalization;
using System.Text.Json;

namespace MudAdmin.Modules.AiOrchestration.Components;

/// <summary>参数问题码（编译期映射到 <c>AiWorkflowCompileCodes</c>，避免按文案分流）。</summary>
public static class AiNodeParamIssueCodes
{
    /// <summary>缺少必填参数</summary>
    public const string Required = "REQUIRED";

    /// <summary>存在未声明参数</summary>
    public const string Unknown = "UNKNOWN";

    /// <summary>类型不匹配</summary>
    public const string Type = "TYPE";

    /// <summary>取值越界（enum/范围/长度/条数）</summary>
    public const string Range = "RANGE";
}

/// <summary>
/// 节点参数 JSON Schema 子集校验器：只支持组件描述符实际用到的关键字，
/// 未知关键字按「宽松」处理（不拒绝），避免把扩展中的 schema 误判为非法。
/// 支持 type / required / properties / additionalProperties（false 或对象 schema）/ enum / minimum / maximum /
/// minLength / maxLength / minItems / maxItems / items / format=longId（非负整数字符串，0 为模板未绑定占位）。
/// </summary>
public static partial class AiNodeParamSchema
{
    /// <summary>校验参数对象；返回问题列表（空 = 通过）。</summary>
    public static IReadOnlyList<AiNodeParamIssue> Validate(JsonElement? schema, JsonElement? parameters)
    {
        var issues = new List<AiNodeParamIssue>();
        if (schema is not { ValueKind: JsonValueKind.Object } document)
        {
            // 无 schema 视为不约束（仅要求 params 为对象）
            if (parameters is { ValueKind: JsonValueKind.Array or JsonValueKind.String or JsonValueKind.Number })
            {
                issues.Add(new AiNodeParamIssue(string.Empty, "params", AiNodeParamIssueCodes.Type, "params 必须是 JSON 对象"));
            }
            return issues;
        }

        // 缺失 params 视为空对象：必填约束仍然生效，避免「不写 params」绕过必填校验
        var actual = parameters is null || parameters.Value.ValueKind == JsonValueKind.Null
            ? EmptyObject()
            : parameters.Value;
        ValidateObject(document, actual, "$", issues);
        return issues;
    }

    private static JsonElement EmptyObject()
    {
        using var document = JsonDocument.Parse("{}");
        return document.RootElement.Clone();
    }

    private static void ValidateObject(JsonElement schema, JsonElement? value, string path,
        List<AiNodeParamIssue> issues)
    {
        if (value is null || value.Value.ValueKind == JsonValueKind.Null)
        {
            // required 判定由调用方按 properties.required 处理；此处只对「已提供但类型错误」报错
            return;
        }

        var actual = value.Value;
        if (!TypeMatches(schema, actual))
        {
            issues.Add(new AiNodeParamIssue(path, path, AiNodeParamIssueCodes.Type, $"参数 {path} 类型应为 {ExpectedTypeName(schema)}，实际为 {actual.ValueKind}"));
            return;
        }

        if (actual.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        var required = StringSet(schema, "required");
        foreach (var name in required)
        {
            if (!actual.TryGetProperty(name, out var child) || child.ValueKind == JsonValueKind.Null)
            {
                var childPath = $"{path}.{name}";
                issues.Add(new AiNodeParamIssue(childPath, childPath, AiNodeParamIssueCodes.Required, $"缺少必填参数 {name}"));
            }
        }

        var hasProperties = schema.TryGetProperty("properties", out var properties)
                            && properties.ValueKind == JsonValueKind.Object;
        var hasAdditionalSchema = schema.TryGetProperty("additionalProperties", out var additional)
                                  && additional.ValueKind == JsonValueKind.Object;
        var rejectUnknown = schema.TryGetProperty("additionalProperties", out var rejectFlag)
                            && rejectFlag.ValueKind == JsonValueKind.False;

        foreach (var property in actual.EnumerateObject())
        {
            var childPath = $"{path}.{property.Name}";
            if (hasProperties && properties.TryGetProperty(property.Name, out var childSchema)
                && childSchema.ValueKind == JsonValueKind.Object)
            {
                ValidateValue(childSchema, property.Value, childPath, issues);
                continue;
            }

            if (rejectUnknown)
            {
                issues.Add(new AiNodeParamIssue(childPath, childPath, AiNodeParamIssueCodes.Unknown, $"存在未声明参数 {property.Name}"));
            }
            else if (hasAdditionalSchema)
            {
                ValidateValue(additional, property.Value, childPath, issues);
            }
        }
    }

    private static void ValidateValue(JsonElement schema, JsonElement value, string path,
        List<AiNodeParamIssue> issues)
    {
        if (value.ValueKind == JsonValueKind.Null)
        {
            return;
        }

        if (!TypeMatches(schema, value))
        {
            issues.Add(new AiNodeParamIssue(path, path, AiNodeParamIssueCodes.Type, $"参数 {path} 类型应为 {ExpectedTypeName(schema)}，实际为 {value.ValueKind}"));
            return;
        }

        if (schema.TryGetProperty("enum", out var enumElement) && enumElement.ValueKind == JsonValueKind.Array)
        {
            var matched = false;
            foreach (var candidate in enumElement.EnumerateArray())
            {
                if (candidate.ValueKind == value.ValueKind && candidate.GetRawText() == value.GetRawText())
                {
                    matched = true;
                    break;
                }
            }
            if (!matched)
            {
                issues.Add(new AiNodeParamIssue(path, path, AiNodeParamIssueCodes.Range, $"参数 {path} 取值不在允许集合内"));
            }
        }

        switch (value.ValueKind)
        {
            case JsonValueKind.Number:
                if (schema.TryGetProperty("minimum", out var minimum) && minimum.TryGetDouble(out var low)
                    && value.GetDouble() < low)
                {
                    issues.Add(new AiNodeParamIssue(path, path, AiNodeParamIssueCodes.Range, $"参数 {path} 不能小于 {low}"));
                }
                if (schema.TryGetProperty("maximum", out var maximum) && maximum.TryGetDouble(out var high)
                    && value.GetDouble() > high)
                {
                    issues.Add(new AiNodeParamIssue(path, path, AiNodeParamIssueCodes.Range, $"参数 {path} 不能大于 {high}"));
                }
                break;
            case JsonValueKind.String:
                var text = value.GetString() ?? string.Empty;
                if (schema.TryGetProperty("format", out var format) && format.ValueKind == JsonValueKind.String
                    && string.Equals(format.GetString(), "longId", StringComparison.Ordinal)
                    && (!long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedId) || parsedId < 0))
                {
                    issues.Add(new AiNodeParamIssue(path, path, AiNodeParamIssueCodes.Range,
                        $"参数 {path} 必须是非负整数字符串（如 \"123\"）"));
                }
                if (schema.TryGetProperty("minLength", out var minLength) && minLength.TryGetInt32(out var min)
                    && text.Length < min)
                {
                    issues.Add(new AiNodeParamIssue(path, path, AiNodeParamIssueCodes.Range, $"参数 {path} 长度不能小于 {min}"));
                }
                if (schema.TryGetProperty("maxLength", out var maxLength) && maxLength.TryGetInt32(out var max)
                    && text.Length > max)
                {
                    issues.Add(new AiNodeParamIssue(path, path, AiNodeParamIssueCodes.Range, $"参数 {path} 长度不能大于 {max}"));
                }
                break;
            case JsonValueKind.Array:
                if (schema.TryGetProperty("minItems", out var minItems) && minItems.TryGetInt32(out var minCount)
                    && value.GetArrayLength() < minCount)
                {
                    issues.Add(new AiNodeParamIssue(path, path, AiNodeParamIssueCodes.Range,
                        $"参数 {path} 条数不能少于 {minCount}"));
                }
                if (schema.TryGetProperty("maxItems", out var maxItems) && maxItems.TryGetInt32(out var maxCount)
                    && value.GetArrayLength() > maxCount)
                {
                    issues.Add(new AiNodeParamIssue(path, path, AiNodeParamIssueCodes.Range,
                        $"参数 {path} 条数不能多于 {maxCount}"));
                }

                if (schema.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Object)
                {
                    var index = 0;
                    foreach (var item in value.EnumerateArray())
                    {
                        ValidateValue(items, item, $"{path}[{index}]", issues);
                        index++;
                    }
                }
                break;
            case JsonValueKind.Object:
                ValidateObject(schema, value, path, issues);
                break;
        }
    }

    private static bool TypeMatches(JsonElement schema, JsonElement value)
    {
        if (!schema.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String)
        {
            return true;
        }

        return type.GetString() switch
        {
            "object" => value.ValueKind == JsonValueKind.Object,
            "array" => value.ValueKind == JsonValueKind.Array,
            "string" => value.ValueKind == JsonValueKind.String,
            "number" => value.ValueKind == JsonValueKind.Number,
            "integer" => value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out _),
            "boolean" => value.ValueKind == JsonValueKind.True || value.ValueKind == JsonValueKind.False,
            "null" => value.ValueKind == JsonValueKind.Null,
            _ => true
        };
    }

    private static string ExpectedTypeName(JsonElement schema)
        => schema.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String
            ? type.GetString() ?? "object"
            : "object";

    private static HashSet<string> StringSet(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var value) || value.ValueKind != JsonValueKind.Array)
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }

        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                result.Add(item.GetString() ?? string.Empty);
            }
        }
        return result;
    }
}

/// <summary>单条参数校验问题：<paramref name="Path"/> 与 <paramref name="Field"/> 均为以 $ 开头的完整子路径（如 <c>$.modelKey</c>）。</summary>
public sealed record AiNodeParamIssue(string Path, string Field, string Code, string Message);
