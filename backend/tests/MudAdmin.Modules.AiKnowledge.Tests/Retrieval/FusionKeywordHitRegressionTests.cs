using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;

namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval;

/// <summary>
/// 融合去重来源回归：同一分段被关键词与向量双通道命中时，代表匹配必须保留
/// <see cref="AiVectorMatch.KeywordHit"/>，否则 filter_empty 会把同时命中关键词的占位块误删。
/// </summary>
public sealed class FusionKeywordHitRegressionTests
{
    private const long KnowledgeId = 100;

    [Fact]
    public void 加权融合双通道命中应保留关键词命中标记()
    {
        var keyword = new AiVectorMatch("kw", KnowledgeId, 1, 1, 0.9, "keyword_content");
        var vector = new AiVectorMatch("vec", KnowledgeId, 1, 1, 0.8);

        var fused = AiVectorWeightedFusion.Fuse([keyword], [[vector]],
            new Dictionary<long, double> { [KnowledgeId] = 0.5 }, 10);

        var match = Assert.Single(fused);
        Assert.True(match.KeywordHit);
        // 代表分仍取向量通道，但事实来源不能丢。
        Assert.Equal(vector.Id, match.Id);
        Assert.InRange(match.Score, 0d, 1d);
    }

    [Fact]
    public void RRF跨排名命中同一块时应保留关键词命中标记()
    {
        var keyword = new AiVectorMatch("kw", KnowledgeId, 1, 1, 0.9, "keyword_keyword");
        var vector = new AiVectorMatch("vec", KnowledgeId, 1, 1, 0.8);

        var fused = AiVectorRrf.Fuse([[keyword], [vector]], 10);

        var match = Assert.Single(fused);
        Assert.True(match.KeywordHit);
    }

    [Fact]
    public void 占位块过滤应以KeywordHit标记保留双通道命中的语义块()
    {
        var placeholder = CitationCandidate(7);
        var candidates = new List<CitationCandidate> { placeholder };
        var matches = new Dictionary<long, AiVectorMatch>
        {
            // Source 为 null（纯向量外观），但融合阶段已打上 KeywordHit。
            [7] = new AiVectorMatch("vec", KnowledgeId, 1, 7, 0.8, null, KeywordHit: true)
        };

        var (kept, filtered) = AiKnowledgePlaceholderPolicy.FilterRecallCandidates(candidates, matches, true);

        Assert.Equal(0, filtered);
        Assert.Single(kept);
    }

    private static CitationCandidate CitationCandidate(long chunkId)
        => new(new AiKnowledgeCitationRow(
            chunkId,
            KnowledgeId,
            200,
            7,
            "",
            "doc.txt",
            "DOC-1",
            "测试库",
            0,
            0,
            0,
            null,
            null,
            null,
            SemanticSource: AiKnowledgeChunk.SemanticSourceRegionDescription), 0.8);
}
