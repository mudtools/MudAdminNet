using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;

using RuoYi.Api.Contracts.Translation;
using RuoYi.SharedKernel.Serialization.Attributes;

namespace RuoYi.Api.Serialization.Translation;

/// <summary>
/// [Translation] 字段异步回填器（消除序列化期同步等待）：
/// 在结果写出前由 <see cref="Filters.TranslationResultFilter"/> 调用，按属性元数据 await 翻译服务并写回 Tag 字段；
/// 序列化阶段只读已回填的值，不再访问数据库/缓存，也不再依赖 AsyncLocal 作用域。
/// 遍历范围：R&lt;T&gt;/PageResult&lt;T&gt;/集合 + 同一产品程序集（RuoYi.*）内的嵌套 DTO，深度上限 6。
/// </summary>
public static class TranslationWalker
{
    private const int MaxDepth = 6;

    private static readonly ConcurrentDictionary<Type, TagBinding[]> Bindings = new();

    /// <summary>递归回填对象图中的翻译字段</summary>
    public static async Task ApplyAsync(object? value, ITranslationService service, CancellationToken ct)
        => await WalkAsync(value, service, ct, 0);

    private static async Task WalkAsync(object? value, ITranslationService service, CancellationToken ct, int depth)
    {
        if (value is null || depth > MaxDepth || IsScalar(value.GetType()))
        {
            return;
        }

        if (value is IEnumerable enumerable)
        {
            foreach (var item in enumerable)
            {
                await WalkAsync(item, service, ct, depth + 1);
            }
            return;
        }

        foreach (var binding in Bindings.GetOrAdd(value.GetType(), static type => Bind(type)))
        {
            var source = binding.Mapper.GetValue(value)?.ToString();
            if (string.IsNullOrEmpty(source))
            {
                continue;
            }

            var translated = await service.TranslateAsync(
                binding.Attribute.Type, source, binding.Attribute.DictType, ct);
            if (!string.IsNullOrEmpty(translated))
            {
                binding.Tag.SetValue(value, translated);
            }
        }

        foreach (var property in value.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!property.CanRead || property.GetIndexParameters().Length > 0 || !ShouldDescend(property.PropertyType))
            {
                continue;
            }
            await WalkAsync(property.GetValue(value), service, ct, depth + 1);
        }
    }

    /// <summary>标量/框架类型不进入遍历</summary>
    private static bool IsScalar(Type type)
        => type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal)
           || type == typeof(DateTime) || type == typeof(DateTimeOffset) || type == typeof(TimeSpan)
           || type == typeof(Guid) || type == typeof(DateOnly) || type == typeof(TimeOnly);

    /// <summary>只下钻集合与产品程序集内的 DTO，避免遍历框架对象图（也杜绝环）</summary>
    private static bool ShouldDescend(Type type)
    {
        if (IsScalar(type))
        {
            return false;
        }
        if (typeof(IEnumerable).IsAssignableFrom(type) && type != typeof(string))
        {
            return true;
        }
        var assembly = type.Assembly.GetName().Name;
        return assembly is not null && assembly.StartsWith("RuoYi.", StringComparison.Ordinal);
    }

    /// <summary>收集类型的 [Translation] 绑定（Tag 属性 ← mapper 属性）</summary>
    private static TagBinding[] Bind(Type type)
    {
        var bindings = new List<TagBinding>();
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var attribute = property.GetCustomAttributes(typeof(TranslationAttribute), true)
                .OfType<TranslationAttribute>()
                .FirstOrDefault();
            if (attribute is null)
            {
                continue;
            }

            // mapper 缺省推导：属性名去 Tag 后缀（源端约定 tag 字段名 = 源字段名 + "Tag"）
            var mapperName = string.IsNullOrEmpty(attribute.Mapper)
                ? (property.Name.EndsWith("Tag", StringComparison.Ordinal) ? property.Name[..^3] : property.Name)
                : attribute.Mapper;
            var mapper = type.GetProperty(mapperName,
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (mapper is null || mapper == property)
            {
                continue;
            }

            bindings.Add(new TagBinding(property, attribute, mapper));
        }
        return [.. bindings];
    }

    private sealed record TagBinding(PropertyInfo Tag, TranslationAttribute Attribute, PropertyInfo Mapper);
}
