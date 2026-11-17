using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using RuoYi.SharedKernel.Serialization.Attributes;

namespace RuoYi.Infrastructure.Serialization.Json;

/// <summary>
/// 字段脱敏转换器（对应源 Jackson JsonValueEnhancer 的 @Sensitive 处理）。
/// JsonTypeInfo Modifier 遍历属性，将带 [Sensitive] 的 string 属性替换为掩码转换器（写入时脱敏）。
/// </summary>
public static class SensitiveModifier
{
    public static void Apply(JsonTypeInfo typeInfo)
    {
        foreach (var property in typeInfo.Properties)
        {
            var attr = property.AttributeProvider?
                .GetCustomAttributes(typeof(SensitiveAttribute), false)
                .OfType<SensitiveAttribute>()
                .FirstOrDefault();
            if (attr is null || property.PropertyType != typeof(string))
            {
                continue;
            }
            property.CustomConverter = new SensitiveConverter(attr);
        }
    }
}

/// <summary>字符串脱敏转换器（写入时脱敏，读取原样）</summary>
public sealed class SensitiveConverter(SensitiveAttribute attribute) : JsonConverter<string>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => reader.GetString();

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
        => writer.WriteStringValue(SensitiveMasker.Mask(value, attribute.Type, attribute.Pattern, attribute.Replacement));
}