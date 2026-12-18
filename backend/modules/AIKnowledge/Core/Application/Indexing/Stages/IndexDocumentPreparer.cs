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
    IEnumerable<IAiKnowledgeVisionTranscriber> visionTranscribers,
    IEnumerable<IDocumentPageRenderer> pageRenderers,
    IOptions<AiRagOptions> ragOptions,
    ILogger<IndexDocumentPreparer> logger)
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
        var digest = IndexDigest.ComputeIndexDigest(stored.Content, knowledge, document.OcrMode, limits);
        context.Digest = digest;
        if (string.Equals(document.IndexDigest, digest, StringComparison.Ordinal)
            && document.IndexGeneration > 1)
        {
            var reusable = await documentStore.ListReusableChunksAsync(document.Id,
                document.IndexGeneration - 1, ct);
            if (reusable.Count > 0)
            {
                return new PreparedDocument(limits, digest, null, reusable);
            }
        }
        var extracted = await textExtractor.ExtractAsync(stored.Content, lease.FileName,
            IndexDigest.BuildExtractionLimits(limits, document.OcrMode), ct);
        if (!extracted.Success)
        {
            context.OcrFailureKind = extracted.OcrFailureKind;
            throw new ServiceException(AppendOcrGuidance(
                extracted.Error ?? "知识文档无法抽取有效文本", extracted.OcrFailureKind));
        }
        if (extracted.Truncated)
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
        extracted = await ApplyVisionTranscriptionAsync(lease, document, knowledge, stored.Content, extracted,
            limits, ct);
        if (extracted.UnreadablePages.Count > 0)
        {
            Log.PagesUnreadable(logger, lease.DocumentId, extracted.UnreadablePages.Count, extracted.Note);
        }
        return new PreparedDocument(limits, digest, extracted, null);
    }

    private async Task<DocumentTextResult> ApplyVisionTranscriptionAsync(AiKnowledgeIndexLease lease,
        AiKnowledgeDocument document, AiKnowledgeRow knowledge, ReadOnlyMemory<byte> content,
        DocumentTextResult extracted, AiRagOptions limits, CancellationToken ct)
    {
        if (!AiKnowledgeOcrMode.IsVision(document.OcrMode) || extracted.UnreadablePages.Count == 0)
        {
            return extracted;
        }
        if (!limits.VisionTranscriptionEnabled)
        {
            return AddVisionNote(extracted, "视觉转录总开关已关闭，不可读页按增强档保留");
        }
        var visionTranscriber = visionTranscribers.FirstOrDefault();
        var pageRenderer = pageRenderers.FirstOrDefault();
        if (visionTranscriber is null || pageRenderer is null)
        {
            Log.VisionUnavailable(logger, lease.DocumentId, pageRenderer is null ? "页面渲染" : "视觉转录");
            return AddVisionNote(extracted, "执行端未装配视觉转录，已保留不可读页");
        }
        if (!lease.FileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            return AddVisionNote(extracted, "仅 PDF 支持视觉转录，已保留不可读页");
        }
        var pageBudget = Math.Max(limits.VisionMaxPages, 0);
        if (pageBudget == 0)
        {
            return AddVisionNote(extracted, "视觉转录页数上限为 0，已保留不可读页");
        }

        var pages = extracted.UnreadablePages.Take(pageBudget).ToArray();
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (limits.VisionBudgetSeconds > 0)
        {
            budget.CancelAfter(TimeSpan.FromSeconds(limits.VisionBudgetSeconds));
        }

        IReadOnlyList<DocumentPageImage> images;
        try
        {
            images = await pageRenderer.RenderAsync(content, pages, IndexDigest.VisionRenderDpi, budget.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            Log.VisionTimeout(logger, lease.DocumentId, "页面渲染");
            return AddVisionNote(extracted, "视觉转录页面渲染超出时长预算，已保留不可读页");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.VisionRenderFailed(logger, lease.DocumentId, ex);
            return AddVisionNote(extracted, "视觉转录页面渲染失败，已保留不可读页");
        }
        if (images.Count == 0)
        {
            Log.VisionRenderEmpty(logger, lease.DocumentId);
            return AddVisionNote(extracted, "视觉转录未渲染出可用页面，已保留不可读页");
        }

        AiVisionTranscriptionResult result;
        try
        {
            result = await visionTranscriber.TranscribeAsync(document.OwnerId, knowledge.VisualModelKey,
                lease.FileName, images, budget.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            Log.VisionTimeout(logger, lease.DocumentId, "模型调用");
            return AddVisionNote(extracted, "视觉转录超出时长预算，已按可用内容建索引");
        }
        if (!result.Succeeded)
        {
            Log.VisionFailed(logger, lease.DocumentId, result.FailureReason);
            return AddVisionNote(extracted, result.FailureReason ?? "视觉转录未产出文本，已保留不可读页");
        }

        var transcript = result.Text!.Trim();
        var mergedText = string.IsNullOrEmpty(extracted.Text)
            ? transcript
            : $"{extracted.Text}\n{transcript}";
        if (mergedText.Length > limits.MaxDocumentChars)
        {
            Log.VisionOverflow(logger, lease.DocumentId, mergedText.Length, limits.MaxDocumentChars);
            return AddVisionNote(extracted, "视觉转录结果超出索引字符上限，已跳过");
        }

        var coveredPages = images.Select(image => image.Page).ToHashSet();
        var remaining = extracted.UnreadablePages.Where(page => !coveredPages.Contains(page)).ToArray();
        var pageText = string.Join("、", images.Select(image => image.Page));
        var note = remaining.Length == 0
            ? $"第 {pageText} 页由视觉模型转录"
            : $"第 {pageText} 页由视觉模型转录，第 {string.Join("、", remaining)} 页仍不可读";
        Log.VisionTranscribed(logger, lease.DocumentId, images.Count);
        return extracted with
        {
            Text = mergedText,
            Sections = [.. extracted.Sections, new DocumentSection(transcript, "视觉转录", 1, images[0].Page)],
            UnreadablePages = remaining,
            Note = IndexingText.CombineNotes(extracted.Note, note)
        };
    }

    private static DocumentTextResult AddVisionNote(DocumentTextResult extracted, string note)
        => extracted with { Note = IndexingText.CombineNotes(extracted.Note, note) };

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
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "知识文档有 {Count} 页未能识别文字（documentId={DocumentId}，{Note}），已按可用内容建索引")]
        public static partial void PagesUnreadable(ILogger logger, long documentId, int count, string? note);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "执行端未装配{Port}端口，Vision 档降级为增强档：documentId={DocumentId}")]
        public static partial void VisionUnavailable(ILogger logger, long documentId, string port);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "视觉转录{Phase}超出时长预算，已回退本地识别结果：documentId={DocumentId}")]
        public static partial void VisionTimeout(ILogger logger, long documentId, string phase);

        [LoggerMessage(Level = LogLevel.Warning, Message = "视觉转录页面渲染失败，已回退本地识别结果：documentId={DocumentId}")]
        public static partial void VisionRenderFailed(ILogger logger, long documentId, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "视觉转录未渲染出可用页面，已保留不可读页：documentId={DocumentId}")]
        public static partial void VisionRenderEmpty(ILogger logger, long documentId);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "视觉转录未产出文本，已保留不可读页：documentId={DocumentId}，{Reason}")]
        public static partial void VisionFailed(ILogger logger, long documentId, string? reason);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "视觉转录结果超出索引字符上限，已跳过：documentId={DocumentId}，{Length}/{MaxChars}")]
        public static partial void VisionOverflow(ILogger logger, long documentId, int length, int maxChars);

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

        [LoggerMessage(Level = LogLevel.Information,
            Message = "视觉转录完成：documentId={DocumentId}，{PageCount} 页已并入正文")]
        public static partial void VisionTranscribed(ILogger logger, long documentId, int pageCount);
    }
}
