using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Ai;

/// <summary>
/// 附件装配（ADR-08）：按 ossId 读原文件、校验上传者归属与体积，图片保留字节，
/// 文档经 <see cref="IDocumentTextExtractor"/> 抽取为文本；失败一律显式报错，不静默丢附件。
/// </summary>
public sealed class AiAttachmentContentLoader(
    IStoredFileReader fileReader,
    IDocumentTextExtractor textExtractor,
    IOptions<AiOptions> options) : IAiAttachmentContentLoader
{
    public async Task<IReadOnlyList<AiResolvedAttachment>> LoadAsync(long userId,
        IReadOnlyList<AiChatAttachment> attachments, CancellationToken ct = default)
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
            if (!extracted.Success)
            {
                throw new AiChatException(AiChatErrorCodes.UpstreamError,
                    $"附件「{name}」解析失败：{extracted.Error}");
            }
            totalChars += extracted.Text.Length;
            if (totalChars > limits.MaxTotalChars)
            {
                throw new AiChatException(AiChatErrorCodes.UpstreamError,
                    $"全部附件文本合计超过 {limits.MaxTotalChars} 字符，请减少附件或拆分后重试");
            }
            resolved.Add(new AiResolvedAttachment(AiAttachmentKind.Text, name, null,
                Text: extracted.Text, Truncated: extracted.Truncated));
        }

        return resolved;
    }
}
