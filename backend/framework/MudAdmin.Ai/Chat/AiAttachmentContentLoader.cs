using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Ai;

/// <summary>
/// 附件装配：按 ossId 读原文件、校验上传者归属与体积，图片保留字节，
/// 文档经 <see cref="IDocumentTextExtractor"/> 抽取为文本；失败一律显式报错，不静默丢附件。
/// <para>
/// <b>视觉兜底</b>（docs/PRD/PRD-13-扫描件与转曲PDF识别能力完善-v1.0.md §4.3）：
/// 本地识别仍无文本的页，在“开关 && 模型支持视觉 && 用户已同意附件外发 &&
/// 页数 ≤ <see cref="AiAttachmentOptions.VisionFallbackMaxPages"/>”时渲染后交模型逐页转录，
/// 与本地文本按 <see cref="VisionSectionHeader"/> 分节合并；任一条不满足则静默降级（保留原文案）。
/// </para>
/// </summary>
public sealed class AiAttachmentContentLoader(
    IStoredFileReader fileReader,
    IDocumentTextExtractor textExtractor,
    IDocumentPageRenderer pageRenderer,
    IPdfPageVisionTranscriber visionTranscriber,
    IOptions<AiOptions> options) : IAiAttachmentContentLoader
{
    /// <summary>视觉转录结果的分节标题（与本地文本合并时使用）。</summary>
    private const string VisionSectionHeader = "【页面图像识别】";

    /// <summary>整篇内容全部由页面图像识别时的注记。</summary>
    private const string ScannedNote = "该文件为扫描件，内容由页面图像识别";

    /// <summary>部分页面由页面图像识别时的注记。</summary>
    private const string PartialNote = "部分页面内容由页面图像识别";

    public async Task<IReadOnlyList<AiResolvedAttachment>> LoadAsync(long userId,
        IReadOnlyList<AiChatAttachment> attachments, AiAttachmentVisionContext? vision = null,
        CancellationToken ct = default)
    {
        var limits = options.Value.Attachment;
        if (attachments.Count > limits.MaxFiles)
        {
            throw new AiChatException(AiChatErrorCodes.UpstreamError,
                $"单轮最多上传 {limits.MaxFiles} 个附件");
        }
        if (attachments.Count(attachment => attachment.IsImage) > limits.MaxImages)
        {
            throw new AiChatException(AiChatErrorCodes.UpstreamError,
                $"单轮最多上传 {limits.MaxImages} 张图片");
        }

        var resolved = new List<AiResolvedAttachment>(attachments.Count);
        var totalChars = 0;

        foreach (var attachment in attachments)
        {
            var file = await fileReader.ReadAsync(attachment.OssId, ct)
                       ?? throw new AiChatException(AiChatErrorCodes.UpstreamError,
                           "附件不存在或已被删除，请移除后重新上传");
            if (file.OwnerId != userId)
            {
                // 越权读取与不存在同语义，避免暴露他人文件是否存在
                throw new AiChatException(AiChatErrorCodes.UpstreamError,
                    "附件不存在或无权访问，请移除后重新上传");
            }
            if (file.Content.Length > limits.MaxBytes)
            {
                throw new AiChatException(AiChatErrorCodes.UpstreamError,
                    $"附件「{attachment.Name ?? file.FileName}」超过 {limits.MaxBytes / 1024 / 1024}MB 上限");
            }

            var name = string.IsNullOrWhiteSpace(attachment.Name)
                ? file.FileName ?? $"附件-{attachment.OssId}"
                : attachment.Name;
            ct.ThrowIfCancellationRequested();

            if (attachment.IsImage)
            {
                resolved.Add(new AiResolvedAttachment(AiAttachmentKind.Image, name,
                    attachment.MimeType ?? file.ContentType, Bytes: file.Content));
                continue;
            }

            var extracted = await textExtractor.ExtractAsync(file.Content, name, ct);
            var transcript = await TryTranscribeAsync(file.Content, name, extracted.UnreadablePages, vision, limits, ct);

            string text;
            string? note;
            if (!extracted.Success)
            {
                if (transcript.Text is null)
                {
                    throw new AiChatException(AiChatErrorCodes.UpstreamError,
                        $"附件「{name}」解析失败：{extracted.Error}");
                }
                // 本地四级识别全无结果、模型转录成功：按“视觉识别的扫描件”交付
                text = transcript.Text;
                note = BuildAllVisualNote(extracted.UnreadablePages, transcript.Pages);
            }
            else
            {
                text = transcript.Text is null ? extracted.Text : Merge(extracted.Text, transcript.Text);
                note = transcript.Text is null
                    ? extracted.Note
                    : BuildMergedNote(extracted.UnreadablePages, transcript.Pages);
            }

            totalChars += text.Length;
            if (totalChars > limits.MaxTotalChars)
            {
                throw new AiChatException(AiChatErrorCodes.UpstreamError,
                    $"全部附件文本合计超过 {limits.MaxTotalChars} 字符，请减少附件或拆分后重试");
            }
            resolved.Add(new AiResolvedAttachment(AiAttachmentKind.Text, name, null,
                Text: text, Truncated: extracted.Truncated, Note: note));
        }

        return resolved;
    }

    /// <summary>
    /// 视觉兜底：仅当上下文具备转录能力、存在不可读页且页数在预算内时渲染并转录。
    /// 渲染/转录失败一律返回空结果（保留本地文案），只有用户取消才向上抛。
    /// </summary>
    private async Task<VisionTranscript> TryTranscribeAsync(byte[] content, string name,
        IReadOnlyList<int> unreadablePages, AiAttachmentVisionContext? vision, AiAttachmentOptions limits,
        CancellationToken ct)
    {
        if (vision is not { CanTranscribe: true } || unreadablePages.Count == 0)
        {
            return VisionTranscript.Empty;
        }
        var targets = unreadablePages.Take(Math.Max(0, limits.VisionFallbackMaxPages)).ToList();
        if (targets.Count == 0)
        {
            return VisionTranscript.Empty;
        }

        try
        {
            var images = await pageRenderer.RenderAsync(content, targets, limits.PdfRenderDpi, ct).ConfigureAwait(false);
            if (images.Count == 0)
            {
                return VisionTranscript.Empty;
            }
            var text = await visionTranscriber.TranscribeAsync(vision.Model!, name, images, ct).ConfigureAwait(false);
            return string.IsNullOrWhiteSpace(text)
                ? VisionTranscript.Empty
                : new VisionTranscript(text.Trim(), images.Select(image => image.Page).ToList());
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // 兜底失败不影响主链路：用户仍拿到本地文本与不可读页提示
            return VisionTranscript.Empty;
        }
    }

    private static string Merge(string localText, string visionText)
        => string.IsNullOrWhiteSpace(localText)
            ? visionText
            : $"{localText}\n\n{VisionSectionHeader}\n{visionText}";

    /// <summary>整篇由视觉识别的注记；仍有未转录页时补一句页码提示。</summary>
    private static string BuildAllVisualNote(IReadOnlyList<int> unreadablePages, IReadOnlyList<int> transcribedPages)
    {
        var remaining = unreadablePages.Except(transcribedPages).ToList();
        return remaining.Count == 0
            ? ScannedNote
            : $"{ScannedNote}；第 {FormatPages(remaining)} 页仍未能识别";
    }

    /// <summary>部分页面由视觉识别：已全部覆盖则只注明来源，否则保留剩余页码提示。</summary>
    private static string BuildMergedNote(IReadOnlyList<int> unreadablePages, IReadOnlyList<int> transcribedPages)
    {
        var remaining = unreadablePages.Except(transcribedPages).ToList();
        return remaining.Count == 0
            ? PartialNote
            : $"第 {FormatPages(remaining)} 页未能识别文字，内容可能不完整";
    }

    private static string FormatPages(IReadOnlyList<int> pages)
        => pages.Count <= 10
            ? string.Join('、', pages)
            : string.Join('、', pages.Take(10)) + " 等";

    /// <summary>视觉转录结果（无结果时 <see cref="Text"/> 为 null）。</summary>
    private sealed record VisionTranscript(string? Text, IReadOnlyList<int> Pages)
    {
        public static VisionTranscript Empty { get; } = new(null, []);
    }
}
