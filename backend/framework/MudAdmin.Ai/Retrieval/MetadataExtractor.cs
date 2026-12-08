using System.Text.Json;
using System.Text.RegularExpressions;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Ai.Retrieval;

/// <summary>
/// 索引期文档元数据抽取（<c>autoMetadataPrompt</c> 对译）。
/// <para>
/// 按库级 schema 构造 JSON Schema 提示词，强约束：固定键集、严格证据、枚举过滤、零幻觉。
/// 输出再按声明键与枚举二次过滤，模型多给的键一律丢弃；失败返回空字段与注记，<b>绝不抛出</b>。
/// </para>
/// </summary>
public sealed partial class MetadataExtractor(
    ISysAiModelRepository modelRepository,
    IAiChatClientProvider clientProvider,
    ILogger<MetadataExtractor> logger,
    IAiQuotaReserver? quotaReserver = null) : IAiMetadataExtractor
{
    private const int MaxPromptContentChars = 12_000;

    private static readonly Regex CombinedValueSeparators = new(@"[,，|;；、]+", RegexOptions.Compiled);

    public async Task<AiMetadataExtractionResult> ExtractAsync(AiMetadataExtractionRequest request,
        CancellationToken ct = default)
    {
        if (request.Schema.Count == 0 || string.IsNullOrWhiteSpace(request.Content))
        {
            return new AiMetadataExtractionResult(null);
        }

        var model = await modelRepository.GetDefaultAsync(AiModelTypes.Chat, ct);
        if (model is null)
        {
            Log.LogModelMissing(logger);
            return new AiMetadataExtractionResult(null, "未配置默认对话模型，已跳文档元数据抽取");
        }

        var reserved = false;
        if (quotaReserver is not null && model.DailyQuota > 0)
        {
            if (!await quotaReserver.TryReserveAsync(request.OwnerUserId, model.ModelKey, model.DailyQuota, ct))
            {
                return new AiMetadataExtractionResult(null, "模型配额不足，已跳过文档元数据抽取");
            }
            reserved = true;
        }

        try
        {
            var client = clientProvider.GetClient(AiModelRegistry.ToDescriptor(model));
            var response = await client.GetResponseAsync(
                [new ChatMessage(ChatRole.User, BuildPrompt(request.Schema, request.Content))],
                new ChatOptions { Temperature = 0f, MaxOutputTokens = 400 }, ct);
            var fields = ParseFields(response.Text, request.Schema);
            if (fields.Count == 0)
            {
                return new AiMetadataExtractionResult(null);
            }
            return new AiMetadataExtractionResult(
                JsonSerializer.Serialize(fields, JsonDefaults.Web));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            if (reserved)
            {
                await ReleaseAsync(request.OwnerUserId, model.ModelKey);
            }
            throw;
        }
        catch (Exception ex)
        {
            if (reserved)
            {
                await ReleaseAsync(request.OwnerUserId, model.ModelKey);
            }
            Log.LogExtractionFailed(logger, ex);
            return new AiMetadataExtractionResult(null, "文档元数据抽取失败，已跳过（索引继续）");
        }
    }

    private async Task ReleaseAsync(long ownerUserId, string modelKey)
    {
        if (quotaReserver is null)
        {
            return;
        }
        try
        {
            await quotaReserver.ReleaseAsync(ownerUserId, modelKey, CancellationToken.None);
        }
        catch
        {
            // 归还失败不影响索引主流程（Redis 抖动时以配额服务自身重试为准）。
        }
    }

    private static string BuildPrompt(IReadOnlyList<AiMetadataField> schema, string content)
    {
        var schemaJson = BuildSchemaJson(schema);
        var text = content.Length <= MaxPromptContentChars
            ? content
            : content[..MaxPromptContentChars];
        return $$"""
## Role: Metadata extraction expert.
## Rules:
 - Fixed Key Set: Output ONLY the keys that appear in the Schema. Never add, rename, translate, pluralize or re-case a key, and never invent an extra key even if the Content clearly carries that information. Any key that is not in the Schema MUST be omitted.
 - Strict Evidence Only: Extract a value ONLY if it is explicitly mentioned in the Content.
 - Enum Filter: For any field with an 'enum' list, the list acts as a strict filter. If no element from the list (or its direct synonym) is found in the Content, you MUST NOT extract that field.
 - No Meta-Inference: Do not infer values based on the document's nature, format, or category. If the text does not literally state the information, treat it as missing.
 - Zero-Hallucination: Never invent information or pick a "likely" value from the enum to fill a field.
 - Empty Result: If no matches are found for any field, or if the content is irrelevant, output ONLY {}.
 - Output: ONLY a valid JSON string. No Markdown, no notes.

## Schema for extraction:
{{schemaJson}}

---

## Content
{{text}}
""";
    }

    private static string BuildSchemaJson(IReadOnlyList<AiMetadataField> schema)
    {
        var properties = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var field in schema)
        {
            if (string.IsNullOrWhiteSpace(field.Key))
            {
                continue;
            }
            var property = new Dictionary<string, object>(StringComparer.Ordinal);
            if (!string.IsNullOrWhiteSpace(field.Description))
            {
                property["description"] = field.Description!;
            }
            if (field.Enum is { Count: > 0 })
            {
                property["enum"] = field.Enum;
                property["type"] = "string";
            }
            else
            {
                property["type"] = string.IsNullOrWhiteSpace(field.Type) ? "string" : field.Type!;
            }
            properties[field.Key] = property;
        }
        var schemaObject = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["additionalProperties"] = false,
        };
        return JsonSerializer.Serialize(schemaObject, JsonDefaults.Web);
    }

    /// <summary>解析并二次过滤：只保留声明键，枚举字段落入白名单之外的取值直接丢弃。</summary>
    private static Dictionary<string, object> ParseFields(string? response, IReadOnlyList<AiMetadataField> schema)
    {
        var json = ExtractJson(response);
        if (json is null)
        {
            return new Dictionary<string, object>(StringComparer.Ordinal);
        }
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return new Dictionary<string, object>(StringComparer.Ordinal);
            }
            var declared = schema.Where(field => !string.IsNullOrWhiteSpace(field.Key))
                .ToDictionary(field => field.Key, StringComparer.OrdinalIgnoreCase);
            var output = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (!declared.TryGetValue(property.Name, out var field))
                {
                    continue;
                }
                var value = NormalizeValue(property.Value, field);
                if (value is not null)
                {
                    output[field.Key] = value;
                }
            }
            return output;
        }
        catch (JsonException)
        {
            return new Dictionary<string, object>(StringComparer.Ordinal);
        }
    }

    private static object? NormalizeValue(JsonElement element, AiMetadataField field)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            var list = new List<string>();
            foreach (var item in element.EnumerateArray())
            {
                var text = Scalar(item);
                if (text is not null && EnumAllows(field, text))
                {
                    list.Add(text);
                }
            }
            return list.Count == 0 ? null : list;
        }

        var value = Scalar(element);
        if (value is null)
        {
            return null;
        }
        // 组合值按分隔符拆成多值（ `_split_combined_values`），让 contains/in 等操作符逐项生效。
        var parts = SplitCombined(value);
        if (parts.Count <= 1)
        {
            return EnumAllows(field, value) ? value : null;
        }
        var allowed = parts.Where(part => EnumAllows(field, part)).ToList();
        return allowed.Count == 0 ? null : allowed;
    }

    /// <summary>按 <c>、,|;；</c> 拆分组合值并去重；无分隔符时返回单元素。</summary>
    private static List<string> SplitCombined(string value)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in CombinedValueSeparators.Split(value))
        {
            var part = candidate.Trim();
            if (part.Length > 0 && seen.Add(part))
            {
                result.Add(part);
            }
        }
        return result.Count == 0 ? [value] : result;
    }

    private static string? Scalar(JsonElement element)
    {
        var value = element.ValueKind switch
        {
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number => element.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null,
        };
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static bool EnumAllows(AiMetadataField field, string value)
        => field.Enum is not { Count: > 0 }
           || field.Enum.Any(item => string.Equals(item.Trim(), value, StringComparison.OrdinalIgnoreCase));

    /// <summary>从回复中提取第一个完整 JSON 对象（兼容代码块包裹与前后说明文字）。</summary>
    private static string? ExtractJson(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return null;
        }
        var text = CodeFencePattern().Replace(content, string.Empty).Trim();
        var start = text.IndexOf('{');
        if (start < 0)
        {
            return null;
        }
        var depth = 0;
        var inString = false;
        var escaped = false;
        for (var i = start; i < text.Length; i++)
        {
            var ch = text[i];
            if (inString)
            {
                if (escaped)
                {
                    escaped = false;
                }
                else if (ch == '\\')
                {
                    escaped = true;
                }
                else if (ch == '"')
                {
                    inString = false;
                }
                continue;
            }
            switch (ch)
            {
                case '"':
                    inString = true;
                    break;
                case '{':
                    depth++;
                    break;
                case '}':
                    depth--;
                    if (depth == 0)
                    {
                        return text[start..(i + 1)];
                    }
                    break;
            }
        }
        return null;
    }

    [GeneratedRegex("```[a-zA-Z]*|```", RegexOptions.Compiled)]
    private static partial Regex CodeFencePattern();

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "未配置默认对话模型，已跳过文档元数据抽取")]
        public static partial void LogModelMissing(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "文档元数据抽取失败")]
        public static partial void LogExtractionFailed(ILogger logger, Exception exception);
    }
}
