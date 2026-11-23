using System.Globalization;

using Microsoft.Extensions.Options;

using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;

using RuoYi.Api.Contracts.Dictionaries;
using RuoYi.Api.Contracts.Documents.Pdf;
using RuoYi.Documents.Common;
using RuoYi.Documents.Excel;
using RuoYi.SharedKernel.Exceptions;
using RuoYi.SharedKernel.Options;

namespace RuoYi.Documents.Pdf;

/// <summary>
/// PDFsharp + MigraDoc 导出实现：与 Excel 导出共用 <c>ExcelColumnAttribute</c>、字典解析、
/// 展示时区与行数闸门；使用 A4 横向表格、表头跨页重复、页脚页码，内置 Noto Sans SC 中文字体。
/// MigraDoc 在内存中构建整份文档（无流式写出），因此行数上限默认低于 Excel。
/// </summary>
public sealed class PdfExporter(
    IDictService dictService,
    IOptions<DisplayOptions> displayOptions,
    IOptions<ExcelOptions> excelOptions,
    IOptions<PdfOptions> pdfOptions) : IPdfExporter
{
    private readonly TimeZoneInfo _displayZone = displayOptions.Value.Resolve();
    private readonly ExcelOptions _excelLimits = excelOptions.Value;
    private readonly PdfOptions _limits = pdfOptions.Value;

    /// <summary>单元格文本上限（防止单条超长备注把整页撑爆）</summary>
    private const int MaxCellTextLength = 2000;

    /// <summary>列宽下限（厘米，列数过多时会等比缩放到可用宽度）</summary>
    private const double MinColumnWidthCm = 1.2;

    /// <summary>列宽权重下限（字符数）</summary>
    private const int MinColumnWeight = 6;

    /// <summary>列宽权重上限（字符数）</summary>
    private const int MaxColumnWeight = 40;

    /// <summary>A4 短边（厘米）</summary>
    private const double A4ShortCm = 21.0;

    /// <summary>A4 长边（厘米）</summary>
    private const double A4LongCm = 29.7;

    /// <summary>页边距（厘米）</summary>
    private const double MarginCm = 1.5;

    /// <summary>标题长度上限</summary>
    private const int MaxTitleLength = 100;

    public async Task<byte[]> ExportAsync<T>(IReadOnlyCollection<T> rows, string title,
        CancellationToken ct = default)
    {
        var columns = ExcelColumnMap.Of<T>();
        if (columns.Count == 0)
        {
            throw new InvalidOperationException($"{typeof(T).Name} 未声明任何 [ExcelColumn] 列");
        }

        EnsureRowLimit(rows.Count);

        var dictMaps = await ExportValueResolver.LoadDictMapsAsync(columns, dictService, ct);
        var headers = columns.Select(a => a.Attribute.Name).ToArray();
        var data = new List<string?[]>(rows.Count);
        foreach (var row in rows)
        {
            ct.ThrowIfCancellationRequested();
            var values = new string?[columns.Count];
            for (var i = 0; i < columns.Count; i++)
            {
                var column = columns[i];
                var raw = ExportValueResolver.ToDisplayValue(column.Property.GetValue(row), column, _displayZone);
                values[i] = ExportValueResolver.ResolveText(raw, column, dictMaps);
            }

            data.Add(values);
        }

        return Render(title, headers, data, ct);
    }

    public Task<byte[]> ExportDynamicAsync(IReadOnlyList<string> headers,
        IReadOnlyList<IReadOnlyList<object?>> rows, string title, CancellationToken ct = default)
    {
        if (headers.Count == 0)
        {
            throw new InvalidOperationException("动态导出未声明任何列");
        }

        EnsureRowLimit(rows.Count);

        var data = new List<string?[]>(rows.Count);
        foreach (var row in rows)
        {
            ct.ThrowIfCancellationRequested();
            var values = new string?[headers.Count];
            for (var i = 0; i < headers.Count; i++)
            {
                var raw = i < row.Count ? row[i] : null;
                values[i] = raw switch
                {
                    null => null,
                    DateTime date when date.Kind != DateTimeKind.Unspecified
                        => ExportValueResolver.DescribeDate(date, _displayZone),
                    _ => Convert.ToString(raw, CultureInfo.InvariantCulture)
                };
            }

            data.Add(values);
        }

        return Task.FromResult(Render(title, headers, data, ct));
    }

    /// <summary>正文字号（配置异常时夹取到可读范围）</summary>
    private int EffectiveFontSize => Math.Clamp(_limits.FontSize, 6, 24);

    /// <summary>行数闸门：PDF 专属上限与 Excel 全局上限取较小者</summary>
    private void EnsureRowLimit(int rowCount)
    {
        var maxRows = Math.Min(_limits.MaxExportRows, _excelLimits.MaxExportRows);
        if (rowCount > maxRows)
        {
            throw new ServiceException(
                $"本次导出 {rowCount} 行，超过单次导出上限 {maxRows} 行，请缩小筛选范围后重试");
        }
    }

    /// <summary>构建 MigraDoc 文档并渲染为 PDF 字节流</summary>
    private byte[] Render(string title, IReadOnlyList<string> headers, IReadOnlyList<string?[]> rows,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        PdfFontRegistration.EnsureInitialized(_limits);

        var cleanTitle = CleanTitle(title);
        var fontSize = EffectiveFontSize;
        var hasBoldFont = _limits.HasBoldFont;

        var document = new Document();
        var normal = document.Styles["Normal"]!;
        normal.Font.Name = _limits.FontFamily;
        normal.Font.Size = Unit.FromPoint(fontSize);

        var section = document.AddSection();
        section.PageSetup.PageFormat = PageFormat.A4;
        section.PageSetup.Orientation = _limits.Landscape ? Orientation.Landscape : Orientation.Portrait;
        section.PageSetup.TopMargin = Unit.FromCentimeter(MarginCm);
        section.PageSetup.BottomMargin = Unit.FromCentimeter(MarginCm);
        section.PageSetup.LeftMargin = Unit.FromCentimeter(MarginCm);
        section.PageSetup.RightMargin = Unit.FromCentimeter(MarginCm);

        var titleParagraph = section.AddParagraph(cleanTitle);
        titleParagraph.Format.Font.Size = Unit.FromPoint(fontSize + 6);
        // PDFsharp 6.2 不支持模拟加粗：只有配置了真实粗体文件才启用 Bold，避免“设置了但无效”
        titleParagraph.Format.Font.Bold = hasBoldFont;
        titleParagraph.Format.Alignment = ParagraphAlignment.Center;
        titleParagraph.Format.SpaceAfter = Unit.FromMillimeter(5);

        AddFooter(section, fontSize);
        AddTable(section, headers, rows, fontSize, hasBoldFont, ct);

        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.RenderDocument();
        renderer.PdfDocument.Info.Title = cleanTitle;

        using var pdfDocument = renderer.PdfDocument;
        using var buffer = new MemoryStream();
        pdfDocument.Save(buffer, false);
        ct.ThrowIfCancellationRequested();
        return buffer.ToArray();
    }

    /// <summary>页脚：第 X 页 / 共 Y 页</summary>
    private static void AddFooter(Section section, int fontSize)
    {
        var footer = section.Footers.Primary.AddParagraph();
        footer.Format.Alignment = ParagraphAlignment.Center;
        footer.Format.Font.Size = Unit.FromPoint(Math.Max(7, fontSize - 2));
        footer.AddText("第 ");
        footer.AddPageField();
        footer.AddText(" 页 / 共 ");
        footer.AddNumPagesField();
        footer.AddText(" 页");
    }

    /// <summary>表格：表头灰色填充、跨页重复，列宽按内容宽度权重分配</summary>
    private void AddTable(Section section, IReadOnlyList<string> headers, IReadOnlyList<string?[]> rows,
        int fontSize, bool hasBoldFont, CancellationToken ct)
    {
        var table = section.AddTable();
        table.Borders.Width = 0.5;
        table.Borders.Color = Colors.Gray;

        foreach (var width in ComputeColumnWidths(headers, rows))
        {
            table.AddColumn(Unit.FromCentimeter(width));
        }

        var headerRow = table.AddRow();
        headerRow.HeadingFormat = true;
        headerRow.Format.Font.Bold = hasBoldFont;
        headerRow.Format.Font.Size = Unit.FromPoint(fontSize + 1);
        headerRow.Shading.Color = Colors.LightGray;
        for (var i = 0; i < headers.Count; i++)
        {
            var cell = headerRow.Cells[i];
            cell.VerticalAlignment = VerticalAlignment.Center;
            cell.Format.Alignment = ParagraphAlignment.Center;
            cell.AddParagraph(headers[i]);
        }

        foreach (var values in rows)
        {
            ct.ThrowIfCancellationRequested();
            var row = table.AddRow();
            row.Format.Font.Size = Unit.FromPoint(fontSize);
            for (var i = 0; i < headers.Count; i++)
            {
                var cell = row.Cells[i];
                cell.VerticalAlignment = VerticalAlignment.Center;
                cell.AddParagraph(Truncate(i < values.Length ? values[i] : null));
            }
        }
    }

    /// <summary>按内容估算列宽（中文按 2 字符），超出可用宽度时等比缩放</summary>
    private double[] ComputeColumnWidths(IReadOnlyList<string> headers, IReadOnlyList<string?[]> rows)
    {
        var weights = headers
            .Select(h => Math.Max(MinColumnWeight, ExportValueResolver.DisplayWidth(h)))
            .ToArray();

        foreach (var values in rows)
        {
            for (var i = 0; i < headers.Count; i++)
            {
                var text = i < values.Length ? values[i] : null;
                weights[i] = Math.Max(weights[i],
                    Math.Min(MaxColumnWeight, ExportValueResolver.DisplayWidth(Truncate(text))));
            }
        }

        var available = (_limits.Landscape ? A4LongCm : A4ShortCm) - (2 * MarginCm);
        var total = weights.Sum();
        var widths = weights
            .Select(weight => Math.Max(MinColumnWidthCm, available * weight / total))
            .ToArray();

        var sum = widths.Sum();
        return sum <= available ? widths : widths.Select(width => width * available / sum).ToArray();
    }

    private static string Truncate(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        return text.Length <= MaxCellTextLength ? text : text[..MaxCellTextLength] + "…";
    }

    private static string CleanTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return "导出数据";
        }

        var clean = new string(title.Where(ch => !char.IsControl(ch)).ToArray()).Trim();
        if (clean.Length == 0)
        {
            return "导出数据";
        }

        return clean.Length > MaxTitleLength ? clean[..MaxTitleLength] : clean;
    }
}
