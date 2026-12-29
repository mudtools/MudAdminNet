using Microsoft.Extensions.Logging.Abstractions;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.Indexing.Stages;
using MudAdmin.Modules.AiKnowledge.Application.Indexing;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Tests.Indexing.Stages;

public sealed class IndexEnrichmentPipelineTests
{
    [Fact]
    public async Task 增强器与元数据抽取器均缺失时应跳过且不抛异常()
    {
        var pipeline = CreatePipeline();

        var enhancement = await pipeline.EnhanceChunksAsync(1, 7, ["内容"], new AiRagOptions(),
            autoQuestionsOverride: null, autoSummary: true, CancellationToken.None);
        var metadata = await pipeline.ExtractMetadataAsync(1, 7, """[{"key":"dept"}]""", "内容",
            CancellationToken.None);

        Assert.Null(enhancement);
        Assert.NotNull(metadata);
        Assert.Null(metadata!.FieldsJson);
        Assert.Contains("未注册", metadata.Note);
    }

    [Fact]
    public async Task 仅注册增强器时应执行增强且元数据仍然降级()
    {
        var enhancer = new StubEnhancer();
        var pipeline = CreatePipeline(enhancer: enhancer);

        var enhancement = await pipeline.EnhanceChunksAsync(1, 7, ["内容"], new AiRagOptions
        {
            AutoKeywords = true
        }, autoQuestionsOverride: false, autoSummary: false, CancellationToken.None);
        var metadata = await pipeline.ExtractMetadataAsync(1, 7, """[{"key":"dept"}]""", "内容",
            CancellationToken.None);

        Assert.NotNull(enhancement);
        Assert.Equal(1, enhancer.Calls);
        Assert.False(enhancer.LastRequest!.AutoQuestions);
        Assert.NotNull(metadata);
        Assert.Contains("未注册", metadata!.Note);
    }

    [Fact]
    public async Task 仅注册元数据抽取器时应返回字段且增强跳过()
    {
        var extractor = new StubExtractor();
        var pipeline = CreatePipeline(extractor: extractor);

        var enhancement = await pipeline.EnhanceChunksAsync(1, 7, ["内容"], new AiRagOptions(),
            autoQuestionsOverride: null, autoSummary: true, CancellationToken.None);
        var metadata = await pipeline.ExtractMetadataAsync(1, 7, """[{"key":"dept"}]""", "内容",
            CancellationToken.None);

        Assert.Null(enhancement);
        Assert.NotNull(metadata);
        Assert.Equal("""{"dept":"财务"}""", metadata!.FieldsJson);
        Assert.Equal(1, extractor.Calls);
    }

    [Fact]
    public async Task 抽取器异常应降级为空并记录注记()
    {
        var pipeline = CreatePipeline(extractor: new ThrowingExtractor());

        var metadata = await pipeline.ExtractMetadataAsync(1, 7, """[{"key":"dept"}]""", "内容",
            CancellationToken.None);

        Assert.NotNull(metadata);
        Assert.Null(metadata!.FieldsJson);
        Assert.Contains("异常", metadata.Note);
    }

    [Fact]
    public async Task 增强器异常应降级为空结果不击穿索引()
    {
        var pipeline = CreatePipeline(enhancer: new ThrowingEnhancer());

        var enhancement = await pipeline.EnhanceChunksAsync(1, 7, ["内容"], new AiRagOptions
        {
            AutoKeywords = true
        }, autoQuestionsOverride: null, autoSummary: false, CancellationToken.None);

        Assert.NotNull(enhancement);
        Assert.Empty(enhancement!.Items);
        Assert.Contains("跳过", enhancement.Note);
    }

    private static IndexEnrichmentPipeline CreatePipeline(IAiKnowledgeChunkEnhancer? enhancer = null,
        IAiMetadataExtractor? extractor = null)
        => new(enhancer is null ? [] : [enhancer], extractor is null ? [] : [extractor],
            NullLogger<IndexEnrichmentPipeline>.Instance);

    private sealed class StubEnhancer : IAiKnowledgeChunkEnhancer
    {
        public int Calls { get; private set; }
        public AiKnowledgeChunkEnhanceRequest? LastRequest { get; private set; }

        public Task<AiKnowledgeChunkEnhanceResult> EnhanceAsync(AiKnowledgeChunkEnhanceRequest request,
            CancellationToken ct = default)
        {
            Calls++;
            LastRequest = request;
            return Task.FromResult(new AiKnowledgeChunkEnhanceResult(
                [new AiKnowledgeChunkEnhancement("摘要", "关键词", "问题")], "增强完成"));
        }
    }

    private sealed class ThrowingEnhancer : IAiKnowledgeChunkEnhancer
    {
        public Task<AiKnowledgeChunkEnhanceResult> EnhanceAsync(AiKnowledgeChunkEnhanceRequest request,
            CancellationToken ct = default)
            => throw new InvalidOperationException("enhancer down");
    }

    private sealed class StubExtractor : IAiMetadataExtractor
    {
        public int Calls { get; private set; }

        public Task<AiMetadataExtractionResult> ExtractAsync(AiMetadataExtractionRequest request,
            CancellationToken ct = default)
        {
            Calls++;
            return Task.FromResult(new AiMetadataExtractionResult("""{"dept":"财务"}""", "抽取完成"));
        }
    }

    private sealed class ThrowingExtractor : IAiMetadataExtractor
    {
        public Task<AiMetadataExtractionResult> ExtractAsync(AiMetadataExtractionRequest request,
            CancellationToken ct = default)
            => throw new InvalidOperationException("extractor down");
    }
}
