using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval;

public sealed class RetrievalPostProcessTests
{
    // CA1861：重复调用的方法参数使用 static readonly 字段
    private static readonly int[] TwoItems = [1, 2];
    private static readonly int[] SingleItem = [1];
    private static readonly float[] UnitVector = [1f, 0f];

    [Fact]
    public void 余弦去重应丢弃与已保留块近重复的候选()
    {
        var vectors = new ReadOnlyMemory<float>[]
        {
            new float[] { 1f, 0f },
            new float[] { 1f, 0f },   // 与首个完全重复
            new float[] { 0f, 1f }    // 正交，保留
        };

        var keep = RedundancyFilter.ComputeKeepMask(vectors, 0.95);

        Assert.Equal([true, false, true], keep);
    }

    [Fact]
    public void 余弦去重对缺失向量应直接保留不误删()
    {
        var vectors = new ReadOnlyMemory<float>[]
        {
            new float[] { 1f, 0f },
            ReadOnlyMemory<float>.Empty
        };

        var keep = RedundancyFilter.ComputeKeepMask(vectors, 0.95);

        Assert.Equal([true, true], keep);
    }

    [Fact]
    public void 上下文预算应从低排名整块丢弃且不提前结束扫描()
    {
        // 首个超长被跳过，后续较短块仍可填充预算。
        var keep = ContextBudget.ComputeKeepMask([900, 100, 100], 200);

        Assert.Equal([false, true, true], keep);
    }

    [Fact]
    public void 上下文预算为零表示不限制全部保留()
    {
        var keep = ContextBudget.ComputeKeepMask([1000, 1000], 0);

        Assert.Equal([true, true], keep);
    }

    [Fact]
    public void LostInTheMiddle重排应使高分段位于首尾()
    {
        var ordered = new[] { 1, 2, 3, 4, 5 };

        var reordered = LostInTheMiddle.Reorder(ordered);

        Assert.Equal([1, 3, 5, 4, 2], reordered);
    }

    [Fact]
    public void LostInTheMiddle重排对不超过两项保持不变()
    {
        Assert.Equal(TwoItems, LostInTheMiddle.Reorder(TwoItems));
        Assert.Equal(SingleItem, LostInTheMiddle.Reorder(SingleItem));
    }

    [Fact]
    public void 向量余弦相似度计算应正确()
    {
        Assert.Equal(1d, RedundancyFilter.CosineSimilarity(new float[] { 1f, 0f }, new float[] { 2f, 0f }), 6);
        Assert.Equal(0d, RedundancyFilter.CosineSimilarity(new float[] { 1f, 0f }, new float[] { 0f, 1f }), 6);
        Assert.Equal(0d, RedundancyFilter.CosineSimilarity(new float[] { 1f }, new float[] { 1f, 0f }), 6);
    }

    [Fact]
    public void MMR应优先选择与已选结果不相似的候选()
    {
        var candidates = new ReadOnlyMemory<float>[]
        {
            new float[] { 1f, 0f },   // 与查询最相关
            new float[] { 1f, 0f },   // 与 idx0 完全重复
            new float[] { 0f, 1f }    // 与查询正交但多样
        };
        var query = UnitVector.AsMemory();

        var order = MmrSelector.Select(candidates, query, 3, 0.3);

        Assert.Equal(3, order.Length);
        Assert.Equal(0, order[0]);
        Assert.Equal(2, order[1]);
    }

    [Fact]
    public void MMR应拒绝越界lambda()
    {
        Assert.Throws<DomainException>(() => MmrSelector.Select(
            [UnitVector], UnitVector.AsMemory(), 1, 1.5));
    }
}
