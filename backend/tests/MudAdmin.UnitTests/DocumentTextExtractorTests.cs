using System.IO.Compression;
using System.Text;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction;
using MudAdmin.SharedKernel.Options;

using NPOI.XSSF.UserModel;
using NPOI.XWPF.UserModel;

using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace MudAdmin.UnitTests;

/// <summary>
/// 对话附件文本抽取（docs/需求说明-05-AI.md）：
/// 全部用代码生成最小样例（NPOI / PdfPig），不引入二进制测试资产。
/// </summary>
public class DocumentTextExtractorTests
{
    private static DocumentTextExtractor Create(int maxFileChars = 32000, int maxPdfPages = 200)
        => new(Options.Create(new AiOptions
        {
            Attachment = new AiAttachmentOptions
            {
                MaxFileChars = maxFileChars,
                MaxPdfPages = maxPdfPages,
            }
        }));

    [Fact]
    public async Task C2_txt应能抽取文本()
    {
        var bytes = Encoding.UTF8.GetBytes("第一行\r\n第二行");

        var result = await Create().ExtractAsync(bytes, "说明.txt");

        Assert.True(result.Success);
        Assert.Equal("第一行\n第二行", result.Text);
        Assert.False(result.Truncated);
    }

    [Fact]
    public async Task C2_带BOM的文本应正确解码()
    {
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("你好")).ToArray();

        var result = await Create().ExtractAsync(bytes, "a.md");

        Assert.True(result.Success);
        Assert.Equal("你好", result.Text);
    }

    [Fact]
    public async Task C2_超长应截断()
    {
        var result = await Create(maxFileChars: 5)
            .ExtractAsync(Encoding.UTF8.GetBytes("0123456789"), "a.txt");

        Assert.True(result.Success);
        Assert.True(result.Truncated);
        Assert.Equal("01234", result.Text);
    }

    [Fact]
    public async Task C2_空文本应失败()
    {
        var result = await Create().ExtractAsync(Encoding.UTF8.GetBytes("   \r\n "), "a.txt");

        Assert.False(result.Success);
        Assert.Contains("未包含可提取的文本", result.Error);
    }

    [Fact]
    public async Task C2_非法扩展名应拒绝()
    {
        var result = await Create().ExtractAsync(Encoding.UTF8.GetBytes("x"), "a.exe");

        Assert.False(result.Success);
        Assert.Contains("暂不支持", result.Error);
    }

    [Fact]
    public async Task C2_docx应能抽取文本()
    {
        using var document = new XWPFDocument();
        document.CreateParagraph().CreateRun().SetText("Word 正文");
        using var stream = new MemoryStream();
        document.Write(stream);

        var result = await Create().ExtractAsync(stream.ToArray(), "报告.docx");

        Assert.True(result.Success);
        Assert.Contains("Word 正文", result.Text);
    }

    [Fact]
    public async Task C2_xlsx应能抽取单元格()
    {
        using var workbook = new XSSFWorkbook();
        var sheet = workbook.CreateSheet("Sheet1");
        var row = sheet.CreateRow(0);
        row.CreateCell(0).SetCellValue("单元格内容");
        row.CreateCell(1).SetCellValue(42);
        using var stream = new MemoryStream();
        workbook.Write(stream);

        var result = await Create().ExtractAsync(stream.ToArray(), "台账.xlsx");

        Assert.True(result.Success, result.Error);
        Assert.Contains("[Sheet1]", result.Text);
        Assert.Contains("单元格内容", result.Text);
        Assert.Contains("42", result.Text);
    }

    [Fact]
    public async Task C2_pdf应能抽取文本()
    {
        var result = await Create().ExtractAsync(BuildPdf("hello pdf"), "文档.pdf");

        Assert.True(result.Success);
        Assert.Contains("hello", result.Text);
    }

    [Fact]
    public async Task C2_扫描件PDF应提示上传截图()
    {
        var result = await Create().ExtractAsync(BuildPdf(null), "扫描件.pdf");

        Assert.False(result.Success);
        Assert.True(result.IsScanned);
        Assert.Contains("截图", result.Error);
    }

    [Fact]
    public async Task C2_损坏PDF应转可读文案()
    {
        var result = await Create().ExtractAsync(new byte[] { 1, 2, 3, 4 }, "损坏.pdf");

        Assert.False(result.Success);
        Assert.Contains("文件解析失败", result.Error);
    }

    /// <summary>生成最小 PDF；<paramref name="text"/> 为 null 时生成无文本页（模拟扫描件）</summary>
    private static byte[] BuildPdf(string? text)
    {
        var builder = new PdfDocumentBuilder();
        var page = builder.AddPage(PageSize.A4);
        if (text is not null)
        {
            var font = builder.AddStandard14Font(Standard14Font.Helvetica);
            page.AddText(text, 12, new PdfPoint(25, 700), font);
        }
        return builder.Build();
    }
}

/// <summary>
/// 抽取能力增强（docs/PRD/PRD-AI文档工具能力完善-v1.0.md §4.3）：
/// 旧格式/不可读格式可读提示、字节超限前置拒绝、pptx 零依赖读取。
/// </summary>
public sealed class DocumentTextExtractorEnhancementTests
{
    private static DocumentTextExtractor Build() => new(Options.Create(new AiOptions()));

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
