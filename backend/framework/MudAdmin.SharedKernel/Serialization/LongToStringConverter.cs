using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MudAdmin.SharedKernel.Serialization;

/// <summary>
/// 大数字转字符串转换器（对应源 Jackson 全局 bigNumber 序列化策略，docs/需求说明-01-系统基础设施.md“大数字（Long/雪花 ID）转字符串”）。
/// 避免 JS Number 精度丢失：long/ulong（及其可空）一律输出为 JSON 字符串。
/// 注意：可空类型必须使用 <c>JsonConverter&lt;long?&gt;</c> 等实现，否则 STJ 会在运行期判定
/// “converter handles Int64 but is asked to convert Nullable&lt;Int64&gt;” 而抛错。
/// 表现层管线全局注册；契约层也可通过 <c>[JsonConverter]</c> 精确标注单个属性（如 SSE 的 messageId）。
/// </summary>
public sealed class LongToStringConverter : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert)
        => typeToConvert == typeof(long) || typeToConvert == typeof(long?)
           || typeToConvert == typeof(ulong) || typeToConvert == typeof(ulong?);

    public override JsonConverter? CreateConverter(Type typeToConvert, JsonSerializerOptions options)
        => typeToConvert switch
        {
            _ when typeToConvert == typeof(long) => new LongConverter(),
            _ when typeToConvert == typeof(long?) => new NullableLongConverter(),
            _ when typeToConvert == typeof(ulong) => new ULongConverter(),
            _ when typeToConvert == typeof(ulong?) => new NullableULongConverter(),
            _ => null
        };

    private static long ReadLong(ref Utf8JsonReader reader)
        => reader.TokenType == JsonTokenType.String
            ? long.Parse(reader.GetString()!, CultureInfo.InvariantCulture)
            : reader.GetInt64();

    private static ulong ReadULong(ref Utf8JsonReader reader)
        => reader.TokenType == JsonTokenType.String
            ? ulong.Parse(reader.GetString()!, CultureInfo.InvariantCulture)
            : reader.GetUInt64();

    private static void WriteNullable<T>(Utf8JsonWriter writer, T? value) where T : struct, IFormattable
    {
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }

        writer.WriteStringValue(value.Value.ToString(null, CultureInfo.InvariantCulture));
    }

    private sealed class LongConverter : JsonConverter<long>
    {
        public override long Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => ReadLong(ref reader);

        public override void Write(Utf8JsonWriter writer, long value, JsonSerializerOptions options)
            => writer.WriteStringValue(value.ToString(CultureInfo.InvariantCulture));
    }

    private sealed class NullableLongConverter : JsonConverter<long?>
    {
        public override long? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => reader.TokenType == JsonTokenType.Null ? null : ReadLong(ref reader);

        public override void Write(Utf8JsonWriter writer, long? value, JsonSerializerOptions options)
            => WriteNullable(writer, value);
    }

    private sealed class ULongConverter : JsonConverter<ulong>
    {
        public override ulong Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => ReadULong(ref reader);

        public override void Write(Utf8JsonWriter writer, ulong value, JsonSerializerOptions options)
            => writer.WriteStringValue(value.ToString(CultureInfo.InvariantCulture));
    }

    private sealed class NullableULongConverter : JsonConverter<ulong?>
    {
        public override ulong? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => reader.TokenType == JsonTokenType.Null ? null : ReadULong(ref reader);

        public override void Write(Utf8JsonWriter writer, ulong? value, JsonSerializerOptions options)
            => WriteNullable(writer, value);
    }
}
