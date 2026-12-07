using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// 递归多级分块：按中英文分隔符（段落→换行→句号→空格）逐级回退，贪心打包；无分隔符时按长度
/// 硬切并用 <see cref="RuneBoundary"/> 避免切碎代理对。分隔符集改为中英文、改为同步返回并记录全文内位置。
/// <para>
/// 本实现全程携带 <see cref="TextSpan"/> 而非裸字符串：切分、贪心打包与空白收紧都在区间上完成，
/// 因此坐标天然精确（含重复段落也不会错位），无需再用 <c>IndexOf</c> 反查。
/// </para>
/// <para>
/// Markdown 表格感知：区间整体就是一张表格（首行以 <c>|</c> 起始、其余行均为表格行）时按数据行贪心打包，
/// 每片固定携带「表头」前缀（复用 <see cref="TextChunk.PrefixText"/> 机制，与 Hierarchical 面包屑一致），
/// 既避免单块装下整张宽表撑爆向量输入，又让脱离上下文的表格片段自带列名。普通文本仍走原有分隔符递归。
/// </para>
/// </summary>
public sealed class RecursiveChunkingStrategy : IChunkingStrategy
{
    private static readonly string[] Separators = ["\n\n", "\n", "。", "！", "？", "；", ". ", " "];

    /// <summary>一个切片：正文区间 + 固定前缀（表格片为表头原文，普通片为空串）。</summary>
    private readonly record struct ChunkSlice(TextSpan Span, string FixedPrefix);

    public string Name => "Recursive";

    public IReadOnlyList<TextChunk> Chunk(string text, ChunkingOptions options)
    {
        if (string.IsNullOrEmpty(text))
        {
            throw new DomainException("文档未包含可索引文本");
        }

        var maxSize = Math.Max(1, options.TargetChars);
        var overlap = Math.Clamp(options.OverlapChars, 0, maxSize - 1);

        var chunks = new List<TextChunk>();
        var previousStart = -1;
        var previousEnd = -1;
        foreach (var slice in SplitRecursively(text, 0, text.Length, maxSize, 0))
        {
            var span = slice.Span;
            if (span.IsEmpty)
            {
                continue;
            }

            var prefix = slice.FixedPrefix;
            if (prefix.Length == 0 && overlap > 0 && previousEnd > 0)
            {
                // 重叠取上一块正文的尾部；可能落在代理对中间，向前对齐保证字符完整。
                var overlapLength = Math.Min(overlap, previousEnd - previousStart);
                var overlapStart = RuneBoundary.AtOrBefore(text, previousEnd - overlapLength);
                if (overlapStart < previousStart)
                {
                    overlapStart = previousStart;
                }

                prefix = text[overlapStart..previousEnd];
            }

            var body = text[span.Start..span.End];
            chunks.Add(new TextChunk
            {
                Text = prefix.Length == 0 ? body : prefix + body,
                PrefixText = prefix,
                ChunkIndex = chunks.Count,
                StartPosition = span.Start,
                EndPosition = span.End
            });

            if (slice.FixedPrefix.Length > 0)
            {
                // 表格片自带表头语义；下一块不再从表格数据行尾部回填重叠（避免把数据行当上下文前缀）。
                previousStart = -1;
                previousEnd = -1;
            }
            else
            {
                previousStart = span.Start;
                previousEnd = span.End;
            }
        }

        if (chunks.Count == 0)
        {
            throw new DomainException("文档未包含可索引文本");
        }

        return chunks;
    }

    private static IEnumerable<ChunkSlice> SplitRecursively(string source, int start, int end, int maxSize,
        int separatorIndex)
    {
        if (end - start <= maxSize)
        {
            var trimmed = TextSpans.Trim(source, start, end);
            if (!trimmed.IsEmpty)
            {
                yield return new ChunkSlice(trimmed, string.Empty);
            }

            yield break;
        }

        // 表格感知先于分隔符回退：整段都是表格行时按行打包并重复表头，避免被 "\n" 拆成零碎行。
        if (TrySplitTable(source, start, end, maxSize, out var tableSlices))
        {
            foreach (var slice in tableSlices)
            {
                yield return slice;
            }

            yield break;
        }

        if (separatorIndex >= Separators.Length)
        {
            foreach (var span in HardSplit(source, start, end, maxSize))
            {
                yield return new ChunkSlice(span, string.Empty);
            }

            yield break;
        }

        var parts = SplitBySeparator(source, start, end, Separators[separatorIndex]);
        if (parts.Count <= 1)
        {
            foreach (var span in SplitRecursively(source, start, end, maxSize, separatorIndex + 1))
            {
                yield return span;
            }

            yield break;
        }

        foreach (var span in SplitParts(source, parts, maxSize, separatorIndex))
        {
            yield return span;
        }
    }

