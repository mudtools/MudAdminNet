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

    /// <summary>未应用人工校对的载荷指纹占位。</summary>
    internal const string NoProofreadHash = "none";

    /// <summary>
    /// digest schema 版本锚点：字段序列整体升代。v5 纳入人工校对生效载荷指纹，
    /// 使「同文件 + 同配置 + 同校对内容」的普通重跑与校对增量发布产出同一摘要。
    /// </summary>
    internal const int DigestSchemaVersion = 5;

    /// <summary>知识文档行上参与 digest 的解析相关输入。</summary>
    /// <param name="ParseProfile">实际生效解析档：local/mineru/docling。</param>
    /// <param name="AttachIndexEnabled">邮件/Epub 附件是否参与索引。</param>
    internal readonly record struct DocumentParseInputs(string ParseProfile, bool AttachIndexEnabled);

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
        MudAdmin.Modules.AiKnowledge.Domain.AiKnowledgeBase knowledge, string ocrMode, AiRagOptions rag,
        DocumentParseInputs parseInputs, string effectiveProofreadHash = NoProofreadHash)
    {
        var contentSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content))
            .ToLowerInvariant();
        return ComputeIndexDigestFromSha256(contentSha256, knowledge, ocrMode, rag, parseInputs,
            effectiveProofreadHash);
    }

    /// <summary>
    /// 以源文件字节 SHA256 计算索引摘要：跳 OCR 的校对发布无需读取文件字节即可复用同一口径。
    /// </summary>
    internal static string ComputeIndexDigestFromSha256(string contentSha256,
        MudAdmin.Modules.AiKnowledge.Domain.AiKnowledgeBase knowledge, string ocrMode, AiRagOptions rag,
        DocumentParseInputs parseInputs, string effectiveProofreadHash = NoProofreadHash)
    {
        var (targetChars, overlapChars) = AiKnowledgeChunkSizing.Resolve(knowledge.ChunkTargetChars,
            knowledge.ChunkOverlapChars, rag.ChunkTargetChars, rag.ChunkOverlapChars);
        // 字段序列是显式枚举：新增输入必须在此登记并递增 DigestSchemaVersion，禁止整体序列化 Options。
        var config = JsonSerializer.Serialize(new
        {
            DigestSchemaVersion,
            ChunkKernelVersion,
            HiddenParentModelVersion,
            PipelineVersion = DocumentExtractionPipeline.Version,
            knowledge.EmbeddingModelKey,
            TargetChars = targetChars,
            OverlapChars = overlapChars,
            knowledge.ChunkingPreset,
            knowledge.ChunkOverlapPercent,
            rag.ChunkOverlappedPercent,
            rag.ChunkDelimiters,
            rag.ChunkChildrenDelimiters,
            rag.TableContextSize,
            rag.ImageContextSize,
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
            EffectiveProofreadHash = NormalizeProofreadHash(effectiveProofreadHash),
            parseInputs.ParseProfile,
            parseInputs.AttachIndexEnabled,
            rag.MediaRefsEnabled,
            FileNameEmbdWeight = rag.FileNameEmbdWeight,
            Extraction = BuildExtractionLimits(rag, ocrMode),
            VisualModelKey = AiKnowledgeOcrMode.IsVision(ocrMode) ? knowledge.VisualModelKey : null,
            VisionTranscriptionEnabled = AiKnowledgeOcrMode.IsVision(ocrMode)
                ? rag.VisionTranscriptionEnabled
                : (bool?)null,
        }, JsonDefaults.Web);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes(contentSha256));
        hash.AppendData(Encoding.UTF8.GetBytes(config));
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    private static string NormalizeProofreadHash(string value)
        => string.IsNullOrWhiteSpace(value) ? NoProofreadHash : value.Trim();
}
