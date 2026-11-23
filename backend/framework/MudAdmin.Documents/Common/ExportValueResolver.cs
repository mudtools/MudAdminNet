using System.Globalization;
using System.Reflection;

using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Documents.Excel;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.Documents.Common;

/// <summary>
/// Excel/PDF 共用的导出取值逻辑：字典标签、readConverterExp、展示时区、日期格式与列宽估算。
/// 两条导出链路共用一份实现，避免字典/时区规则变更后版式与文本不一致。
/// </summary>
internal static class ExportValueResolver
{
    /// <summary>
    /// 存储为 UTC 的时刻按展示时区还原；浮空值与 [CalendarDate] 日历字段保持原样。
    /// </summary>
    public static object? ToDisplayValue(object? raw, ExcelColumn column, TimeZoneInfo displayZone)
    {
        if (raw is DateTime date
            && date.Kind != DateTimeKind.Unspecified
            && column.Property.GetCustomAttribute<CalendarDateAttribute>() is null)
        {
            return ToDisplayDate(date, displayZone);
        }

        return raw;
    }

    /// <summary>UTC 时刻 → 展示时区本地时刻</summary>
    public static DateTime ToDisplayDate(DateTime date, TimeZoneInfo displayZone)
        => TimeZoneInfo.ConvertTimeFromUtc(DateUtils.EnsureUtc(date), displayZone);

    /// <summary>值 → 文本（字典标签优先，其次 readConverterExp，最后原值）</summary>
    public static string? ResolveText(object? raw, ExcelColumn column,
        Dictionary<string, IReadOnlyDictionary<string, string>> dictMaps)
    {
        var value = raw switch
        {
            null => null,
            DateTime date => FormatDate(date, column.Attribute.DateFormat),
            _ => Convert.ToString(raw, CultureInfo.InvariantCulture)
        };

        if (value is null)
        {
            return null;
        }

        if (!string.IsNullOrEmpty(column.Attribute.DictType)
            && dictMaps.TryGetValue(column.Attribute.DictType, out var map)
            && map.TryGetValue(value, out var label)
            && !string.IsNullOrEmpty(label))
        {
            return label;
        }

        return ExcelValueFormatter.ToLabel(value, column.Attribute);
    }

    /// <summary>动态导出的时间列：UTC 转展示时区后按默认格式输出</summary>
    public static string DescribeDate(DateTime date, TimeZoneInfo displayZone)
    {
        var local = ToDisplayDate(date, displayZone);
        return local.ToString(DateUtils.DateTimePattern, CultureInfo.InvariantCulture);
    }

    /// <summary>动态导出必须声明列，否则配置错误</summary>
    public static void EnsureHeaders(IReadOnlyList<string> headers)
    {
        if (headers.Count == 0)
        {
            throw new InvalidOperationException("动态导出未声明任何列");
        }
    }

    /// <summary>动态导出单元格文本：UTC 时刻按展示时区输出，其余按 InvariantCulture</summary>
    public static string? ToDynamicText(object? raw, TimeZoneInfo displayZone)
        => raw switch
        {
            null => null,
            DateTime date when date.Kind != DateTimeKind.Unspecified => DescribeDate(date, displayZone),
            _ => Convert.ToString(raw, CultureInfo.InvariantCulture)
        };

    /// <summary>按日期格式串输出；格式非法时回退默认格式，不让单个坏配置打断整次导出</summary>
    public static string FormatDate(DateTime date, string? format)
    {
        try
        {
            return date.ToString(
                string.IsNullOrWhiteSpace(format) ? DateUtils.DateTimePattern : format,
                CultureInfo.InvariantCulture);
        }
        catch (FormatException)
        {
            return date.ToString(DateUtils.DateTimePattern, CultureInfo.InvariantCulture);
        }
    }

    /// <summary>按列收集字典类型并各取一次全量映射（dictValue → dictLabel）</summary>
    public static async Task<Dictionary<string, IReadOnlyDictionary<string, string>>> LoadDictMapsAsync(
        IReadOnlyList<ExcelColumn> columns, IDictService dictService, CancellationToken ct)
    {
        var maps = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
        foreach (var dictType in columns
                     .Select(a => a.Attribute.DictType)
                     .Where(a => !string.IsNullOrEmpty(a))
                     .Distinct(StringComparer.Ordinal))
        {
            maps[dictType!] = await dictService.GetAllDictAsync(dictType!, ct);
        }

        return maps;
    }

    /// <summary>中文按 2 个字符宽度估算列宽</summary>
    public static int DisplayWidth(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        var width = 0;
        foreach (var ch in text)
        {
            width += ch > 0x7F ? 2 : 1;
        }

        return width;
    }
}
