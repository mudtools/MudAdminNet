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

    [Fact]
    public void 通用更新不得变更图谱本体开关()
    {
        var entity = Create();
        Assert.Null(entity.GraphEnabled);
        Assert.Null(entity.OntologyEnabled);

        // 请求夹带编译输入开关也不得静默写入或清除库级覆盖。
        Assert.False(entity.ApplySettings(new TestSettings { GraphEnabled = false, OntologyEnabled = true }));
        Assert.Null(entity.GraphEnabled);
        Assert.Null(entity.OntologyEnabled);

        entity.ChangeGraphEnabled(true);
        entity.ChangeOntologyEnabled(true);
        Assert.False(entity.ApplySettings(new TestSettings { GraphEnabled = false, OntologyEnabled = false }));
        Assert.True(entity.GraphEnabled);
        Assert.True(entity.OntologyEnabled);
    }

    [Fact]
    public void 编译设置入口应变更图谱本体开关()
    {
        var entity = Create();

        entity.ApplyCompileSettings(new TestSettings { GraphEnabled = true, OntologyEnabled = false });
        Assert.True(entity.GraphEnabled);
        Assert.False(entity.OntologyEnabled);

        entity.ApplyCompileSettings(new TestSettings { GraphEnabled = null, OntologyEnabled = null });
        Assert.Null(entity.GraphEnabled);
        Assert.Null(entity.OntologyEnabled);
    }

    private sealed class TestSettings : IAiKnowledgeSettings
    {
        public bool? CompileEnabled { get; set; }

        public bool? ClaimsEnabled { get; set; }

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
