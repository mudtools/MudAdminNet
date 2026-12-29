using System.Security.Cryptography;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Application.Indexing.Stages;

/// <summary>
/// 邮件/Epub 附件处理：按文档开关决定是否把文本类附件正文并入索引；
/// 所有收下的附件统一上传 OSS 并登记 SHA256 指纹，删除级联按 ossId 清理。
/// 单个附件失败只注记跳过，不阻断文档索引。
/// </summary>
public sealed partial class IndexAttachmentProcessor(
    IKnowledgeFileWriter fileWriter,
    IDocumentTextExtractor textExtractor,
    IMediaRefExtractor mediaRefExtractor,
    ILogger<IndexAttachmentProcessor> logger)
{
    /// <summary>单篇文档最多并入正文的文本附件数（防 embedding 预算被附件吃光）。</summary>
    internal const int MaxIndexedAttachments = 10;

    /// <summary>单个附件可并入正文的字符上限。</summary>
    internal const int MaxAttachmentChars = 200_000;

    /// <summary>附件对象键前缀目录。</summary>
    internal const string ObjectKeyPrefixDirectory = "ai-knowledge-attachment";

    /// <summary>单篇文档最多生成的多模态引用数（与抽取端口默认值对齐）。</summary>
    internal const int MaxMediaRefs = 50;

    /// <summary>缩略图最长边像素上限（等比缩小，控制 OSS 体积）。</summary>
    internal const int ThumbnailMaxEdge = 1_024;

    /// <summary>附件处理结果：合并后的抽取结果 + 媒体元数据 JSON + 媒体引用 + 用户可读注记。</summary>
    public sealed record AttachmentProcessResult(DocumentTextResult Extracted, string? MediaMetaJson,
        IReadOnlyList<DocumentMediaRef> MediaRefs, string? Note);

    public async Task<AttachmentProcessResult> ProcessAsync(AiKnowledgeDocument document,
        DocumentTextResult extracted, DocumentExtractionLimits limits, CancellationToken ct)
    {
        var attachments = extracted.Attachments;
        if (attachments.Count == 0 && !limits.MediaRefsEnabled)
        {
            return new AttachmentProcessResult(extracted, null, [], null);
        }

        var meta = new List<AiKnowledgeAttachmentMeta>(attachments.Count);
        var extraSections = new List<DocumentSection>();
        var extraTexts = new List<string>();
        var indexedCount = 0;
        var uploadFailed = 0;
        var parseSkipped = 0;
        var budgetSkipped = 0;
        foreach (var attachment in attachments)
        {
            ct.ThrowIfCancellationRequested();
            string fileName;
            try
            {
                fileName = await UploadAttachmentAsync(document, attachment, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // 单个附件上传失败不影响其余附件与文档索引（对象缺失时最多少一个引用）
                uploadFailed++;
                Log.AttachmentUploadFailed(logger, document.Id, attachment.FileName, ex);
                continue;
            }
            var sha256 = Convert.ToHexString(SHA256.HashData(attachment.Content)).ToLowerInvariant();
            var attachmentOssId = long.Parse(fileName, System.Globalization.CultureInfo.InvariantCulture);
            var isIndexed = false;
            var textLike = document.AttachIndexEnabled && IsTextLike(attachment.FileName);
            // 图片型附件自身即原图：并入一条图形片段，让多模态引用能锚定并生成缩略图，
            // MediaSourceOssId 指向附件对象（而非主文档），删除级联按该键清理。
            if (limits.MediaRefsEnabled && IsImageLike(attachment.FileName, attachment.ContentType))
            {
                var caption = $"附件：{attachment.FileName}";
                extraSections.Add(new DocumentSection(caption, caption, 2, Kind: DocumentSectionKind.Figure,
                    RegionLabel: "attachment-image", Media: new DocumentSectionMedia(0, 0, attachment.Content),
                    MediaSourceOssId: attachmentOssId));
                extraTexts.Add(caption);
            }
            else if (textLike && indexedCount < MaxIndexedAttachments)
            {
                var sub = await TryExtractAttachmentAsync(attachment, limits, ct);
                if (sub is { Success: true, Truncated: false, Text.Length: > 0 and <= MaxAttachmentChars })
                {
                    extraSections.AddRange(sub.Sections.Select(section =>
                        section with { Heading = $"附件：{attachment.FileName}", HeadingLevel = 2 }));
                    extraTexts.Add(sub.Text);
                    isIndexed = true;
                    indexedCount++;
                }
                else
                {
                    parseSkipped++;
                }
            }
            else if (textLike)
            {
                // 已上传登记但未并入正文：数量预算耗尽，需注记避免用户以为已全部索引。
                budgetSkipped++;
            }
            meta.Add(new AiKnowledgeAttachmentMeta(attachment.FileName, attachment.Size, sha256,
                attachmentOssId, attachment.ContentType, isIndexed));
        }

        var merged = MergeExtracted(extracted, extraSections, extraTexts, limits);
        var notes = new List<string>();
        var note = BuildNote(uploadFailed, parseSkipped, budgetSkipped, attachments.Count - meta.Count);
        if (note is not null)
        {
            notes.Add(note);
        }

        // 多模态引用：锚点必须在附件正文并入后计算，否则全文偏移整体错位
        IReadOnlyList<DocumentMediaRef> refs = [];
        if (limits.MediaRefsEnabled)
        {
            var mediaResult = await mediaRefExtractor.ExtractAsync(new DocumentMediaRefRequest(document.KnowledgeId,
                document.Id, document.OssId, document.FileName, merged, MaxMediaRefs,
                ThumbnailMaxEdge), ct);
            refs = mediaResult.Refs;
            if (mediaResult.Note is not null)
            {
                notes.Add(mediaResult.Note);
            }
        }

        var mediaMeta = new AiKnowledgeMediaMeta(AiKnowledgeMediaMeta.CurrentSchemaVersion, meta)
            .WithThumbnails(refs.Select(ref_ => ref_.ThumbnailOssId).Where(id => id.HasValue).Select(id => id!.Value))
            .ToJson();
        return new AttachmentProcessResult(merged, mediaMeta, refs,
            notes.Count == 0 ? null : string.Join("；", notes));
    }

    /// <summary>附件对象键：ai-knowledge-attachment/{知识库}/{文档}/ 下按通用规则命名。</summary>
    private async Task<string> UploadAttachmentAsync(AiKnowledgeDocument document, DocumentAttachment attachment,
        CancellationToken ct)
    {
        var prefix = $"{ObjectKeyPrefixDirectory}/{document.KnowledgeId}/{document.Id}";
        using var stream = new MemoryStream(attachment.Content, writable: false);
        var stored = await fileWriter.WriteAsync(attachment.FileName, attachment.ContentType,
            attachment.Content.LongLength, stream, ct: ct, objectKeyPrefix: prefix);
        return stored.OssId.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private async Task<DocumentTextResult> TryExtractAttachmentAsync(DocumentAttachment attachment,
        DocumentExtractionLimits limits, CancellationToken ct)
    {
        try
        {
            return await textExtractor.ExtractAsync(attachment.Content, attachment.FileName, limits, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return DocumentTextResult.Fail($"附件解析失败：{ex.GetType().Name}");
        }
    }

    /// <summary>把通过预算校验的附件正文并入全文与分段；超限则整体放弃并入（保留原文结果）。</summary>
    private static DocumentTextResult MergeExtracted(DocumentTextResult extracted,
        List<DocumentSection> extraSections, List<string> extraTexts, DocumentExtractionLimits limits)
    {
        if (extraTexts.Count == 0)
        {
            return extracted;
        }
        var mergedText = $"{extracted.Text}\n{string.Join("\n", extraTexts)}";
        if (mergedText.Length > limits.MaxChars)
        {
            return extracted;
        }
        return extracted with
        {
            Text = mergedText,
            Sections = [.. extracted.Sections, .. extraSections]
        };
    }

    private bool IsTextLike(string fileName)
    {
        var extension = Path.GetExtension(fileName);
        return extension.Length > 0
               && textExtractorExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>图片型附件判定：扩展名或 MIME 任一命中即视为原图对象。</summary>
    private static bool IsImageLike(string fileName, string? contentType)
    {
        if (contentType is { Length: > 0 } && contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        var extension = Path.GetExtension(fileName);
        return extension.Length > 0 && ImageExtensions.Contains(extension);
    }

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".webp", ".gif", ".tif", ".tiff",
    };

    private static string? BuildNote(int uploadFailed, int parseSkipped, int budgetSkipped, int skippedCount)
    {
        var parts = new List<string>(4);
        if (skippedCount > 0)
        {
            parts.Add($"{skippedCount} 个附件未能入库（体积或数量超限），仅保留正文");
        }
        if (uploadFailed > 0)
        {
            parts.Add($"{uploadFailed} 个附件上传失败已跳过");
        }
        if (parseSkipped > 0)
        {
            parts.Add($"{parseSkipped} 个文本附件未通过内容校验，未并入索引");
        }
        if (budgetSkipped > 0)
        {
            parts.Add($"{budgetSkipped} 个文本附件超出单篇并入上限（{MaxIndexedAttachments} 个），仅保留引用");
        }
        return parts.Count == 0 ? null : string.Join("；", parts);
    }

    /// <summary>可抽取扩展名快照（注册期固定，避免每次读 DI 集合）。</summary>
    private IReadOnlyCollection<string> textExtractorExtensions => textExtractor.SupportedExtensions;

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "知识文档附件上传失败已跳过：documentId={DocumentId}，附件={FileName}")]
        public static partial void AttachmentUploadFailed(ILogger logger, long documentId, string fileName,
            Exception exception);
    }
}
