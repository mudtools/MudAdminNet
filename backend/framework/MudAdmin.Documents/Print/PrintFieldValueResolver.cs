using MudAdmin.Api.Contracts.Documents.Print;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Documents.Print;

/// <summary>按字段映射从单据数据取值：路径缺失渲染为空串，值统一转展示文本。</summary>
internal static class PrintFieldValueResolver
{
    public static Dictionary<string, string> Resolve(DocumentRenderRequest request)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (placeholder, path) in request.FieldMapping)
        {
            if (string.IsNullOrWhiteSpace(placeholder) || placeholder.Length > PrintTemplatePath.MaxLength)
            {
                throw new ServiceException("字段映射包含非法占位符");
            }
            if (!PrintTemplatePath.IsValid(path))
            {
                throw new ServiceException($"字段映射[{placeholder}]的数据路径非法");
            }
            var key = placeholder.Trim();
            values[key] = TryReadPath(request.Data, path, out var value) ? ToText(value) : string.Empty;
        }
        return values;
    }

    /// <summary>点分路径取值（数组下标用 [n]）；语义与执行期入参映射一致</summary>
    private static bool TryReadPath(IReadOnlyDictionary<string, object?> data, string? path, out object? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        object? current = data;
        foreach (var rawSegment in path.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            var segment = rawSegment.Trim();
            var bracket = segment.IndexOf('[', StringComparison.Ordinal);
            var name = bracket >= 0 ? segment[..bracket] : segment;
            if (name.Length > 0)
            {
                if (!TryReadProperty(current, name, out current))
                {
                    return false;
                }
            }
            while (bracket >= 0 && bracket < segment.Length)
            {
                var close = segment.IndexOf(']', bracket);
                if (close < 0 || !int.TryParse(segment[(bracket + 1)..close], out var index))
                {
                    return false;
                }
                if (!TryReadIndex(current, index, out current))
                {
                    return false;
                }
                bracket = segment.IndexOf('[', close);
            }
        }

        value = current;
        return true;
    }

    private static bool TryReadProperty(object? node, string name, out object? value)
    {
        value = null;
        switch (node)
        {
            case null:
                return false;
            case IReadOnlyDictionary<string, object?> map:
                return map.TryGetValue(name, out value);
            case IDictionary<string, object?> dict:
                return dict.TryGetValue(name, out value);
            case System.Text.Json.JsonElement element when element.ValueKind == System.Text.Json.JsonValueKind.Object:
                if (element.TryGetProperty(name, out var property))
                {
                    value = property;
                    return true;
                }
                return false;
            default:
                return false;
        }
    }

    private static bool TryReadIndex(object? node, int index, out object? value)
    {
        value = null;
        switch (node)
        {
            case System.Text.Json.JsonElement element when element.ValueKind == System.Text.Json.JsonValueKind.Array:
                if (index >= 0 && index < element.GetArrayLength())
                {
                    value = element[index];
                    return true;
                }
                return false;
            case System.Collections.IList list:
                if (index >= 0 && index < list.Count)
                {
                    value = list[index];
                    return true;
                }
                return false;
            case System.Collections.IEnumerable items when node is not string:
                var i = 0;
                foreach (var item in items)
                {
                    if (i++ == index)
                    {
                        value = item;
                        return true;
                    }
                }
                return false;
            default:
                return false;
        }
    }

    public static string ToText(object? value) => value switch
    {
        null => string.Empty,
        string text => text,
        System.Text.Json.JsonElement element => element.ValueKind switch
        {
            System.Text.Json.JsonValueKind.String => element.GetString() ?? string.Empty,
            System.Text.Json.JsonValueKind.Null or System.Text.Json.JsonValueKind.Undefined => string.Empty,
            System.Text.Json.JsonValueKind.True => "是",
            System.Text.Json.JsonValueKind.False => "否",
            _ => element.ToString()
        },
        bool flag => flag ? "是" : "否",
        DateTime time => time.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture),
        IFormattable formattable => formattable.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty
    };
}
