using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiKnowledge.Application.Indexing;

/// <summary>
/// 索引摘要契约：内容或任一抽取/分块/增强配置变化都必须令旧摘要失效，否则重索引会静默复用旧分段。
/// 常量值与计算输入保持既有口径，版本号仅在算法或字段语义变更时递增。
/// </summary>
internal static class IndexDigest
{
    internal const int BasicRenderDpi = 150;
    internal const int EnhancedRenderDpi = 300;
    internal const int VisionRenderDpi = 150;
    internal const int EnhancedMaxOcrPages = 300;
    internal const int EnhancedOcrBudgetSeconds = 300;
    internal const int ChunkKernelVersion = 3;
    internal const int HiddenParentModelVersion = 1;

    internal static DocumentExtractionLimits BuildExtractionLimits(AiRagOptions limits, string? ocrMode)
    {
        if (!string.Equals(ocrMode, AiKnowledgeOcrMode.Enhanced, StringComparison.OrdinalIgnoreCase)
            && !AiKnowledgeOcrMode.IsVision(ocrMode))
        {
            return DocumentExtractionLimitsFactory.ForIndex(limits, limits.PdfOcrMaxPages,
                limits.PdfOcrBudgetSeconds, BasicRenderDpi);
        }
        return DocumentExtractionLimitsFactory.ForIndex(limits, Math.Min(limits.MaxPdfPages, EnhancedMaxOcrPages),
            EnhancedOcrBudgetSeconds, EnhancedRenderDpi);
    }

    internal static string ComputeIndexDigest(ReadOnlySpan<byte> content,
        MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge knowledge, string ocrMode, AiRagOptions rag)
    {
        var (targetChars, overlapChars) = AiKnowledgeChunkSizing.Resolve(knowledge.ChunkTargetChars,
            knowledge.ChunkOverlapChars, rag.ChunkTargetChars, rag.ChunkOverlapChars);
        var config = JsonSerializer.Serialize(new
        {
            ChunkKernelVersion,
            HiddenParentModelVersion,
            PipelineVersion = DocumentExtractionPipeline.Version,
            knowledge.EmbeddingModelKey,
            TargetChars = targetChars,
            OverlapChars = overlapChars,
            knowledge.ChunkingPreset,
            knowledge.ChunkOverlapPercent,
            rag.ChunkingStrategy,
            ParentChildEnabled = knowledge.ParentChild ?? rag.ParentChildEnabled,
            rag.ParentChunkTargetChars,
            rag.ChunkTargetTokens,
            rag.ChunkOverlapTokens,
            rag.SemanticBreakpointPercentile,
            rag.SemanticCrossSectionBreak,
            rag.AutoKeywords,
            knowledge.TableRowsPerChunk,
            AutoQuestions = string.Equals(knowledge.ChunkingPreset, AiKnowledgeChunkingPresets.Qa,
                StringComparison.OrdinalIgnoreCase)
                ? false
                : (knowledge.AutoQuestions ?? rag.AutoQuestions),
            rag.AutoSummary,
            rag.ChunkTokenizerModel,
            knowledge.MetadataSchemaJson,
            OcrMode = AiKnowledgeOcrMode.Normalize(ocrMode),
            FileNameEmbdWeight = rag.FileNameEmbdWeight,
            Extraction = BuildExtractionLimits(rag, ocrMode),
            VisualModelKey = AiKnowledgeOcrMode.IsVision(ocrMode) ? knowledge.VisualModelKey : null,
            VisionTranscriptionEnabled = AiKnowledgeOcrMode.IsVision(ocrMode)
                ? rag.VisionTranscriptionEnabled
                : (bool?)null,
        }, JsonDefaults.Web);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(content);
        hash.AppendData(Encoding.UTF8.GetBytes(config));
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }
}
