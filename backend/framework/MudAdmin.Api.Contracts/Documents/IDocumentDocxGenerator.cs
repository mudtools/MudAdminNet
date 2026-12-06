namespace MudAdmin.Api.Contracts.Documents;

/// <summary>docx 生成请求：<paramref name="Markdown"/> 为受支持的 Markdown 子集（标题/段落/列表/表格/代码块）。</summary>
public sealed record DocumentDocxRequest(string Title, string? Markdown);

/// <summary>生成结果：统一返回字节流，与 <c>IExcelExporter</c> 口径一致。</summary>
public sealed record DocumentGenerateResult(byte[] Content, string FileName, string ContentType);

/// <summary>
/// docx 生成端口（只负责 docx）：xlsx 复用 <c>IExcelExporter.ExportSheetsAsync</c>，
/// 避免为同一种导出写第二套 NPOI 实现。实现见 <c>MudAdmin.Documents.Generation.OfficeDocumentDocxGenerator</c>。
/// </summary>
public interface IDocumentDocxGenerator
{
    DocumentGenerateResult Generate(DocumentDocxRequest request);
}
