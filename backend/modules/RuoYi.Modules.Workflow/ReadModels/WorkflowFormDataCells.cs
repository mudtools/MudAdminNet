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

    /// <summary>
    /// 按字段路径（子表单为 parent.child）取值；缺失返回 null。
    /// 子表单字段按行收集后用顿号连接（与数组单元格口径一致）。
    /// </summary>
    public static object? Read(JsonElement? root, string path)
    {
        if (root is null)
        {
            return null;
        }
        var values = new List<JsonElement>();
        CollectPath(root.Value, path.Split('.'), 0, values);
        return values.Count switch
        {
            0 => null,
            1 => ToCell(values[0]),
            _ => string.Join("、", values.Select(ToCell))
        };
    }

    private static void CollectPath(JsonElement current, string[] segments, int index, List<JsonElement> values)
    {
        if (index >= segments.Length)
        {
            values.Add(current);
            return;
        }
        if (current.ValueKind == JsonValueKind.Object)
        {
            if (current.TryGetProperty(segments[index], out var child))
            {
                CollectPath(child, segments, index + 1, values);
            }
            return;
        }
        if (current.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in current.EnumerateArray())
            {
                CollectPath(item, segments, index, values);
            }
        }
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
        // 附件引用对象（{ossId,name,url}）按文件名展示，避免报表/导出出现整段 JSON
        JsonValueKind.Object when element.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String
            => name.GetString(),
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
