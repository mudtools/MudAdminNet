using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application;

// 规则器分块：路径取值/引用、骨架创建、ToDataDictionary 与值归一。
public static partial class WorkflowFormRuleValidator
{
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

    /// <summary>按路径剥离字段；数组（子表单行）不消耗路径段，逐行处理</summary>
    private static void RemoveByPath(Dictionary<string, object?> data, string path)
        => RemoveByPath(data, path.Split('.', StringSplitOptions.RemoveEmptyEntries), 0);

    private static bool RemoveByPath(object? container, string[] segments, int index)
    {
        if (index >= segments.Length)
        {
            return false;
        }
        switch (container)
        {
            case Dictionary<string, object?> map:
                if (index == segments.Length - 1)
                {
                    return map.Remove(segments[index]);
                }
                if (!map.TryGetValue(segments[index], out var child)
                    || ToMutableContainer(child) is not { } nested)
                {
                    return false;
                }
                map[segments[index]] = nested;
                return RemoveByPath(nested, segments, index + 1);
            case List<object?> rows:
                var removed = false;
                for (var row = 0; row < rows.Count; row++)
                {
                    if (ToMutableContainer(rows[row]) is not { } item)
                    {
                        continue;
                    }
                    rows[row] = item;
                    removed |= RemoveByPath(item, segments, index);
                }
                return removed;
            default:
                return false;
        }
    }

    private static void RemoveRowField(Dictionary<string, object?> data, string path, string rowPath)
        => RemoveRowField(data, path.Split('.', StringSplitOptions.RemoveEmptyEntries), 0,
            rowPath.Split('.', StringSplitOptions.RemoveEmptyEntries), 0);

    private static bool RemoveRowField(object? container, string[] segments, int segmentIndex,
        string[] rowSegments, int rowIndex)
    {
        if (segmentIndex >= segments.Length)
        {
            return false;
        }
        if (container is List<object?> rows)
        {
            if (rowIndex >= rowSegments.Length || !int.TryParse(rowSegments[rowIndex], out var index)
                || index < 0 || index >= rows.Count || ToMutableContainer(rows[index]) is not { } row)
            {
                return false;
            }
            rows[index] = row;
            return RemoveRowField(row, segments, segmentIndex, rowSegments, rowIndex + 1);
        }
        if (container is not Dictionary<string, object?> map)
        {
            return false;
        }
        if (segmentIndex == segments.Length - 1)
        {
            return map.Remove(segments[segmentIndex]);
        }
        if (!map.TryGetValue(segments[segmentIndex], out var child)
            || ToMutableContainer(child) is not { } nested)
        {
            return false;
        }
        map[segments[segmentIndex]] = nested;
        return RemoveRowField(nested, segments, segmentIndex + 1, rowSegments, rowIndex);
    }

    /// <summary>按路径从历史值覆盖；数组按行号与历史数组对齐（行级只读）</summary>
    private static void SetByPath(Dictionary<string, object?> data, IReadOnlyDictionary<string, object?>? previous,
        string path)
        => SetByPath(data, previous, path.Split('.', StringSplitOptions.RemoveEmptyEntries), 0);

    private static void SetByPath(object? container, object? previous, string[] segments, int index)
    {
        if (index >= segments.Length)
        {
            return;
        }
        var segment = segments[index];
        if (container is List<object?> rows)
        {
            var previousRows = ToArrayValues(previous);
            for (var row = 0; row < rows.Count; row++)
            {
                if (ToMutableContainer(rows[row]) is not { } item)
                {
                    continue;
                }
                rows[row] = item;
                var previousRow = previousRows is not null && row < previousRows.Count ? previousRows[row] : null;
                if (index == segments.Length - 1)
                {
                    if (item is Dictionary<string, object?> itemMap)
                    {
                        if (TryReadProperty(previousRow, segment, out var previousValue))
                        {
                            itemMap[segment] = previousValue;
                        }
                        else
                        {
                            itemMap.Remove(segment);
                        }
                    }
                }
                else
                {
                    SetByPath(item, previousRow, segments, index);
                }
            }
            return;
        }
        if (container is not Dictionary<string, object?> map)
        {
            return;
        }
        if (index == segments.Length - 1)
        {
            if (TryReadProperty(previous, segment, out var value))
            {
                map[segment] = value;
            }
            else
            {
                map.Remove(segment);
            }
            return;
        }
        object? nested;
        if (map.TryGetValue(segment, out var child) && ToMutableContainer(child) is { } mutable)
        {
            nested = mutable;
        }
        else
        {
            // 提交遗漏父容器时，只按历史结构创建空骨架，再由后续路径回填只读字段；
            // 不能整份复制历史对象，否则会把用户遗漏的可写字段一并带回。
            if (!TryReadProperty(previous, segment, out var previousChild)
                || CreateContainerSkeleton(previousChild) is not { } skeleton)
            {
                return;
            }
            nested = skeleton;
        }
        map[segment] = nested;
        TryReadProperty(previous, segment, out var historicalChild);
        SetByPath(nested, historicalChild, segments, index + 1);
    }

    private static object? CreateContainerSkeleton(object? value)
    {
        if (ToObjectValues(value) is not null)
        {
            return new Dictionary<string, object?>(StringComparer.Ordinal);
        }
        if (ToArrayValues(value) is { } rows)
        {
            // null/非法行保留位置，避免子表历史行号错位。
            return rows.Select(row => ToObjectValues(row) is not null
                ? (object?)new Dictionary<string, object?>(StringComparer.Ordinal)
                : null).ToList();
        }
        return null;
    }

    /// <summary>把 JsonElement/字典/集合转换为可写容器（字典与列表，复制一层避免修改调用方数据），其余返回 null</summary>
    private static object? ToMutableContainer(object? value)
        => value switch
        {
            IReadOnlyDictionary<string, object?> map => new Dictionary<string, object?>(map, StringComparer.Ordinal),
            IDictionary<string, object?> dictionary => new Dictionary<string, object?>(dictionary, StringComparer.Ordinal),
            JsonElement element when element.ValueKind == JsonValueKind.Object => element.EnumerateObject()
                .ToDictionary(property => property.Name, property => (object?)property.Value.Clone(),
                    StringComparer.Ordinal),
            JsonElement element when element.ValueKind == JsonValueKind.Array =>
                element.EnumerateArray().Select(item => (object?)item.Clone()).ToList(),
            System.Collections.ICollection collection when value is not string => collection.Cast<object?>().ToList(),
            _ => null
        };

    private static bool TryReadProperty(object? source, string name, out object? value)
    {
        switch (source)
        {
            case IReadOnlyDictionary<string, object?> map when map.TryGetValue(name, out var next):
                value = next;
                return true;
            case JsonElement element when element.ValueKind == JsonValueKind.Object
                                          && element.TryGetProperty(name, out var property):
                value = property;
                return true;
            default:
                value = null;
                return false;
        }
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

    private static JsonDocument ParseDocument(string json)
    {
        if (Encoding.UTF8.GetByteCount(json) > MaxRuntimeJsonBytes)
        {
            throw new DomainException($"表单 JSON 超过 {MaxRuntimeJsonBytes / 1024 / 1024}MB 限制");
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
}
