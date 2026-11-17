using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace RuoYi.Api.Serialization.Json;

/// <summary>
/// RuoYi JSON 序列化管线装配（docs §3.3/WP1.3）：
/// 1) 大数字（long/ulong）→ 字符串（雪花 ID 精度保护）；
/// 2) 定制日期格式（yyyy-MM-dd HH:mm:ss）；
/// 3) [Sensitive] 字段脱敏（SensitiveModifier）；
/// 4) [Translation] 字段翻译回填（TranslationEnricher，OnSerializing 钩子）。
/// 属表示层策略：仅宿主（Api）使用，基础设施层不依赖 System.Text.Json 契约细节。
/// </summary>
public static class RuoYiJsonOptions
{
    /// <summary>构建全局序列化选项（控制器/HTTP 模型绑定共用同一管线）</summary>
    public static JsonSerializerOptions Create(string dateTimeFormat = "yyyy-MM-dd HH:mm:ss")
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DictionaryKeyPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            WriteIndented = false
        };

        options.Converters.Add(new LongToStringConverter());
        options.Converters.Add(new DateTimeFormatConverter(dateTimeFormat));

        options.TypeInfoResolver = new DefaultJsonTypeInfoResolver
        {
            Modifiers =
            {
                SensitiveModifier.Apply,
                TranslationEnricher.Apply
            }
        };

        return options;
    }
}
