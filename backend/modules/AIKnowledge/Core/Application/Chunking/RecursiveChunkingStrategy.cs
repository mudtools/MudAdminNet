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
/// <b>表格行识别/分组已抽到 <see cref="TableRowGrouper"/></b>，与 <c>table</c> 预设的行数切片共用同一实现。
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
        foreach (var slice in SplitRecursively(text, 0, text.Length, maxSize, overlap, 0))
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
        int overlapChars, int separatorIndex)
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
        if (TableRowGrouper.TrySliceByChars(source, start, end, maxSize, out var tableSlices))
        {
            foreach (var slice in tableSlices)
            {
                yield return new ChunkSlice(slice.Span, slice.Prefix);
            }

            yield break;
        }

        if (separatorIndex >= Separators.Length)
        {
            foreach (var span in TableRowGrouper.HardSplit(source, start, end, maxSize))
            {
                yield return new ChunkSlice(span, string.Empty);
            }

            yield break;
        }

        var parts = SplitBySeparator(source, start, end, Separators[separatorIndex]);
        if (parts.Count <= 1)
        {
            foreach (var span in SplitRecursively(source, start, end, maxSize, overlapChars,
                         separatorIndex + 1))
            {
                yield return span;
            }

            yield break;
        }

        foreach (var span in SplitParts(source, parts, maxSize, overlapChars, separatorIndex))
        {
            yield return span;
        }
    }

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
    /// <c>naive_merge</c> 分组：相邻片段之间恰好是一个分隔符，因此"缓冲区 + 分隔符 + 下一片段"的长度
    /// 等价于 <c>next.End - bufferStart</c>，直接用区间算长度即可，不做字符串拼接。
    /// 分组判定统一收敛到 <see cref="NaiveChunkMerger"/>；超长片段仍回退既有递归护栏。
    /// </summary>
    private static IEnumerable<ChunkSlice> SplitParts(string source, List<TextSpan> parts, int maxSize,
        int overlapChars, int separatorIndex)
    {
        foreach (var group in NaiveChunkMerger.Group(parts, maxSize, overlapChars))
        {
            if (!group.Oversized)
            {
                foreach (var flushed in Flush(source, group.Span.Start, group.Span.End))
                {
                    yield return flushed;
                }
                continue;
            }

            foreach (var sub in SplitRecursively(source, group.Span.Start, group.Span.End, maxSize,
                         overlapChars, separatorIndex + 1))
            {
                yield return sub;
            }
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
}
