using System.Globalization;
using System.Text;

using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

using MudAdmin.Api.Contracts.Documents.Print;
using MudAdmin.Documents.Print;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

using NPOI.XWPF.UserModel;

namespace MudAdmin.UnitTests.Documents.Print;

public sealed class PrintDocumentRendererTests
{
    private static readonly DateTimeOffset Start = new(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);

    [Fact]
    public async Task Word模板导出DOCX应填充占位符并返回对应类型与文件名()
    {
        var clock = new FakeTimeProvider(Start);
        var renderer = Build(clock);
        var request = new DocumentRenderRequest(PrintTemplateEngine.Word, BuildDocx("金额 ${amount}"),
            new Dictionary<string, string> { ["amount"] = "order.total" },
            new Dictionary<string, object?> { ["order"] = new Dictionary<string, object?> { ["total"] = 99 } },
            Title: "对账单", OutputFormat: DocumentOutputFormat.Docx);

        var result = await renderer.RenderAsync(request);

        Assert.Equal("application/vnd.openxmlformats-officedocument.wordprocessingml.document", result.ContentType);
        Assert.Equal($"对账单-{Stamp(clock)}.docx", result.FileName);
        using var document = new XWPFDocument(new MemoryStream(result.Content));
        Assert.Equal("金额 99", document.Paragraphs[0].Text);
    }

    [Fact]
    public async Task HTML模板导出PDF应返回PDF内容与文件名()
    {
        var clock = new FakeTimeProvider(Start);
        var renderer = Build(clock);
        var request = new DocumentRenderRequest(PrintTemplateEngine.Html,
            Encoding.UTF8.GetBytes("<h1>${title}</h1><p>正文</p>"),
            new Dictionary<string, string> { ["title"] = "bill.title" },
            new Dictionary<string, object?> { ["bill"] = new Dictionary<string, object?> { ["title"] = "结算单" } },
            Title: "结算单");

        var result = await renderer.RenderAsync(request);

        Assert.Equal("application/pdf", result.ContentType);
        Assert.Equal($"结算单-{Stamp(clock)}.pdf", result.FileName);
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(result.Content, 0, 4));
    }

    [Fact]
    public async Task 空模板应抛出业务异常()
    {
        var renderer = Build(new FakeTimeProvider(Start));
        var request = new DocumentRenderRequest(PrintTemplateEngine.Html, [],
            new Dictionary<string, string>(), new Dictionary<string, object?>());

        var error = await Assert.ThrowsAsync<ServiceException>(() => renderer.RenderAsync(request));

        Assert.Equal("打印模板内容为空，请重新上传模板", error.Message);
    }

    [Fact]
    public async Task 模板为空但已取消时先抛校验异常()
    {
        var renderer = Build(new FakeTimeProvider(Start));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var request = new DocumentRenderRequest(PrintTemplateEngine.Html, [],
            new Dictionary<string, string>(), new Dictionary<string, object?>());

        await Assert.ThrowsAsync<ServiceException>(() => renderer.RenderAsync(request, cts.Token));
    }

    [Fact]
    public async Task 参数合法但已取消时抛出取消异常()
    {
        var renderer = Build(new FakeTimeProvider(Start));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var request = new DocumentRenderRequest(PrintTemplateEngine.Html,
            Encoding.UTF8.GetBytes("<p>x</p>"),
            new Dictionary<string, string>(), new Dictionary<string, object?>());

        await Assert.ThrowsAsync<OperationCanceledException>(() => renderer.RenderAsync(request, cts.Token));
    }

    private static string Stamp(FakeTimeProvider clock)
        => clock.GetLocalNow().ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);

    private static PrintDocumentRenderer Build(TimeProvider clock)
    {
        var options = Options.Create(new PdfOptions());
        var writer = new PrintPdfDocumentWriter(options);
        var converter = new WordPdfLayoutConverter(writer, options);
        return new PrintDocumentRenderer(new WordPrintRenderer(converter),
            new HtmlPrintRenderer(writer, options), clock);
    }

    private static byte[] BuildDocx(string text)
    {
        using var document = new XWPFDocument();
        document.CreateParagraph().CreateRun().SetText(text);
        using var stream = new MemoryStream();
        document.Write(stream);
        return stream.ToArray();
    }
}
