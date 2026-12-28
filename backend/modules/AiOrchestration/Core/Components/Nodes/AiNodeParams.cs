using System.Globalization;
using System.Text.Json;

using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Runtime;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiOrchestration.Components.Nodes;

/// <summary>节点参数读取工具：所有读取均为空安全，缺失返回 null/空。</summary>
internal static class AiNodeParams
{
    /// <summary>读取 double 参数。</summary>
    public static double? DoubleParam(AiCompiledNode node, string name)
        => node.Params is { ValueKind: JsonValueKind.Object } value
            && value.TryGetProperty(name, out var property)
            && property.ValueKind == JsonValueKind.Number
            && property.TryGetDouble(out var parsed)
                ? parsed
                : null;

    /// <summary>读取 bool 参数（显式 false 与缺失区分）。</summary>
    public static bool? BoolParam(AiCompiledNode node, string name)
        => node.Params is { ValueKind: JsonValueKind.Object } value
            && value.TryGetProperty(name, out var property)
            && property.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? property.GetBoolean()
                : null;

    /// <summary>读取整型参数。</summary>
    public static int? IntParam(AiCompiledNode node, string name)
        => node.Params is { ValueKind: JsonValueKind.Object } value
            && value.TryGetProperty(name, out var property)
            && property.ValueKind == JsonValueKind.Number
            && property.TryGetInt32(out var parsed)
                ? parsed
                : null;

    /// <summary>读取长整型 ID 数组参数：仅接受字符串元素且大于 0（模板占位 "0" 不进入运行查询）。</summary>
    public static IReadOnlyList<long>? LongArrayParam(AiCompiledNode node, string name)
        => node.Params is { ValueKind: JsonValueKind.Object } value
            && value.TryGetProperty(name, out var property)
            && property.ValueKind == JsonValueKind.Array
                ? ReadLongArray(property)
                : null;

    /// <summary>读取字符串数组参数。</summary>
    public static IReadOnlyList<string>? StringArrayParam(AiCompiledNode node, string name)
        => node.Params is { ValueKind: JsonValueKind.Object } value
            && value.TryGetProperty(name, out var property)
            && property.ValueKind == JsonValueKind.Array
                ? ReadStringArray(property)
                : null;

    /// <summary>读取对象参数原始 JSON 文本；非对象返回 null。</summary>
    public static string? ObjectJsonParam(AiCompiledNode node, string name)
        => node.Params is { ValueKind: JsonValueKind.Object } value
            && value.TryGetProperty(name, out var property)
            && property.ValueKind == JsonValueKind.Object
                ? property.GetRawText()
                : null;

    /// <summary>读取赋值数组（Variable 节点）：每项 name/valueTemplate/type。</summary>
    public static IReadOnlyList<AiVariableAssignmentSpec>? AssignmentParam(AiCompiledNode node, string name)
        => node.Params is { ValueKind: JsonValueKind.Object } value
            && value.TryGetProperty(name, out var property)
            && property.ValueKind == JsonValueKind.Array
                ? ReadAssignments(property)
                : null;

    private static List<long> ReadLongArray(JsonElement array)
    {
        var items = new List<long>();
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String
                && long.TryParse(item.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
                && parsed > 0)
            {
                items.Add(parsed);
            }
        }

        return items;
    }

    private static List<string> ReadStringArray(JsonElement array)
    {
        var items = new List<string>();
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                items.Add(item.GetString() ?? string.Empty);
            }
        }

        return items;
    }

    private static List<AiVariableAssignmentSpec> ReadAssignments(JsonElement array)
    {
        var items = new List<AiVariableAssignmentSpec>();
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var spec = new AiVariableAssignmentSpec(
                item.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String
                    ? name.GetString() ?? string.Empty
                    : string.Empty,
                item.TryGetProperty("valueTemplate", out var template) && template.ValueKind == JsonValueKind.String
                    ? template.GetString() ?? string.Empty
                    : string.Empty,
                item.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String
                    ? type.GetString() ?? "string"
                    : "string");
            items.Add(spec);
        }

        return items;
    }
}

/// <summary>Variable 节点单条赋值声明。</summary>
internal sealed record AiVariableAssignmentSpec(string Name, string ValueTemplate, string Type);

/// <summary>JSON 值构造/解析工具（变量赋值归一化用）。</summary>
internal static class AiJsonValue
{
    /// <summary>按声明类型把渲染结果归一化为 JSON 元素。</summary>
    public static JsonElement FromTyped(string type, string rendered)
    {
        switch (type.ToLowerInvariant())
        {
            case "number":
                if (long.TryParse(rendered, out var integer))
                {
                    return JsonSerializer.SerializeToElement(integer, JsonDefaults.Web);
                }

                return JsonSerializer.SerializeToElement(double.Parse(rendered,
                    System.Globalization.CultureInfo.InvariantCulture), JsonDefaults.Web);

            case "boolean":
                return JsonSerializer.SerializeToElement(
                    bool.TryParse(rendered, out var flag) && flag, JsonDefaults.Web);

            case "json":
                return AiCanvasState.JsonElementParse(rendered);

            default:
                return JsonSerializer.SerializeToElement(rendered, JsonDefaults.Web);
        }
    }

    /// <summary>CLR 标量转 JSON 元素（sys 上下文注入用）。</summary>
    public static JsonElement FromScalar(object? value)
        => value switch
        {
            null => JsonSerializer.SerializeToElement((string?)null, JsonDefaults.Web),
            JsonElement element => element,
            _ => JsonSerializer.SerializeToElement(value, JsonDefaults.Web),
        };
}
