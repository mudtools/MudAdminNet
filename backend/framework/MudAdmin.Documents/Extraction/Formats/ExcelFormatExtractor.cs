using MudAdmin.Api.Contracts.Documents;

using NPOI.SS.UserModel;
using NPOI.XSSF.UserModel;

namespace MudAdmin.Documents.Extraction.Formats;

/// <summary>
/// Excel（.xlsx）：逐表读取单元格与合并区域，命中合并表头时按「表头层级行 + 列名\t值」逐数据行成段。
/// 表头判定/探测/层级拼接见 <see cref="ExcelHeaderDetector"/>，装配期累计与截断见 <see cref="ExtractionAccumulator"/>。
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
        var accumulator = new ExtractionAccumulator(limits.MaxChars);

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
                    accumulator.MarkTruncated();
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
            AppendExcelSheet(sections, rows, merged, accumulator);
            if (accumulator.Truncated)
            {
                break;
            }
        }

        var result = DocumentResultBuilder.BuildFromSections(sections, limits);
        return accumulator.Truncated && result.Success ? result with { Truncated = true } : result;
    }

    /// <summary>
    /// 单表处理：命中合并表头时按「表头层级行 + 列名\t值」逐数据行成段，让 Recursive 表格感知切片后每片自带列名；普通/无表头工作簿保持逐行输出。
    /// </summary>
    private static void AppendExcelSheet(List<DocumentSection> sections, List<ExcelRow> rows,
        IReadOnlyList<ExcelMergedRange> merged, ExtractionAccumulator accumulator)
    {
        var nonEmpty = rows.Where(row => row.Cells.Any(cell => !string.IsNullOrWhiteSpace(cell))).ToList();
        if (nonEmpty.Count == 0)
        {
            return;
        }

        var headerRows = ExcelHeaderDetector.HasComplexHeader(merged)
            ? ExcelHeaderDetector.DetectHeaderRows(rows)
            : 1;
        // 没有数据行（例如单行台账）时层级表头无收益，保持逐行原文，避免把同一行当表头吞掉。
        if (headerRows >= nonEmpty.Count
            || (headerRows <= 1 && !ExcelHeaderDetector.RowLooksLikeHeader(nonEmpty[0].Cells)))
        {
            foreach (var row in nonEmpty)
            {
                var line = string.Join('\t', row.Cells).TrimEnd();
                if (line.Length == 0)
                {
                    continue;
                }
                sections.Add(new DocumentSection(line));
                if (!accumulator.Add(line.Length + 1))
                {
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

        var headers = ExcelHeaderDetector.BuildHierarchicalHeaders(rows, headerRows, merged, maxColumns);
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
            if (!accumulator.Add(text.Length + 1))
            {
                return;
            }
        }

        if (!dataAdded)
        {
            // 只有表头没有数据行时也保留表头，避免空表整表丢失。
            sections.Add(new DocumentSection(string.Join('\t', headers)));
        }
    }
}
