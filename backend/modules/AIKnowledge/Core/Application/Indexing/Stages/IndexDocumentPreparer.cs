using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

namespace MudAdmin.Modules.AiKnowledge.Application.Indexing;

public sealed partial class IndexDocumentPreparer(
    IAiKnowledgeDocumentStore documentStore,
    IStoredFileReader fileReader,
    IDocumentTextExtractor textExtractor,
    AiVisionTranscriptionStage visionTranscription,
    IndexAttachmentProcessor attachmentProcessor,
    IOptions<AiRagOptions> ragOptions,
    ILogger<IndexDocumentPreparer> logger,
    IExternalDocumentParser externalParser)
{
    public async Task<PreparedDocument> PrepareAsync(AiKnowledgeIndexRunContext context, CancellationToken ct)
    {
        var document = context.Document;
        var knowledge = context.Knowledge;
        var lease = context.Lease;
        var limits = ragOptions.Value;
        var stored = await fileReader.ReadAsync(lease.OssId, ct)
                     ?? throw new ServiceException(
                         "知识文档原文件不存在（请检查执行端与 Api 的 Oss:RootPath 是否指向同一存储目录，或改用 S3）");
        if (stored.Content.Length > limits.MaxDocumentBytes || stored.Content.Length == 0)
        {
            throw new ServiceException("知识文档为空或超过索引大小上限");
        }
        var extractionLimits = IndexDigest.BuildExtractionLimits(limits, document.OcrMode);
        var requested = AiKnowledgeParseProfile.Normalize(document.ParseProfile);
        // 本地档解析是确定性的：摘要一致时直接复用上一代分段，不再重复读取与解析原文；
        // 外部档必须实际调用（成功或回落）后才能按生效档判定
        var reuseChecked = false;
        if (requested == AiKnowledgeParseProfile.Local)
        {
            var knownDigest = IndexDigest.ComputeIndexDigest(stored.Content, knowledge, document.OcrMode,
                limits, new IndexDigest.DocumentParseInputs(requested, document.AttachIndexEnabled));
            if (MatchesPreviousGeneration(document, knownDigest))
            {
                var reusable = await documentStore.ListReusableChunksAsync(document.Id,
                    document.IndexGeneration - 1, ct);
                reuseChecked = true;
                if (reusable.Count > 0)
                {
                    return new PreparedDocument(limits, knownDigest, null, reusable);
                }
            }
        }

        var (extracted, effectiveProfile) = await ResolveExtractionAsync(document, lease, stored,
            extractionLimits, ct);
        // digest 必须在「实际生效档位」确定后计算：外部档回落本地改变了输入，旧摘要不得复用
        var digest = IndexDigest.ComputeIndexDigest(stored.Content, knowledge, document.OcrMode, limits,
            new IndexDigest.DocumentParseInputs(effectiveProfile, document.AttachIndexEnabled));
        context.Digest = digest;
        document.ParseProfile = effectiveProfile;
        // 回落场景：上一代同为生效本地档且内容未变时可复用（通常首次请求没有旧分段，判定成本低）
        if (!reuseChecked && MatchesPreviousGeneration(document, digest))
        {
            var reusable = await documentStore.ListReusableChunksAsync(document.Id,
                document.IndexGeneration - 1, ct);
            if (reusable.Count > 0)
            {
                return new PreparedDocument(limits, digest, null, reusable);
            }
        }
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
        extracted = await visionTranscription.ApplyAsync(lease, document, knowledge, stored.Content, extracted,
            limits, ct);
        // 邮件/Epub 附件：开关关闭只登记引用；文本类附件正文按预算并入，注记进文档注记列
        var attachments = await attachmentProcessor.ProcessAsync(document, extracted, extractionLimits, ct);
        if (attachments.Note is not null)
        {
            extracted = extracted with { Note = IndexingText.CombineNotes(extracted.Note, attachments.Note) };
            Log.AttachmentNote(logger, lease.DocumentId, attachments.Note);
        }
        if (extracted.UnreadablePages.Count > 0)
        {
            Log.PagesUnreadable(logger, lease.DocumentId, extracted.UnreadablePages.Count, extracted.Note);
        }
        return new PreparedDocument(limits, digest, extracted, null, attachments.MediaMetaJson,
            attachments.MediaRefs);
    }

    private static bool MatchesPreviousGeneration(AiKnowledgeDocument document, string digest)
        => string.Equals(document.IndexDigest, digest, StringComparison.Ordinal) && document.IndexGeneration > 1;

    /// <summary>
    /// 解析档位决策：请求外部档时先确认已装配且已配置服务地址，再发起调用；
    /// 未装配/未配置/调用失败一律回落本地引擎，并把实际生效档位与用户可读注记回传。
    /// </summary>
    private async Task<(DocumentTextResult Extracted, string EffectiveProfile)> ResolveExtractionAsync(
        AiKnowledgeDocument document, AiKnowledgeIndexLease lease, StoredFileContent stored,
        DocumentExtractionLimits limits, CancellationToken ct)
    {
        var requested = AiKnowledgeParseProfile.Normalize(document.ParseProfile);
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
