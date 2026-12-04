namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>句子片段：在全文中的字符区间（含标点）。</summary>
public readonly record struct SentenceSpan(string Text, int Start, int End);

/// <summary>句子片段与其预计算向量（语义分块输入）。</summary>
public sealed record SentenceVector(SentenceSpan Span, ReadOnlyMemory<float> Vector);

/// <summary>
/// 语义分块（Semantic）：按句子相邻 embedding 的相似度断点分组——相似度处于最低分位的相邻句之间
/// 视为语义转折，在此切块，从而尽量让块内语义连贯。
/// <para>
/// 拆分与分组是纯函数（分组接收已算好的句子向量），embedding 由索引器异步计算后传入，便于离线单测。成本较高（需对句子额外 embedding），
/// 默认关闭、按全局开关启用。
/// </para>
/// <para>
/// 坐标口径：块正文直接取 <c>sourceText[start..end]</c>（而非拼接句片段），因此句子之间被跳过的
/// 纯空白片段不会造成 <c>Text</c> 与坐标区间不一致（F-24 不变量 1）。
/// </para>
/// </summary>
public static class SemanticChunker
{
    private static readonly char[] SentenceDelimiters = ['。', '！', '？', '!', '?', '；', ';', '\n'];

    /// <summary>
    /// 把全文切为句子片段，区间覆盖原文且为精确子串。
    /// <paramref name="maxSpanChars"/> &gt; 0 时，超长单句（无标点的长段落）会被硬切，
    /// 保证后续分组不会产出超过目标字符上限、进而撑爆 embedding token 上限的块。
    /// </summary>
    public static IReadOnlyList<SentenceSpan> SplitSentences(string text, int maxSpanChars = 0)
    {
        var spans = new List<SentenceSpan>();
        if (string.IsNullOrEmpty(text))
        {
            return spans;
        }

        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (Array.IndexOf(SentenceDelimiters, text[i]) < 0)
            {
                continue;
            }
            AddSpan(spans, text, start, i + 1);
            start = i + 1;
        }
        AddSpan(spans, text, start, text.Length);
        return maxSpanChars > 0 ? CapOversizedSpans(spans, maxSpanChars) : spans;
    }

    /// <summary>把超过 <paramref name="maxSpanChars"/> 的单句按 rune 安全边界硬切为多个片段。</summary>
    private static IReadOnlyList<SentenceSpan> CapOversizedSpans(IReadOnlyList<SentenceSpan> spans, int maxSpanChars)
    {
        if (!spans.Any(span => span.Text.Length > maxSpanChars))
        {
            return spans;
        }

        var capped = new List<SentenceSpan>(spans.Count);
        foreach (var span in spans)
        {
            if (span.Text.Length <= maxSpanChars)
            {
                capped.Add(span);
                continue;
            }

            var start = 0;
            while (start < span.Text.Length)
            {
                var end = RuneBoundary.AtOrBefore(span.Text, Math.Min(start + maxSpanChars, span.Text.Length));
                if (end <= start)
                {
                    end = Math.Min(start + 2, span.Text.Length);
                }
                var slice = span.Text[start..end];
                if (!string.IsNullOrWhiteSpace(slice))
                {
                    capped.Add(new SentenceSpan(slice, span.Start + start, span.Start + end));
                }
                start = end;
            }
        }
        return capped;
    }

    private static void AddSpan(List<SentenceSpan> spans, string text, int start, int end)
    {
        if (end <= start)
        {
            return;
        }
        var slice = text[start..end];
        if (string.IsNullOrWhiteSpace(slice))
        {
            return;
        }
        spans.Add(new SentenceSpan(slice, start, end));
    }

    /// <summary>
    /// 按相邻句相似度断点分组。<paramref name="sentenceEmbeddings"/> 与 <paramref name="sentences"/> 一一对应。
    /// <paramref name="breakpointPercentile"/> 越小，断点越少（块越大）。
    /// <para><paramref name="sourceText"/> 是句子区间所属的原文，块正文按区间从它切片。</para>
    /// </summary>
    public static IReadOnlyList<TextChunk> Group(string sourceText, IReadOnlyList<SentenceSpan> sentences,
        IReadOnlyList<ReadOnlyMemory<float>> sentenceEmbeddings, int targetChars, double breakpointPercentile)
    {
        if (sentences.Count == 0)
        {
            return [];
        }

        var chunks = new List<TextChunk>();
        if (sentences.Count == 1)
        {
            AddChunk(chunks, sourceText, [sentences[0]]);
            return chunks;
        }

        var count = Math.Min(sentences.Count, sentenceEmbeddings.Count);
        var similarities = new double[Math.Max(0, count - 1)];
        for (var i = 1; i < count; i++)
        {
            similarities[i - 1] = Retrieval.RedundancyFilter.CosineSimilarity(
                sentenceEmbeddings[i - 1].Span, sentenceEmbeddings[i].Span);
        }

        var threshold = Percentile(similarities, breakpointPercentile);

        var buffer = new List<SentenceSpan> { sentences[0] };
        for (var i = 1; i < sentences.Count; i++)
        {
            var breakBefore = i - 1 < similarities.Length && similarities[i - 1] < threshold;
            var exceed = sentences[i].End - buffer[0].Start > targetChars;
            if (breakBefore || exceed)
            {
                AddChunk(chunks, sourceText, buffer);
                buffer = [];
            }
            buffer.Add(sentences[i]);
        }
        AddChunk(chunks, sourceText, buffer);
        return chunks;
    }

    /// <summary>把一组句子收成一个块：区间取首句起点到末句终点，再按空白收紧。</summary>
    private static void AddChunk(List<TextChunk> chunks, string sourceText, List<SentenceSpan> buffer)
    {
        if (buffer.Count == 0)
        {
            return;
        }

        var span = TextSpans.Trim(sourceText, buffer[0].Start, buffer[^1].End);
        if (span.IsEmpty)
        {
            return;
        }

        chunks.Add(new TextChunk
        {
            Text = sourceText[span.Start..span.End],
            ChunkIndex = chunks.Count,
            StartPosition = span.Start,
            EndPosition = span.End
        });
    }

    /// <summary>计算分位阈值（p∈[0,1]）；空数组返回负无穷（即不产生断点）。</summary>
    internal static double Percentile(double[] values, double percentile)
    {
        if (values.Length == 0)
        {
            return double.NegativeInfinity;
        }
        var sorted = (double[])values.Clone();
        Array.Sort(sorted);
        var p = Math.Clamp(percentile, 0d, 1d);
        var index = Math.Clamp((int)Math.Floor(p * sorted.Length), 0, sorted.Length - 1);
        return sorted[index];
    }
}
