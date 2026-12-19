using System.Text.Encodings.Web;
using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiKnowledge.Domain;

/// <summary>
/// 库级文档元数据 schema 的解析与规范化。
/// <para>
/// 接受两种写法：字段数组 <c>[{key,type,description,enum}]</c>，或对象 <c>{"fields":[...]}</c>。
/// 保存前统一规范化为紧凑字段数组，避免同一语义出现多种存储形态。
/// </para>
/// </summary>
public static class AiKnowledgeMetadataSchema
{
    /// <summary>schema JSON 最大长度。</summary>
    public const int MaxSchemaLength = 8_000;

    /// <summary>文档元数据 JSON 最大长度。</summary>
    public const int MaxMetaFieldsLength = 8_000;

    private static readonly JsonSerializerOptions SerializerOptions =
        JsonDefaults.CreateWeb(options =>
        {
            // 元数据落库保留中文原文（便于人工排查），同时仍是合法 JSON。
            options.Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
        });

    /// <summary>校验并规范化 schema；空白输入返回 <c>null</c>（表示未声明，不启用抽取）。</summary>
    public static string? Normalize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }
        var trimmed = json.Trim();
        if (trimmed.Length > MaxSchemaLength)
        {
            throw new DomainException($"元数据 schema 不能超过 {MaxSchemaLength} 个字符");
        }
        var fields = Parse(trimmed);
        if (fields.Count == 0)
        {
            return null;
        }
        var normalized = JsonSerializer.Serialize(fields, SerializerOptions);
        if (normalized.Length > MaxSchemaLength)
        {
            throw new DomainException($"元数据 schema 规范化后超过 {MaxSchemaLength} 个字符");
        }
        return normalized;
    }

    /// <summary>解析已存储的 schema；非法内容按未声明处理，不影响索引与检索主链路。</summary>
    public static IReadOnlyList<AiMetadataField> Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }
        try
        {
            using var document = JsonDocument.Parse(json);
            var element = document.RootElement;
            if (element.ValueKind == JsonValueKind.Object
                && element.TryGetProperty("fields", out var fieldsElement))
            {
                element = fieldsElement;
            }
            if (element.ValueKind != JsonValueKind.Array)
            {
                return [];
            }
            var fields = new List<AiMetadataField>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in element.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }
                var key = GetString(item, "key");
                if (string.IsNullOrWhiteSpace(key) || !seen.Add(key))
                {
                    continue;
                }
                var enumValues = new List<string>();
                if (item.TryGetProperty("enum", out var enumElement) && enumElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (var value in enumElement.EnumerateArray())
                    {
                        if (value.ValueKind == JsonValueKind.String
                            && !string.IsNullOrWhiteSpace(value.GetString()))
                        {
                            enumValues.Add(value.GetString()!.Trim());
                        }
                    }
                }
                fields.Add(new AiMetadataField(key.Trim(), GetString(item, "type"),
                    GetString(item, "description"), enumValues.Count == 0 ? null : enumValues,
                    GetBool(item, "important")));
            }
            return fields;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>规范化元数据对象；只保留字符串/数组值，忽略 null 与空值。</summary>
    public static string? NormalizeMetaFields(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }
        var trimmed = json.Trim();
        if (trimmed.Length > MaxMetaFieldsLength)
        {
            trimmed = trimmed[..MaxMetaFieldsLength];
        }
        try
        {
            using var document = JsonDocument.Parse(trimmed);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }
            var output = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (property.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                {
                    continue;
                }
                output[property.Name] = property.Value.Clone();
            }
            return output.Count == 0 ? null : JsonSerializer.Serialize(output, SerializerOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>读取字符串属性并去空白；缺失或类型不符返回 <c>null</c>。</summary>
    private static string? GetString(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()?.Trim()
            : null;

    /// <summary>读取布尔属性；缺失或类型不符返回 <c>false</c>。</summary>
    private static bool GetBool(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
           && value.GetBoolean();
}
