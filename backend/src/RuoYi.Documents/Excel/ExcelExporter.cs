using System.Globalization;
using System.Reflection;

using Microsoft.Extensions.Options;

using NPOI.SS.UserModel;
using NPOI.SS.Util;
using NPOI.XSSF.UserModel;

using RuoYi.Api.Contracts.Dictionaries;
using RuoYi.Api.Contracts.Excel;
using RuoYi.SharedKernel.Attributes;
using RuoYi.SharedKernel.Excel;
using RuoYi.SharedKernel.Exceptions;
using RuoYi.SharedKernel.Options;
using RuoYi.SharedKernel.Utils;

namespace RuoYi.Infrastructure.Excel;

/// <summary>
/// NPOI 导出实现（对应源 ExcelBuilder 的写出链路）：
/// 表头加粗填色 + 冻结首行 + 自动筛选 + 列宽自适应；字典列按字典类型批量解析后转标签，
/// readConverterExp 走本地映射。字节流返回（超大导出按 docs/miniexcel-decision.md 预留 SXSSF 流式扩展）。
/// 时刻型时间按 <see cref="DisplayOptions.TimeZone"/> 转换后写出并按该列 <c>DateFormat</c> 设置样式；
/// [CalendarDate] 日历字段不转换；19 位长整型写文本避免 Excel 15 位精度截断。
/// </summary>
public sealed class ExcelExporter(
    IDictService dictService,
    IOptions<DisplayOptions> displayOptions,
    IOptions<ExcelOptions> excelOptions) : IExcelExporter
{
    private readonly TimeZoneInfo _displayZone = displayOptions.Value.Resolve();
    private readonly ExcelOptions _limits = excelOptions.Value;

    /// <summary>列宽上限（字符数，避免备注列撑爆版面）</summary>
    private const int MaxColumnWidthChars = 50;

    /// <summary>列宽默认值（字符数）</summary>
    private const int DefaultColumnWidthChars = 16;

    /// <summary>Excel 数值单元格的有效数字上限（2^53-1），超过即写文本避免精度丢失</summary>
    private const long ExcelMaxExactInteger = 9_007_199_254_740_991L;

    public async Task<byte[]> ExportAsync<T>(IReadOnlyCollection<T> rows, string sheetName,
        CancellationToken ct = default)
    {
        var columns = ExcelColumnMap.Of<T>();
        if (columns.Count == 0)
        {
            throw new InvalidOperationException($"{typeof(T).Name} 未声明任何 [ExcelColumn] 列");
        }

        if (rows.Count > _limits.MaxExportRows)
        {
            throw new ServiceException(
                $"本次导出 {rows.Count} 行，超过单次上限 {_limits.MaxExportRows} 行，请缩小筛选范围后重试");
        }

        // 每个字典类型只解析一次（原实现每单元格一次 Redis 往返 + 全量建表）
        var dictMaps = await LoadDictMapsAsync(columns, ct);

        using var workbook = new XSSFWorkbook();
        var sheet = workbook.CreateSheet(ExcelSheetNames.Sanitize(sheetName));

        var headerStyle = CreateHeaderStyle(workbook);
        var dateStyles = new Dictionary<string, ICellStyle>(StringComparer.Ordinal);

        var header = sheet.CreateRow(0);
        header.HeightInPoints = 20f;
        var widths = new int[columns.Count];

        for (var i = 0; i < columns.Count; i++)
        {
            var cell = header.CreateCell(i);
            cell.SetCellValue(columns[i].Attribute.Name);
            cell.CellStyle = headerStyle;
            widths[i] = Math.Max(DefaultColumnWidthChars, DisplayWidth(columns[i].Attribute.Name));
        }

        var rowIndex = 1;
        foreach (var row in rows)
        {
            ct.ThrowIfCancellationRequested();
            var excelRow = sheet.CreateRow(rowIndex++);

            for (var i = 0; i < columns.Count; i++)
            {
                var column = columns[i];
                var raw = column.Property.GetValue(row);
                if (raw is DateTime dt
                    && dt.Kind != DateTimeKind.Unspecified
                    && column.Property.GetCustomAttribute<CalendarDateAttribute>() is null)
                {
                    // 存储为 UTC，导出按展示时区还原；浮空值与日历字段保持原样
                    raw = TimeZoneInfo.ConvertTimeFromUtc(DateUtils.EnsureUtc(dt), _displayZone);
                }

                var text = ResolveText(raw, column, dictMaps);
                var forceText = !string.IsNullOrEmpty(column.Attribute.DictType)
                                || !string.IsNullOrEmpty(column.Attribute.ReadConverterExp);
                WriteCell(excelRow.CreateCell(i), raw, text, ResolveDateStyle(workbook, dateStyles, column),
                    forceText);
                widths[i] = Math.Max(widths[i], Math.Min(MaxColumnWidthChars, DisplayWidth(text)));
            }
        }

        for (var i = 0; i < widths.Length; i++)
        {
            sheet.SetColumnWidth(i, Math.Min(MaxColumnWidthChars, widths[i]) * 256);
        }

        sheet.CreateFreezePane(0, 1);
        sheet.SetAutoFilter(new CellRangeAddress(0, Math.Max(0, rowIndex - 1), 0, columns.Count - 1));

        using var buffer = new MemoryStream();
        workbook.Write(buffer, true);
        return buffer.ToArray();
    }

    /// <summary>按列收集字典类型并各取一次全量映射（dictValue → dictLabel）</summary>
    private async Task<Dictionary<string, IReadOnlyDictionary<string, string>>> LoadDictMapsAsync(
        IReadOnlyList<ExcelColumn> columns, CancellationToken ct)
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

    /// <summary>值 → 文本（字典标签优先，其次 readConverterExp，最后原值）</summary>
    private static string? ResolveText(object? raw, ExcelColumn column,
        Dictionary<string, IReadOnlyDictionary<string, string>> dictMaps)
    {
        var value = raw switch
        {
            null => null,
            DateTime date => date.ToString(column.Attribute.DateFormat, CultureInfo.InvariantCulture),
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

    /// <summary>按日期格式串取样式（同一导出内每种格式只建一次）；格式不在受支持子集内返回 null（该列退化文本）</summary>
    private static ICellStyle? ResolveDateStyle(IWorkbook workbook, Dictionary<string, ICellStyle> styles,
        ExcelColumn column)
    {
        var format = ExcelDateFormat.ToExcelFormat(column.Attribute.DateFormat);
        if (format is null)
        {
            return null;
        }

        if (styles.TryGetValue(format, out var cached))
        {
            return cached;
        }

        var style = workbook.CreateCellStyle();
        style.DataFormat = workbook.CreateDataFormat().GetFormat(format);
        styles[format] = style;
        return style;
    }

    /// <summary>
    /// 单元格写出：判定顺序即规则（见 docs/excel-import-export-remediation-plan.md §3 不变量 I1/I2/I8）。
    /// </summary>
    private static void WriteCell(ICell cell, object? raw, string? text, ICellStyle? dateStyle, bool forceText)
    {
        switch (raw)
        {
            case null:
                cell.SetCellValue(string.Empty);
                return;
            case DateTime date when dateStyle is not null:
                // 原生日期单元格 + 本列 DateFormat 样式（优先于文本声明）
                cell.SetCellValue(date);
                cell.CellStyle = dateStyle;
                return;
            case DateTime date:
                // DateFormat 落在受支持子集外：退化为文本，仍按声明格式展示
                cell.SetCellValue(text ?? date.ToString(CultureInfo.InvariantCulture));
                return;
            case bool flag when !forceText:
                cell.SetCellValue(flag);
                return;
            case long value when Math.Abs((decimal)value) > ExcelMaxExactInteger:
                // 雪花主键等 19 位整数：Excel 只有 15 位有效数字，写数值会被截断
                cell.SetCellValue(text ?? value.ToString(CultureInfo.InvariantCulture));
                return;
            case int or long or short or byte or decimal or double or float when !forceText:
                cell.SetCellValue(Convert.ToDouble(raw, CultureInfo.InvariantCulture));
                return;
            default:
                cell.SetCellValue(text ?? Convert.ToString(raw, CultureInfo.InvariantCulture) ?? string.Empty);
                return;
        }
    }

    /// <summary>中文按 2 个字符宽度估算列宽</summary>
    private static int DisplayWidth(string? text)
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

    private static ICellStyle CreateHeaderStyle(IWorkbook workbook)
    {
        var style = workbook.CreateCellStyle();
        var font = workbook.CreateFont();
        font.IsBold = true;
        style.SetFont(font);
        style.FillForegroundColor = IndexedColors.Grey25Percent.Index;
        style.FillPattern = FillPattern.SolidForeground;
        style.Alignment = HorizontalAlignment.Center;
        style.VerticalAlignment = VerticalAlignment.Center;
        style.BorderBottom = BorderStyle.Thin;
        return style;
    }
}
