using System.Text.Json;
using System.Text.Json.Serialization;

namespace RuoYi.Infrastructure.Serialization.Json;

/// <summary>
/// 定制日期格式转换器（对应源 Jackson date 定制格式：默认 yyyy-MM-dd HH:mm:ss）。
/// 输出固定格式；读取兼容 ISO 与目标格式。
/// </summary>
public sealed class DateTimeFormatConverter(string format = "yyyy-MM-dd HH:mm:ss") : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert)
        => typeToConvert == typeof(DateTime) || typeToConvert == typeof(DateTime?)
           || typeToConvert == typeof(DateTimeOffset) || typeToConvert == typeof(DateTimeOffset?);

    public override JsonConverter? CreateConverter(Type typeToConvert, JsonSerializerOptions options)
    {
        return typeToConvert == typeof(DateTime) || typeToConvert == typeof(DateTime?)
            ? new DateTimeConverter(format)
            : new DateTimeOffsetConverter(format);
    }

    private sealed class DateTimeConverter(string format) : JsonConverter<DateTime>
    {
        public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => reader.TokenType == JsonTokenType.String
                ? DateTime.Parse(reader.GetString()!, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind)
                : reader.GetDateTime();

        public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options)
            => writer.WriteStringValue(value.ToString(format, System.Globalization.CultureInfo.InvariantCulture));
    }

    private sealed class DateTimeOffsetConverter(string format) : JsonConverter<DateTimeOffset>
    {
        public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => reader.TokenType == JsonTokenType.String
                ? DateTimeOffset.Parse(reader.GetString()!, System.Globalization.CultureInfo.InvariantCulture)
                : reader.GetDateTimeOffset();

        public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options)
            => writer.WriteStringValue(value.ToString(format, System.Globalization.CultureInfo.InvariantCulture));
    }
}