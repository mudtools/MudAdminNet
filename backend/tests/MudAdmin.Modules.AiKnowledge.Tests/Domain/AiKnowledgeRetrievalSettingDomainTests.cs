using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Tests.Domain;

public sealed class AiKnowledgeRetrievalSettingDomainTests
{
    private static AiKnowledgeBase Create() =>
        AiKnowledgeBase.Create("测试知识库", null, "embedding", 7, "T0001");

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

    [Fact]
    public void Claim过滤开关变更不触发重建()
    {
        var entity = Create();
        Assert.Null(entity.ClaimFilterEnabled);
        Assert.True(entity.ChangeClaimFilter(true));
        Assert.True(entity.ClaimFilterEnabled);
        Assert.False(entity.ChangeClaimFilter(true));
        Assert.True(entity.ChangeClaimFilter(null));
        Assert.Null(entity.ClaimFilterEnabled);

        entity.ChangeClaimFilter(true);
        Assert.False(entity.ApplySettings(new TestSettings { ClaimFilterEnabled = true }));
    }

    private sealed class TestSettings : IAiKnowledgeSettings
    {
        public int? ChunkTargetChars { get; set; }

        public int? ChunkOverlapChars { get; set; }

        public string? MetadataSchemaJson { get; set; }

        public string? ChunkingPreset { get; set; }

        public int? ChunkOverlapPercent { get; set; }

        public bool? AutoQuestions { get; set; }

        public bool? ParentChild { get; set; }

        public bool? VectorOnly { get; set; }

        public double? VectorSimilarityWeight { get; set; }

        public bool? RankFeatureEnabled { get; set; }

        public int? TableRowsPerChunk { get; set; }

        public bool QueryExpansionEnabled { get; set; }

        public string? QueryExpansionModelKey { get; set; }

        public bool? ClaimFilterEnabled { get; set; }

        public string? DefaultOcrMode { get; set; }

        public string? VisualModelKey { get; set; }

        public bool? GraphEnabled { get; set; }

        public bool? OntologyEnabled { get; set; }
    }
}
