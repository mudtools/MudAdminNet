using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval;

public sealed class RankFeatureTests
{
    private const long KnowledgeId = 10;

    private static AiKnowledgeCitationRow Row(long chunkId, long documentId = 1, int? page = null,
        string? heading = null, string? questions = null)
        => new(chunkId, KnowledgeId, documentId, (int)chunkId, "正文", "文件.txt", "T1", "测试知识库", 10, 0, 0,
            heading, page, null, "", null, questions);

    private static Dictionary<long, IReadOnlyList<AiMetadataField>> ImportantFields(
        params string[] keys)
        => new()
        {
            [KnowledgeId] = keys.Select(key => new AiMetadataField(key, Important: true)).ToArray()
        };

    [Fact]
    public void 问题命中重要标签值时应按余弦加分()
    {
        var scores = RankFeature.ComputeTagScores("财务报销流程是什么",
            ImportantFields("dept", "level"),
            [
                new AiKnowledgeDocumentMetaRow(1, KnowledgeId, """{"dept":"财务","level":"公开"}"""),
                new AiKnowledgeDocumentMetaRow(2, KnowledgeId, """{"dept":"财务"}"""),
                new AiKnowledgeDocumentMetaRow(3, KnowledgeId, """{"dept":"人事"}""")
            ]);

        Assert.Equal(1 / Math.Sqrt(2), scores[1], 6);
        Assert.Equal(1, scores[2], 6);
        Assert.False(scores.ContainsKey(3));
    }

    [Fact]
    public void 未声明为重要的字段不参与标签匹配()
    {
        var scores = RankFeature.ComputeTagScores("财务报销",
            ImportantFields("dept"),
            [new AiKnowledgeDocumentMetaRow(1, KnowledgeId, """{"level":"财务"}""")]);

        Assert.Empty(scores);
    }

    [Fact]
    public void 问题未命中任何标签时不加分()
    {
        var scores = RankFeature.ComputeTagScores("完全无关的问题",
            ImportantFields("dept"),
            [new AiKnowledgeDocumentMetaRow(1, KnowledgeId, """{"dept":"财务"}""")]);

        Assert.Empty(scores);
    }

    [Fact]
    public void 标签数组值应逐项参与匹配()
    {
        var scores = RankFeature.ComputeTagScores("合规审计",
            ImportantFields("tags"),
            [new AiKnowledgeDocumentMetaRow(1, KnowledgeId, """{"tags":["财务","合规"]}""")]);

        Assert.Equal(1 / Math.Sqrt(2), scores[1], 6);
    }

    [Fact]
    public void 首页标题问题块应按配置加分并重新排序()
    {
        var options = new AiRagRankFeatureOptions
        {
            FirstPageWeight = 0.5,
            HeadingWeight = 0.3,
            QuestionBlockWeight = 0.3
        };
        var candidates = new (AiKnowledgeCitationRow Row, double Score)[]
        {
            (Row(1), 0.8),
            (Row(2, page: 1), 0.8),
            (Row(3, heading: "第二章"), 0.8),
            (Row(4, questions: "问题一"), 0.8)
        };

        var boosted = RankFeature.Boost(candidates, new Dictionary<long, double>(), options);

        Assert.Equal([2L, 3L, 4L, 1L], boosted.Select(item => item.Row.ChunkId).ToArray());
        Assert.Equal(1.3, boosted[0].Score, 6);
        Assert.Equal(1.1, boosted[1].Score, 6);
        Assert.Equal(0.8, boosted[3].Score, 6);
    }

    [Fact]
    public void 加分相同应保持融合原顺序()
    {
        var candidates = new (AiKnowledgeCitationRow Row, double Score)[]
        {
            (Row(1), 0.6),
            (Row(2), 0.6),
            (Row(3), 0.9)
        };

        var boosted = RankFeature.Boost(candidates, new Dictionary<long, double>(), new AiRagRankFeatureOptions());

        Assert.Equal([3L, 1L, 2L], boosted.Select(item => item.Row.ChunkId).ToArray());
    }

    [Fact]
    public void 标签相似度应按标签权重计入最终分()
    {
        var candidates = new (AiKnowledgeCitationRow Row, double Score)[] { (Row(1, documentId: 7), 0.5) };

        var boosted = RankFeature.Boost(candidates, new Dictionary<long, double> { [7] = 0.5 },
            new AiRagRankFeatureOptions { TagWeight = 10 });

        Assert.Equal(5.5, boosted[0].Score, 6);
    }

    [Fact]
    public void 关键词tsim应按配置权重加性提权()
    {
        var options = new AiRagRankFeatureOptions { TsimWeight = 0.5 };
        var candidates = new (AiKnowledgeCitationRow Row, double Score)[]
        {
            (Row(1), 0.4),
            (Row(2), 0.4)
        };
        var tsim = new Dictionary<long, double> { [2L] = 0.8 };

        var boosted = RankFeature.Boost(candidates, new Dictionary<long, double>(), options, tsim);

        Assert.Equal(2L, boosted[0].Row.ChunkId);
        Assert.Equal(1L, boosted[1].Row.ChunkId);
        Assert.Equal(0.8, boosted[0].Score, 6);
        Assert.Equal(0.4, boosted[1].Score, 6);
    }

    [Fact]
    public void tsim权重为零或缺省不应改变融合顺序()
    {
        var candidates = new (AiKnowledgeCitationRow Row, double Score)[]
        {
            (Row(1), 0.6),
            (Row(2), 0.6)
        };
        var tsim = new Dictionary<long, double> { [1L] = 0.9, [2L] = 0.1 };

        var zero = RankFeature.Boost(candidates, new Dictionary<long, double>(),
            new AiRagRankFeatureOptions { TsimWeight = 0 }, tsim);
        var missing = RankFeature.Boost(candidates, new Dictionary<long, double>(),
            new AiRagRankFeatureOptions(), null);

        Assert.Equal(1L, zero[0].Row.ChunkId);
        Assert.Equal(2L, zero[1].Row.ChunkId);
        Assert.Equal(1L, missing[0].Row.ChunkId);
        Assert.Equal(2L, missing[1].Row.ChunkId);
    }
}
