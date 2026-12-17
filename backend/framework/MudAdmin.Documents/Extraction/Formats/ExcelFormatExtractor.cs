using MudAdmin.Api.Contracts.Documents;

using NPOI.SS.UserModel;
using NPOI.XSSF.UserModel;

namespace MudAdmin.Documents.Extraction.Formats;

/// <summary>
/// Excel（.xlsx）：逐表读取单元格与合并区域，命中合并表头时按「表头层级行 + 列名\t值」逐数据行成段。
/// </summary>
internal sealed class ExcelFormatExtractor : IDocumentFormatExtractor
{
    public IReadOnlyCollection<string> Extensions { get; } = [".xlsx"];

    public Task<DocumentTextResult> ExtractAsync(ReadOnlyMemory<byte> content, string fileName,
        DocumentExtractionLimits limits, CancellationToken ct)
        => Task.FromResult(FromExcel(content.ToArray(), limits));

    private static DocumentTextResult FromExcel(byte[] bytes, DocumentExtractionLimits limits)
    {
        using var workbook = new XSSFWorkbook(new MemoryStream(bytes));
        var evaluator = workbook.GetCreationHelper().CreateFormulaEvaluator();
        var formatter = new DataFormatter();
        var sections = new List<DocumentSection>();
        var rowCount = 0;
        var truncated = false;
        var totalChars = 0;

        for (var sheetIndex = 0; sheetIndex < workbook.NumberOfSheets; sheetIndex++)
        {
            var sheet = workbook.GetSheetAt(sheetIndex);
            sections.Add(new DocumentSection($"[{sheet.SheetName}]"));
            var rows = new List<ExcelRow>();
            foreach (var row in sheet)
            {
                // 表格行数硬上限：超限即止损，不继续遍历整本工作簿
                if (++rowCount > limits.MaxTableRows)
                {
                    truncated = true;
                    break;
                }
                // 按列号补齐空列：合并表头常在中间留空单元格，直接 ToList 会丢失列对齐。
                var cells = new List<string>();
                foreach (var cell in row)
                {
                    while (cells.Count < cell.ColumnIndex)
                    {
                        cells.Add(string.Empty);
                    }
                    var value = formatter.FormatCellValue(cell, evaluator);
                    if (cell.ColumnIndex < cells.Count)
                    {
                        cells[cell.ColumnIndex] = value;
                    }
                    else
                    {
                        cells.Add(value);
                    }
                }
                rows.Add(new ExcelRow(row.RowNum, cells));
            }

            var merged = new List<ExcelMergedRange>(sheet.NumMergedRegions);
            for (var index = 0; index < sheet.NumMergedRegions; index++)
            {
                var region = sheet.GetMergedRegion(index);
                merged.Add(new ExcelMergedRange(region.FirstRow, region.LastRow,
                    region.FirstColumn, region.LastColumn));
            }
            AppendExcelSheet(sections, rows, merged, limits, ref totalChars, ref truncated);
            if (truncated)
            {
                break;
            }
        }

        var result = DocumentResultBuilder.BuildFromSections(sections, limits);
        return truncated && result.Success ? result with { Truncated = true } : result;
    }

    /// <summary>
    /// 单表处理：命中合并表头时按「表头层级行 + 列名\t值」逐数据行成段，让 Recursive 表格感知切片后每片自带列名；普通/无表头工作簿保持逐行输出。
    /// </summary>
    private static void AppendExcelSheet(List<DocumentSection> sections, List<ExcelRow> rows,
        IReadOnlyList<ExcelMergedRange> merged, DocumentExtractionLimits limits,
        ref int totalChars, ref bool truncated)
    {
        var nonEmpty = rows.Where(row => row.Cells.Any(cell => !string.IsNullOrWhiteSpace(cell))).ToList();
        if (nonEmpty.Count == 0)
        {
            return;
        }

        var headerRows = HasComplexHeader(merged) ? DetectHeaderRows(rows) : 1;
        // 没有数据行（例如单行台账）时层级表头无收益，保持逐行原文，避免把同一行当表头吞掉。
        if (headerRows >= nonEmpty.Count || (headerRows <= 1 && !RowLooksLikeHeader(nonEmpty[0].Cells)))
        {
            foreach (var row in nonEmpty)
            {
                var line = string.Join('\t', row.Cells).TrimEnd();
                if (line.Length == 0)
                {
                    continue;
                }
                sections.Add(new DocumentSection(line));
                totalChars += line.Length + 1;
                if (totalChars > limits.MaxChars * 2)
                {
                    truncated = true;
                    return;
                }
            }
            return;
        }

        var maxColumns = rows.Take(headerRows).Select(row => row.Cells.Count).DefaultIfEmpty(0).Max();
        foreach (var row in rows.Skip(headerRows))
        {
            maxColumns = Math.Max(maxColumns, row.Cells.Count);
        }
        if (maxColumns == 0)
        {
            return;
        }

        var headers = BuildHierarchicalHeaders(rows, headerRows, merged, maxColumns);
        var dataAdded = false;
        foreach (var row in rows.Skip(headerRows))
        {
            if (row.Cells.All(string.IsNullOrWhiteSpace))
            {
                continue;
            }
            var values = new string[maxColumns];
            for (var column = 0; column < maxColumns; column++)
            {
                values[column] = column < row.Cells.Count ? row.Cells[column] : string.Empty;
            }
            var text = string.Join('\t', headers) + "\n" + string.Join('\t', values).TrimEnd();
            sections.Add(new DocumentSection(text));
            dataAdded = true;
            totalChars += text.Length + 1;
            if (totalChars > limits.MaxChars * 2)
            {
                truncated = true;
                return;
            }
        }

        if (!dataAdded)
        {
            // 只有表头没有数据行时也保留表头，避免空表整表丢失。
            sections.Add(new DocumentSection(string.Join('\t', headers)));
        }
    }

