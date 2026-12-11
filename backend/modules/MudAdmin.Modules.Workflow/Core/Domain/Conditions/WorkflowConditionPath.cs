using System.Collections;
using System.Text.Json;

namespace MudAdmin.Modules.Workflow.Domain.Conditions;

/// <summary>条件路径片段：对象成员或数组下标。</summary>
[NonPersistentDomainType]
public sealed record WorkflowConditionPathSegment(string? Member, int? Index)
{
    public static WorkflowConditionPathSegment Property(string name) => new(name, null);
    public static WorkflowConditionPathSegment Element(int index) => new(null, index);
}

/// <summary>已解析的条件路径。</summary>
[NonPersistentDomainType]
public sealed record WorkflowConditionLocation(string Root, IReadOnlyList<WorkflowConditionPathSegment> Segments)
{
    /// <summary>去掉数组下标后的 Schema 路径，用于匹配 items.amount 描述符。</summary>
    public string SchemaPath => string.Join('.', Segments.Where(segment => segment.Member is not null)
        .Select(segment => segment.Member));

    public string Reference => Root + string.Concat(Segments.Select(segment =>
        segment.Member is { } member ? "." + member : $"[{segment.Index}]"));

    public bool TryResolve(IReadOnlyDictionary<string, object?>? variables, out object? value)
    {
        value = null;
        if (variables is null || !TryRoot(variables, Root, out var current))
        {
            return false;
        }
        foreach (var segment in Segments)
        {
            if (current is null)
            {
                return false;
            }
            if (segment.Member is { } member)
            {
                if (!TryMember(current, member, out var next))
                {
                    if (IsObject(current))
                    {
                        return false;
                    }
                    if (IsArray(current) || IsScalar(current))
                    {
                        throw new DomainException($"条件路径 {Reference} 访问了非对象成员 [{member}]");
                    }
                    return false;
                }
                current = next;
                continue;
            }
            if (!TryElement(current, segment.Index!.Value, out var item))
            {
                if (IsArray(current))
                {
                    return false;
                }
                if (IsObject(current) || IsScalar(current))
                {
                    throw new DomainException($"条件路径 {Reference} 访问了非数组下标 [{segment.Index}]");
                }
                return false;
            }
            current = item;
        }
        value = current;
        return true;
    }

    private static bool TryRoot(IReadOnlyDictionary<string, object?> variables, string root, out object? value)
    {
        if (variables.TryGetValue(root, out value))
        {
            return true;
        }
        foreach (var (key, item) in variables)
        {
            if (string.Equals(key.TrimStart('#', '$'), root, StringComparison.OrdinalIgnoreCase))
            {
                value = item;
                return true;
            }
        }
        return false;
    }

    private static bool TryMember(object? current, string member, out object? value)
    {
        value = null;
        switch (current)
        {
            case JsonElement element when element.ValueKind == JsonValueKind.Object:
                if (!element.TryGetProperty(member, out var property))
                {
                    return false;
                }
                value = property;
                return true;
            case IReadOnlyDictionary<string, object?> map:
                return map.TryGetValue(member, out value);
            case IDictionary<string, object?> dictionary:
                return dictionary.TryGetValue(member, out value);
            case IDictionary dictionary:
                if (!dictionary.Contains(member))
                {
                    return false;
                }
                value = dictionary[member];
                return true;
            default:
                return false;
        }
    }

    private static bool TryElement(object? current, int index, out object? value)
    {
        value = null;
        if (index < 0)
        {
            return false;
        }
        switch (current)
        {
            case JsonElement element when element.ValueKind == JsonValueKind.Array:
                if (index >= element.GetArrayLength())
                {
                    return false;
                }
                value = element[index];
                return true;
            case IList list:
                if (index >= list.Count)
                {
                    return false;
                }
                value = list[index];
                return true;
            case IEnumerable items when items is not string and not IDictionary:
                var position = 0;
                foreach (var item in items)
                {
                    if (position++ == index)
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

    private static bool IsObject(object? value)
        => value is JsonElement { ValueKind: JsonValueKind.Object }
           || value is IDictionary or IReadOnlyDictionary<string, object?>;

    private static bool IsArray(object? value)
        => value is JsonElement { ValueKind: JsonValueKind.Array }
           || value is IEnumerable and not string and not IDictionary
              and not IReadOnlyDictionary<string, object?>;

    private static bool IsScalar(object? value)
        => value is JsonElement { ValueKind: not (JsonValueKind.Object or JsonValueKind.Array or JsonValueKind.Null or JsonValueKind.Undefined) }
           || value is string or bool or byte or sbyte or short or ushort or int or uint or long or ulong
           or float or double or decimal or DateTime or DateTimeOffset or Guid;
}

/// <summary>formData.* 与普通顶层变量路径的解析原语。</summary>
public static class WorkflowConditionPath
{
    public const string FormDataRoot = "formData";
    public const int MaxSegments = 32;
    public const int MaxLength = 256;

    private static readonly HashSet<string> ForbiddenSegments = new(StringComparer.Ordinal)
    {
        "__proto__", "constructor", "prototype"
    };

    public static WorkflowConditionLocation Parse(string? path)
        => TryParse(path, out var parsed)
            ? parsed
            : throw new DomainException($"条件路径 [{path}] 非法，仅支持对象成员与数组下标");

    public static bool TryParse(string? path, out WorkflowConditionLocation location)
    {
        location = null!;
        if (string.IsNullOrWhiteSpace(path) || path.Length > MaxLength)
        {
            return false;
        }
        var text = path.Trim();
        var position = 0;
        if (!TryIdentifier(text, ref position, out var root) || ForbiddenSegments.Contains(root))
        {
            return false;
        }
        var segments = new List<WorkflowConditionPathSegment>();
        while (position < text.Length)
        {
            if (text[position] == '.')
            {
                position++;
                if (!TryIdentifier(text, ref position, out var member) || ForbiddenSegments.Contains(member))
                {
                    return false;
                }
                segments.Add(WorkflowConditionPathSegment.Property(member));
                continue;
            }
            if (text[position] != '[')
            {
                return false;
            }
            position++;
            var start = position;
            while (position < text.Length && char.IsAsciiDigit(text[position]))
            {
                position++;
            }
            if (position == start || position >= text.Length || text[position] != ']'
                || !int.TryParse(text[start..position], out var index))
            {
                return false;
            }
            position++;
            segments.Add(WorkflowConditionPathSegment.Element(index));
        }
        if (segments.Count > MaxSegments)
        {
            return false;
        }
        location = new WorkflowConditionLocation(root, segments);
        return true;
    }

    public static bool TryParseFormData(string? path, out WorkflowConditionLocation location)
        => TryParse(path, out location) && string.Equals(location.Root, FormDataRoot, StringComparison.Ordinal)
           && location.Segments.Count > 0;

    private static bool TryIdentifier(string text, ref int position, out string identifier)
    {
        identifier = string.Empty;
        if (position >= text.Length || !(text[position] is '_' || char.IsAsciiLetter(text[position])))
        {
            return false;
        }
        var start = position++;
        while (position < text.Length && (text[position] is '_' || char.IsAsciiLetterOrDigit(text[position])))
        {
            position++;
        }
        identifier = text[start..position];
        return true;
    }
}
