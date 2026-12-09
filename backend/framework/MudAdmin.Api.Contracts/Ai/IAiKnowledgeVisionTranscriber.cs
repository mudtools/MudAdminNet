using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// 视觉转录结果：<see cref="Text"/> 非空即成功；失败时 <see cref="FailureReason"/> 为可读中文原因，
/// 调用方据此写文档注记（索引不因视觉转录失败中断）。
/// </summary>
public sealed record AiVisionTranscriptionResult(string? Text, string? FailureReason)
{
    public bool Succeeded => !string.IsNullOrWhiteSpace(Text);

    public static AiVisionTranscriptionResult Fail(string reason) => new(null, reason);
}

/// <summary>
/// 索引期 PDF 页面视觉转录端口（docs/PRD/PRD-20-RAG知识库缺陷修复与能力完善方案-v1.0.md §4.3.1）：
/// 把本地 OCR 仍无文本的页图交给视觉模型转录，产出按页拼接进索引正文。
/// <para>
/// 实现（<c>MudAdmin.Ai.KnowledgeVisionTranscriber</c>）负责模型解析、视觉能力校验与配额预留，
/// 页面转录本身复用 <c>IPdfPageVisionTranscriber</c>；模型未配置/调用失败一律返回失败结果而不抛异常，
/// 由索引器保留 <c>UnreadablePages</c> 并记 Warning。仅当用户取消时上抛 <see cref="OperationCanceledException"/>。
/// </para>
/// </summary>
public interface IAiKnowledgeVisionTranscriber
{
    /// <summary>
    /// 转录页面图像（顺序与入参一致）。
    /// </summary>
    /// <param name="userId">配额归属用户（知识文档所有者）</param>
    /// <param name="modelKey">库级视觉模型标识；为空时取全局默认（优先支持视觉的聊天模型）</param>
    /// <param name="fileName">文档名（仅用于提示词上下文）</param>
    /// <param name="pages">已渲染的页面图像（顺序敏感）</param>
    /// <param name="ct">取消令牌</param>
    Task<AiVisionTranscriptionResult> TranscribeAsync(long userId, string? modelKey, string fileName,
        IReadOnlyList<DocumentPageImage> pages, CancellationToken ct = default);
}
