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

    /// <summary>
    /// embedding_input 落库契约版本（FR-KB-02）：字段集或语义变更时递增，与 digest schema 版本解耦。
    /// </summary>
    internal const int EmbeddingInputContractVersion = 1;

    /// <summary>未应用人工校对的载荷指纹占位。</summary>
    internal const string NoProofreadHash = "none";

    /// <summary>
    /// digest schema 版本锚点：字段序列整体升代。
    /// <para>
    /// v5 纳入人工校对生效载荷指纹；v6 纳入切块管线版本/哈希、manual 人工边界指纹，
    /// 并预留 tokenizer 资产 id 与 embedding_input 契约版本两个输入位——Phase 2
    /// （FR-KB-01/02）只切换取值来源，不改变字段语义，因此不再升代。
    /// </para>
    /// </summary>
    internal const int DigestSchemaVersion = 6;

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
        string effectiveProofreadHash = NoProofreadHash, string? tokenizerAssetId = null)
    {
        var contentSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content))
            .ToLowerInvariant();
        return ComputeIndexDigestFromSha256(contentSha256, knowledge, ocrMode, rag, parseInputs, chunkInputs,
            effectiveProofreadHash, tokenizerAssetId);
    }

    /// <summary>
    /// 以源文件字节 SHA256 计算索引摘要：跳 OCR 的校对发布无需读取文件字节即可复用同一口径。
    /// </summary>
    internal static string ComputeIndexDigestFromSha256(string contentSha256,
        MudAdmin.Modules.AiKnowledge.Domain.AiKnowledgeBase knowledge, string ocrMode, AiRagOptions rag,
        DocumentParseInputs parseInputs, DocumentChunkInputs chunkInputs = default,
        string effectiveProofreadHash = NoProofreadHash, string? tokenizerAssetId = null)
    {
        var (targetChars, overlapChars) = AiKnowledgeChunkSizing.Resolve(knowledge.ChunkTargetChars,
            knowledge.ChunkOverlapChars, rag.ChunkTargetChars, rag.ChunkOverlapChars);
        // 未设置人工边界与显式 none 同值：空指纹统一折叠为占位符，避免调用方传 null 时产出第二套口径。
        var manualBoundariesHash = string.IsNullOrWhiteSpace(chunkInputs.ManualBoundariesHash)
            ? NoProofreadHash
            : chunkInputs.ManualBoundariesHash;
        // 库级 active 绑定存在时，管线快照为唯一切块事实源：库级切块字段全部中和（不参与摘要）。
        var pipelineBound = chunkInputs.PipelineVersionId is not null;
        if (pipelineBound)
        {
            targetChars = 0;
            overlapChars = 0;
        }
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
            ChunkingPreset = pipelineBound ? null : knowledge.ChunkingPreset,
            ChunkOverlapPercent = pipelineBound ? (int?)null : knowledge.ChunkOverlapPercent,
            rag.ChunkOverlappedPercent,
            rag.ChunkDelimiters,
            rag.ChunkChildrenDelimiters,
            rag.TableContextSize,
            rag.ImageContextSize,
            rag.ChunkingStrategy,
            ParentChildEnabled = pipelineBound ? false : knowledge.ParentChild ?? rag.ParentChildEnabled,
            rag.ParentChunkTargetChars,
            rag.ChunkTargetTokens,
            rag.ChunkOverlapTokens,
            rag.SemanticBreakpointPercentile,
            rag.SemanticCrossSectionBreak,
            rag.AutoKeywords,
            TableRowsPerChunk = pipelineBound ? (int?)null : knowledge.TableRowsPerChunk,
            AutoQuestions = pipelineBound
                ? false
                : string.Equals(knowledge.ChunkingPreset, AiKnowledgeChunkingPresets.Qa,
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
            chunkInputs.PipelineVersionId,
            chunkInputs.PipelineHash,
            manualBoundariesHash,
            // FR-KB-01/02 取值来源：模型卡 TokenizerAssetId（未配置为 null）；契约版本固定，值源切换不再升代。
            TokenizerAssetId = tokenizerAssetId,
            EmbeddingInputContractVersion = EmbeddingInputContractVersion,
        }, JsonDefaults.Web);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes(contentSha256));
        hash.AppendData(Encoding.UTF8.GetBytes(config));
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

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
