using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// 递归多级分块：按中英文分隔符（段落→换行→句号→空格）逐级回退，贪心打包；无分隔符时按长度
/// 硬切并用 <see cref="RuneBoundary"/> 避免切碎代理对。分隔符集改为中英文、改为同步返回并记录全文内位置。
/// <para>
/// 本实现全程携带 <see cref="TextSpan"/> 而非裸字符串：切分、贪心打包与空白收紧都在区间上完成，
/// 因此坐标天然精确（含重复段落也不会错位），无需再用 <c>IndexOf</c> 反查。
/// </para>
/// </summary>
public sealed class RecursiveChunkingStrategy : IChunkingStrategy
{
    private static readonly string[] Separators = ["\n\n", "\n", "。", "！", "？", "；", ". ", " "];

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
        foreach (var span in SplitRecursively(text, 0, text.Length, maxSize, 0))
        {
            if (span.IsEmpty)
            {
                continue;
            }

            var prefix = string.Empty;
            if (overlap > 0 && previousEnd > 0)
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

            previousStart = span.Start;
            previousEnd = span.End;
        }

        if (chunks.Count == 0)
        {
            throw new DomainException("文档未包含可索引文本");
        }

        return chunks;
    }

    private static IEnumerable<TextSpan> SplitRecursively(string source, int start, int end, int maxSize,
        int separatorIndex)
    {
        if (end - start <= maxSize)
        {
            var trimmed = TextSpans.Trim(source, start, end);
            if (!trimmed.IsEmpty)
            {
                yield return trimmed;
            }

            yield break;
        }

        if (separatorIndex >= Separators.Length)
        {
            foreach (var span in HardSplit(source, start, end, maxSize))
            {
                yield return span;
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
    private static IEnumerable<TextSpan> SplitParts(string source, List<TextSpan> parts, int maxSize,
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

    private static IEnumerable<TextSpan> Flush(string source, int start, int end)
    {
        if (start < 0)
        {
            yield break;
        }

        var trimmed = TextSpans.Trim(source, start, end);
        if (!trimmed.IsEmpty)
        {
            yield return trimmed;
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
