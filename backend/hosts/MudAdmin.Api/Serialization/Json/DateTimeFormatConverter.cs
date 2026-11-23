using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.Api.Serialization.Json;

/// <summary>
/// 日期时间序列化契约（ISO 8601）：
/// 1) 时刻型 <see cref="DateTime"/>（Kind=Utc）→ <c>yyyy-MM-dd'T'HH:mm:ss.fff'Z'</c>；
/// 2) 浮空值（Kind=Unspecified，日历日期/未归一值）→ 无偏移 <c>yyyy-MM-dd'T'HH:mm:ss.fff</c>；
/// 3) <see cref="DateTimeOffset"/> → 保留偏移 <c>yyyy-MM-dd'T'HH:mm:ss.fffzzz</c>。
/// 入站：带偏移/Z → 归一 UTC；无偏移 → 保留浮空（不猜测服务器时区）；数字 → 按 Unix 毫秒转 UTC。
/// </summary>
public sealed class DateTimeFormatConverter : JsonConverterFactory
{
    private const string UtcPattern = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";
    private const string FloatingPattern = "yyyy-MM-dd'T'HH:mm:ss.fff";
    private const string OffsetPattern = "yyyy-MM-dd'T'HH:mm:ss.fffzzz";

    public override bool CanConvert(Type typeToConvert)
        => typeToConvert == typeof(DateTime) || typeToConvert == typeof(DateTime?)
           || typeToConvert == typeof(DateTimeOffset) || typeToConvert == typeof(DateTimeOffset?);

    public override JsonConverter? CreateConverter(Type typeToConvert, JsonSerializerOptions options)
        => typeToConvert switch
        {
            _ when typeToConvert == typeof(DateTime) => new DateTimeConverter(),
            _ when typeToConvert == typeof(DateTime?) => new NullableDateTimeConverter(),
            _ when typeToConvert == typeof(DateTimeOffset) => new DateTimeOffsetConverter(),
            _ when typeToConvert == typeof(DateTimeOffset?) => new NullableDateTimeOffsetConverter(),
            _ => null
        };

    /// <summary>按 Kind 选择输出形态：Utc 带 Z、Local 先转 UTC、Unspecified 保持浮空</summary>
    private static string Format(DateTime value)
        => value.Kind switch
        {
            DateTimeKind.Utc => value.ToString(UtcPattern, CultureInfo.InvariantCulture),
            DateTimeKind.Local => value.ToUniversalTime().ToString(UtcPattern, CultureInfo.InvariantCulture),
            _ => value.ToString(FloatingPattern, CultureInfo.InvariantCulture)
        };

    private static DateTime ReadDateTime(ref Utf8JsonReader reader)
    {
        return reader.TokenType switch
        {
            JsonTokenType.String => DateUtils.TryParseDateTime(reader.GetString())?.Value ?? default,
            // 数字：Unix 毫秒（对应源时间戳入参），换算为 UTC 时刻
            JsonTokenType.Number => DateTime.SpecifyKind(
                DateTime.UnixEpoch.AddMilliseconds(reader.GetDouble()), DateTimeKind.Utc),
            _ => reader.GetDateTime()
        };
    }

    private static DateTimeOffset ReadDateTimeOffset(ref Utf8JsonReader reader)
    {
        if (reader.TokenType == JsonTokenType.Number)
        {
            return DateTimeOffset.FromUnixTimeMilliseconds((long)reader.GetDouble());
        }

        if (reader.TokenType != JsonTokenType.String)
        {
            return reader.GetDateTimeOffset();
        }

        var text = reader.GetString();
        if (DateUtils.TryParseDateTime(text) is { } parsed)
        {
            // 无偏移按 UTC 解释（与存储基准一致）；带偏移已归一为 UTC
            return new DateTimeOffset(DateUtils.EnsureUtc(parsed.Value), TimeSpan.Zero);
        }

        return default;
    }

    private sealed class DateTimeConverter : JsonConverter<DateTime>
    {
        public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => ReadDateTime(ref reader);

        public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options)
            => writer.WriteStringValue(Format(value));
    }

    private sealed class NullableDateTimeConverter : JsonConverter<DateTime?>
    {
        public override DateTime? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => reader.TokenType == JsonTokenType.Null ? null : ReadDateTime(ref reader);

        public override void Write(Utf8JsonWriter writer, DateTime? value, JsonSerializerOptions options)
        {
            if (value is null)
            {
                writer.WriteNullValue();
                return;
            }
            writer.WriteStringValue(Format(value.Value));
        }
    }

    private sealed class DateTimeOffsetConverter : JsonConverter<DateTimeOffset>
    {
        public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => ReadDateTimeOffset(ref reader);

        public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options)
            => writer.WriteStringValue(value.ToString(OffsetPattern, CultureInfo.InvariantCulture));
    }

    private sealed class NullableDateTimeOffsetConverter : JsonConverter<DateTimeOffset?>
    {
        public override DateTimeOffset? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => reader.TokenType == JsonTokenType.Null ? null : ReadDateTimeOffset(ref reader);

        public override void Write(Utf8JsonWriter writer, DateTimeOffset? value, JsonSerializerOptions options)
        {
            if (value is null)
            {
                writer.WriteNullValue();
                return;
            }
            writer.WriteStringValue(value.Value.ToString(OffsetPattern, CultureInfo.InvariantCulture));
        }
    }
}
