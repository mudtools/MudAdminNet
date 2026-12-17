using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.Modules.AiKnowledge.Application.Indexing;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

namespace MudAdmin.Modules.AiKnowledge.Tests.Indexing.Stages;

public sealed class IndexChunkBuilderTests
{
    private const string ModelKey = "embedding";

    [Fact]
    public void 内置向量库分段数超过硬护栏应拒绝()
    {
        var builder = CreateBuilder(AiVectorStoreOptions.BuiltIn, builtInMaxChunks: 2);

        var exception = Assert.Throws<ServiceException>(() => builder.EnsureBuiltInCapacity(3));

        Assert.Contains("仅支持不超过 2 分段", exception.Message);
        builder.EnsureBuiltInCapacity(2);
    }

    [Fact]
    public void 外部向量库不受内置分段硬护栏限制()
    {
        var builder = CreateBuilder(AiVectorStoreOptions.Qdrant, builtInMaxChunks: 1);

        builder.EnsureBuiltInCapacity(100);
    }

    [Fact]
    public void 超大块软护栏应返回注记但不阻断()
    {
        var builder = CreateBuilder(AiVectorStoreOptions.BuiltIn, oneChunkSoftLimit: 10);

        var note = builder.BuildOversizeNote(200, ["短文本", new string('长', 11)]);

        Assert.NotNull(note);
        Assert.Contains("超过软上限 10", note!);
        Assert.Null(builder.BuildOversizeNote(200, ["短文本"]));
    }

    [Fact]
    public void 构建索引分段应合并关键词并识别空正文语义来源()
    {
        var builder = CreateBuilder(AiVectorStoreOptions.BuiltIn);
        var chunks = new[]
        {
            new TextChunk
            {
                Text = "正文内容",
                ChunkIndex = 0,
                Keywords = "分块词",
                StartPosition = 0,
                EndPosition = 4
            },
            new TextChunk
            {
                Text = "",
                ChunkIndex = 1,
                SemanticDescription = "架构图描述"
            },
            new TextChunk
            {
                Text = "隐藏父块",
                ChunkIndex = 2,
                IsVisible = false,
                ParentKey = "parent-1"
            }
        };
        var enhancement = new AiKnowledgeChunkEnhanceResult(
        [
            new AiKnowledgeChunkEnhancement("增强词", "增强问题", "增强摘要"),
            new AiKnowledgeChunkEnhancement("区域词", null, null)
        ]);

        var result = builder.BuildIndexChunks(chunks, enhancement,
            [new ReadOnlyMemory<float>(new float[] { 1, 0 }), new ReadOnlyMemory<float>(new float[] { 0, 1 })]);

        Assert.Equal(3, result.Length);
        Assert.Equal(1, result[0].ChunkNo);
        Assert.Equal("分块词,增强摘要,增强词", result[0].Keywords);
        Assert.Equal("增强问题", result[0].Questions);
        Assert.Null(result[0].SemanticSource);
        Assert.Equal(MudAdmin.Infrastructure.Abstractions.Text.TokenCounter.Count("o200k_base", "正文内容"),
            result[0].TokenCount);

        Assert.Equal(2, result[1].ChunkNo);
        Assert.Equal(AiKnowledgeChunk.SemanticSourceRegionDescription, result[1].SemanticSource);
        Assert.Equal("区域词", result[1].Keywords);

        Assert.Equal(3, result[2].ChunkNo);
        Assert.False(result[2].IsVisible);
        Assert.Equal("parent-1", result[2].ParentKey);
        Assert.Equal(0, result[2].TokenCount);
        Assert.True(result[2].Vector.IsEmpty);
    }

    [Fact]
    public void 向量文本解析应在摘要存在时前置拼接摘要()
    {
        var visible = new[]
        {
            new TextChunk { Text = "正文", ChunkIndex = 0, Keywords = "关键词" },
            new TextChunk { Text = "正文二", ChunkIndex = 1 }
        };
        var enhancement = new AiKnowledgeChunkEnhanceResult(
            [new AiKnowledgeChunkEnhancement(null, null, "摘要一")]);

        var texts = IndexChunkBuilder.ResolveVectorTexts(visible, enhancement);

        Assert.Equal("摘要一\n正文", texts[0]);
        Assert.Equal("正文二", texts[1]);
    }

    private static IndexChunkBuilder CreateBuilder(string provider, int builtInMaxChunks = 0,
        int oneChunkSoftLimit = 0)
    {
        var rag = new AiRagOptions
        {
            ChunkTargetChars = 100,
            ChunkOverlapChars = 10,
            ChunkTokenizerModel = "o200k_base",
            OneChunkSoftLimit = oneChunkSoftLimit
        };
        return new IndexChunkBuilder(new KnowledgeChunker(Options.Create(rag)), Options.Create(rag),
            Options.Create(new AiVectorStoreOptions
            {
                Provider = provider,
                BuiltInMaxChunks = builtInMaxChunks
            }),
            NullLogger<IndexChunkBuilder>.Instance);
    }
}
