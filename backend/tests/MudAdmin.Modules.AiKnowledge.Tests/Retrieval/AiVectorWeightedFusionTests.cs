using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;

namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval;

public sealed class AiVectorWeightedFusionTests
{
    private const long KnowledgeId = 1;

    private static AiVectorMatch Match(long chunkId, double score, long knowledgeId = KnowledgeId)
        => new($"c{chunkId}", knowledgeId, 1, chunkId, score);

    private static Dictionary<long, double> Weights(double weight)
        => new Dictionary<long, double> { [KnowledgeId] = weight };

    [Fact]
    public void 权重为零时按关键词分排序且向量分不参与()
    {
        var keyword = new[] { Match(1, 0.4), Match(2, 0.9) };
        var vectors = new IReadOnlyList<AiVectorMatch>[] { new[] { Match(1, 1.0), Match(3, 0.1) } };

        var fused = AiVectorWeightedFusion.Fuse(keyword, vectors, Weights(0), 10);

        Assert.Equal([2L, 1L, 3L], fused.Select(a => a.ChunkId));
        Assert.Equal(0.4, fused[1].Score, 6);
        Assert.Equal(0.9, fused[0].Score, 6);
    }

    [Fact]
    public void 权重为一时按向量分排序且关键词分不参与()
    {
        var keyword = new[] { Match(1, 0.9) };
        var vectors = new IReadOnlyList<AiVectorMatch>[] { new[] { Match(3, 0.6), Match(1, 0.2) } };

        var fused = AiVectorWeightedFusion.Fuse(keyword, vectors, Weights(1), 10);

        Assert.Equal([3L, 1L], fused.Select(a => a.ChunkId));
        Assert.Equal(0.6, fused[0].Score, 6);
    }

    [Fact]
    public void 加权公式按缺失通道取零计算()
    {
        var keyword = new[] { Match(1, 1.0) };
        var vectors = new IReadOnlyList<AiVectorMatch>[] { new[] { Match(2, 1.0) } };

        // 默认 0.3：仅关键词命中 0.7，仅向量命中 0.3。
        var fused = AiVectorWeightedFusion.Fuse(keyword, vectors, Weights(0.3), 10);

        Assert.Equal(1L, fused[0].ChunkId);
        Assert.Equal(0.7, fused[0].Score, 6);
        Assert.Equal(0.3, fused[1].Score, 6);
    }

    [Fact]
    public void 双通道命中应相加而不是取最大值()
    {
        var keyword = new[] { Match(1, 0.5) };
        var vectors = new IReadOnlyList<AiVectorMatch>[] { new[] { Match(1, 0.8) } };

        var fused = AiVectorWeightedFusion.Fuse(keyword, vectors, Weights(0.5), 10);

        Assert.Single(fused);
        Assert.Equal(0.65, fused[0].Score, 6);
    }

    [Fact]
    public void 同一分段重复命中只取通道内最高分()
    {
        var keyword = new[] { Match(1, 0.2), Match(1, 0.6) };
        var vectors = new IReadOnlyList<AiVectorMatch>[]
        {
            new[] { Match(1, 0.1) },
            new[] { Match(1, 0.4) }
        };

        var fused = AiVectorWeightedFusion.Fuse(keyword, vectors, Weights(0.5), 10);

        Assert.Single(fused);
        Assert.Equal(0.5, fused[0].Score, 6);
    }

    [Fact]
    public void 权重字典缺失按关键词优先处理()
    {
        var keyword = new[] { Match(1, 0.8) };
        var vectors = new IReadOnlyList<AiVectorMatch>[] { new[] { Match(1, 0.2), Match(2, 0.9) } };

        var fused = AiVectorWeightedFusion.Fuse(keyword, vectors, new Dictionary<long, double>(), 10);

        Assert.Equal(1L, fused[0].ChunkId);
        Assert.Equal(0.8, fused[0].Score, 6);
        Assert.Equal(0d, fused[1].Score, 6);
    }

    [Fact]
    public void 同分时按分段标识稳定排序并截断到上限()
    {
        var keyword = new[] { Match(3, 0.5), Match(1, 0.5), Match(2, 0.5) };

        var fused = AiVectorWeightedFusion.Fuse(keyword, [], Weights(0.3), 2);

        Assert.Equal([1L, 2L], fused.Select(a => a.ChunkId));
    }

    [Fact]
    public void 候选上限不再被内部硬钳到一百()
    {
        var keyword = Enumerable.Range(1, 150).Select(index => Match(index, 0.5)).ToArray();

        var fused = AiVectorWeightedFusion.Fuse(keyword, [], Weights(0), 150);

        Assert.Equal(150, fused.Count);
    }

    [Fact]
    public void 越界权重与分数应被截断到合法区间()
    {
        var keyword = new[] { Match(1, 1.5) };
        var vectors = new IReadOnlyList<AiVectorMatch>[] { new[] { Match(1, -0.2) } };

        var fused = AiVectorWeightedFusion.Fuse(keyword, vectors, Weights(2), 10);

        Assert.Single(fused);
        Assert.Equal(0d, fused[0].Score, 6);
    }
}
