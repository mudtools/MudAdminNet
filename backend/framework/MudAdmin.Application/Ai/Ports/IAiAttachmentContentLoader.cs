using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Application.Ai.Ports;

/// <summary>
/// 已解析的附件内容（服务端装配本轮消息用）：
/// 图片带原始字节（直接作为多模态内容），文本带抽取后的正文。
/// </summary>
/// <param name="Kind">附件类别（图片/文本）</param>
/// <param name="Name">展示名</param>
/// <param name="MimeType">MIME（图片用）</param>
/// <param name="Text">抽取正文（文本附件用）</param>
/// <param name="Bytes">原始字节（图片用）</param>
/// <param name="Truncated">正文是否已截断</param>
/// <param name="Note">
/// 面向用户的附注（如“该文件为扫描件，内容由页面图像识别”）；渲染到消息里供模型与用户同时可见。
/// </param>
public sealed record AiResolvedAttachment(
    string Kind,
    string Name,
    string? MimeType,
    string? Text = null,
    byte[]? Bytes = null,
    bool Truncated = false,
    string? Note = null);

/// <summary>
/// 附件内容装载端口：按 ossId 读取原始文件、校验上传者归属，
/// 图片保留字节、文档抽取为文本。任何越权/缺失/超限都以可分流错误抛出，不静默跳过。
/// </summary>
public interface IAiAttachmentContentLoader
{
    /// <summary>
    /// 解析并校验一组附件（顺序与入参一致）。
    /// </summary>
    /// <param name="userId">当前用户（必须与上传者一致）</param>
    /// <param name="attachments">客户端提交的附件引用</param>
    /// <param name="vision">视觉兜底上下文；不传表示不做模型转录（知识索引/工具链路）</param>
    /// <param name="ct">取消令牌</param>
    Task<IReadOnlyList<AiResolvedAttachment>> LoadAsync(long userId,
        IReadOnlyList<AiChatAttachment> attachments, AiAttachmentVisionContext? vision = null,
        CancellationToken ct = default);
}
