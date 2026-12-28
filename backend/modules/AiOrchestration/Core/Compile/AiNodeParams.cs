using System.Globalization;
using System.Text.Json;

namespace MudAdmin.Modules.AiOrchestration.Compile;

/// <summary>
/// 节点参数读取唯一入口：所有读取均为空安全，缺失返回 null/空。
/// <para>
/// 编译期规则、运行期节点处理器、宏执行器与重试策略都经此读取 <see cref="AiCompiledNode.Params"/>，
/// 任何类型判断/缺省口径只在此处定义，避免同一语义散落多处手工 <c>TryGetProperty</c>。
/// </para>
/// </summary>
internal static class AiNodeParams
{
    /// <summary>判断参数是否存在（含显式 null 值）。</summary>
    public static bool HasParam(AiCompiledNode node, string name)
        => node.Params is { ValueKind: JsonValueKind.Object } value && value.TryGetProperty(name, out _);

    /// <summary>读取字符串参数；缺失返回 null。</summary>
    public static string? StringParam(AiCompiledNode node, string name)
        => node.Params is { ValueKind: JsonValueKind.Object } value
            && value.TryGetProperty(name, out var property)
            && property.ValueKind == JsonValueKind.String
                ? property.GetString()
                : null;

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
