using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

using MudAdmin.SharedKernel.Log;

namespace MudAdmin.Api.Serialization.SensitiveTerms;

/// <summary>
/// JSON 感知的敏感词改写：
/// - 输出：令牌级重写（默认编码器会把中文写成 \uXXXX，直接按字节替换不会命中），
///   非字符串令牌按原文写出，避免数字精度/日期格式漂移；
/// - 输入：JsonNode 遍历还原别名，先做写守卫（非豁免用户提交真实术语即命中）。
/// 凭证类属性名（<see cref="SensitiveFieldMasker.DefaultFields"/>）两向跳过。
/// </summary>
internal static class SensitiveTermJsonRewriter
{
    private static readonly HashSet<string> ExcludedProperties =
        new(SensitiveFieldMasker.DefaultFields, StringComparer.OrdinalIgnoreCase);

    private static readonly JsonSerializerOptions InputWriteOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>响应体令牌级改写；返回 false 表示无变化或非 JSON（调用方原样写回）。</summary>
    public static bool TryRewriteJson(ReadOnlySpan<byte> input, TermAliasMatcher matcher, out byte[] output)
    {
        output = [];
        var buffer = new ArrayBufferWriter<byte>(input.Length + 16);
        var changed = false;
        string? propertyName = null;
        var propertyDepth = -1;

        try
        {
            var reader = new Utf8JsonReader(input, new JsonReaderOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip
            });
            using var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions
            {
                Encoder = JavaScriptEncoder.Default,
                Indented = false
            });

            while (reader.Read())
            {
                switch (reader.TokenType)
                {
                    case JsonTokenType.StartObject:
                        writer.WriteStartObject();
                        break;
                    case JsonTokenType.EndObject:
                        writer.WriteEndObject();
                        break;
                    case JsonTokenType.StartArray:
                        writer.WriteStartArray();
                        break;
                    case JsonTokenType.EndArray:
                        writer.WriteEndArray();
                        break;
                    case JsonTokenType.PropertyName:
                        propertyName = reader.GetString();
                        propertyDepth = reader.CurrentDepth;
                        writer.WritePropertyName(propertyName!);
                        break;
                    case JsonTokenType.String:
                        var original = reader.GetString() ?? string.Empty;
                        var excluded = propertyName is not null
                                       && reader.CurrentDepth >= propertyDepth
                                       && ExcludedProperties.Contains(propertyName);
                        var rewritten = excluded ? original : matcher.Replace(original);
                        if (!string.Equals(original, rewritten, StringComparison.Ordinal))
                        {
                            changed = true;
                        }
                        writer.WriteStringValue(rewritten);
                        break;
                    case JsonTokenType.Number:
                        writer.WriteRawValue(reader.ValueSpan, skipInputValidation: true);
                        break;
                    case JsonTokenType.True:
                        writer.WriteBooleanValue(true);
                        break;
                    case JsonTokenType.False:
                        writer.WriteBooleanValue(false);
                        break;
                    case JsonTokenType.Null:
                        writer.WriteNullValue();
                        break;
                }
            }

            writer.Flush();
        }
        catch (JsonException)
        {
            return false;
        }

        if (!changed)
        {
            return false;
        }

        output = buffer.WrittenSpan.ToArray();
        return true;
    }

    /// <summary>
    /// 请求体还原：先按规则做写守卫，再把别名替换为真实文本。
    /// 返回 true 表示产生了新报文；<paramref name="guardHit"/> 为 true 表示非豁免用户提交了真实术语。
    /// </summary>
    public static bool TryRestoreJson(ReadOnlySpan<byte> input, TermAliasMatcher restoreMatcher,
        TermAliasMatcher guardMatcher, out byte[]? output, out bool guardHit)
    {
        output = null;
        guardHit = false;
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(input, nodeOptions: null, documentOptions: new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip
            });
        }
        catch (JsonException)
        {
            return false;
        }

        var modified = false;

        bool Walk(JsonNode? node, string? inheritedKey)
        {
            switch (node)
            {
                case JsonObject obj:
                    foreach (var key in obj.Select(static pair => pair.Key).ToArray())
                    {
                        var child = obj[key];
                        if (child is JsonValue value && value.TryGetValue<string>(out var text))
                        {
                            if (IsExcluded(key))
                            {
                                continue;
                            }
                            if (!guardMatcher.IsEmpty && guardMatcher.Contains(text))
                            {
                                return false;
                            }
                            var replaced = restoreMatcher.Replace(text);
                            if (!string.Equals(text, replaced, StringComparison.Ordinal))
                            {
                                obj[key] = replaced;
                                modified = true;
                            }
                        }
                        else if (!Walk(child, key))
                        {
                            return false;
                        }
                    }
                    return true;

                case JsonArray array:
                    for (var index = 0; index < array.Count; index++)
                    {
                        var child = array[index];
                        if (child is JsonValue value && value.TryGetValue<string>(out var text))
                        {
                            if (IsExcluded(inheritedKey))
                            {
                                continue;
                            }
                            if (!guardMatcher.IsEmpty && guardMatcher.Contains(text))
                            {
                                return false;
                            }
                            var replaced = restoreMatcher.Replace(text);
                            if (!string.Equals(text, replaced, StringComparison.Ordinal))
                            {
                                array[index] = replaced;
                                modified = true;
                            }
                        }
                        else if (!Walk(child, inheritedKey))
                        {
                            return false;
                        }
                    }
                    return true;

                default:
                    return true;
            }
        }

        if (!Walk(root, null))
        {
            guardHit = true;
            return false;
        }

        if (!modified)
        {
            return false;
        }

        output = Encoding.UTF8.GetBytes(root?.ToJsonString(InputWriteOptions) ?? "null");
        return true;
    }

    private static bool IsExcluded(string? key) => key is not null && ExcludedProperties.Contains(key);
}
