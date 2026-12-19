using System.IO.Compression;
using System.Text;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Formats;

using NPOI.XSSF.UserModel;
using NPOI.XWPF.UserModel;

namespace MudAdmin.UnitTests.Documents.Extraction;

public sealed class FormatExtractorTests
{
    private static readonly DocumentExtractionLimits Limits = new(10_000, 100);

    [Fact]
    public async Task 纯文本按换行归一且保留BOM解码()
    {
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("第一行\r\n第二行")).ToArray();

        var result = await new PlainTextFormatExtractor().ExtractAsync(bytes, "a.txt", Limits, default);

        Assert.True(result.Success);
        Assert.Equal("第一行\n第二行", result.Text);
    }

    [Fact]
    public async Task Markdown按标题切分片段()
    {
        var bytes = Encoding.UTF8.GetBytes("# 概述\n正文\n## 细节\n更多正文");

        var result = await new PlainTextFormatExtractor().ExtractAsync(bytes, "a.md", Limits, default);

        Assert.True(result.Success);
        Assert.Equal(2, result.Sections.Count);
        Assert.Equal("概述", result.Sections[0].Heading);
        Assert.Equal(2, result.Sections[1].HeadingLevel);
    }

    [Fact]
    public async Task 空白文本文件返回未包含可提取文本()
    {
        var result = await new PlainTextFormatExtractor().ExtractAsync("   "u8.ToArray(), "a.txt", Limits, default);

        Assert.False(result.Success);
        Assert.Equal("文件未包含可提取的文本", result.Error);
    }

    [Fact]
    public async Task Word最小文档可提取段落文本()
    {
        using var document = new XWPFDocument();
        document.CreateParagraph().CreateRun().SetText("合同正文");
        using var stream = new MemoryStream();
        document.Write(stream);

        var result = await new WordFormatExtractor().ExtractAsync(stream.ToArray(), "a.docx", Limits, default);

        Assert.True(result.Success);
        Assert.Contains("合同正文", result.Text);
    }

    [Fact]
    public async Task Excel最小工作簿可提取单元格文本()
    {
        using var workbook = new XSSFWorkbook();
        var sheet = workbook.CreateSheet("明细");
        var row = sheet.CreateRow(0);
        row.CreateCell(0).SetCellValue("姓名");
        row.CreateCell(1).SetCellValue("张三");
        using var stream = new MemoryStream();
        workbook.Write(stream, leaveOpen: true);

        var result = await new ExcelFormatExtractor().ExtractAsync(stream.ToArray(), "a.xlsx", Limits, default);

        Assert.True(result.Success);
        Assert.Contains("姓名", result.Text);
        Assert.Contains("张三", result.Text);
    }

    [Fact]
    public async Task Pptx按页序提取文本()
    {
        var bytes = BuildPptx(("ppt/slides/slide2.xml", "第二页"), ("ppt/slides/slide1.xml", "第一页"));

        var result = await new PowerPointFormatExtractor().ExtractAsync(bytes, "a.pptx", Limits, default);

        Assert.True(result.Success);
        Assert.Equal(2, result.Sections.Count);
        Assert.Equal("第 1 页", result.Sections[0].Heading);
        Assert.Equal("第一页", result.Sections[0].Text);
        Assert.Equal("第 2 页", result.Sections[1].Heading);
    }

    [Fact]
    public async Task Pptx无幻灯片时返回未包含可提取文本()
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            archive.CreateEntry("docProps/core.xml");
        }

        var result = await new PowerPointFormatExtractor()
            .ExtractAsync(stream.ToArray(), "a.pptx", Limits, default);

        Assert.False(result.Success);
        Assert.Equal("文件未包含可提取的文本", result.Error);
    }

    [Fact]
    public async Task Word按文档顺序保留段落与表格交错()
    {
        using var document = new XWPFDocument();
        document.CreateParagraph().CreateRun().SetText("开头段落");
        var table = document.CreateTable(1, 2);
        table.GetRow(0).GetCell(0).SetText("姓名");
        table.GetRow(0).GetCell(1).SetText("张三");
        document.CreateParagraph().CreateRun().SetText("结尾段落");
        using var stream = new MemoryStream();
        document.Write(stream);

        var result = await new WordFormatExtractor().ExtractAsync(stream.ToArray(), "a.docx", Limits, default);

        Assert.True(result.Success);
        Assert.Equal(3, result.Sections.Count);
        Assert.Contains("开头段落", result.Sections[0].Text);
        Assert.Contains("姓名", result.Sections[1].Text);
        Assert.Contains("张三", result.Sections[1].Text);
        Assert.Contains("结尾段落", result.Sections[2].Text);
    }

    [Fact]
    public async Task Pptx超出页数上限应截断并给出提示()
    {
        var bytes = BuildPptx(
            ("ppt/slides/slide1.xml", "第一页"),
            ("ppt/slides/slide2.xml", "第二页"),
            ("ppt/slides/slide3.xml", "第三页"));

        var result = await new PowerPointFormatExtractor()
            .ExtractAsync(bytes, "a.pptx", Limits with { MaxPdfPages = 2 }, default);

        Assert.True(result.Success);
        Assert.True(result.Truncated);
        Assert.Equal(2, result.Sections.Count);
        Assert.Contains("仅解析前 2 页", result.Note);
    }

    [Fact]
    public async Task Pptx字符超上限时应截断并给出提示()
    {
        var bytes = BuildPptx(
            ("ppt/slides/slide1.xml", "第一页正文"),
            ("ppt/slides/slide2.xml", "第二页正文"));

        var result = await new PowerPointFormatExtractor()
            .ExtractAsync(bytes, "a.pptx", Limits with { MaxChars = 5 }, default);

        Assert.True(result.Success);
        Assert.True(result.Truncated);
        Assert.Contains("字符上限", result.Note);
    }

    private static byte[] BuildPptx(params (string Path, string Text)[] slides)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, text) in slides)
            {
                var entry = archive.CreateEntry(path);
                using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
                writer.Write("""
                    <?xml version="1.0" encoding="UTF-8"?>
                    <p:sld xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"
                           xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main">
                      <p:cSld><p:spTree><p:sp><p:txBody><a:p><a:r><a:t>
                    """ + text + """
                    </a:t></a:r></a:p></p:txBody></p:sp></p:spTree></p:cSld>
                    </p:sld>
                    """);
            }
        }
        return stream.ToArray();
    }
}
