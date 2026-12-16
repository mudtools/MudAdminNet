using System.IO.Compression;

using MudAdmin.Documents.Print;
using MudAdmin.SharedKernel.Exceptions;

using NPOI.XWPF.UserModel;

namespace MudAdmin.UnitTests.Documents.Print;

public sealed class WordTemplateFillerTests
{
    [Fact]
    public void 跨run占位符可替换并保留其余文本()
    {
        using var document = new XWPFDocument();
        var paragraph = document.CreateParagraph();
        paragraph.CreateRun().SetText("客户：${na");
        paragraph.CreateRun().SetText("me}，金额 ${amount}");
        using var template = new MemoryStream();
        document.Write(template);

        var filled = WordTemplateFiller.Fill(template.ToArray(),
            new Dictionary<string, string> { ["name"] = "张三", ["amount"] = "100" });

        using var result = new XWPFDocument(new MemoryStream(filled));
        Assert.Equal("客户：张三，金额 100", result.Paragraphs[0].Text);
    }

    [Fact]
    public void 未映射占位符保持原样()
    {
        using var document = new XWPFDocument();
        document.CreateParagraph().CreateRun().SetText("保留 ${unknown}");
        using var template = new MemoryStream();
        document.Write(template);

        var filled = WordTemplateFiller.Fill(template.ToArray(),
            new Dictionary<string, string> { ["name"] = "张三" });

        using var result = new XWPFDocument(new MemoryStream(filled));
        Assert.Equal("保留 ${unknown}", result.Paragraphs[0].Text);
    }

    [Fact]
    public void 表格内占位符可替换()
    {
        using var document = new XWPFDocument();
        var table = document.CreateTable(1, 1);
        table.GetRow(0).GetCell(0).SetText("${name}");
        using var template = new MemoryStream();
        document.Write(template);

        var filled = WordTemplateFiller.Fill(template.ToArray(),
            new Dictionary<string, string> { ["name"] = "张三" });

        using var result = new XWPFDocument(new MemoryStream(filled));
        Assert.Equal("张三", result.Tables[0].GetRow(0).GetCell(0).GetText());
    }

    [Fact]
    public void 压缩包条目过多应拒绝()
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            for (var i = 0; i < 1025; i++)
            {
                archive.CreateEntry($"e/{i}.txt");
            }
        }

        var error = Assert.Throws<ServiceException>(() =>
            WordTemplateFiller.Fill(stream.ToArray(), new Dictionary<string, string>()));

        Assert.Contains("条目过多", error.Message);
    }
}
