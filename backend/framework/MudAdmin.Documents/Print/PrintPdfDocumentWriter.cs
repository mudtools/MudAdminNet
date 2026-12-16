using Microsoft.Extensions.Options;

using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using MigraDocDocument = MigraDoc.DocumentObjectModel.Document;

using MudAdmin.Documents.Pdf;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Documents.Print;

/// <summary>
/// 打印 PDF 文档骨架与输出：字体注册、Normal 字体/字号、A4 与 2cm 页边距、MigraDoc 渲染。
/// Word 与 HTML 两条路径共用，字号由调用方给出。
/// </summary>
internal sealed class PrintPdfDocumentWriter(IOptions<PdfOptions> pdfOptions)
{
    private readonly PdfOptions _limits = pdfOptions.Value;

    /// <summary>创建空白文档并返回首个节；字体大小与页边距固定。</summary>
    public MigraDocDocument CreateDocument(double fontSize, out Section section)
    {
        PdfFontRegistration.EnsureInitialized(_limits);
        var document = new MigraDocDocument();
        var normal = document.Styles["Normal"]!;
        normal.Font.Name = PdfFontResolver.FamilyName;
        normal.Font.Size = Unit.FromPoint(fontSize);

        section = document.AddSection();
        section.PageSetup.PageFormat = PageFormat.A4;
        section.PageSetup.TopMargin = Unit.FromCentimeter(2);
        section.PageSetup.BottomMargin = Unit.FromCentimeter(2);
        section.PageSetup.LeftMargin = Unit.FromCentimeter(2);
        section.PageSetup.RightMargin = Unit.FromCentimeter(2);
        return document;
    }

    /// <summary>渲染为 PDF 字节流并沿用文档标题元数据。</summary>
    public static byte[] Render(MigraDocDocument document)
    {
        // PDFsharp 6 的 PdfDocumentRenderer 不实现 IDisposable；只释放产出的 PdfDocument
        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.RenderDocument();
        if (!string.IsNullOrWhiteSpace(document.Info.Title))
        {
            renderer.PdfDocument.Info.Title = document.Info.Title;
        }

        using var buffer = new MemoryStream();
        using var pdf = renderer.PdfDocument;
        pdf.Save(buffer, false);
        return buffer.ToArray();
    }
}
