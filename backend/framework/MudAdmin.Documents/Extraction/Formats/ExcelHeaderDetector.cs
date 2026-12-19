namespace MudAdmin.Documents.Extraction.Formats;

/// <summary>
/// Excel 表头启发式与层级表头构建（CB-2 从 <c>ExcelFormatExtractor</c> 抽出）：
/// 复杂表头判定、连续表头行探测、逐单元格"像表头/像数据"打分、跨表头行按列拼接。
/// 纯函数集，不持有状态；装配与截断累计由调用方的 <see cref="ExtractionAccumulator"/> 负责。
/// </summary>
internal static class ExcelHeaderDetector
{
    /// <summary>前两行存在合并单元格即视为复杂表头（`_has_complex_header_structure`）。</summary>
    public static bool HasComplexHeader(IReadOnlyList<ExcelMergedRange> merged)
        => merged.Any(range => range.FirstRow <= 1);

    /// <summary>自第 2 行起最多连续探测 5 行表头（`_detect_header_rows`）。</summary>
    public static int DetectHeaderRows(IReadOnlyList<ExcelRow> rows)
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
    public static bool RowLooksLikeHeader(IReadOnlyList<string> cells)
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

    /// <summary>逐列跨表头行取值，用 "-" 连接（如 <c>地区-省</c>）；无效片段被过滤。</summary>
    public static List<string> BuildHierarchicalHeaders(IReadOnlyList<ExcelRow> rows, int headerRows,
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
}

/// <summary>工作簿中的一行单元格（列号已按空列补齐，索引即列号）。</summary>
internal sealed record ExcelRow(int RowIndex, List<string> Cells);

/// <summary>合并单元格区域（起止行列均为闭区间）。</summary>
internal readonly record struct ExcelMergedRange(int FirstRow, int LastRow, int FirstColumn, int LastColumn);
