using System.Reflection;

using Microsoft.Extensions.Options;

using NPOI.SS.UserModel;
using NPOI.SS.Util;
using NPOI.XSSF.UserModel;

using RuoYi.Api.Contracts.Dictionaries;
using RuoYi.Api.Contracts.Excel;
using RuoYi.SharedKernel.Attributes;
using RuoYi.SharedKernel.Options;
using RuoYi.SharedKernel.Utils;

namespace RuoYi.Infrastructure.Excel;

/// <summary>
/// NPOI 导出实现（对应源 ExcelBuilder 的写出链路）：
/// 表头加粗填色 + 冻结首行 + 自动筛选 + 列宽自适应；字典列经 <see cref="IDictService"/> 转标签，
/// readConverterExp 走本地映射。字节流返回（Excel 通常为几千行以内；超大导出按 §5.5 预留 SXSSF 流式扩展）。
/// 时刻型时间按 <see cref="DisplayOptions.TimeZone"/> 转换后写出；[CalendarDate] 日历字段不转换。
/// </summary>
public sealed class ExcelExporter(IDictService dictService, IOptions<DisplayOptions> displayOptions) : IExcelExporter
{
    private readonly TimeZoneInfo _displayZone = displayOptions.Value.Resolve();
    /// <summary>列宽上限（字符数，避免备注列撑爆版面）</summary>
    private const int MaxColumnWidthChars = 50;

    /// <summary>列宽默认值（字符数）</summary>
    private const int DefaultColumnWidthChars = 16;

    public async Task<byte[]> ExportAsync<T>(IReadOnlyCollection<T> rows, string sheetName,
        CancellationToken ct = default)
    {
        var columns = ExcelColumnMap.Of<T>();
        if (columns.Count == 0)
        {
            throw new InvalidOperationException($"{typeof(T).Name} 未声明任何 [ExcelColumn] 列");
        }

        using var workbook = new XSSFWorkbook();
        var sheet = workbook.CreateSheet(string.IsNullOrWhiteSpace(sheetName) ? "Sheet1" : sheetName);

        var headerStyle = CreateHeaderStyle(workbook);
        var dateStyle = CreateDateStyle(workbook);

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
                var text = await ResolveTextAsync(raw, column, ct);
                WriteCell(excelRow.CreateCell(i), raw, text, dateStyle);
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

    /// <summary>值 → 文本（字典标签优先，其次 readConverterExp）</summary>
    private async Task<string?> ResolveTextAsync(object? raw, ExcelColumn column, CancellationToken ct)
    {
        var value = raw switch
        {
            null => null,
            DateTime date => date.ToString(column.Attribute.DateFormat),
            _ => raw.ToString()
        };

        if (value is null)
        {
            return null;
        }

        if (!string.IsNullOrEmpty(column.Attribute.DictType))
        {
            var label = await dictService.GetDictLabelAsync(column.Attribute.DictType, value, null, ct);
            if (!string.IsNullOrEmpty(label))
            {
                return label;
            }
        }

        return ExcelValueFormatter.ToLabel(value, column.Attribute);
    }

    private static void WriteCell(ICell cell, object? raw, string? text, ICellStyle dateStyle)
    {
        switch (raw)
        {
            case DateTime date:
                cell.SetCellValue(date);
                cell.CellStyle = dateStyle;
                break;
            case int or long or short or byte or decimal or double or float:
                cell.SetCellValue(Convert.ToDouble(raw));
                break;
            case bool flag:
                cell.SetCellValue(flag);
                break;
            default:
                cell.SetCellValue(text ?? string.Empty);
                break;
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

    private static ICellStyle CreateDateStyle(IWorkbook workbook)
    {
        var style = workbook.CreateCellStyle();
        style.DataFormat = workbook.CreateDataFormat().GetFormat("yyyy-mm-dd hh:mm:ss");
        return style;
    }
}
