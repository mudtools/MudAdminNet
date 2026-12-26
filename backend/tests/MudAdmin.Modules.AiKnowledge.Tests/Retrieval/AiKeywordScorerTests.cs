using Microsoft.Extensions.Options;

using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval;

public sealed class AiKeywordScorerTests
{
    private const long KnowledgeId = 10;

    [Fact]
    public void 词项明细应给出可复算的df与IDF()
    {
        var options = new AiRagOptions();
        var scorer = new AiKeywordScorer(Options.Create(options));
        var statistics = new AiKeywordTermStatistics(10,
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["权限"] = 3 });

        var score = scorer.Score(
            new AiKnowledgeKeywordChunk(1, KnowledgeId, 2, "权限说明"),
            ["权限"], statistics);

        var expected = Math.Log(1d + (10d - 3d + 0.5d) / 3.5d)
                       / Math.Log(1d + (10d - 0.5d) / 1.5d);
        var detail = Assert.Single(score.Terms);
        Assert.Equal("权限", detail.Term);
        Assert.Equal(3, detail.DocumentFrequency);
        Assert.Equal(expected, detail.Idf, 6);
        Assert.InRange(detail.Idf, 0d, 1d);
    }

    [Fact]
    public void 仅正文命中且字段权重为零时应为满分()
    {
        var options = new AiRagOptions();
        options.KeywordScoring.KeywordFieldWeight = 0d;
        var scorer = new AiKeywordScorer(Options.Create(options));
        var statistics = new AiKeywordTermStatistics(10,
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["权限"] = 9 });

        var score = scorer.Score(
            new AiKnowledgeKeywordChunk(1, KnowledgeId, 2, "权限说明"),
            ["权限"], statistics);

        Assert.Equal(1d, score.Value, 6);
    }

    [Fact]
    public void 仅关键词字段命中应按字段权重折算()
    {
        var options = new AiRagOptions();
        options.KeywordScoring.KeywordFieldWeight = 1d;
        var scorer = new AiKeywordScorer(Options.Create(options));
        var statistics = new AiKeywordTermStatistics(10,
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["权限"] = 1 });

        var score = scorer.Score(
            new AiKnowledgeKeywordChunk(1, KnowledgeId, 2, "无关正文", Keywords: "权限说明"),
            ["权限"], statistics);

        // weighted = idf·fieldWeight，maximum = idf·(1 + 2·fieldWeight) = 3·idf。
        Assert.Equal(1d / 3d, score.Value, 6);
    }

    [Fact]
    public void 词项越普遍IDF应越低且tsim保持零到一()
    {
        var options = new AiRagOptions();
        var scorer = new AiKeywordScorer(Options.Create(options));
        var rare = scorer.Score(new AiKnowledgeKeywordChunk(1, KnowledgeId, 2, "权限说明"), ["权限"],
            new AiKeywordTermStatistics(10,
                new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["权限"] = 1 }));
        var common = scorer.Score(new AiKnowledgeKeywordChunk(1, KnowledgeId, 2, "权限说明"), ["权限"],
            new AiKeywordTermStatistics(10,
                new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["权限"] = 9 }));

        Assert.True(rare.Terms[0].Idf > common.Terms[0].Idf);
        Assert.InRange(rare.Value, 0d, 1d);
        Assert.InRange(common.Value, 0d, 1d);
    }

    [Fact]
    public void 无命中或空统计应为零分()
    {
        var options = new AiRagOptions();
        var scorer = new AiKeywordScorer(Options.Create(options));
        var chunk = new AiKnowledgeKeywordChunk(1, KnowledgeId, 2, "完全无关");

        Assert.Equal(0d, scorer.Score(chunk, ["权限"],
            new AiKeywordTermStatistics(10,
                new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["权限"] = 1 })).Value);
        Assert.Equal(0d, scorer.Score(chunk, [],
            new AiKeywordTermStatistics(10, new Dictionary<string, int>())).Value);
        Assert.Empty(scorer.Score(chunk, ["权限"], new AiKeywordTermStatistics(0,
            new Dictionary<string, int>())).Terms);
    }

    [Fact]
    public void df超出总量时应被夹紧且仍产出有限结果()
    {
        var options = new AiRagOptions();
        var scorer = new AiKeywordScorer(Options.Create(options));

        var score = scorer.Score(new AiKnowledgeKeywordChunk(1, KnowledgeId, 2, "权限说明"), ["权限"],
            new AiKeywordTermStatistics(4,
                new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["权限"] = 99 }));

        Assert.Equal(4, score.Terms[0].DocumentFrequency);
        Assert.True(double.IsFinite(score.Value));
        Assert.InRange(score.Value, 0d, 1d);
    }
}
