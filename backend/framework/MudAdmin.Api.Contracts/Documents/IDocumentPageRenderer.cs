namespace MudAdmin.Api.Contracts.Documents;

/// <summary>
/// 单页渲染图（PNG）：PDF 无文字层、无内嵌位图（文字转曲）或位图无法解码时的兜底输入。
/// </summary>
/// <param name="Page">页码（从 1 开始，与 PDF 页号一致）</param>
/// <param name="MimeType">图片 MIME（当前恒为 <c>image/png</c>）</param>
/// <param name="Bytes">图片字节</param>
public sealed record DocumentPageImage(int Page, string MimeType, byte[] Bytes);

/// <summary>
/// PDF 整页渲染端口（docs/PRD/PRD-13-扫描件与转曲PDF识别能力完善-v1.0.md §3）：
/// 把指定页渲染为位图，供本地 OCR 与视觉模型兜底使用。
/// <para>
/// 实现见 <c>MudAdmin.Documents.Extraction.PdfPageRenderer</c>（PdfPig.Rendering.Skia）。
/// 渲染失败（加密/损坏/单页异常）返回空集合而不抛异常，由调用方按“该页不可读”处理；
/// 仅当用户取消时抛 <see cref="OperationCanceledException"/>。
/// </para>
/// </summary>
public interface IDocumentPageRenderer
{
    /// <summary>
    /// 渲染指定页（页码越界/不存在的页自动跳过）。
    /// </summary>
    /// <param name="content">PDF 原始字节</param>
    /// <param name="pages">页号集合（从 1 开始）；顺序不敏感，结果按页号升序</param>
    /// <param name="dpi">渲染分辨率，72 DPI 为 PDF 原生尺寸</param>
    /// <param name="ct">取消令牌</param>
    Task<IReadOnlyList<DocumentPageImage>> RenderAsync(ReadOnlyMemory<byte> content, IReadOnlyList<int> pages,
        int dpi, CancellationToken ct = default);
}
