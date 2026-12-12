namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>表格切片结果：正文区间 + 固定前缀（表头原文）。</summary>
internal readonly record struct TableSlice(TextSpan Span, string Prefix);

/// <summary>
/// Markdown 表格行的识别、表头定位与两种分组方式（按字符预算 / 按数据行数）。
/// <para>
/// 抽取自 <see cref="RecursiveChunkingStrategy"/>，供两处共用：递归策略的“整段皆表格”自适应打包（原有行为），
/// 以及 <c>table</c> 预设的“每 N 个数据行一片”（docs/需求说明-06-AI知识库.md §4.2，BUG-02）。
/// 两边各写一份会让“什么样的行算表格行”“表头是否包含分隔行”逐渐漂移，最终出现两套不一致的分块口径。
/// </para>
/// </summary>
internal static class TableRowGrouper
{
    /// <summary>行内容（不含换行符）去首部空白后以 <c>|</c> 起始即视为表格行。</summary>
    public static bool IsRow(string source, int start, int end)
    {
        while (start < end && char.IsWhiteSpace(source[start]))
        {
            start++;
        }

        return start < end && source[start] == '|';
    }

    /// <summary>分隔行：仅由 <c>| - :</c> 与空白组成且至少含一个 <c>-</c>。</summary>
    public static bool IsDelimiterRow(string source, int start, int end)
    {
        var sawDash = false;
        for (var index = start; index < end; index++)
        {
            switch (source[index])
            {
                case '-':
                    sawDash = true;
                    break;
                case '|':
                case ':':
                case ' ':
                case '\t':
                case '\r':
                    break;
                default:
                    return false;
            }
        }

        return sawDash;
    }

    public static int LineEnd(string source, int start, int end)
    {
        var index = source.IndexOf('\n', start, end - start);
        return index < 0 ? end : index;
    }

    public static int NextLineStart(int lineEnd, int end) => lineEnd >= end ? end : lineEnd + 1;

    /// <summary>
    /// 表头区间终点：首行 + 紧随其后的分隔行（若有）。
    /// 调用方需先确认 <paramref name="start"/> 处是表格行。
    /// </summary>
    public static int HeaderEnd(string source, int start, int end)
    {
        var firstLineEnd = LineEnd(source, start, end);
        var secondLineStart = NextLineStart(firstLineEnd, end);
        if (secondLineStart >= end)
        {
            return firstLineEnd;
        }

        var secondLineEnd = LineEnd(source, secondLineStart, end);
        return IsDelimiterRow(source, secondLineStart, secondLineEnd) ? secondLineEnd : firstLineEnd;
    }

    /// <summary>
    /// 收集从 <paramref name="cursor"/> 起的全部数据行；任一行不是表格行即返回 false（整段必须是一张表）。
    /// </summary>
    private static bool TryCollectRows(string source, int cursor, int end, out List<TextSpan> rows)
    {
        rows = [];
        while (cursor < end)
        {
            var lineEnd = LineEnd(source, cursor, end);
            if (!IsRow(source, cursor, lineEnd))
            {
                return false;
            }

            rows.Add(new TextSpan(cursor, lineEnd));
            cursor = NextLineStart(lineEnd, end);
        }

        return true;
    }

    /// <summary>
    /// 按字符预算切片（原有自适应行为）：每片前缀固定为表头原文，片内为不超过预算的连续数据行；
    /// 单行超预算时按 rune 边界硬切，各自重复表头。
    /// </summary>
    public static bool TrySliceByChars(string source, int start, int end, int maxSize,
        out List<TableSlice> slices)
    {
        slices = [];

        var firstLineEnd = LineEnd(source, start, end);
        if (!IsRow(source, start, firstLineEnd))
        {
            return false;
        }

        var headerEnd = HeaderEnd(source, start, end);
        var prefix = source[start..headerEnd] + "\n";
        if (prefix.Length > maxSize)
        {
            // 表头本身放不进预算：退回通用递归，避免产出空正文或零预算死循环。
            return false;
        }

        if (!TryCollectRows(source, NextLineStart(headerEnd, end), end, out var dataRows) || dataRows.Count == 0)
        {
            return false;
        }

        var budget = maxSize - prefix.Length;
        if (budget <= 0)
        {
            return false;
        }

        var bufferStart = -1;
        var bufferEnd = -1;
        foreach (var row in dataRows)
        {
            if (row.Length <= budget)
            {
                if (bufferStart < 0)
                {
                    bufferStart = row.Start;
                    bufferEnd = row.End;
                }
                else if (row.End - bufferStart <= budget)
                {
                    bufferEnd = row.End;
                }
                else
                {
                    slices.Add(new TableSlice(new TextSpan(bufferStart, bufferEnd), prefix));
                    bufferStart = row.Start;
                    bufferEnd = row.End;
                }

                continue;
            }

            // 单行就超预算：按 rune 边界硬切成多片，各自重复表头。
            if (bufferStart >= 0)
            {
                slices.Add(new TableSlice(new TextSpan(bufferStart, bufferEnd), prefix));
                bufferStart = -1;
                bufferEnd = -1;
            }

            foreach (var piece in HardSplit(source, row.Start, row.End, budget))
            {
                slices.Add(new TableSlice(piece, prefix));
            }
        }

        if (bufferStart >= 0)
        {
            slices.Add(new TableSlice(new TextSpan(bufferStart, bufferEnd), prefix));
        }

        return true;
    }

    /// <summary>
    /// 按固定数据行数分组（<c>table</c> 预设 + 库级 <c>TableRowsPerChunk</c>）：
    /// 每 <paramref name="rowsPerChunk"/> 个连续数据行一片，前缀固定为表头原文。
    /// <para>不做字符预算折算——行数才是该预设的显式语义；超长的组仍会照常产出，由文档级超大块注记兜底。</para>
    /// </summary>
    public static bool TryGroupByRowCount(string source, int start, int end, int rowsPerChunk,
        out List<TableSlice> slices)
    {
        slices = [];
        if (rowsPerChunk < 1)
        {
            return false;
        }

        var firstLineEnd = LineEnd(source, start, end);
        if (!IsRow(source, start, firstLineEnd))
        {
            return false;
        }

        var headerEnd = HeaderEnd(source, start, end);
        var prefix = source[start..headerEnd] + "\n";
        if (!TryCollectRows(source, NextLineStart(headerEnd, end), end, out var dataRows) || dataRows.Count == 0)
        {
            return false;
        }

        for (var index = 0; index < dataRows.Count; index += rowsPerChunk)
        {
            var last = Math.Min(index + rowsPerChunk, dataRows.Count) - 1;
            slices.Add(new TableSlice(new TextSpan(dataRows[index].Start, dataRows[last].End), prefix));
        }

        return true;
    }

    /// <summary>按 rune 边界硬切（单行超长时使用，避免切碎代理对）。</summary>
    public static IEnumerable<TextSpan> HardSplit(string source, int start, int end, int maxSize)
    {
        var cursor = start;
        while (cursor < end)
        {
            var next = RuneBoundary.AtOrBefore(source, Math.Min(cursor + maxSize, end));

            // 仅当单字符宽度超过 maxSize 时可达；整字输出而非切碎。
            if (next <= cursor)
            {
                next = Math.Min(cursor + 2, end);
            }

            var trimmed = TextSpans.Trim(source, cursor, next);
            if (!trimmed.IsEmpty)
            {
                yield return trimmed;
            }

            cursor = next;
        }
    }
}
