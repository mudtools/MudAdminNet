using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;

using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

namespace MudAdmin.Modules.AiKnowledge.Application.Indexing;

/// <summary>
/// 视觉转录阶段：把增强档中未能识别文字的页交给视觉模型转录并拼回正文，
/// 页数/时长/字符三重预算任一耗尽都保留不可读页并写注记，不阻断索引。
/// </summary>
public sealed partial class AiVisionTranscriptionStage(
    IEnumerable<IAiKnowledgeVisionTranscriber> visionTranscribers,
    IEnumerable<IDocumentPageRenderer> pageRenderers,
    ILogger<AiVisionTranscriptionStage> logger)
{
    public async Task<DocumentTextResult> ApplyAsync(AiKnowledgeIndexLease lease, AiKnowledgeDocument document,
        AiKnowledgeRow knowledge, ReadOnlyMemory<byte> content, DocumentTextResult extracted,
        AiRagOptions limits, CancellationToken ct)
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

    private static partial class Log
    {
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
            Message = "视觉转录完成：documentId={DocumentId}，{PageCount} 页已并入正文")]
        public static partial void VisionTranscribed(ILogger logger, long documentId, int pageCount);
    }
}
