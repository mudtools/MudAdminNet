using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.Chunking;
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
    internal const int ChunkKernelVersion = 4;
    internal const int HiddenParentModelVersion = 1;

    /// <summary>
    /// embedding_input 落库契约版本：字段集或语义变更时递增，与 digest schema 版本解耦。
    /// v2 起占位块按显式内容类别回退摘要/关键词，且快照 fields 与向量输入口径一致。
    /// </summary>
    internal const int EmbeddingInputContractVersion = 2;

    /// <summary>未应用人工校对的载荷指纹占位。</summary>
    internal const string NoProofreadHash = "none";

    /// <summary>
    /// digest schema 版本锚点：字段序列整体升代。
    /// <para>
    /// v5 纳入人工校对生效载荷指纹；v6 纳入切块管线版本/哈希、manual 人工边界指纹；
    /// v7 纳入显式块内容类别语义与父子区间对齐后的分块内核。字段语义变更时必须递增本版本，禁止读取旧版摘要。
    /// </para>
    /// </summary>
    internal const int DigestSchemaVersion = 7;

    /// <summary>知识文档行上参与 digest 的解析相关输入。</summary>
    /// <param name="ParseProfile">实际生效解析档：local/mineru/docling。</param>
    /// <param name="AttachIndexEnabled">邮件/Epub 附件是否参与索引。</param>
    internal readonly record struct DocumentParseInputs(string ParseProfile, bool AttachIndexEnabled);

    /// <summary>
    /// 知识文档行上参与 digest 的切块相关输入：库级 active 管线身份与文档人工边界指纹。
    /// <para>
    /// 未绑定管线时三者均为空，库级 <c>ChunkTargetChars/Overlap/Preset/...</c> 继续参与摘要；
    /// 绑定后管线快照是唯一事实源，库级切块字段在摘要中统一中和，避免无关字段变化误判重建。
    /// </para>
    /// </summary>
    internal readonly record struct DocumentChunkInputs(long? PipelineVersionId, string? PipelineHash,
        string? ManualBoundariesHash);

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
        DocumentParseInputs parseInputs, DocumentChunkInputs chunkInputs = default,
        string effectiveProofreadHash = NoProofreadHash, string? tokenizerAssetId = null,
        EffectiveChunkingSpec? chunkSpec = null)
    {
        var contentSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content))
            .ToLowerInvariant();
        return ComputeIndexDigestFromSha256(contentSha256, knowledge, ocrMode, rag, parseInputs, chunkInputs,
            effectiveProofreadHash, tokenizerAssetId, chunkSpec);
    }

    /// <summary>
    /// 以源文件字节 SHA256 计算索引摘要：跳 OCR 的校对发布无需读取文件字节即可复用同一口径。
    /// </summary>
    internal static string ComputeIndexDigestFromSha256(string contentSha256,
        MudAdmin.Modules.AiKnowledge.Domain.AiKnowledgeBase knowledge, string ocrMode, AiRagOptions rag,
        DocumentParseInputs parseInputs, DocumentChunkInputs chunkInputs = default,
        string effectiveProofreadHash = NoProofreadHash, string? tokenizerAssetId = null,
        EffectiveChunkingSpec? chunkSpec = null)
    {
        // 摘要只序列化生效切块策略的固定字段投影：执行、门控与摘要共用同一实例，杜绝各处重复推导。
        var spec = chunkSpec ?? EffectiveChunkingSpec.Resolve(knowledge, rag, null,
            chunkInputs.ManualBoundariesHash, tokenizerAssetId);
        var manualBoundariesHash = spec.ManualBoundariesHash is null
            ? NormalizeManualHash(chunkInputs.ManualBoundariesHash)
            : spec.ManualBoundariesHash;
        // 字段序列是显式枚举：新增输入必须在此登记并递增 DigestSchemaVersion，禁止整体序列化 Options。
        var config = JsonSerializer.Serialize(new
        {
            DigestSchemaVersion,
            ChunkKernelVersion,
            HiddenParentModelVersion,
            PipelineVersion = DocumentExtractionPipeline.Version,
            knowledge.EmbeddingModelKey,
            // 只序列化最终有效执行值；Source 仅用于溯源展示，不参与摘要，避免来源标签变化误触发重建。
            spec.PipelineVersionId,
            spec.PipelineHash,
            spec.Strategy,
            spec.ChunkingPreset,
            spec.SizingUnit,
            TargetChars = spec.TargetChars,
            OverlapChars = spec.OverlapChars,
            TargetTokens = spec.TargetTokens,
            OverlapTokens = spec.OverlapTokens,
            spec.ChunkOverlapPercent,
            spec.Delimiters,
            spec.ChildrenDelimiters,
            spec.TableContextSize,
            spec.ImageContextSize,
            spec.TableRowsPerChunk,
            spec.ParentChildEnabled,
            spec.ParentTargetChars,
            spec.AutoKeywords,
            spec.AutoQuestions,
            spec.AutoSummary,
            spec.SemanticBreakpointPercentile,
            spec.SemanticCrossSectionBreak,
            spec.ChunkTokenizerModel,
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
            manualBoundariesHash,
            TokenizerAssetId = tokenizerAssetId,
            EmbeddingInputContractVersion = EmbeddingInputContractVersion,
        }, JsonDefaults.Web);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes(contentSha256));
        hash.AppendData(Encoding.UTF8.GetBytes(config));
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    private static string NormalizeManualHash(string? value)
        => string.IsNullOrWhiteSpace(value) ? NoProofreadHash : value;

    private static string NormalizeProofreadHash(string value)
        => string.IsNullOrWhiteSpace(value) ? NoProofreadHash : value.Trim();

    /// <summary>
    /// manual 人工边界指纹：结构未变时产出稳定值，边界内容变化即令旧分段失效。
    /// </summary>
    internal static string ComputeManualBoundariesHash(string? json)
        => string.IsNullOrWhiteSpace(json)
            ? NoProofreadHash
            : Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(json)))
                .ToLowerInvariant();
}
