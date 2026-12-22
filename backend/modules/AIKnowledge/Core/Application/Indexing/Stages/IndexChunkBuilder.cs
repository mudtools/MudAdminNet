using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Infrastructure.Abstractions.Text;
using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

namespace MudAdmin.Modules.AiKnowledge.Application.Indexing;

public sealed partial class IndexChunkBuilder(
    KnowledgeChunker chunker,
    IOptions<AiRagOptions> ragOptions,
    IOptions<AiVectorStoreOptions> vectorOptions,
    ILogger<IndexChunkBuilder> logger)
{
    public bool RequiresSentenceEmbeddings(string? preset) => chunker.RequiresSentenceEmbeddings(preset);

    public IReadOnlyList<SentenceSpan> SplitSentences(string text, ChunkSizingOverride sizing)
        => chunker.SplitSentences(text, sizing);

    public static IReadOnlyList<SentenceVector> BuildSentenceVectors(IReadOnlyList<SentenceSpan> sentences,
        IReadOnlyList<ReadOnlyMemory<float>> embeddings)
        => sentences
            .Select((sentence, index) => new SentenceVector(sentence, embeddings[index]))
            .ToArray();

    public static bool IsQaPreset(AiKnowledgeRow knowledge)
        => string.Equals(knowledge.ChunkingPreset, AiKnowledgeChunkingPresets.Qa, StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<TextChunk> ChunkForIndex(AiKnowledgeRow knowledge, AiKnowledgeIndexLease lease,
        DocumentTextResult extracted, ChunkSizingOverride sizing, IReadOnlyList<SentenceVector>? sentenceVectors,
        ICollection<string> chunkNotes)
    {
        var parentChild = knowledge.ParentChild ?? ragOptions.Value.ParentChildEnabled;
        return chunker.Chunk(
            new ChunkRequest(extracted.Sections, extracted.Text, sentenceVectors, lease.FileName,
                knowledge.Id, lease.DocumentId),
            new ChunkPolicy(knowledge.ChunkingPreset, sizing, knowledge.ChunkOverlapPercent,
                parentChild, knowledge.TableRowsPerChunk),
            chunkNotes);
    }

    public static TextChunk[] VisibleChunks(IReadOnlyList<TextChunk> textChunks)
        => textChunks.Where(chunk => chunk.IsVisible).ToArray();

    public static string[] EnhanceInputs(TextChunk[] visibleChunks)
        => visibleChunks
            .Select(chunk => AiChunkVectorText.Resolve(chunk.Text, chunk.Keywords))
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
                summary);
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
                $"（本库将产出 {chunkCount} 段），请切换 PgVector/Qdrant 或拆分知识库");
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
        AiKnowledgeChunkEnhanceResult? enhancement, IReadOnlyList<ReadOnlyMemory<float>> vectors)
    {
        var chunks = new AiKnowledgeIndexChunk[textChunks.Count];
        var visibleIndex = 0;
        for (var index = 0; index < textChunks.Count; index++)
        {
            var chunk = textChunks[index];
            var enriched = default(AiKnowledgeChunkEnhancement);
            var vector = ReadOnlyMemory<float>.Empty;
            var tokenCount = 0;
            if (chunk.IsVisible)
            {
                enriched = enhancement?.Items is { } items && visibleIndex < items.Count
                    ? items[visibleIndex]
                    : null;
                vector = vectors[visibleIndex];
                tokenCount = TokenCounter.Count(ragOptions.Value.ChunkTokenizerModel, chunk.Text);
                visibleIndex++;
            }
            chunks[index] = new AiKnowledgeIndexChunk(index + 1, chunk.Text, tokenCount, vector,
                chunk.StartPosition, chunk.EndPosition, chunk.Heading, chunk.Page, chunk.Top, chunk.Left,
                chunk.ParentKey, chunk.IsVisible, chunk.PrefixText,
                MergeKeywords(MergeKeywords(chunk.Keywords, enriched?.Summary), enriched?.Keywords),
                chunk.Questions ?? enriched?.Questions, SemanticSourceOf(chunk), chunk.SemanticDescription,
                enriched?.Summary, MediaRefsJson: chunk.MediaRefsJson);
        }
        return chunks;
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
