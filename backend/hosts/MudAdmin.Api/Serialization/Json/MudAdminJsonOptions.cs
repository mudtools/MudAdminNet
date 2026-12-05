using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace MudAdmin.Api.Serialization.Json;

/// <summary>
/// MudAdmin JSON 序列化管线装配（docs/需求说明-01-系统基础设施.md）：
/// 1) 大数字（long/ulong）→ 字符串（雪花 ID 精度保护）；
/// 2) 日期 ISO 8601 契约（时刻带 Z、浮空无偏移、DateTimeOffset 保留偏移）；
/// 3) [Sensitive] 字段脱敏（SensitiveModifier）。
/// [Translation] 回填已改由 <see cref="TranslationResultFilter"/> 在写出前异步完成，
/// 序列化阶段不再产生数据库/缓存访问。
/// 属表示层策略：仅宿主（Api）使用，基础设施层不依赖 System.Text.Json 契约细节。
/// </summary>
public static class MudAdminJsonOptions
{
    /// <summary>构建全局序列化选项（控制器/HTTP 模型绑定共用同一管线）</summary>
    public static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DictionaryKeyPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            WriteIndented = false
        };

        options.Converters.Add(new LongToStringConverter());
        options.Converters.Add(new DateTimeFormatConverter());

        options.TypeInfoResolver = new DefaultJsonTypeInfoResolver
        {
            Modifiers = { SensitiveModifier.Apply }
        };

        return options;
    }
}
