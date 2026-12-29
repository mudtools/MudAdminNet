using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

/// <summary>
/// 零长度语义占位块的统一判定与护栏：区域视觉描述等机器语义块只携带关键词/描述，
/// 与正文块同权竞争 TopK/重排名额会稀释正文召回，故在召回入口过滤、排序链路降权、占比设上限。
/// <para>
/// 占位判定唯一口径为块级 <see cref="AiKnowledgeChunk.SemanticSource"/>（非空即机器语义来源），
/// 不新增 <c>source=semantic_placeholder</c> 字段，诊断直接复用该标记。
/// </para>
/// </summary>
public static class AiKnowledgePlaceholderPolicy
{
    /// <summary>单次候选集中占位块允许占据的占比上限。</summary>
    public const double MaxShare = 0.2d;

    /// <summary>占位块降权系数：其分数来自关键词/描述通道，不与正文向量分同权。</summary>
    public const double ScorePenalty = 0.8d;

    /// <summary>占位块判定：正文为空，或带机器语义来源标记。</summary>
    public static bool IsPlaceholder(AiKnowledgeCitationRow row)
        => string.IsNullOrWhiteSpace(row.Content)
           || !string.IsNullOrWhiteSpace(row.SemanticSource);

    /// <summary>关键词通道命中：融合去重后由 <see cref="AiVectorMatch.KeywordHit"/> 携带，兼容未打标的旧调用。</summary>
    public static bool IsKeywordHit(AiVectorMatch match)
        => match.KeywordHit || !string.IsNullOrWhiteSpace(match.Source);

    /// <summary>
    /// 召回入口剔除：开启 <c>filter_empty</c> 时，纯向量命中的占位块直接丢弃，
    /// 仅保留关键词命中的占位块作为补充候选。
    /// </summary>
    public static (CitationCandidate[] Kept, int Filtered) FilterRecallCandidates(
        IReadOnlyList<CitationCandidate> candidates,
        IReadOnlyDictionary<long, AiVectorMatch> matchesByChunk,
        bool filterEmpty)
    {
        if (!filterEmpty)
        {
            return (candidates.ToArray(), 0);
        }

        var kept = new List<CitationCandidate>(candidates.Count);
        var filtered = 0;
        foreach (var candidate in candidates)
        {
            if (IsPlaceholder(candidate.Row)
                && !(matchesByChunk.TryGetValue(candidate.Row.ChunkId, out var match) && IsKeywordHit(match)))
            {
                filtered++;
                continue;
            }
            kept.Add(candidate);
        }

        return (kept.ToArray(), filtered);
    }

    /// <summary>
    /// 占比护栏：按分数升序丢弃占位块，直到其在剩余候选中的占比不超过 <paramref name="maxShare"/>。
    /// 返回丢弃条数与保留占位块的来源明细（供 trace 区分来源）。
    /// </summary>
    public static (int Dropped, string Sources) ApplyShareCap(
        List<CitationCandidate> candidates, double maxShare)
    {
        var ratio = Math.Clamp(maxShare, 0d, 1d);
        var dropped = new HashSet<long>();
        var orderedPlaceholders = candidates.Where(a => IsPlaceholder(a.Row))
            .OrderBy(a => a.Score)
            .ThenByDescending(a => a.Row.ChunkId)
            .ToArray();

        while (candidates.Count - dropped.Count > 0)
        {
            var remaining = candidates.Count - dropped.Count;
            var placeholders = candidates.Count(
                a => IsPlaceholder(a.Row) && !dropped.Contains(a.Row.ChunkId));
            if (placeholders * 1d / remaining <= ratio)
            {
                break;
            }

            var next = orderedPlaceholders.First(a => !dropped.Contains(a.Row.ChunkId));
            dropped.Add(next.Row.ChunkId);
        }

        var sources = candidates
            .Where(a => IsPlaceholder(a.Row) && !dropped.Contains(a.Row.ChunkId))
            .GroupBy(a => string.IsNullOrWhiteSpace(a.Row.SemanticSource) ? "empty" : a.Row.SemanticSource!)
            .Select(g => $"{g.Key}×{g.Count()}")
            .ToArray();

        if (dropped.Count > 0)
        {
            candidates.RemoveAll(a => dropped.Contains(a.Row.ChunkId));
        }

        return (dropped.Count, sources.Length == 0 ? "无" : string.Join("，", sources));
    }
}
