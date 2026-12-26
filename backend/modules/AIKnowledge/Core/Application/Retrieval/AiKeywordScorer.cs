using Microsoft.Extensions.Options;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

/// <summary>
/// 关键词通道 IDF 相似度（tsim）的唯一产出端口。
/// <para>
/// 口径对齐上游 scripted_sim：<c>idf = ln(1 + (N - df + 0.5)/(df + 0.5)) / ln(1 + (N - 0.5)/1.5)</c>，
/// 其中 N 为库内可见已发布块总数，df 为包含该词项的块数。tsim 只来自本端口，
/// 关键词原始计数分仍由 <see cref="AiKnowledgeKeywordSearch.Rank"/> 独立产出，二者不得混用。
/// </para>
/// </summary>
public interface IAiKeywordScorer
{
    /// <summary>计算单个候选块的 tsim（0..1）与可复算的词项 IDF 明细。</summary>
    AiKeywordScore Score(AiKnowledgeKeywordChunk chunk, IReadOnlyList<string> queryTerms,
        AiKeywordTermStatistics statistics);
}

/// <summary>一个候选块的关键词 IDF 打分结果。</summary>
/// <param name="Value">归一化 tsim（0..1），可复算。</param>
/// <param name="Terms">逐词项 df 与 IDF 明细，供 trace 展示。</param>
public sealed record AiKeywordScore(double Value, IReadOnlyList<AiKeywordTermScore> Terms);

/// <summary>单个词项的 IDF 明细。</summary>
public sealed record AiKeywordTermScore(string Term, int DocumentFrequency, double Idf);

/// <summary>关键词 IDF 打分实现：纯内存算法，统计量由 <see cref="IAiKnowledgeKeywordSearch"/> 提供。</summary>
public sealed class AiKeywordScorer(IOptions<AiRagOptions> ragOptions) : IAiKeywordScorer
{
    public AiKeywordScore Score(AiKnowledgeKeywordChunk chunk, IReadOnlyList<string> queryTerms,
        AiKeywordTermStatistics statistics)
    {
        var terms = queryTerms
            .Where(static term => !string.IsNullOrWhiteSpace(term))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (terms.Length == 0 || statistics.TotalChunks <= 0)
        {
            return new AiKeywordScore(0d, []);
        }

        var options = ragOptions.Value.KeywordScoring;
        var fieldWeight = Math.Clamp(options.KeywordFieldWeight, 0d, 1d);
        var denominator = Math.Log(1d + (statistics.TotalChunks - 0.5d) / 1.5d);
        var details = new List<AiKeywordTermScore>(terms.Length);
        var weighted = 0d;
        var maximum = 0d;
        foreach (var term in terms)
        {
            var df = Math.Clamp(
                statistics.DocumentFrequency.TryGetValue(term, out var frequency) ? frequency : 0,
                0, (int)Math.Min(int.MaxValue, statistics.TotalChunks));
            var idf = denominator <= 0d
                ? 0d
                : Math.Log(1d + (statistics.TotalChunks - df + 0.5d) / (df + 0.5d)) / denominator;
            var contentHit = Contains(chunk.Content, term);
            var keywordHit = Contains(chunk.Keywords, term);
            var questionHit = Contains(chunk.Questions, term);
            weighted += idf * ((contentHit ? 1d : 0d)
                               + fieldWeight * ((keywordHit ? 1d : 0d) + (questionHit ? 1d : 0d)));
            maximum += idf * (1d + 2d * fieldWeight);
            details.Add(new AiKeywordTermScore(term, df, idf));
        }

        return new AiKeywordScore(maximum <= 0d ? 0d : Math.Clamp(weighted / maximum, 0d, 1d), details);
    }

    private static bool Contains(string? field, string term)
        => !string.IsNullOrEmpty(field)
           && field.Contains(term, StringComparison.OrdinalIgnoreCase);
}
