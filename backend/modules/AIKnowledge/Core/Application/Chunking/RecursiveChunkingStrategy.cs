using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// 递归多级分块：按中英文分隔符（段落→换行→句号→空格）逐级回退、贪心打包；无分隔符时按长度硬切，并用 <see cref="RuneBoundary"/> 避免切碎代理对。
/// <para>
/// 全程携带 <see cref="TextSpan"/> 而非裸字符串，坐标精确、无需 <c>IndexOf</c> 反查。
/// </para>
/// <para>
/// Markdown 表格感知：整段为表格时按数据行打包并固定携带表头前缀（<see cref="TextChunk.PrefixText"/>），避免宽表撑爆向量输入；行分组见 <see cref="TableRowGrouper"/>。
/// </para>
/// </summary>
public sealed class RecursiveChunkingStrategy : IChunkingStrategy
{
    /// <summary>内置默认分隔符表（段落→换行→中文句末→句号→空格），仅作为未配置时的回落。</summary>
    private static readonly string[] DefaultSeparators = ["\n\n", "\n", "。", "！", "？", "；", ". ", " "];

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
        var overlap = options.ResolveOverlapChars();
        var separators = options.ResolveDelimiters(DefaultSeparators);

        var chunks = new List<TextChunk>();
        var previousStart = -1;
        var previousEnd = -1;
        foreach (var slice in SplitRecursively(text, 0, text.Length, maxSize, overlap, separators, 0))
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
        int overlapChars, IReadOnlyList<string> separators, int separatorIndex)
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

        if (separatorIndex >= separators.Count)
        {
            foreach (var span in TableRowGrouper.HardSplit(source, start, end, maxSize))
            {
                yield return new ChunkSlice(span, string.Empty);
            }

            yield break;
        }

        var parts = SplitBySeparator(source, start, end, separators[separatorIndex]);
        if (parts.Count <= 1)
        {
            foreach (var span in SplitRecursively(source, start, end, maxSize, overlapChars,
                         separators, separatorIndex + 1))
            {
                yield return span;
            }

            yield break;
        }

        foreach (var span in SplitParts(source, parts, maxSize, overlapChars, separators, separatorIndex))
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
        int overlapChars, IReadOnlyList<string> separators, int separatorIndex)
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
                         overlapChars, separators, separatorIndex + 1))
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
