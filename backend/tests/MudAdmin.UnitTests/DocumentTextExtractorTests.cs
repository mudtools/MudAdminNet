using System.Text;

using Microsoft.Extensions.Options;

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
/// 对话附件文本抽取（docs/ai-assistant-remediation-plan.md ADR-05/ADR-14 / C-2）：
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
