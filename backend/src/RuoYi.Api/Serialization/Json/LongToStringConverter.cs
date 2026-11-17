using System.Text.Json;
using System.Text.Json.Serialization;

namespace RuoYi.Api.Serialization.Json;

/// <summary>
/// 大数字转字符串转换器（对应源 Jackson 全局 bigNumber 序列化策略，docs §3.3“大数字（Long/雪花 ID）转字符串”）。
/// 避免 JS Number 精度丢失：long/ulong（及其可空）一律输出为 JSON 字符串。
/// </summary>
public sealed class LongToStringConverter : JsonConverterFactory
{
    private static readonly HashSet<Type> Supported =
    [
        typeof(long), typeof(ulong), typeof(long?), typeof(ulong?)
    ];

    public override bool CanConvert(Type typeToConvert) => Supported.Contains(typeToConvert);

    public override JsonConverter? CreateConverter(Type typeToConvert, JsonSerializerOptions options)
    {
        if (typeToConvert == typeof(long) || typeToConvert == typeof(long?))
        {
            return new LongConverter();
        }
        if (typeToConvert == typeof(ulong) || typeToConvert == typeof(ulong?))
        {
            return new ULongConverter();
        }
        return null;
    }

    private sealed class LongConverter : JsonConverter<long>
    {
        public override long Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            // 兼容字符串/数字两种入参（前端可能回传字符串）
            return reader.TokenType == JsonTokenType.String
                ? long.Parse(reader.GetString()!, System.Globalization.CultureInfo.InvariantCulture)
                : reader.GetInt64();
        }

        public override void Write(Utf8JsonWriter writer, long value, JsonSerializerOptions options)
            => writer.WriteStringValue(value.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    private sealed class ULongConverter : JsonConverter<ulong>
    {
        public override ulong Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            return reader.TokenType == JsonTokenType.String
                ? ulong.Parse(reader.GetString()!, System.Globalization.CultureInfo.InvariantCulture)
                : reader.GetUInt64();
        }

        public override void Write(Utf8JsonWriter writer, ulong value, JsonSerializerOptions options)
            => writer.WriteStringValue(value.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
}
