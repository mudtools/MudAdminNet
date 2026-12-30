using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Infrastructure.Abstractions.Text;
using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.Modules.AiKnowledge.Application.Indexing.Stages;
using MudAdmin.Modules.AiKnowledge.Application.Indexing;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Serialization;
using System.Text.Json;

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
            [Outcome(0, new float[] { 1, 0 }), Outcome(1, new float[] { 0, 1 })]);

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

    [Fact]
    public void 构建索引分段应写入嵌入输入快照并在缺上下文时为空()
    {
        var builder = CreateBuilder(AiVectorStoreOptions.BuiltIn);
        var chunks = new[]
        {
            new TextChunk { Text = "正文", ChunkIndex = 0, Keywords = "关键词" },
            // 占位块与 RegionSemanticApplier 同口径：正文空、关键词来自区域语义描述。
            new TextChunk
            {
                Text = "",
                ChunkIndex = 1,
                Keywords = "架构图关键词",
                SemanticDescription = "架构图描述"
            }
        };
        var enhancement = new AiKnowledgeChunkEnhanceResult(
        [
            new AiKnowledgeChunkEnhancement(null, null, "摘要"),
            new AiKnowledgeChunkEnhancement("区域词", null, "区域摘要")
        ]);
        var vectors = new[]
        {
            Outcome(0, new float[] { 1, 0 }),
            Outcome(1, new float[] { 0, 1 })
        };

        var withoutContext = builder.BuildIndexChunks(chunks, enhancement, vectors);
        Assert.All(withoutContext, chunk => Assert.Null(chunk.EmbeddingInputJson));

        var context = new AiKnowledgeEmbeddingInputContext("文档标题", 0.25, "bpe-asset", ModelKey, 3);
        var withContext = builder.BuildIndexChunks(chunks, enhancement, vectors, context);

        var input = JsonSerializer.Deserialize<AiKnowledgeEmbeddingInput>(
            withContext[0].EmbeddingInputJson!, JsonDefaults.Storage);
        Assert.NotNull(input);
        Assert.Equal("文档标题", input!.Title);
        Assert.Equal(0.25, input.TitleWeight);
        Assert.Equal("bpe-asset", input.TokenizerAssetId);
        Assert.Equal(ModelKey, input.EmbeddingModelKey);
        Assert.Equal(3, input.Dimension);
        // 与向量文本同口径：摘要存在时前置；占位块按「摘要 + 区域关键词」拼接。
        Assert.Equal(["摘要", "正文"], input.Fields);
        var placeholder = JsonSerializer.Deserialize<AiKnowledgeEmbeddingInput>(
            withContext[1].EmbeddingInputJson!, JsonDefaults.Storage);
        Assert.NotNull(placeholder);
        Assert.Equal(["区域摘要", "架构图关键词"], placeholder!.Fields);
    }

    [Fact]
    public void token计数降级应写入索引诊断注记()
    {
        var rag = new AiRagOptions
        {
            ChunkTargetChars = 100,
            ChunkOverlapChars = 10,
            ChunkTokenizerModel = "unknown-embedding-model"
        };
        var builder = new IndexChunkBuilder(new KnowledgeChunker(Options.Create(rag)), Options.Create(rag),
            Options.Create(new AiVectorStoreOptions { Provider = AiVectorStoreOptions.BuiltIn }),
            new EmbeddingTokenCounter(), NullLogger<IndexChunkBuilder>.Instance);
        var chunks = new[] { new TextChunk { Text = "正文", ChunkIndex = 0 } };
        var notes = new List<string>();

        builder.BuildIndexChunks(chunks, null,
            [Outcome(0, new float[] { 1, 0 })], null, notes);

        var note = Assert.Single(notes);
        Assert.StartsWith("tokenizer_fallback=", note);
        Assert.Contains("tokenizer_mode=fallback", note);
    }

    [Fact]
    public void 块级token计数应按模型卡口径并在降级时留痕()
    {
        var chunks = new[] { new TextChunk { Text = "中文正文", ChunkIndex = 0 } };
        var vectors = new[] { Outcome(0, new float[] { 1, 0 }) };

        // 无模型上下文：沿用库级分词模型（真实编码），不产生降级注记。
        var defaultNotes = new List<string>();
        var defaultChunk = CreateBuilder(AiVectorStoreOptions.BuiltIn, tokenizerModel: "gpt-4")
            .BuildIndexChunks(chunks, null, vectors, null, defaultNotes);
        Assert.Empty(defaultNotes);
        Assert.Equal(TokenCounter.Count("gpt-4", "中文正文"), defaultChunk[0].TokenCount);

        // 模型卡声明的编码器不可用：按启发式估算并显式留痕。
        var heuristicNotes = new List<string>();
        var heuristicChunk = CreateBuilder(AiVectorStoreOptions.BuiltIn, tokenizerModel: "gpt-4")
            .BuildIndexChunks(chunks, null, vectors,
                new AiKnowledgeEmbeddingInputContext("文档标题", 0, null, "unknown-embedding-model", 3),
                heuristicNotes);
        Assert.Contains(heuristicNotes, note => note.Contains("tokenizer_mode=fallback"));
        Assert.Equal(TokenCounter.Heuristic("中文正文"), heuristicChunk[0].TokenCount);

        // 模型卡声明词表资产但加载失败：即便回落到内置真实编码，也按资产缺失告警。
        var assetNotes = new List<string>();
        var assetChunk = CreateBuilder(AiVectorStoreOptions.BuiltIn, tokenizerModel: "gpt-4")
            .BuildIndexChunks(chunks, null, vectors,
                new AiKnowledgeEmbeddingInputContext("文档标题", 0, "missing.tiktoken", "gpt-4", 3),
                assetNotes);
        Assert.Contains(assetNotes, note => note.Contains("tokenizer_mode=asset_missing"));
        Assert.Equal(TokenCounter.Count("gpt-4", "中文正文"), assetChunk[0].TokenCount);
    }

    [Fact]
    public void 空文本块不应产生tokenizer降级注记()
    {
        var rag = new AiRagOptions { ChunkTokenizerModel = "unknown-embedding-model" };
        var builder = new IndexChunkBuilder(new KnowledgeChunker(Options.Create(rag)), Options.Create(rag),
            Options.Create(new AiVectorStoreOptions { Provider = AiVectorStoreOptions.BuiltIn }),
            new EmbeddingTokenCounter(), NullLogger<IndexChunkBuilder>.Instance);
        var chunks = new[] { new TextChunk { Text = "", ChunkIndex = 0 } };
        var notes = new List<string>();

        var indexed = builder.BuildIndexChunks(chunks, null,
            [new ChunkVectorOutcome(0, ReadOnlyMemory<float>.Empty, AiKnowledgeChunkVectorStatus.Embedded)],
            null, notes);

        Assert.Empty(notes);
        Assert.Equal(0, indexed[0].TokenCount);
    }

    private static ChunkVectorOutcome Outcome(int index, float[] vector)
        => new(index, new ReadOnlyMemory<float>(vector), AiKnowledgeChunkVectorStatus.Embedded);

    private static IndexChunkBuilder CreateBuilder(string provider, int builtInMaxChunks = 0,
        int oneChunkSoftLimit = 0, string tokenizerModel = "o200k_base")
    {
        var rag = new AiRagOptions
        {
            ChunkTargetChars = 100,
            ChunkOverlapChars = 10,
            ChunkTokenizerModel = tokenizerModel,
            OneChunkSoftLimit = oneChunkSoftLimit
        };
        return new IndexChunkBuilder(new KnowledgeChunker(Options.Create(rag)), Options.Create(rag),
            Options.Create(new AiVectorStoreOptions
            {
                Provider = provider,
                BuiltInMaxChunks = builtInMaxChunks
            }),
            new EmbeddingTokenCounter(),
            NullLogger<IndexChunkBuilder>.Instance);
    }
}
