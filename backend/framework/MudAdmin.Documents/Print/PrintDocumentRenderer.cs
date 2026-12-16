using MudAdmin.Api.Contracts.Documents.Print;

namespace MudAdmin.Documents.Print;

/// <summary>
/// 打印模板渲染门面（Word/HTML → PDF，或 Word 填充后原样导出 DOCX）：
/// 校验与取值由纯函数类承担，模板填充/版面转换/PDF 输出由引擎渲染器承担，本类只做路由、文件名与 MIME 组装。
/// 模板与单据数据均由调用方给出，本类不访问存储。
/// </summary>
public sealed class PrintDocumentRenderer : IDocumentRenderer
{
    private const string WordContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
    private const string PdfContentType = "application/pdf";

    private readonly WordPrintRenderer _wordRenderer;
    private readonly HtmlPrintRenderer _htmlRenderer;
    private readonly TimeProvider _timeProvider;

    internal PrintDocumentRenderer(WordPrintRenderer wordRenderer, HtmlPrintRenderer htmlRenderer,
        TimeProvider timeProvider)
    {
        _wordRenderer = wordRenderer;
        _htmlRenderer = htmlRenderer;
        _timeProvider = timeProvider;
    }

    public Task<DocumentRenderResult> RenderAsync(DocumentRenderRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var normalized = PrintRequestValidator.Validate(request);
        ct.ThrowIfCancellationRequested();
        var values = PrintFieldValueResolver.Resolve(normalized);
        var fileName = PrintFileNameBuilder.Build(normalized.Title, _timeProvider.GetLocalNow());

        var result = normalized.Engine == PrintTemplateEngine.Word
            ? RenderWord(normalized, values, fileName)
            : RenderHtml(normalized, values, fileName);
        return Task.FromResult(result);
    }

    private DocumentRenderResult RenderWord(DocumentRenderRequest request,
        IReadOnlyDictionary<string, string> values, string fileName)
    {
        var content = _wordRenderer.Render(request, values);
        return string.Equals(request.OutputFormat, DocumentOutputFormat.Docx, StringComparison.OrdinalIgnoreCase)
            ? new DocumentRenderResult(content, WordContentType, fileName + ".docx")
            : new DocumentRenderResult(content, PdfContentType, fileName + ".pdf");
    }

    private DocumentRenderResult RenderHtml(DocumentRenderRequest request,
        IReadOnlyDictionary<string, string> values, string fileName)
    {
        var content = _htmlRenderer.Render(request, values);
        return new DocumentRenderResult(content, PdfContentType, fileName + ".pdf");
    }
}
