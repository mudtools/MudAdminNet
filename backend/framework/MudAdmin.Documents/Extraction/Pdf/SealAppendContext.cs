using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Documents.Extraction.Pdf;

/// <summary>
/// 整页印章兜底的页上下文（NA-5）：把产出目标（段落集合 / 页面正文 / 页面位图 / 页号 / 统计）打包，
/// 使 <see cref="PdfSealRecognizer.AppendWholePageSealAsync"/> 只接收本上下文加少量判断条件与取消令牌。
/// </summary>
internal sealed class SealAppendContext(
    List<DocumentSection> sections,
    string pageText,
    DocumentPageImage page,
    int pageNumber,
    PdfPageTally tally)
{
    /// <summary>产出目标：命中整页印章时追加的段落集合。</summary>
    public List<DocumentSection> Sections { get; } = sections;

    /// <summary>该页正文，用于判断印章文字是否已被包含。</summary>
    public string PageText { get; } = pageText;

    /// <summary>该页位图（含几何），整页检测的输入。</summary>
    public DocumentPageImage Page { get; } = page;

    /// <summary>页码，写入新增印章片段。</summary>
    public int PageNumber { get; } = pageNumber;

    /// <summary>页级统计，登记印章数与降级原因。</summary>
    public PdfPageTally Tally { get; } = tally;
}
