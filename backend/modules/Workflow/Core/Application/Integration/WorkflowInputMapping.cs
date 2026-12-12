using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.Workflow.Application.Integration;

/// <summary>
/// 触发器入参映射与模板渲染（Webhook / 事件 / 定时共用）。
/// 模板语法：<c>{{path}}</c>，path 以点分路径取值（如 <c>payload.orderNo</c> / <c>headers.X-Tenant</c> / <c>nonce</c>）；
/// 单 token 模板保留原始类型（数字/布尔/对象），混合文本按字符串拼接。
/// 映射配置为 JSON 对象 <c>{"目标变量":"{{payload.orderNo}}"}</c>，目标值为字面量时原样写入。
/// </summary>
public static partial class WorkflowInputMapping
{
    private static readonly JsonSerializerOptions JsonOptions = JsonDefaults.Web;

    /// <summary>解析 JSON 对象为可路径访问的字典（非对象/非法 JSON 返回 null）</summary>
    public static Dictionary<string, object?>? ParseJsonObject(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            return ToObject(document.RootElement) as Dictionary<string, object?>;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>按映射配置构造目标变量；配置为空返回空字典</summary>
    public static Dictionary<string, object?> Build(string? mappingJson, IReadOnlyDictionary<string, object?> context)
    {
        var result = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(mappingJson))
        {
            return result;
        }

        Dictionary<string, object?>? mapping;
        try
        {
            using var document = JsonDocument.Parse(mappingJson);
            mapping = ToObject(document.RootElement) as Dictionary<string, object?>;
        }
        catch (JsonException)
        {
            throw new DomainException("触发器入参映射不是合法 JSON");
        }

        if (mapping is null)
        {
            throw new DomainException("触发器入参映射必须是 JSON 对象");
        }

        foreach (var (key, value) in mapping)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                continue;
            }
            result[key.Trim()] = value is string template ? ResolveValue(template, context) : value;
        }
        return result;
    }

    /// <summary>渲染幂等键：模板为空/解析为空时回落到调用方给出的默认键</summary>
    public static string RenderDedupeKey(string? template, IReadOnlyDictionary<string, object?> context, string fallback)
    {
        if (string.IsNullOrWhiteSpace(template))
        {
            return fallback;
        }

        var rendered = RenderText(template, context, fallback);
        return string.IsNullOrWhiteSpace(rendered) ? fallback : Truncate(rendered, 200);
    }

    /// <summary>渲染文本模板（缺失路径按空串）</summary>
    public static string RenderText(string? template, IReadOnlyDictionary<string, object?> context, string empty = "")
    {
        if (string.IsNullOrEmpty(template))
        {
            return empty;
        }

        var buffer = new StringBuilder(template.Length + 16);
        var last = 0;
        foreach (Match match in TokenRegex().Matches(template))
        {
            buffer.Append(template, last, match.Index - last);
            buffer.Append(ToText(Lookup(context, match.Groups[1].Value.Trim())));
            last = match.Index + match.Length;
        }
        buffer.Append(template, last, template.Length - last);
        return buffer.ToString();
    }

    /// <summary>取模板值：单 token 保留原始类型，其余按文本渲染</summary>
    public static object? ResolveValue(string? template, IReadOnlyDictionary<string, object?> context)
    {
        if (string.IsNullOrEmpty(template))
        {
            return null;
        }

        var whole = WholeTokenRegex().Match(template);
        return whole.Success ? Lookup(context, whole.Groups[1].Value.Trim()) : RenderText(template, context);
    }

    /// <summary>构造过滤器变量：负载顶层标量 + 上下文内置项（与流程条件 DSL 共用求值器）</summary>
    public static Dictionary<string, object?> BuildFilterVariables(IReadOnlyDictionary<string, object?> context)
    {
        var variables = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        if (context.TryGetValue(PayloadKey, out var payload) && payload is Dictionary<string, object?> root)
        {
            foreach (var (key, value) in root)
            {
                variables[key] = value;
            }
        }
        foreach (var (key, value) in context)
        {
            variables[key] = value;
        }
        return variables;
    }

    /// <summary>负载字典在上下文中的键</summary>
    public const string PayloadKey = "payload";

    /// <summary>请求头字典在上下文中的键</summary>
    public const string HeadersKey = "headers";

    private static object? Lookup(IReadOnlyDictionary<string, object?> context, string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        var segments = path.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (segments.Length == 0)
        {
            return null;
        }

        // 根键先查上下文；未命中再回落到 payload 顶层（允许 {{orderNo}} 简写）
        object? current;
        var start = 0;
        if (Find(context, segments[0], out var rootValue))
        {
            current = rootValue;
            start = 1;
        }
        else if (context.TryGetValue(PayloadKey, out var payload) && payload is Dictionary<string, object?> root
                                                                    && Find(root, segments[0], out var payloadValue))
        {
            current = payloadValue;
            start = 1;
        }
        else
        {
            return null;
        }

        for (var index = start; index < segments.Length; index++)
        {
            current = Step(current, segments[index]);
            if (current is null)
            {
                return null;
            }
        }
        return current;
    }

    private static bool Find(IReadOnlyDictionary<string, object?> source, string key, out object? value)
    {
        foreach (var (itemKey, itemValue) in source)
        {
            if (string.Equals(itemKey, key, StringComparison.OrdinalIgnoreCase))
            {
                value = itemValue;
                return true;
            }
        }
        value = null;
        return false;
    }

    private static object? Step(object? current, string segment)
    {
        switch (current)
        {
            case Dictionary<string, object?> map:
                return Find(map, segment, out var value) ? value : null;
            case IList<object?> list when int.TryParse(segment, NumberStyles.Integer, CultureInfo.InvariantCulture,
                out var index):
                return index >= 0 && index < list.Count ? list[index] : null;
            case JsonElement element:
                return Step(ToObject(element), segment);
            default:
                return null;
        }
    }

    private static object? ToObject(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                var map = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                foreach (var property in element.EnumerateObject())
                {
                    map[property.Name] = ToObject(property.Value);
                }
                return map;
            case JsonValueKind.Array:
                return element.EnumerateArray().Select(ToObject).ToList();
            case JsonValueKind.String:
                return element.GetString();
            case JsonValueKind.Number:
                // 分支各自返回，避免 long/double 的公共类型把整数提升成 double（大整数会丢精度）
                if (element.TryGetInt64(out var number))
                {
                    return number;
                }
                return element.GetDouble();
            case JsonValueKind.True:
                return true;
            case JsonValueKind.False:
                return false;
            default:
                return null;
        }
    }

    private static string ToText(object? value) => value switch
    {
        null => string.Empty,
        string text => text,
        bool flag => flag ? "true" : "false",
        double number => number.ToString("G17", CultureInfo.InvariantCulture),
        float number => number.ToString("G9", CultureInfo.InvariantCulture),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => JsonSerializer.Serialize(value, JsonOptions)
    };

    private static string Truncate(string text, int max)
        => text.Length <= max ? text : text[..max];

    [GeneratedRegex(@"\{\{\s*([\w\.\-]+)\s*\}\}")]
    private static partial Regex TokenRegex();

    [GeneratedRegex(@"^\s*\{\{\s*([\w\.\-]+)\s*\}\}\s*$")]
    private static partial Regex WholeTokenRegex();
}