    /// <summary>
    /// 表格感知切片：仅当整个区间都是一张 Markdown 表格（首行以 <c>|</c> 起始、其余行均为表格行）时命中；
    /// 否则返回 <c>false</c> 交回通用递归，绝不吞掉区间内的非表格内容。
    /// <para>表头 = 首行 + 可选分隔行；每片前缀固定为表头原文，保证单独命中时仍能读出列名。</para>
    /// </summary>
    private static bool TrySplitTable(string source, int start, int end, int maxSize, out List<ChunkSlice> slices)
    {
        slices = [];

        var firstLineEnd = LineEnd(source, start, end);
        if (!IsTableRow(source, start, firstLineEnd))
        {
            return false;
        }

        var headerEnd = firstLineEnd;
        var secondLineStart = NextLineStart(firstLineEnd, end);
        if (secondLineStart < end)
        {
            var secondLineEnd = LineEnd(source, secondLineStart, end);
            if (IsDelimiterRow(source, secondLineStart, secondLineEnd))
            {
                headerEnd = secondLineEnd;
            }
        }

        var header = source[start..headerEnd];
        var prefix = header + "\n";
        if (prefix.Length > maxSize)
        {
            // 表头本身放不进预算：退回通用递归，避免产出空正文或零预算死循环。
            return false;
        }

        var dataRows = new List<TextSpan>();
        var cursor = NextLineStart(headerEnd, end);
        while (cursor < end)
        {
            var lineEnd = LineEnd(source, cursor, end);
            if (!IsTableRow(source, cursor, lineEnd))
            {
                return false;
            }

            dataRows.Add(new TextSpan(cursor, lineEnd));
            cursor = NextLineStart(lineEnd, end);
        }

        if (dataRows.Count == 0)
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
                    slices.Add(new ChunkSlice(new TextSpan(bufferStart, bufferEnd), prefix));
                    bufferStart = row.Start;
                    bufferEnd = row.End;
                }

                continue;
            }

            // 单行就超预算：按 rune 边界硬切成多片，各自重复表头。
            if (bufferStart >= 0)
            {
                slices.Add(new ChunkSlice(new TextSpan(bufferStart, bufferEnd), prefix));
                bufferStart = -1;
                bufferEnd = -1;
            }

            foreach (var piece in HardSplit(source, row.Start, row.End, budget))
            {
                slices.Add(new ChunkSlice(piece, prefix));
            }
        }

        if (bufferStart >= 0)
        {
            slices.Add(new ChunkSlice(new TextSpan(bufferStart, bufferEnd), prefix));
        }

        return true;
    }

    /// <summary>行内容（不含换行符）去首部空白后以 <c>|</c> 起始即视为表格行。</summary>
    private static bool IsTableRow(string source, int start, int end)
    {
        while (start < end && char.IsWhiteSpace(source[start]))
        {
            start++;
        }

        return start < end && source[start] == '|';
    }

    /// <summary>分隔行：仅由 <c>| - :</c> 与空白组成且至少含一个 <c>-</c>。</summary>
    private static bool IsDelimiterRow(string source, int start, int end)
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

    private static int LineEnd(string source, int start, int end)
    {
        var index = source.IndexOf('\n', start, end - start);
        return index < 0 ? end : index;
    }

    private static int NextLineStart(int lineEnd, int end) => lineEnd >= end ? end : lineEnd + 1;

    /// <summary>按分隔符切分并保留每个片段的精确区间（片段之间恰好是一个分隔符）。</summary>
    private static List<TextSpan> SplitBySeparator(string source, int start, int end, string separator)
    {
        var parts = new List<TextSpan>();
        var cursor = start;
        while (true)
        {
            var index = source.IndexOf(separator, cursor, end - cursor, StringComparison.Ordinal);
            if (index < 0)
            {
                parts.Add(new TextSpan(cursor, end));
                return parts;
            }

            parts.Add(new TextSpan(cursor, index));
            cursor = index + separator.Length;
        }
    }

    /// <summary>
    /// 贪心打包：相邻片段之间恰好是一个分隔符，因此"缓冲区 + 分隔符 + 下一片段"的长度
    /// 等价于 <c>next.End - bufferStart</c>，直接用区间算长度即可，不做字符串拼接。
    /// </summary>
    private static IEnumerable<ChunkSlice> SplitParts(string source, List<TextSpan> parts, int maxSize,
        int separatorIndex)
    {
        var bufferStart = -1;
        var bufferEnd = -1;
        foreach (var part in parts)
        {
            if (part.Length <= maxSize)
            {
                if (bufferStart < 0)
                {
                    bufferStart = part.Start;
                    bufferEnd = part.End;
                }
                else if (part.End - bufferStart <= maxSize)
                {
                    bufferEnd = part.End;
                }
                else
                {
                    foreach (var flushed in Flush(source, bufferStart, bufferEnd))
                    {
                        yield return flushed;
                    }

                    bufferStart = part.Start;
                    bufferEnd = part.End;
                }

                continue;
            }

            foreach (var flushed in Flush(source, bufferStart, bufferEnd))
            {
                yield return flushed;
            }

            bufferStart = -1;
            bufferEnd = -1;

            foreach (var sub in SplitRecursively(source, part.Start, part.End, maxSize, separatorIndex + 1))
            {
                yield return sub;
            }
        }

        foreach (var flushed in Flush(source, bufferStart, bufferEnd))
        {
            yield return flushed;
        }
    }

    private static IEnumerable<ChunkSlice> Flush(string source, int start, int end)
    {
        if (start < 0)
        {
            yield break;
        }

        var trimmed = TextSpans.Trim(source, start, end);
        if (!trimmed.IsEmpty)
        {
            yield return new ChunkSlice(trimmed, string.Empty);
        }
    }

    private static IEnumerable<TextSpan> HardSplit(string source, int start, int end, int maxSize)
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
