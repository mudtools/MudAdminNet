using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

using MudAdmin.Api.Filters;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Api.Serialization.Json;

/// <summary>
/// MudAdmin JSON 表现层管线装配（docs/需求说明-01-系统基础设施.md）：
/// 在 <see cref="JsonDefaults.Web"/> 参数之上叠加表现层策略：
/// 1) 字典键 camelCase（仅表现层追加，基础设施 profile 不改字典键）；
/// 2) 大数字（long/ulong）→ 字符串（雪花 ID 精度保护）；
/// 3) 日期 ISO 8601 契约（时刻带 Z、浮空无偏移、DateTimeOffset 保留偏移）；
/// 4) [Sensitive] 字段脱敏（SensitiveModifier）。
/// [Translation] 回填由 <see cref="TranslationResultFilter"/> 在写出前异步完成，序列化阶段不触库。
/// </summary>
public static class MudAdminJsonOptions
{
    /// <summary>构建独立的全局序列化选项（测试与无 DI 场景使用）</summary>
    public static JsonSerializerOptions Create()
        => Apply(new JsonSerializerOptions(JsonSerializerDefaults.Web));

    /// <summary>就地应用表现层策略（MVC / HttpJson 目标 options 共用，避免逐属性手抄漂移）</summary>
    public static JsonSerializerOptions Apply(JsonSerializerOptions target)
    {
        target.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        target.DictionaryKeyPolicy = JsonNamingPolicy.CamelCase;
        target.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
        target.WriteIndented = false;

        if (!target.Converters.OfType<LongToStringConverter>().Any())
        {
            target.Converters.Add(new LongToStringConverter());
        }

        if (!target.Converters.OfType<DateTimeFormatConverter>().Any())
        {
            target.Converters.Add(new DateTimeFormatConverter());
        }

        target.TypeInfoResolver = new DefaultJsonTypeInfoResolver
        {
            Modifiers = { SensitiveModifier.Apply }
        };

        return target;
    }
}
