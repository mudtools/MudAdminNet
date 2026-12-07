using System.Text.Encodings.Web;
using System.Text.Json;

using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Infrastructure.Install;

/// <summary>
/// 安装向导写部署配置的纯函数内核（与文件 IO 分离，便于单测）：
/// 只覆盖安装过程真正决定的节（FreeSql/Redis），其余键（运维手工添加）原样保留；
/// 现有文件不是合法 JSON 时拒绝写入，避免静默吞掉人工配置。
/// </summary>
internal static class InstallConfigWriter
{
    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        // 中文直接输出，不做 \uXXXX 转义（仅写本地文件，无 HTML 注入风险）
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>
    /// 合并：读现有 JSON（可空）→ 用 <paramref name="overrides"/> 覆盖同名节 → 序列化。
    /// </summary>
    /// <exception cref="ServiceException">现有内容不是合法 JSON（含无法解析的注释/结构）</exception>
    public static string Merge(string? existingJson, IReadOnlyDictionary<string, object?> overrides)
    {
        var merged = ReadExisting(existingJson);
        foreach (var (key, value) in overrides)
        {
            // 大小写不敏感地覆盖同名节（appsettings 读取本身大小写不敏感）
            var existingKey = merged.Keys.FirstOrDefault(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
            var mergedValue = existingKey is not null ? DeepMerge(merged[existingKey], value) : value;
            if (existingKey is not null)
            {
                merged.Remove(existingKey);
            }

            merged[key] = mergedValue;
        }

        return JsonSerializer.Serialize(merged, WriteOptions);
    }

    /// <summary>
    /// 递归合并对象节点：同名键以 <paramref name="overrideValue"/> 为准，其余键保留。
    /// 目的：安装向导只改连接串，不能把运维在同一节里加的调优键（如 Redis:MonitorScanMaxKeys）一并抹掉。
    /// </summary>
    private static object? DeepMerge(object? existing, object? overrideValue)
    {
        var existingMap = AsMap(existing);
        var overrideMap = AsMap(overrideValue);
        if (existingMap is null || overrideMap is null)
        {
            return overrideValue;
        }

        foreach (var (key, value) in overrideMap)
        {
            var existingKey = existingMap.Keys.FirstOrDefault(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
            var mergedValue = existingKey is not null ? DeepMerge(existingMap[existingKey], value) : value;
            if (existingKey is not null)
            {
                existingMap.Remove(existingKey);
            }

            existingMap[key] = mergedValue;
        }

        return existingMap;
    }

    /// <summary>把 JSON 对象节点（反序列化产物为 JsonElement）规整成可变字典；非对象返回 null</summary>
    private static Dictionary<string, object?>? AsMap(object? value)
    {
        switch (value)
        {
            case Dictionary<string, object?> map:
                return new Dictionary<string, object?>(map, StringComparer.OrdinalIgnoreCase);
            case JsonElement { ValueKind: JsonValueKind.Object } element:
                return element.EnumerateObject()
                    .ToDictionary(property => property.Name, property => (object?)property.Value,
                        StringComparer.OrdinalIgnoreCase);
            default:
                return null;
        }
    }

    /// <summary>解析现有配置（空内容返回空字典）</summary>
    public static Dictionary<string, object?> ReadExisting(string? existingJson)
    {
        if (string.IsNullOrWhiteSpace(existingJson))
        {
            return new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        }

        try
        {
            var existing = JsonSerializer.Deserialize<Dictionary<string, object?>>(existingJson, ReadOptions);
            return new Dictionary<string, object?>(existing ?? new Dictionary<string, object?>(),
                StringComparer.OrdinalIgnoreCase);
        }
        catch (JsonException ex)
        {
            throw new ServiceException(
                "部署配置文件 appsettings.Install.json 不是合法 JSON（可能含注释或手工编辑错误），" +
                "为避免覆盖人工配置已中止写入，请修正或删除该文件后重试", ex);
        }
    }
}
