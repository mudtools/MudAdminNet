using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

/// <summary>
/// 命中词高亮纯函数：在 snippet 上查找检索词的每次出现并合并重叠/相邻区间。
/// <para>
/// 为什么要在服务端算：关键词通道命中的 token 来自后端分词，前端再做一套切分会与
/// 索引侧口径漂移；且脱敏 snippet 的区间只能在脱敏文本上计算。
/// </para>
/// </summary>
public static class AiSnippetHighlighter
{
    /// <summary>
    /// 计算高亮区间并按起点排序、合并重叠与相邻区间。
    /// </summary>
    /// <param name="snippet">展示用片段（可能已脱敏）。</param>
    /// <param name="tokens">检索词集合；空集合返回空区间。</param>
    public static IReadOnlyList<AiHighlightRange> Compute(
        string snippet, IReadOnlyCollection<string> tokens)
    {
        ArgumentNullException.ThrowIfNull(snippet);
        ArgumentNullException.ThrowIfNull(tokens);
        if (snippet.Length == 0 || tokens.Count == 0)
        {
            return [];
        }

        var ranges = new List<AiHighlightRange>();
        foreach (var token in tokens)
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                continue;
            }
            // 检索词超过片段长度时必然不命中，跳过以免 IndexOf 的边界分支。
            if (token.Length > snippet.Length)
            {
                continue;
            }
            var from = 0;
            while (from <= snippet.Length - token.Length)
            {
                var index = snippet.IndexOf(token, from, StringComparison.OrdinalIgnoreCase);
                if (index < 0)
                {
                    break;
                }
                var end = index + token.Length;
                if (end > index)
                {
                    ranges.Add(new AiHighlightRange(index, end));
                }
                from = end;
            }
        }
        if (ranges.Count == 0)
        {
            return [];
        }

        ranges.Sort(static (left, right) => left.Start.CompareTo(right.Start));
        var merged = new List<AiHighlightRange>(ranges.Count)
        {
            ranges[0]
        };
        for (var index = 1; index < ranges.Count; index++)
        {
            var current = merged[^1];
            var next = ranges[index];
            // 重叠或首尾相邻时合成一段，避免渲染层出现碎片化的高亮标签。
            if (next.Start <= current.End)
            {
                merged[^1] = current with { End = Math.Max(current.End, next.End) };
            }
            else
            {
                merged.Add(next);
            }
        }
        return merged;
    }
}
