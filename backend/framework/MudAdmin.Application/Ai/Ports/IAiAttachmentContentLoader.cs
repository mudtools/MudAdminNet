using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Application.Ai.Ports;

/// <summary>
/// 已解析的附件内容（服务端装配本轮消息用）：
/// 图片带原始字节（直接作为多模态内容），文本带抽取后的正文。
/// </summary>
public sealed record AiResolvedAttachment(
    string Kind,
    string Name,
    string? MimeType,
    string? Text = null,
    byte[]? Bytes = null,
    bool Truncated = false);

/// <summary>
/// 附件内容装载端口（ADR-08）：按 ossId 读取原始文件、校验上传者归属，
/// 图片保留字节、文档抽取为文本。任何越权/缺失/超限都以可分流错误抛出，不静默跳过。
/// </summary>
public interface IAiAttachmentContentLoader
{
    /// <summary>
    /// 解析并校验一组附件（顺序与入参一致）。
    /// </summary>
    /// <param name="userId">当前用户（必须与上传者一致）</param>
    /// <param name="attachments">客户端提交的附件引用</param>
    Task<IReadOnlyList<AiResolvedAttachment>> LoadAsync(long userId,
        IReadOnlyList<AiChatAttachment> attachments, CancellationToken ct = default);
}
