using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Application.Ai.Ports;

/// <summary>
/// 视觉兜底上下文（docs/PRD/PRD-13-扫描件与转曲PDF识别能力完善-v1.0.md §4.3）：
/// 本地四级识别仍未产出文本的页面，是否允许渲染后交给<b>当前会话模型</b>逐页转录。
/// <para>
/// 仅对话附件路径构造并传入；知识库索引、文档工具、远程文件解析一律不传
/// （这些链路无"当前会话模型"语义，且批处理不应产生模型成本）。
/// </para>
/// </summary>
/// <param name="Enabled">部署开关 <c>Ai:Attachment:VisionFallbackEnabled</c></param>
/// <param name="Model">本轮对话模型；为 null 表示尚未解析</param>
public sealed record AiAttachmentVisionContext(bool Enabled, AiModelDescriptor? Model)
{
    /// <summary>
    /// 是否具备转录条件：开关打开 <b>且</b> 模型声明支持视觉。
    /// 任一不满足即静默降级（用户没有上传图片，不构成参数错误，不该报错）。
    /// </summary>
    public bool CanTranscribe => Enabled && Model is { SupportsVision: true };

    /// <summary>未启用视觉兜底的上下文（默认值）。</summary>
    public static AiAttachmentVisionContext Disabled { get; } = new(false, null);
}

/// <summary>
/// PDF 页面视觉转录端口（对话附件兜底）：把已渲染的页图交给会话模型逐页转成文本。
/// <para>
/// 实现见 <c>MudAdmin.Ai.PdfPageVisionTranscriber</c>；只取模型最终文本，不落思考过程，
/// 失败一律返回 null（<see cref="OperationCanceledException"/> 除外），由调用方保留原有文案。
/// </para>
/// </summary>
public interface IPdfPageVisionTranscriber
{
    /// <summary>
    /// 逐页转录（页序与入参一致）。
    /// </summary>
    /// <param name="model">本轮对话模型（必须支持视觉）</param>
    /// <param name="fileName">附件名（仅用于提示词上下文，可不传）</param>
    /// <param name="pages">已渲染的页面图像（顺序敏感，输出按同一顺序）</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>转录文本；全部失败/为空时返回 null</returns>
    Task<string?> TranscribeAsync(AiModelDescriptor model, string fileName,
        IReadOnlyList<DocumentPageImage> pages, CancellationToken ct = default);
}
