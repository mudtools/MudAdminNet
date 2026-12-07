namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// <c>naive_merge</c> 分组内核（RagFlow <c>rag/nlp/__init__.py:_merge_paragraph_groups</c> 对译）。
/// <para>
/// 只负责"哪些相邻片段并入同一块"的判定，不产生字符串：
/// 给定目标上限 <c>target</c> 与重叠字符数 <c>overlap</c>，阈值按
/// <c>threshold = target * (100 - overlapped_percent) / 100</c> 折算为 <c>target - overlap</c>。
/// 当当前块已达到阈值，或并入下一片段会突破硬上限时，开启新块（UNDER_CAP 语义）。
/// </para>
/// <para>
/// 单片段超过硬上限时原样作为独立分组返回（<see cref="NaiveGroup.Oversized"/> = true），
/// 由调用方沿用既有递归/RuneBoundary 护栏继续切分，确保坐标与代理对安全不被破坏。
/// </para>
/// </summary>
internal static class NaiveChunkMerger
{
    internal readonly record struct NaiveGroup(TextSpan Span, bool Oversized);

    public static int ResolveThreshold(int target, int overlapChars)
        => Math.Max(1, target - Math.Clamp(overlapChars, 0, Math.Max(0, target - 1)));

    public static List<NaiveGroup> Group(IReadOnlyList<TextSpan> parts, int target, int overlapChars)
    {
        var groups = new List<NaiveGroup>();
        if (parts.Count == 0)
        {
            return groups;
        }

        var threshold = ResolveThreshold(target, overlapChars);
        var bufferStart = -1;
        var bufferEnd = -1;

        void Flush()
        {
            if (bufferStart >= 0)
            {
                groups.Add(new NaiveGroup(new TextSpan(bufferStart, bufferEnd), false));
                bufferStart = -1;
                bufferEnd = -1;
            }
        }

        foreach (var part in parts)
        {
            if (part.Length > target)
            {
                Flush();
                groups.Add(new NaiveGroup(part, true));
                continue;
            }

            if (bufferStart < 0)
            {
                bufferStart = part.Start;
                bufferEnd = part.End;
                continue;
            }

            var current = bufferEnd - bufferStart;
            if (current > threshold || part.End - bufferStart > target)
            {
                Flush();
                bufferStart = part.Start;
                bufferEnd = part.End;
            }
            else
            {
                bufferEnd = part.End;
            }
        }

        Flush();
        return groups;
    }
}
