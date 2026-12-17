using MudAdmin.Api.Contracts.Documents.Print;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Documents.Print;

/// <summary>Word 打印模板入口：占位符填充后按输出格式原样导出 DOCX 或轻量转换为 PDF。</summary>
internal sealed class WordPrintRenderer(WordPdfLayoutConverter converter)
{
    public byte[] Render(DocumentRenderRequest request, IReadOnlyDictionary<string, string> values)
    {
        byte[] filled;
        try
        {
            filled = WordTemplateFiller.Fill(request.Template, values);
        }
        catch (Exception ex) when (ex is not ServiceException and not OperationCanceledException)
        {
            throw new ServiceException($"Word 模板解析失败：{ex.Message}");
        }

        return string.Equals(request.OutputFormat, DocumentOutputFormat.Docx, StringComparison.OrdinalIgnoreCase)
            ? filled
            : converter.ConvertToPdf(filled);
    }
}
