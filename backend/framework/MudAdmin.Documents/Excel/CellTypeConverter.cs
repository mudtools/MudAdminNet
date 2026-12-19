using System.Globalization;

namespace MudAdmin.Documents.Excel;

/// <summary>
/// 单元格文本 → 目标属性类型的转换策略表：17 种「按不变区域解析」的类型集中登记，统一 InvariantCulture。
/// bool（是/否、1/0）与 enum（名称/数值、忽略大小写）语义特殊，不入表，由 ExcelImporter.TryConvert 特判。
/// </summary>
internal static class CellTypeConverter
{
    /// <summary>类型 → 解析函数；解析失败抛 <see cref="FormatException"/> / <see cref="OverflowException"/>，由调用方收口为用户文案。</summary>
    public static IReadOnlyDictionary<Type, Func<string, object>> Converters { get; } =
        new Dictionary<Type, Func<string, object>>
        {
            [typeof(string)] = value => value,
            [typeof(DateTime)] = value => DateTime.Parse(value, CultureInfo.InvariantCulture),
            [typeof(DateOnly)] = value => DateOnly.Parse(value, CultureInfo.InvariantCulture),
            [typeof(TimeOnly)] = value => TimeOnly.Parse(value, CultureInfo.InvariantCulture),
            [typeof(TimeSpan)] = value => TimeSpan.Parse(value, CultureInfo.InvariantCulture),
            [typeof(Guid)] = value => Guid.Parse(value),
            [typeof(int)] = value => int.Parse(value, CultureInfo.InvariantCulture),
            [typeof(uint)] = value => uint.Parse(value, CultureInfo.InvariantCulture),
            [typeof(long)] = value => long.Parse(value, CultureInfo.InvariantCulture),
            [typeof(ulong)] = value => ulong.Parse(value, CultureInfo.InvariantCulture),
            [typeof(short)] = value => short.Parse(value, CultureInfo.InvariantCulture),
            [typeof(ushort)] = value => ushort.Parse(value, CultureInfo.InvariantCulture),
            [typeof(byte)] = value => byte.Parse(value, CultureInfo.InvariantCulture),
            [typeof(sbyte)] = value => sbyte.Parse(value, CultureInfo.InvariantCulture),
            [typeof(decimal)] = value => decimal.Parse(value, CultureInfo.InvariantCulture),
            [typeof(double)] = value => double.Parse(value, CultureInfo.InvariantCulture),
            [typeof(float)] = value => float.Parse(value, CultureInfo.InvariantCulture),
        };
}
