using System.Security.Cryptography;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.Modules.AiKnowledge.Application.Chunking.Pipeline;
using MudAdmin.Modules.AiKnowledge.Application.OcrProofread;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;


namespace MudAdmin.Modules.AiKnowledge.Application.Indexing.Stages;

public sealed partial class IndexDocumentPreparer(
    IAiKnowledgeDocumentStore documentStore,
    IStoredFileReader fileReader,
    IDocumentTextExtractor textExtractor,
    AiKnowledgeExtractionPostProcessor postProcessor,
    IOptions<AiRagOptions> ragOptions,
    ILogger<IndexDocumentPreparer> logger,
    IExternalDocumentParser externalParser,
    AiKnowledgeOcrProofreadSource proofreadSource)
{
    public async Task<PreparedDocument> PrepareAsync(AiKnowledgeIndexRunContext context, CancellationToken ct)
    {
        var document = context.Document;
        var knowledge = context.Knowledge;
        var lease = context.Lease;
        var limits = ragOptions.Value;
        // 词表资产 id 由主流水线解析模型卡后写入运行上下文，digest v6 与逐块计数共用同一来源。
        var tokenizerAssetId = context.TokenizerAssetId;
        var stored = await fileReader.ReadAsync(lease.OssId, ct)
                     ?? throw new ServiceException(
                         "知识文档原文件不存在（请检查执行端与 Api 的 Oss:RootPath 是否指向同一存储目录，或改用 S3）");
        if (stored.Content.Length > limits.MaxDocumentBytes || stored.Content.Length == 0)
        {
            throw new ServiceException("知识文档为空或超过索引大小上限");
        }
        var extractionLimits = IndexDigest.BuildExtractionLimits(limits, document.OcrMode);
        // 请求档与生效档分离：这里只读用户请求值，索引期回落只改 ParseProfile，保证重跑可再次尝试外部档。
        var requested = AiKnowledgeParseProfile.Normalize(document.RequestedParseProfile);
        var contentSha256 = Convert.ToHexString(SHA256.HashData(stored.Content.ToArray())).ToLowerInvariant();
        // 库级 active 管线：绑定后快照为唯一切块事实源（未绑定返回 null，沿用库级切块字段）。
        var activePipeline = context.ActivePipeline;
        var chunkInputs = new IndexDigest.DocumentChunkInputs(activePipeline?.PipelineVersionId,
            activePipeline?.Hash, IndexDigest.ComputeManualBoundariesHash(document.ManualBoundariesJson));
        // 生效切块策略一次解析：digest、句向量门控、增强开关与父子目标校验共用同一快照。
        var chunkSpec = EffectiveChunkingSpec.Resolve(knowledge, limits, activePipeline,
            chunkInputs.ManualBoundariesHash, tokenizerAssetId);
        // 已发布人工载荷参与分块时，预抽取短路不可用：合并结果依赖新机器基线，
        // 必须完成抽取与合并后再按最终 digest 判复用。
        var applicableProofread = await proofreadSource.LoadApplicableAsync(document.Id, document.OssId,
            contentSha256, ct);
        // 本地档解析是确定性的：摘要一致时直接复用上一代分段，不再重复读取与解析原文；
        // 外部档必须实际调用（成功或回落）后才能按生效档判定
        var reuseChecked = false;
        if (requested == AiKnowledgeParseProfile.Local && applicableProofread is null)
        {
            var knownDigest = IndexDigest.ComputeIndexDigestFromSha256(contentSha256, knowledge, document.OcrMode,
                limits, new IndexDigest.DocumentParseInputs(requested, document.AttachIndexEnabled), chunkInputs,
                tokenizerAssetId: tokenizerAssetId, chunkSpec: chunkSpec);
            if (await CanReuseGenerationAsync(document, knownDigest, lease.FileName, ct))
            {
                var reusable = await documentStore.ListReusableChunksAsync(document.Id,
                    document.IndexGeneration - 1, ct);
                reuseChecked = true;
                if (reusable.Count > 0)
                {
                    return new PreparedDocument(limits, knownDigest, null, reusable, Pipeline: activePipeline,
                        ChunkSpec: chunkSpec);
                }
            }
        }

        var (extracted, effectiveProfile) = await ResolveExtractionAsync(document, lease, stored,
            extractionLimits, ct);
        // 请求档与生效档分离落库：回落原因进降级汇总，保证「配了外部档却用本地引擎」在治理端可见。
        if (effectiveProfile != requested)
        {
            var detail = string.IsNullOrWhiteSpace(extracted.Note) ? "无补充说明" : extracted.Note;
            document.AppendDegradedReason(
                $"解析档位降级：请求 {AiKnowledgeParseProfile.DisplayName(requested)}，" +
                $"实际 {AiKnowledgeParseProfile.DisplayName(effectiveProfile)}（{detail}）");
        }
        document.ParseProfile = effectiveProfile;
        if (!extracted.Success)
        {
            context.OcrFailureKind = extracted.OcrFailureKind;
            throw new ServiceException(AppendOcrGuidance(
                extracted.Error ?? "知识文档无法抽取有效文本", extracted.OcrFailureKind));
        }
        // 外部档成功路径不产出 Truncated，统一按字符上限再判一次，口径与本地截断一致
        if (extracted.Truncated || extracted.Text.Length > limits.MaxDocumentChars)
        {
            throw new ServiceException(
                $"文档超过知识库索引字符上限（{limits.MaxDocumentChars} 字符），请拆分文档后重新上传，" +
                "或通过环境变量 Ai__Rag__MaxDocumentChars 调大上限后重新索引");
        }
        if (extracted.Diagnostics is { } pipeline)
        {
            if (logger.IsEnabled(LogLevel.Information))
            {
                var degradedReasons = string.Join(',', pipeline.DegradedReasons);
                Log.ExtractionDiagnostics(logger, lease.DocumentId, pipeline.PipelineVersion,
                    pipeline.OcrModel, pipeline.OcrProfileDigest, pipeline.StructurePages, pipeline.TableCount,
                    pipeline.FigureCount, pipeline.SealCount, pipeline.OrientationPages,
                    pipeline.UnwarpPages, pipeline.OcrAverageConfidence, pipeline.LowConfidenceLines,
                    degradedReasons);
            }
        }
        var attachments = await postProcessor.ApplyAsync(lease, document, knowledge, stored.Content, extracted,
            limits, extractionLimits, ct);
        // 后处理结果已含视觉转录改写：正文/注记/不可读页均以它为基准，再叠加附件注记。
        extracted = attachments.Extracted;
        if (attachments.Note is not null)
        {
            extracted = extracted with { Note = IndexingText.CombineNotes(extracted.Note, attachments.Note) };
            Log.AttachmentNote(logger, lease.DocumentId, attachments.Note);
        }
        if (extracted.UnreadablePages.Count > 0)
        {
            Log.PagesUnreadable(logger, lease.DocumentId, extracted.UnreadablePages.Count, extracted.Note);
        }

        // 校对基线只固化「机器抽取」原貌：快照是重跑 LCS 合并的旧基线（base），
        // 人工载荷已发布的文本不得当作机器基线写入，否则下轮重跑无法区分人工改动与新机器结果。
        var machineExtracted = extracted;
        var machineMediaRefs = attachments.MediaRefs;
        var notesBeforeMerge = extracted.Note;
        var resultMediaRefs = attachments.MediaRefs;
        var effectiveProofreadHash = IndexDigest.NoProofreadHash;
        if (applicableProofread is not null)
        {
            var merged = ProofreadIndexTextAssembler.ApplyPublished(extracted, attachments.MediaRefs,
                applicableProofread.Snapshot, applicableProofread.Correction, limits.MaxDocumentChars);
            extracted = merged.Result with { Note = IndexingText.CombineNotes(notesBeforeMerge, merged.Result.Note) };
            resultMediaRefs = merged.MediaRefs;
            effectiveProofreadHash = merged.PayloadHash;
            // 合并页与本代机器快照行 ID 对齐：完成时回写校对稿，避免重跑后发布任务仍锚定旧基线而失败。
            context.EffectiveProofreadJson = merged.MergedPages.Count == 0
                ? null
                : ProofreadJson.EncodePayload(merged.MergedPages);
            context.EffectiveProofreadHash = effectiveProofreadHash;
        }

        // digest 必须在「实际生效档位 + 生效校对载荷」确定后计算：外部档回落本地或人工合并都会改变输入。
        var digest = IndexDigest.ComputeIndexDigestFromSha256(contentSha256, knowledge, document.OcrMode, limits,
            new IndexDigest.DocumentParseInputs(effectiveProfile, document.AttachIndexEnabled), chunkInputs,
            effectiveProofreadHash, tokenizerAssetId: tokenizerAssetId, chunkSpec: chunkSpec);
        context.Digest = digest;
        // 回落场景：上一代同为生效本地档且内容未变时可复用（通常首次请求没有旧分段，判定成本低）
        if (!reuseChecked && await CanReuseGenerationAsync(document, digest, lease.FileName, ct))
        {
            var reusable = await documentStore.ListReusableChunksAsync(document.Id,
                document.IndexGeneration - 1, ct);
            if (reusable.Count > 0)
            {
                return new PreparedDocument(limits, digest, null, reusable, Pipeline: activePipeline,
                    ChunkSpec: chunkSpec);
            }
        }
        return new PreparedDocument(limits, digest, extracted, null, attachments.MediaMetaJson,
            resultMediaRefs, BuildBaseline(document, lease, contentSha256, machineExtracted, machineMediaRefs),
            activePipeline, chunkSpec);
    }

    private static bool MatchesPreviousGeneration(AiKnowledgeDocument document, string digest)
        => string.Equals(document.IndexDigest, digest, StringComparison.Ordinal) && document.IndexGeneration > 1;

    /// <summary>
    /// 摘要一致时复用上一代分段的前置条件：已有基线快照，或文档本身不产出快照（非 PDF）。
    /// PDF 缺快照多是历史漏写，强制重抽一次补齐，保证「索引完成后可立即按行校对」不被复用路径绕过。
    /// </summary>
    private async Task<bool> CanReuseGenerationAsync(AiKnowledgeDocument document, string digest,
        string fileName, CancellationToken ct)
    {
        if (!MatchesPreviousGeneration(document, digest))
        {
            return false;
        }
        if (!fileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        return await proofreadSource.HasSnapshotAsync(document.Id, ct);
    }

    /// <summary>
    /// 构建本代 OCR 校对基线快照：仅本地 PDF 行级抽取（<see cref="DocumentLineSnapshot"/>）可产出，
    /// 文字层/非 PDF/字符截断场景返回 null（文档照常索引，列表能力位提示不可按行校对）。
    /// </summary>
    private static AiKnowledgeOcrSnapshot? BuildBaseline(AiKnowledgeDocument document,
        AiKnowledgeIndexLease lease, string contentSha256, DocumentTextResult extracted,
        IReadOnlyList<DocumentMediaRef>? mediaRefs)
    {
        if (extracted.LineSnapshot is null)
        {
            return null;
        }

        var build = AiKnowledgeOcrBaselineBuilder.Build(extracted, mediaRefs);
        var diagnostics = extracted.Diagnostics;
        return AiKnowledgeOcrSnapshot.Create(document.Id, document.KnowledgeId, lease.OssId, contentSha256,
            document.ParseProfile, document.OcrMode,
            diagnostics?.PipelineVersion ?? DocumentExtractionPipeline.Version,
            build.PagesJson, build.GroupsJson, build.BaselineHash, build.PageCount, build.LineCount,
            diagnostics?.OcrProfileDigest, build.MediaRefsJson, build.SectionPropsJson);
    }

    /// <summary>
    /// 解析档位决策：请求外部档时先确认已装配且已配置服务地址，再发起调用；
    /// 未装配/未配置/调用失败一律回落本地引擎，并把实际生效档位与用户可读注记回传。
    /// </summary>
    private async Task<(DocumentTextResult Extracted, string EffectiveProfile)> ResolveExtractionAsync(
        AiKnowledgeDocument document, AiKnowledgeIndexLease lease, StoredFileContent stored,
        DocumentExtractionLimits limits, CancellationToken ct)
    {
        var requested = AiKnowledgeParseProfile.Normalize(document.RequestedParseProfile);
        if (requested == AiKnowledgeParseProfile.Local)
        {
            return (await textExtractor.ExtractAsync(stored.Content, lease.FileName, limits, ct), requested);
        }
        if (!externalParser.IsConfigured(requested))
        {
            var displayName = AiKnowledgeParseProfile.DisplayName(requested);
            Log.ExternalParserUnavailable(logger, lease.DocumentId, $"{displayName}未装配或地址未配置");
            return (await ExtractLocalWithNoteAsync(lease, stored, limits,
                $"{displayName}外部解析器未装配或地址未配置，已按本地档解析", ct),
                AiKnowledgeParseProfile.Local);
        }

        DocumentTextResult external;
        using (var stream = new MemoryStream(stored.Content, writable: false))
        {
            external = await externalParser.ParseAsync(new ExternalDocumentParseRequest(requested, document.OwnerId,
                lease.FileName, stored.ContentType, stored.Content.LongLength, stream), ct);
        }
        if (external.Success)
        {
            Log.ExternalParsed(logger, lease.DocumentId, requested);
            return (external with
            {
                Note = IndexingText.CombineNotes(external.Note,
                    $"{AiKnowledgeParseProfile.DisplayName(requested)}外部档解析成功")
            }, requested);
        }

        Log.ExternalFailed(logger, lease.DocumentId, requested, external.Error);
        return (await ExtractLocalWithNoteAsync(lease, stored, limits,
            $"外部解析器（{AiKnowledgeParseProfile.DisplayName(requested)}）调用失败：{external.Error}，已回落本地引擎",
            ct), AiKnowledgeParseProfile.Local);
    }

    private async Task<DocumentTextResult> ExtractLocalWithNoteAsync(AiKnowledgeIndexLease lease,
        StoredFileContent stored, DocumentExtractionLimits limits, string note, CancellationToken ct)
    {
        var extracted = await textExtractor.ExtractAsync(stored.Content, lease.FileName, limits, ct);
        return extracted with { Note = IndexingText.CombineNotes(extracted.Note, note) };
    }

    private static string AppendOcrGuidance(string message, DocumentOcrFailureKind failureKind) => failureKind switch
    {
        DocumentOcrFailureKind.NoTextFound or DocumentOcrFailureKind.BudgetExhausted
            => $"{message}；可在文档列表把解析档位改为「增强」后重跑",
        DocumentOcrFailureKind.EngineUnavailable
            => $"{message}；请确认执行端已加载 OCR 模型后再重跑",
        _ => message
    };

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information,
            Message = "知识文档附件处理注记：documentId={DocumentId}，{Note}")]
        public static partial void AttachmentNote(ILogger logger, long documentId, string note);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "知识文档有 {Count} 页未能识别文字（documentId={DocumentId}，{Note}），已按可用内容建索引")]
        public static partial void PagesUnreadable(ILogger logger, long documentId, int count, string? note);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "抽取诊断：documentId={DocumentId} pipeline=v{PipelineVersion} model={OcrModel} " +
                      "ocrProfileDigest={OcrProfileDigest} structurePages={StructurePages} tables={TableCount} " +
                      "figures={FigureCount} seals={SealCount} orientedPages={OrientationPages} " +
                      "unwarpedPages={UnwarpPages} averageConfidence={AverageConfidence} " +
                      "lowConfidenceLines={LowConfidenceLines} degraded={Degraded}")]
        public static partial void ExtractionDiagnostics(ILogger logger, long documentId, int pipelineVersion,
            string ocrModel, string ocrProfileDigest, int structurePages, int tableCount, int figureCount,
            int sealCount, int orientationPages, int unwarpPages, double? averageConfidence,
            int lowConfidenceLines, string degraded);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "知识文档外部解析不可用（{Reason}），已按本地档降级：documentId={DocumentId}")]
        public static partial void ExternalParserUnavailable(ILogger logger, long documentId, string reason);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "知识文档外部解析成功：documentId={DocumentId}，档位={Profile}")]
        public static partial void ExternalParsed(ILogger logger, long documentId, string profile);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "知识文档外部解析失败，已回落本地引擎：documentId={DocumentId}，档位={Profile}，{Error}")]
        public static partial void ExternalFailed(ILogger logger, long documentId, string profile, string? error);
    }
}
