using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;
using AiKnowledgeEntity = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

namespace MudAdmin.Modules.AiKnowledge.Tests.Domain;

public sealed class AiKnowledgeRetrievalSettingDomainTests
{
    private static AiKnowledgeEntity Create() =>
        AiKnowledgeEntity.Create("测试知识库", null, "embedding", 7, "T0001");

    [Theory]
    [InlineData(-0.1)]
    [InlineData(1.1)]
    public void 向量权重越界应被拒绝(double weight)
    {
        Assert.Throws<DomainException>(() => Create().ChangeVectorSimilarityWeight(weight));
    }

    [Fact]
    public void 纯向量开启后权重只能为一或留空()
    {
        var entity = Create();
        Assert.True(entity.ChangeVectorOnly(true));
        Assert.Throws<DomainException>(() => entity.ChangeVectorSimilarityWeight(0.5));
        Assert.True(entity.ChangeVectorSimilarityWeight(1));
        Assert.False(entity.ChangeVectorSimilarityWeight(1));
        Assert.True(entity.ChangeVectorSimilarityWeight(null));
    }

    [Fact]
    public void 已设非一权重时开启纯向量应被拒绝()
    {
        var entity = Create();
        Assert.True(entity.ChangeVectorSimilarityWeight(0.5));
        Assert.Throws<DomainException>(() => entity.ChangeVectorOnly(true));

        entity.ChangeVectorSimilarityWeight(1);
        Assert.True(entity.ChangeVectorOnly(true));
        Assert.False(entity.ChangeVectorOnly(true));
    }
}
