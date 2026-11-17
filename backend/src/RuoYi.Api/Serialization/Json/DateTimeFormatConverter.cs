using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RuoYi.Api.Serialization.Json;

/// <summary>
/// 定制日期格式转换器（对应源 Jackson date 定制格式：默认 yyyy-MM-dd HH:mm:ss）。
/// 输出固定格式；读取兼容 ISO 与目标格式。
/// 可空类型使用独立的 <c>JsonConverter&lt;DateTime?&gt;</c> 实现（STJ 要求转换器与属性可空性一致）。
/// </summary>
public sealed class DateTimeFormatConverter(string format = "yyyy-MM-dd HH:mm:ss") : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert)
        => typeToConvert == typeof(DateTime) || typeToConvert == typeof(DateTime?)
           || typeToConvert == typeof(DateTimeOffset) || typeToConvert == typeof(DateTimeOffset?);

    public override JsonConverter? CreateConverter(Type typeToConvert, JsonSerializerOptions options)
        => typeToConvert switch
        {
            _ when typeToConvert == typeof(DateTime) => new DateTimeConverter(format),
            _ when typeToConvert == typeof(DateTime?) => new NullableDateTimeConverter(format),
            _ when typeToConvert == typeof(DateTimeOffset) => new DateTimeOffsetConverter(format),
            _ when typeToConvert == typeof(DateTimeOffset?) => new NullableDateTimeOffsetConverter(format),
            _ => null
        };

    private static DateTime ReadDateTime(ref Utf8JsonReader reader)
        => reader.TokenType == JsonTokenType.String
            ? DateTime.Parse(reader.GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
            : reader.GetDateTime();

    private static DateTimeOffset ReadDateTimeOffset(ref Utf8JsonReader reader)
        => reader.TokenType == JsonTokenType.String
            ? DateTimeOffset.Parse(reader.GetString()!, CultureInfo.InvariantCulture)
            : reader.GetDateTimeOffset();

    private sealed class DateTimeConverter(string format) : JsonConverter<DateTime>
    {
        public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => ReadDateTime(ref reader);

        public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options)
            => writer.WriteStringValue(value.ToString(format, CultureInfo.InvariantCulture));
    }

    private sealed class NullableDateTimeConverter(string format) : JsonConverter<DateTime?>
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
            writer.WriteStringValue(value.Value.ToString(format, CultureInfo.InvariantCulture));
        }
    }

    private sealed class DateTimeOffsetConverter(string format) : JsonConverter<DateTimeOffset>
    {
        public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => ReadDateTimeOffset(ref reader);

        public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options)
            => writer.WriteStringValue(value.ToString(format, CultureInfo.InvariantCulture));
    }

    private sealed class NullableDateTimeOffsetConverter(string format) : JsonConverter<DateTimeOffset?>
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
            writer.WriteStringValue(value.Value.ToString(format, CultureInfo.InvariantCulture));
        }
    }
}
