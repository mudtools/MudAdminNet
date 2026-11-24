using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

using MudAdmin.SharedKernel.Log;

namespace MudAdmin.Api.Serialization.SensitiveTerms;

/// <summary>
/// JSON 感知的敏感词改写：
/// - 输出：令牌级重写（默认编码器会把中文写成 \uXXXX，直接按字节替换不会命中），
///   非字符串令牌按原文写出，避免数字精度/日期格式漂移；
/// - 输入：令牌级遍历还原别名，先做写守卫（非豁免用户提交真实术语即命中）。
/// 凭证类属性名（<see cref="SensitiveFieldMasker.DefaultFields"/>）两向跳过。
/// </summary>
internal static class SensitiveTermJsonRewriter
{
    private static readonly HashSet<string> ExcludedProperties =
        new(SensitiveFieldMasker.DefaultFields, StringComparer.OrdinalIgnoreCase);

    private const int MaxOutputBytes = 2 * 1024 * 1024;

    /// <summary>响应体令牌级改写；返回 false 表示无变化或非 JSON（调用方原样写回）。</summary>
    public static bool TryRewriteJson(ReadOnlySpan<byte> input, TermAliasMatcher matcher, out byte[] output)
        => TryRewriteJson(input, matcher, MaxOutputBytes, out output, out _);

    public static bool TryRewriteJson(ReadOnlySpan<byte> input, TermAliasMatcher matcher, int maxOutputBytes,
        out byte[] output, out bool outputTooLarge)
    {
        output = [];
        outputTooLarge = false;
        var buffer = new ArrayBufferWriter<byte>(input.Length + 16);
        var changed = false;
        var containerExclusion = new Stack<bool>();
        bool? pendingExclusion = null;

        bool IsExcluded() => pendingExclusion ?? (containerExclusion.Count > 0 && containerExclusion.Peek());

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
                    case JsonTokenType.StartArray:
                        containerExclusion.Push(IsExcluded());
                        pendingExclusion = null;
                        if (reader.TokenType == JsonTokenType.StartObject)
                        {
                            writer.WriteStartObject();
                        }
                        else
                        {
                            writer.WriteStartArray();
                        }
                        break;
                    case JsonTokenType.EndObject:
                    case JsonTokenType.EndArray:
                        containerExclusion.Pop();
                        if (reader.TokenType == JsonTokenType.EndObject)
                        {
                            writer.WriteEndObject();
                        }
                        else
                        {
                            writer.WriteEndArray();
                        }
                        break;
                    case JsonTokenType.PropertyName:
                        var name = reader.GetString() ?? string.Empty;
                        pendingExclusion = IsExcluded() || ExcludedProperties.Contains(name);
                        writer.WritePropertyName(name);
                        break;
                    case JsonTokenType.String:
                        var original = reader.GetString() ?? string.Empty;
                        var excluded = IsExcluded();
                        pendingExclusion = null;
                        var rewritten = original;
                        if (!excluded && !matcher.TryReplace(original, maxOutputBytes, out rewritten))
                        {
                            outputTooLarge = true;
                            return false;
                        }
                        var stringChanged = !string.Equals(original, rewritten, StringComparison.Ordinal);
                        writer.WriteStringValue(rewritten);
                        if ((changed || stringChanged) && buffer.WrittenCount > maxOutputBytes)
                        {
                            outputTooLarge = true;
                            return false;
                        }
                        changed |= stringChanged;
                        break;
                    case JsonTokenType.Number:
                        pendingExclusion = null;
                        writer.WriteRawValue(reader.ValueSpan, skipInputValidation: true);
                        break;
                    case JsonTokenType.True:
                        pendingExclusion = null;
                        writer.WriteBooleanValue(true);
                        break;
                    case JsonTokenType.False:
                        pendingExclusion = null;
                        writer.WriteBooleanValue(false);
                        break;
                    case JsonTokenType.Null:
                        pendingExclusion = null;
                        writer.WriteNullValue();
                        break;
                }
            }

            writer.Flush();
            if (changed && buffer.WrittenCount > maxOutputBytes)
            {
                outputTooLarge = true;
                return false;
            }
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
        var restorePossible = !restoreMatcher.IsEmpty && restoreMatcher.MayMatch(input);
        var guardPossible = !guardMatcher.IsEmpty && guardMatcher.MayMatch(input);
        if (!restorePossible && !guardPossible)
        {
            return false;
        }

        var buffer = new ArrayBufferWriter<byte>(input.Length + 16);
        var changed = false;
        var containerExclusion = new Stack<bool>();
        bool? pendingExclusion = null;

        bool IsExcluded() => pendingExclusion ?? (containerExclusion.Count > 0 && containerExclusion.Peek());

        try
        {
            var reader = new Utf8JsonReader(input, new JsonReaderOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip
            });
            using var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions
            {
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                Indented = false
            });

            while (reader.Read())
            {
                switch (reader.TokenType)
                {
                    case JsonTokenType.StartObject:
                    case JsonTokenType.StartArray:
                        containerExclusion.Push(IsExcluded());
                        pendingExclusion = null;
                        if (reader.TokenType == JsonTokenType.StartObject)
                        {
                            writer.WriteStartObject();
                        }
                        else
                        {
                            writer.WriteStartArray();
                        }
                        break;
                    case JsonTokenType.EndObject:
                    case JsonTokenType.EndArray:
                        containerExclusion.Pop();
                        if (reader.TokenType == JsonTokenType.EndObject)
                        {
                            writer.WriteEndObject();
                        }
                        else
                        {
                            writer.WriteEndArray();
                        }
                        break;
                    case JsonTokenType.PropertyName:
                        var name = reader.GetString() ?? string.Empty;
                        pendingExclusion = IsExcluded() || ExcludedProperties.Contains(name);
                        writer.WritePropertyName(name);
                        break;
                    case JsonTokenType.String:
                        var original = reader.GetString() ?? string.Empty;
                        var excluded = IsExcluded();
                        pendingExclusion = null;
                        var rewritten = original;
                        if (!excluded)
                        {
                            if (guardPossible && guardMatcher.Contains(original))
                            {
                                guardHit = true;
                                return false;
                            }

                            if (restorePossible)
                            {
                                restoreMatcher.TryReplace(original, int.MaxValue, out rewritten);
                            }
                        }

                        writer.WriteStringValue(rewritten);
                        changed |= !string.Equals(original, rewritten, StringComparison.Ordinal);
                        break;
                    case JsonTokenType.Number:
                        pendingExclusion = null;
                        writer.WriteRawValue(reader.ValueSpan, skipInputValidation: true);
                        break;
                    case JsonTokenType.True:
                        pendingExclusion = null;
                        writer.WriteBooleanValue(true);
                        break;
                    case JsonTokenType.False:
                        pendingExclusion = null;
                        writer.WriteBooleanValue(false);
                        break;
                    case JsonTokenType.Null:
                        pendingExclusion = null;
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

    private static bool IsExcluded(string? key) => key is not null && ExcludedProperties.Contains(key);
}
