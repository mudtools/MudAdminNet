using System.Text;

using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// 递归多级分块：按中英文分隔符（段落→换行→句号→空格）逐级回退，贪心打包；无分隔符时按长度
/// 硬切并用 <see cref="RuneBoundary"/> 避免切碎代理对。移植自 RAG.NET
/// <c>RecursiveChunkingStrategy</c>，分隔符集改为中英文、改为同步返回并记录全文内位置。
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

        var sourceText = text;
        var chunks = new List<TextChunk>();
        var chunkIndex = 0;
        var cursor = 0;
        string? previousChunkText = null;

        foreach (var segment in SplitRecursively(sourceText, maxSize, 0))
        {
            var startPosition = FindChunkStart(sourceText, segment, cursor);
            var endPosition = startPosition + segment.Length;

            string chunkText;
            if (overlap > 0 && previousChunkText is not null)
            {
                var overlapLength = Math.Min(overlap, previousChunkText.Length);
                // 重叠从尾部回数，可能落在代理对中间；向前对齐保证字符完整。
                var overlapStart = RuneBoundary.AtOrBefore(previousChunkText, previousChunkText.Length - overlapLength);
                chunkText = previousChunkText[overlapStart..] + segment;
            }
            else
            {
                chunkText = segment;
            }

            chunks.Add(new TextChunk
            {
                Text = chunkText,
                ChunkIndex = chunkIndex++,
                StartPosition = startPosition,
                EndPosition = endPosition
            });

            cursor = endPosition;
            previousChunkText = segment;
        }

        return chunks;
    }

    private static int FindChunkStart(string sourceText, string text, int cursor)
    {
        var pos = sourceText.IndexOf(text, cursor, StringComparison.Ordinal);
        if (pos < 0)
        {
            throw new InvalidOperationException(
                $"分块文本（{text.Length} 字符）在偏移 {cursor} 之后的原文中未找到；块必须是原文的精确子串。");
        }

        return pos;
    }

    private static IEnumerable<string> SplitRecursively(string text, int maxSize, int separatorIndex)
    {
        if (text.Length <= maxSize)
        {
            return YieldTrimmed(text);
        }

        if (separatorIndex >= Separators.Length)
        {
            return HardSplitCore(text, maxSize);
        }

        var parts = text.Split(Separators[separatorIndex]);
        if (parts.Length <= 1)
        {
            return SplitRecursively(text, maxSize, separatorIndex + 1);
        }

        return SplitParts(parts, maxSize, separatorIndex);
    }

    private static IEnumerable<string> SplitParts(string[] parts, int maxSize, int separatorIndex)
    {
        var separator = Separators[separatorIndex];
        var pending = new List<string>();

        foreach (var part in parts)
        {
            if (part.Length <= maxSize)
            {
                pending.Add(part);
                continue;
            }

            foreach (var packed in Pack(pending, separator, maxSize))
            {
                yield return packed;
            }

            pending.Clear();

            foreach (var sub in SplitRecursively(part, maxSize, separatorIndex + 1))
            {
                yield return sub;
            }
        }

        foreach (var packed in Pack(pending, separator, maxSize))
        {
            yield return packed;
        }
    }

    private static IEnumerable<string> Pack(List<string> parts, string separator, int maxSize)
    {
        if (parts.Count == 0)
        {
            yield break;
        }

        var buffer = new StringBuilder(parts[0]);
        for (var i = 1; i < parts.Count; i++)
        {
            if (buffer.Length + separator.Length + parts[i].Length <= maxSize)
            {
                buffer.Append(separator).Append(parts[i]);
                continue;
            }

            var flushed = buffer.ToString().Trim();
            if (flushed.Length > 0)
            {
                yield return flushed;
            }

            buffer.Clear().Append(parts[i]);
        }

        var last = buffer.ToString().Trim();
        if (last.Length > 0)
        {
            yield return last;
        }
    }

    private static IEnumerable<string> HardSplitCore(string text, int maxSize)
    {
        var start = 0;
        while (start < text.Length)
        {
            var end = RuneBoundary.AtOrBefore(text, Math.Min(start + maxSize, text.Length));

            // 仅当单字符宽度超过 maxSize 时可达；整字输出而非切碎。
            if (end <= start)
            {
                end = Math.Min(start + 2, text.Length);
            }

            var segment = text[start..end].Trim();
            if (segment.Length > 0)
            {
                yield return segment;
            }

            start = end;
        }
    }

    private static IEnumerable<string> YieldTrimmed(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.Length > 0)
        {
            yield return trimmed;
        }
    }
}
