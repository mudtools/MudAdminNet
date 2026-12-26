using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;

using SkiaSharp;

namespace MudAdmin.Documents.Parsing.Media;

/// <summary>
/// 多模态引用抽取：把图形区域的裁剪图上传为 OSS 缩略图，并按版面阅读序把图片锚定到全文 UTF-16 区间。
/// <para>
/// 锚点按区域原文在全文中的首次出现定位（游标递增，容忍重复文案）；
/// 单张图片上传失败只保留原图引用并写注记，不阻断索引。
/// </para>
/// </summary>
internal sealed partial class MediaRefExtractor(
    IKnowledgeFileWriter fileWriter,
    ILogger<MediaRefExtractor> logger) : IMediaRefExtractor
{
    /// <summary>对象键前缀目录。</summary>
    internal const string ObjectKeyPrefixDirectory = "ai-knowledge-media";

    public async Task<DocumentMediaRefResult> ExtractAsync(DocumentMediaRefRequest request, CancellationToken ct)
    {
        var refs = new List<DocumentMediaRef>();
        var skippedNoText = 0;
        var skippedNotFound = 0;
        var uploadFailed = 0;
        var fullText = request.Extracted.Text;
        var cursor = 0;
        foreach (var section in request.Extracted.Sections)
        {
            ct.ThrowIfCancellationRequested();
            if (section.Media is not { } media)
            {
                continue;
            }
            if (refs.Count >= Math.Max(1, request.MaxRefs))
            {
                break;
            }
            if (string.IsNullOrEmpty(section.Text))
            {
                skippedNoText++;
                continue;
            }

            var anchor = LocateAnchor(fullText, section.Text, cursor);
            if (anchor is null)
            {
                skippedNotFound++;
                continue;
            }
            cursor = anchor.Value.End;

            long? thumbnailOssId = null;
            try
            {
                thumbnailOssId = await UploadThumbnailAsync(request, section, media, anchor.Value.Start, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // 缩略图失败只留原图引用（源文档对象 + 页码/锚点），不阻断索引
                uploadFailed++;
                Log.ThumbnailUploadFailed(logger, request.DocumentId, section.Page, ex);
            }
            refs.Add(new DocumentMediaRef(section.MediaSourceOssId ?? request.SourceOssId,
                section.Page ?? 0, anchor.Value.Start, anchor.Value.End, section.Text, thumbnailOssId));
        }

        return new DocumentMediaRefResult(refs, BuildNote(skippedNoText, skippedNotFound, uploadFailed));
    }

    /// <summary>在全文中定位锚点：优先从游标向后找，失败再全量回找一次（容忍乱序片段）。</summary>
    private static (int Start, int End)? LocateAnchor(string fullText, string sectionText, int cursor)
    {
        if (fullText.Length == 0)
        {
            return null;
        }
        var start = fullText.IndexOf(sectionText, Math.Min(cursor, fullText.Length), StringComparison.Ordinal);
        if (start < 0)
        {
            start = fullText.IndexOf(sectionText, StringComparison.Ordinal);
        }
        return start < 0 ? null : (start, start + sectionText.Length);
    }

    private async Task<long?> UploadThumbnailAsync(DocumentMediaRefRequest request, DocumentSection section,
        DocumentSectionMedia media, int anchorStart, CancellationToken ct)
    {
        var png = Downscale(media, request.ThumbnailMaxEdge);
        using var stream = new MemoryStream(png, writable: false);
        var name = $"{(section.Page ?? 0)}-{anchorStart}.png";
        var prefix = $"{ObjectKeyPrefixDirectory}/{request.KnowledgeId}/{request.DocumentId}";
        var stored = await fileWriter.WriteAsync(name, "image/png", stream.Length, stream,
            objectKeyPrefix: prefix, ct);
        return stored.OssId;
    }

    /// <summary>超限边长等比缩小，控制 OSS 体积；解码失败返回原字节。</summary>
    private static byte[] Downscale(DocumentSectionMedia media, int maxEdge)
    {
        if (maxEdge <= 0)
        {
            return media.Png;
        }
        using var bitmap = SKBitmap.Decode(media.Png);
        if (bitmap is null)
        {
            return media.Png;
        }

        // 载荷未带尺寸（如图片型附件直传）时按解码结果判定：需要缩小时仍走 PNG 编码，
        // 保证上传对象与 .png 后缀/MIME 一致，避免把 JPEG 字节写成 PNG 对象。
        var longest = Math.Max(bitmap.Width, bitmap.Height);
        if (longest <= maxEdge && (media.Width > 0 && media.Height > 0))
        {
            return media.Png;
        }
        if (longest <= maxEdge)
        {
            using var small = SKImage.FromBitmap(bitmap);
            using var encoded = small.Encode(SKEncodedImageFormat.Png, 90);
            return encoded?.ToArray() ?? media.Png;
        }
        var scale = (double)maxEdge / longest;
        var width = Math.Max(1, (int)Math.Round(bitmap.Width * scale));
        var height = Math.Max(1, (int)Math.Round(bitmap.Height * scale));
        using var resized = bitmap.Resize(new SKImageInfo(width, height),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        using var image = SKImage.FromBitmap(resized);
        using var data = image.Encode(SKEncodedImageFormat.Png, 90);
        return data?.ToArray() ?? media.Png;
    }

    private static string? BuildNote(int skippedNoText, int skippedNotFound, int uploadFailed)
    {
        var parts = new List<string>(3);
        if (skippedNoText > 0)
        {
            parts.Add($"{skippedNoText} 个图形区域没有可锚定文字，未生成媒体引用");
        }
        if (skippedNotFound > 0)
        {
            parts.Add($"{skippedNotFound} 个图形区域原文未在全文命中，未生成媒体引用");
        }
        if (uploadFailed > 0)
        {
            parts.Add($"{uploadFailed} 张缩略图上传失败，已保留原图引用");
        }
        return parts.Count == 0 ? null : string.Join("；", parts);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "知识文档缩略图上传失败，已保留原图引用：documentId={DocumentId}，page={Page}")]
        public static partial void ThumbnailUploadFailed(ILogger logger, long documentId, int? page,
            Exception exception);
    }
}
