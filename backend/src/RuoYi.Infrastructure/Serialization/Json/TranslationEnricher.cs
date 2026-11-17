using System.Reflection;
using System.Text.Json.Serialization.Metadata;
using RuoYi.SharedKernel.Serialization.Attributes;
using RuoYi.Infrastructure.Serialization.Translation;

namespace RuoYi.Infrastructure.Serialization.Json;

/// <summary>
/// 翻译增强器（对应源 Jackson JsonValueEnhancer 的 @Translation 段）：JsonTypeInfo Modifier。
/// 利用 .NET 9+ 的 <see cref="JsonTypeInfo.OnSerializing"/> 回调，在对象写出前按 [Translation] 元数据
/// 读取 mapper 字段值 → ITranslationService 解析 → 回填 Tag 字段（与源端 字段名+Tag 契约一致）。
/// 注意：OnSerializing 为同步回调，翻译查询不命中缓存时为同步等待（PoC 决策；M2 字段级 diff 前评估 AsyncContext）。
/// </summary>
public static class TranslationEnricher
{
    private sealed record TagInfo(PropertyInfo ClrProperty, TranslationAttribute Attribute, PropertyInfo MapperProperty);

    public static void Apply(JsonTypeInfo typeInfo)
    {
        var tags = CollectTags(typeInfo.Type);
        if (tags.Count == 0)
        {
            return;
        }

        var previous = typeInfo.OnSerializing;
        typeInfo.OnSerializing = obj =>
        {
            previous?.Invoke(obj);
            var service = TranslationScope.Current;
            if (service is null)
            {
                return;
            }

            foreach (var tag in tags)
            {
                var source = tag.MapperProperty.GetValue(obj)?.ToString();
                if (string.IsNullOrEmpty(source))
                {
                    continue;
                }
                // 同步等待：查询走 IMemoryCache（30s~5min），PoC 阶段可接受
                var translated = service.TranslateAsync(tag.Attribute.Type, source, tag.Attribute.DictType)
                    .GetAwaiter()
                    .GetResult();
                if (!string.IsNullOrEmpty(translated))
                {
                    tag.ClrProperty.SetValue(obj, translated);
                }
            }
        };
    }

    private static List<TagInfo> CollectTags(Type type)
    {
        var tags = new List<TagInfo>();
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var attr = property.GetCustomAttributes(typeof(TranslationAttribute), true)
                .OfType<TranslationAttribute>()
                .FirstOrDefault();
            if (attr is null)
            {
                continue;
            }

            // mapper 缺省推导：属性名去 Tag 后缀（源端约定 tag 字段名 = 源字段名 + "Tag"）
            var mapperName = string.IsNullOrEmpty(attr.Mapper)
                ? (property.Name.EndsWith("Tag", StringComparison.Ordinal) ? property.Name[..^3] : property.Name)
                : attr.Mapper;
            var mapper = type.GetProperty(mapperName, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (mapper is null || mapper == property)
            {
                continue;
            }
            tags.Add(new TagInfo(property, attr, mapper));
        }
        return tags;
    }
}