    /// <summary>前两行存在合并单元格即视为复杂表头（`_has_complex_header_structure`）。</summary>
    private static bool HasComplexHeader(IReadOnlyList<ExcelMergedRange> merged)
        => merged.Any(range => range.FirstRow <= 1);

    /// <summary>自第 2 行起最多连续探测 5 行表头（`_detect_header_rows`）。</summary>
    private static int DetectHeaderRows(IReadOnlyList<ExcelRow> rows)
    {
        if (rows.Count < 2)
        {
            return 1;
        }
        var headerRows = 1;
        var maxCheck = Math.Min(5, rows.Count);
        for (var index = 1; index < maxCheck; index++)
        {
            if (RowLooksLikeHeader(rows[index].Cells))
            {
                headerRows = index + 1;
            }
            else
            {
                break;
            }
        }
        return headerRows;
    }

    /// <summary>表头行启发式：非空单元格中"像表头"的数量不少于"像数据"的数量。</summary>
    private static bool RowLooksLikeHeader(IReadOnlyList<string> cells)
    {
        var headerLike = 0;
        var dataLike = 0;
        var nonEmpty = 0;
        foreach (var cell in cells)
        {
            if (string.IsNullOrWhiteSpace(cell))
            {
                continue;
            }
            nonEmpty++;
            var value = cell.Trim();
            if (LooksLikeHeader(value))
            {
                headerLike++;
            }
            else if (LooksLikeData(value))
            {
                dataLike++;
            }
        }
        // 只要出现数据型单元格就停止探测，避免把全中文数据行误吞为表头。
        return nonEmpty > 0 && headerLike > 0 && dataLike == 0;
    }

    private static bool LooksLikeHeader(string value)
    {
        if (value.Length == 0)
        {
            return false;
        }
        if (value.Any(character => character > 127))
        {
            return true;
        }
        if (value.Count(char.IsLetter) >= 2)
        {
            return true;
        }
        return value.Any(character => "()：:（）_-".Contains(character, StringComparison.Ordinal));
    }

    private static bool LooksLikeData(string value)
    {
        if (value.Length == 1 && "YNMX/-".Contains(value, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        var compact = value.Replace(".", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace(",", string.Empty, StringComparison.Ordinal);
        if (compact.Length > 0 && compact.All(char.IsDigit))
        {
            return true;
        }
        return value.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && value.Length <= 10;
    }

    /// <summary>逐列跨表头行取值，用 "-" 连接（如 <c>地区-省</c>）；无效片段被过滤。</summary>
    private static List<string> BuildHierarchicalHeaders(IReadOnlyList<ExcelRow> rows, int headerRows,
        IReadOnlyList<ExcelMergedRange> merged, int maxColumns)
    {
        var headers = new List<string>(maxColumns);
        for (var column = 0; column < maxColumns; column++)
        {
            var parts = new List<string>();
            for (var rowIndex = 0; rowIndex < headerRows && rowIndex < rows.Count; rowIndex++)
            {
                var value = GetMergedValue(rows, merged, rows[rowIndex], column)
                            ?? GetCellValue(rows[rowIndex], column);
                var trimmed = value?.Trim();
                if (string.IsNullOrEmpty(trimmed)
                    || !IsValidHeaderPart(trimmed)
                    || parts.Contains(trimmed, StringComparer.Ordinal))
                {
                    continue;
                }
                parts.Add(trimmed);
            }
            headers.Add(parts.Count > 0 ? string.Join('-', parts) : $"Column_{column + 1}");
        }
        return headers;
    }

    private static string? GetMergedValue(IReadOnlyList<ExcelRow> rows,
        IReadOnlyList<ExcelMergedRange> merged, ExcelRow row, int column)
    {
        foreach (var range in merged)
        {
            if (row.RowIndex < range.FirstRow || row.RowIndex > range.LastRow
                || column < range.FirstColumn || column > range.LastColumn)
            {
                continue;
            }
            var anchor = rows.FirstOrDefault(item => item.RowIndex == range.FirstRow);
            return anchor is null ? null : GetCellValue(anchor, range.FirstColumn);
        }
        return null;
    }

    private static string? GetCellValue(ExcelRow row, int column)
        => column >= 0 && column < row.Cells.Count ? row.Cells[column] : null;

    private static bool IsValidHeaderPart(string value)
    {
        if (value.Length == 1 && "YNMX".Contains(value, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        var compact = value.Replace(".", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace(",", string.Empty, StringComparison.Ordinal);
        if (compact.Length > 0 && compact.All(char.IsDigit))
        {
            return false;
        }
        return value is not ("/" or "-" or "+" or "*" or "=");
    }

    private sealed record ExcelRow(int RowIndex, List<string> Cells);

    private readonly record struct ExcelMergedRange(int FirstRow, int LastRow, int FirstColumn, int LastColumn);
}
