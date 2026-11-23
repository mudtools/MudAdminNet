using System.Globalization;
using System.Text.Json;

namespace RuoYi.Modules.Workflow.ReadModels;

/// <summary>
/// 表单 json（flow_instance.variable / flow_form_data.data）单元格读取与格式化：
/// 导出动态列与办理留痕 diff 共用，保证同一字段在报表与留痕中展示一致。
/// </summary>
internal static class WorkflowFormDataCells
{
    /// <summary>解析 json 文本（空或非法返回 null）</summary>
    public static JsonElement? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }
        try
        {
            return JsonSerializer.Deserialize<JsonElement>(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>按字段路径（子表单为 parent.child）取值；缺失返回 null</summary>
    public static object? Read(JsonElement? root, string path)
    {
        if (root is null)
        {
            return null;
        }
        var current = root.Value;
        foreach (var key in path.Split('.'))
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(key, out current))
            {
                return null;
            }
        }
        return ToCell(current);
    }

    /// <summary>json 值 → 单元格值：标量保留原生类型，数组用顿号连接，对象取原始 json</summary>
    public static object? ToCell(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => element.GetString(),
        JsonValueKind.Number when element.TryGetInt64(out var number) => number,
        JsonValueKind.Number => element.GetDouble(),
        JsonValueKind.True => "是",
        JsonValueKind.False => "否",
        JsonValueKind.Array => string.Join("、", element.EnumerateArray().Select(ToCell)),
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        _ => element.GetRawText()
    };

    /// <summary>json 值 → 展示文本（留痕 diff 用；null 保持 null）</summary>
    public static string? Format(JsonElement element)
    {
        var value = ToCell(element);
        return value is null ? null : Convert.ToString(value, CultureInfo.InvariantCulture);
    }
}
