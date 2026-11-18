using System.Collections.Concurrent;
using System.Reflection;

using RuoYi.SharedKernel.Excel;

namespace RuoYi.Infrastructure.Excel;

/// <summary>列映射（属性 + 标注 + 导出顺序）</summary>
internal sealed record ExcelColumn(PropertyInfo Property, ExcelColumnAttribute Attribute);

/// <summary>
/// 列映射缓存：按 Order（未设置时按声明顺序）排序，导出/导入共用同一份映射，避免反复反射。
/// </summary>
internal static class ExcelColumnMap
{
    private static readonly ConcurrentDictionary<Type, IReadOnlyList<ExcelColumn>> Cache = new();

    public static IReadOnlyList<ExcelColumn> Of<T>() => Of(typeof(T));

    public static IReadOnlyList<ExcelColumn> Of(Type type) => Cache.GetOrAdd(type, static t =>
        t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select((property, index) => new
            {
                Property = property,
                Attribute = property.GetCustomAttribute<ExcelColumnAttribute>(),
                Index = index
            })
            .Where(a => a.Attribute is not null)
            .OrderBy(a => a.Attribute!.Order)
            .ThenBy(a => a.Index)
            .Select(a => new ExcelColumn(a.Property, a.Attribute!))
            .ToList());
}
