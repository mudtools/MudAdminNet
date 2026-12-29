using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Indexing.Stages;

public sealed partial class IndexEnrichmentPipeline(
    IEnumerable<IAiKnowledgeChunkEnhancer> chunkEnhancers,
    IEnumerable<IAiMetadataExtractor> metadataExtractors,
    ILogger<IndexEnrichmentPipeline> logger)
{
    public async Task<AiKnowledgeChunkEnhanceResult?> EnhanceChunksAsync(long documentId, long ownerId,
        string[] texts, AiRagOptions options, bool? autoQuestionsOverride, bool autoSummary, CancellationToken ct)
    {
        var autoQuestions = autoQuestionsOverride ?? options.AutoQuestions;
        var chunkEnhancer = chunkEnhancers.FirstOrDefault();
        if (chunkEnhancer is null || texts.Length == 0
            || (!options.AutoKeywords && !autoQuestions && !autoSummary))
        {
            return null;
        }
        var budget = Math.Clamp(options.MaxEnhanceBlocksPerDocument, 0, texts.Length);
        if (budget == 0)
        {
            return null;
        }

        try
        {
            var result = await chunkEnhancer.EnhanceAsync(
                new AiKnowledgeChunkEnhanceRequest(texts, ownerId, budget, autoQuestions, autoSummary), ct);
            if (!string.IsNullOrWhiteSpace(result.Note))
            {
                Log.EnhancementNote(logger, documentId, result.Note);
            }
            return result;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.EnhancementFailed(logger, ex);
            return new AiKnowledgeChunkEnhanceResult(
                Array.Empty<AiKnowledgeChunkEnhancement>(), "分块增强异常，已跳过（索引继续）");
        }
    }

    public async Task<AiMetadataExtractionResult?> ExtractMetadataAsync(long documentId, long ownerId,
        string? metadataSchemaJson, string content, CancellationToken ct)
    {
        var schema = AiKnowledgeMetadataSchema.Parse(metadataSchemaJson);
        if (schema.Count == 0 || string.IsNullOrWhiteSpace(content))
        {
            return null;
        }
        var metadataExtractor = metadataExtractors.FirstOrDefault();
        if (metadataExtractor is null)
        {
            return new AiMetadataExtractionResult(null, "元数据抽取器未注册，已跳过文档元数据抽取");
        }

        try
        {
            var result = await metadataExtractor.ExtractAsync(
                new AiMetadataExtractionRequest(schema, content, ownerId), ct);
            if (!string.IsNullOrWhiteSpace(result.Note))
            {
                Log.MetadataNote(logger, documentId, result.Note);
            }
            return result;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.MetadataFailed(logger, documentId, ex);
            return new AiMetadataExtractionResult(null, "文档元数据抽取异常，已跳过（索引继续）");
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "分块增强注记：documentId={DocumentId}，{Note}")]
        public static partial void EnhancementNote(ILogger logger, long documentId, string? note);

        [LoggerMessage(Level = LogLevel.Warning, Message = "分块关键词/问题增强异常，已跳过分块增强")]
        public static partial void EnhancementFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Debug, Message = "文档元数据抽取注记：documentId={DocumentId}，{Note}")]
        public static partial void MetadataNote(ILogger logger, long documentId, string? note);

        [LoggerMessage(Level = LogLevel.Warning, Message = "文档元数据抽取失败：documentId={DocumentId}")]
        public static partial void MetadataFailed(ILogger logger, long documentId, Exception exception);
    }
}
