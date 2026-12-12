using System.IO.Compression;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction;
using MudAdmin.SharedKernel.Options;

using NPOI.SS.Util;
using NPOI.XSSF.UserModel;
using NPOI.XWPF.UserModel;

using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

using MudAdmin.UnitTests.Testing.TestDoubles;
namespace MudAdmin.UnitTests.Documents.Extraction;

/// <summary>
/// 抽取能力增强（docs/需求说明-05-AI.md §4.3）：
/// 旧格式/不可读格式可读提示、字节超限前置拒绝、pptx 零依赖读取。
/// </summary>
public sealed class DocumentTextExtractorEnhancementTests
{
    private static DocumentTextExtractor Build() => new(Options.Create(new AiOptions()),
        new NoopDocumentPageRenderer(), new NoopPageNormalizer(), new NoopDocumentLayoutAnalyzer(),
        new FakeOcrEngine(), NullLogger<DocumentTextExtractor>.Instance);

    [Fact]
    public async Task 旧Office格式返回可读提示()
    {
        var result = await Build().ExtractAsync(new byte[] { 1, 2, 3 }, "a.doc");

        Assert.False(result.Success);
        Assert.Contains("旧格式", result.Error);
    }

    [Fact]
    public async Task 压缩包与音视频返回不可读提示()
    {
        var result = await Build().ExtractAsync(new byte[] { 1, 2, 3 }, "a.zip");

        Assert.False(result.Success);
        Assert.Contains("不属于可读文档", result.Error);
    }

    [Fact]
    public async Task 字节超限时在进入解析前拒绝()
    {
        var result = await Build().ExtractAsync(new byte[2048], "a.docx",
            new DocumentExtractionLimits(1000, 10, MaxBytes: 1024));

        Assert.False(result.Success);
        Assert.Contains("读取上限", result.Error);
    }

    [Fact]
    public async Task Pptx按页抽取文本并打页标题()
    {
        var result = await Build().ExtractAsync(BuildPptx("第一页标题"), "a.pptx");

        Assert.True(result.Success, result.Error);
        Assert.Contains("第一页标题", result.Text);
        Assert.Single(result.Sections);
        Assert.False(result.OcrApplied);
    }

    private static byte[] BuildPptx(string text)
    {
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, true))
        {
            var entry = archive.CreateEntry("ppt/slides/slide1.xml");
            using var stream = entry.Open();
            using var writer = new StreamWriter(stream, Encoding.UTF8);
            writer.Write(
                "<p:sld xmlns:p=\"http://schemas.openxmlformats.org/presentationml/2006/main\" "
                + "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"><p:cSld><p:spTree>"
                + "<p:sp><p:txBody><a:p><a:r><a:t>" + text + "</a:t></a:r></a:p></p:txBody></p:sp>"
                + "</p:spTree></p:cSld></p:sld>");
        }
        return buffer.ToArray();
    }
}
