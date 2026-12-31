using System.Text.Json;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Infrastructure.Abstractions.Text;
using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.Modules.AiKnowledge.Application.Chunking.Pipeline;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Serialization;


namespace MudAdmin.Modules.AiKnowledge.Application.Indexing.Stages;

public sealed partial class IndexChunkBuilder(
    KnowledgeChunker chunker,
    IOptions<AiRagOptions> ragOptions,
    IOptions<AiVectorStoreOptions> vectorOptions,
    IEmbeddingTokenCounter tokenCounter,
    ILogger<IndexChunkBuilder> logger)
{
    public bool RequiresSentenceEmbeddings(string? preset) => chunker.RequiresSentenceEmbeddings(preset);

    public bool RequiresSentenceEmbeddings(ChunkPolicy policy) => chunker.RequiresSentenceEmbeddings(policy);

    /// <summary>按生效策略快照判定句向量需求，门控与切块不再各自推导。</summary>
    public static bool RequiresSentenceEmbeddings(EffectiveChunkingSpec spec) => spec.RequiresSentenceEmbeddings;

    public IReadOnlyList<SentenceSpan> SplitSentences(string text, ChunkSizingOverride sizing)
        => chunker.SplitSentences(text, sizing);

    public IReadOnlyList<SentenceSpan> SplitSentences(string text, ChunkPolicy policy)
        => chunker.SplitSentences(text, policy);

    public static IReadOnlyList<SentenceVector> BuildSentenceVectors(IReadOnlyList<SentenceSpan> sentences,
        IReadOnlyList<ReadOnlyMemory<float>> embeddings)
        => sentences
            .Select((sentence, index) => new SentenceVector(sentence, embeddings[index]))
            .ToArray();

    public IReadOnlyList<TextChunk> ChunkForIndex(AiKnowledgeBase knowledge, AiKnowledgeDocument document,
        AiKnowledgeChunkPipelineExecution? pipeline, EffectiveChunkingSpec spec, string fileName,
        DocumentTextResult extracted, IReadOnlyList<SentenceVector>? sentenceVectors,
        ICollection<string> chunkNotes)
    {
        var chunks = chunker.Chunk(
            new ChunkRequest(extracted.Sections, extracted.Text, sentenceVectors, fileName,
                knowledge.Id, document.Id),
            spec.ToChunkPolicy(document, pipeline),
            chunkNotes);
        // 落库前二次校验：后处理（媒体引用/增强）不得改写坐标，且父子包含关系必须成立。
        ChunkCoordinateContract.Verify(extracted.Text, chunks);
        return chunks;
    }

    public static TextChunk[] VisibleChunks(IReadOnlyList<TextChunk> textChunks)
        => textChunks.Where(chunk => chunk.IsVisible).ToArray();

    public static string[] EnhanceInputs(TextChunk[] visibleChunks)
        => visibleChunks
            .Select(chunk => AiChunkVectorText.Resolve(chunk.Text, chunk.Keywords, contentKind: chunk.ContentKind))
            .ToArray();

    public static string[] ResolveVectorTexts(TextChunk[] visibleChunks, AiKnowledgeChunkEnhanceResult? enhancement)
    {
        var texts = new string[visibleChunks.Length];
        for (var index = 0; index < visibleChunks.Length; index++)
        {
            var summary = enhancement?.Items is { } items && index < items.Count
                ? items[index].Summary
                : null;
            texts[index] = AiChunkVectorText.Resolve(visibleChunks[index].Text, visibleChunks[index].Keywords,
                summary, visibleChunks[index].ContentKind);
        }
        return texts;
    }

    public void EnsureBuiltInCapacity(int chunkCount)
    {
        if (!string.Equals(vectorOptions.Value.Provider, AiVectorStoreOptions.BuiltIn,
                StringComparison.OrdinalIgnoreCase))
        {
            return;
        }
        var maxChunks = vectorOptions.Value.BuiltInMaxChunks;
        if (maxChunks > 0 && chunkCount > maxChunks)
        {
            throw new ServiceException(
                $"当前向量存储「{vectorOptions.Value.Provider}」仅支持不超过 {maxChunks} 分段的知识库" +
                $"（本库将向量化 {chunkCount} 个可见分段，不含隐藏父块），请切换 PgVector/Qdrant 或拆分知识库");
        }
    }

    public string? BuildOversizeNote(long documentId, string[] texts)
    {
        var softLimit = ragOptions.Value.OneChunkSoftLimit;
        if (softLimit <= 0 || texts.Length == 0)
        {
            return null;
        }
        var longest = texts.Max(text => text.Length);
        if (longest <= softLimit)
        {
            return null;
        }
        Log.OversizedChunk(logger, documentId, longest, softLimit);
        return $"存在超大分段（最长 {longest} 字符，超过软上限 {softLimit}），" +
               "建议改用非 one 预设或调小分块目标字符数";
    }

    public AiKnowledgeIndexChunk[] BuildIndexChunks(IReadOnlyList<TextChunk> textChunks,
        AiKnowledgeChunkEnhanceResult? enhancement, IReadOnlyList<ChunkVectorOutcome> vectorOutcomes,
        AiKnowledgeEmbeddingInputContext? embedding = null, ICollection<string>? tokenFallbackNotes = null)
    {
        var chunks = new AiKnowledgeIndexChunk[textChunks.Count];
        var visibleIndex = 0;
        var tokenizerFallbackNoted = false;
        for (var index = 0; index < textChunks.Count; index++)
        {
            var chunk = textChunks[index];
            var enriched = default(AiKnowledgeChunkEnhancement);
            var vector = ReadOnlyMemory<float>.Empty;
            var outcome = chunk.IsVisible
                ? vectorOutcomes[visibleIndex]
                : ChunkVectorOutcome.Empty(index, AiKnowledgeChunkVectorStatus.NotApplicableHidden, null);
            var tokenCount = 0;
            string? embeddingInputJson = null;
            if (chunk.IsVisible)
            {
                enriched = enhancement?.Items is { } items && visibleIndex < items.Count
                    ? items[visibleIndex]
                    : null;
                vector = outcome.Vector;
                tokenCount = CountTokens(chunk.Text);
                embeddingInputJson = embedding is null
                    ? null
                    : SerializeEmbeddingInput(embedding.Value, chunk, enriched?.Summary);
                visibleIndex++;
            }
            chunks[index] = new AiKnowledgeIndexChunk(index + 1, chunk.Text, tokenCount, vector,
                chunk.StartPosition, chunk.EndPosition, chunk.Heading, chunk.HeadingLevel, chunk.Page,
                chunk.Top, chunk.Left,
                chunk.ParentKey, chunk.IsVisible, chunk.PrefixText,
                MergeKeywords(MergeKeywords(chunk.Keywords, enriched?.Summary), enriched?.Keywords),
                chunk.Questions ?? enriched?.Questions, SemanticSourceOf(chunk), chunk.SemanticDescription,
                enriched?.Summary, chunk.SourceKind ?? AiKnowledgeChunk.SourceKindAuto, chunk.PipelineVersionId,
                chunk.MediaRefsJson, embeddingInputJson,
                chunk.IsVisible ? outcome.Status : AiKnowledgeChunkVectorStatus.NotApplicableHidden,
                chunk.IsVisible ? outcome.ReasonCode : null,
                chunk.IsVisible && outcome.HasVector ? vector.Length / sizeof(float) : 0,
                chunk.ContentKind);
        }
        return chunks;

        /// <summary>
        /// 块级 token 计数唯一走 <see cref="IEmbeddingTokenCounter"/>，且与向量输入同口径：
        /// 有模型上下文时用模型卡的 <c>EmbeddingModelKey</c>/<c>TokenizerAssetId</c>，否则回落库级分词模型。
        /// 档位偏离（启发式或词表资产缺失）必须上报指标并写诊断注记，禁止静默降级。
        /// </summary>
        int CountTokens(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                // 空文本没有可分词内容：直接返回 0，不应触发启发式降级计数与诊断注记。
                return 0;
            }

            var modelKey = embedding is { } context && !string.IsNullOrWhiteSpace(context.EmbeddingModelKey)
                ? context.EmbeddingModelKey
                : ragOptions.Value.ChunkTokenizerModel;
            var count = tokenCounter.Count(modelKey, embedding?.TokenizerAssetId, text);
            var label = count.FallbackLabel;
            if (label is not (EmbeddingTokenizerModes.Real or EmbeddingTokenizerModes.Asset))
            {
                AiKnowledgeMetrics.OnTokenizerFallback(label);
                if (!tokenizerFallbackNoted && tokenFallbackNotes is not null)
                {
                    tokenizerFallbackNoted = true;
                    tokenFallbackNotes.Add(
                        $"tokenizer_fallback=块级 token 计数未按模型卡口径完成（tokenizer_mode={label}" +
                        (string.IsNullOrWhiteSpace(count.Detail) ? "" : $"，{count.Detail}") +
                        "），块大小与嵌入预算按降级档位估算");
                }
            }

            return count.Tokens;
        }
    }

    /// <summary>
    /// 生成块的 embedding 输入快照：fields 记录实际参与向量拼接的片段（与 AiChunkVectorText.Resolve 同口径）。
    /// </summary>
    private static string? SerializeEmbeddingInput(AiKnowledgeEmbeddingInputContext context, TextChunk chunk,
        string? summary)
    {
        var fields = ResolveVectorFields(chunk, summary);
        return JsonSerializer.Serialize(
            new AiKnowledgeEmbeddingInput(context.Title, fields, context.TitleWeight, context.TokenizerAssetId,
                context.EmbeddingModelKey, context.Dimension),
            JsonDefaults.Storage);
    }

    private static List<string> ResolveVectorFields(TextChunk chunk, string? summary)
    {
        if (chunk.ContentKind != ChunkContentKind.Placeholder && !string.IsNullOrWhiteSpace(chunk.Text))
        {
            return string.IsNullOrWhiteSpace(summary) ? [chunk.Text] : [summary, chunk.Text];
        }
        var parts = new List<string>(2);
        if (!string.IsNullOrWhiteSpace(summary))
        {
            parts.Add(summary);
        }
        if (!string.IsNullOrWhiteSpace(chunk.Keywords))
        {
            parts.Add(chunk.Keywords);
        }
        return parts;
    }

    private static string? MergeKeywords(string? chunkKeywords, string? enhancedKeywords)
    {
        if (string.IsNullOrWhiteSpace(chunkKeywords))
        {
            return string.IsNullOrWhiteSpace(enhancedKeywords) ? null : enhancedKeywords;
        }
        if (string.IsNullOrWhiteSpace(enhancedKeywords))
        {
            return chunkKeywords;
        }
        return $"{chunkKeywords},{enhancedKeywords}";
    }

    private static string? SemanticSourceOf(TextChunk chunk)
        => string.IsNullOrWhiteSpace(chunk.Text) && !string.IsNullOrWhiteSpace(chunk.SemanticDescription)
            ? AiKnowledgeChunk.SemanticSourceRegionDescription
            : null;

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "知识文档存在超大分段：documentId={DocumentId}，最长 {LongestChars} 字符，超过软上限 {SoftLimit}")]
        public static partial void OversizedChunk(ILogger logger, long documentId, int longestChars, int softLimit);
    }
}
