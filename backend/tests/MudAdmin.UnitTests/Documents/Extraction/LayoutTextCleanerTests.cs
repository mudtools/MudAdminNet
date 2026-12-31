using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Pdf;

namespace MudAdmin.UnitTests.Documents.Extraction;

/// <summary>版面护栏清洗：跨页重复页眉页脚与页码剔除、目录整页保护、正文保留率回滚。</summary>
public sealed class LayoutTextCleanerTests
{
    private const double PageHeight = 800;

    [Fact]
    public void 跨页重复页眉应仅保留首页实例()
    {
        var sections = new List<DocumentSection>
        {
            Section("保密文件", 1, 20),
            Section(Body(), 1, 100),
            Section("保密文件", 2, 20),
            Section(Body(), 2, 100),
            Section("保密文件", 3, 20),
            Section(Body(), 3, 100),
            Section("保密文件", 4, 20),
            Section(Body(), 4, 100)
        };

        var result = LayoutTextCleaner.Clean(sections, Pages(4), 4);

        Assert.Equal(3, result.FilteredSpanCount);
        Assert.DoesNotContain(result.Sections, section => section.Page == 4 && section.Text == "保密文件");
        Assert.Contains(result.Sections, section => section.Page == 1 && section.Text == "保密文件");
        Assert.Contains(result.Sections, section => section.Page == 2 && section.Text == Body());
    }

    [Fact]
    public void 底部页码应按物理页接近度剔除()
    {
        var sections = new List<DocumentSection>
        {
            Section("- 2 -", 2, 770),
            Section(Body(), 2, 200),
            Section("- 9 -", 2, 770)
        };

        var result = LayoutTextCleaner.Clean(sections, Pages(3), 3);

        Assert.Equal(2, result.Sections.Count);
        Assert.Contains(result.Sections, section => section.Text == Body());
        // 与物理页差 7 页的孤立数字不判为页码，避免误删正文。
        Assert.Contains(result.Sections, section => section.Text == "- 9 -");
        Assert.Equal(1, result.FilteredSpanCount);
    }

    [Fact]
    public void 单页绝大部分被剔除时应整页回滚()
    {
        var sections = new List<DocumentSection>
        {
            Section("唯一正文", 1, 20),
            Section("唯一正文", 2, 20),
            Section("唯一正文", 3, 20),
            Section("页码", 3, 770)
        };

        var result = LayoutTextCleaner.Clean(sections, Pages(3), 3);

        Assert.Contains(result.RollbackPages, page => page == 3);
        Assert.Contains(result.Sections, section => section.Page == 3 && section.Text == "唯一正文");
    }

    [Fact]
    public void 整页目录应原样保留并记录页码()
    {
        var toc = string.Join("\n",
            "第一章 概述 ....... 1",
            "第二章 背景 ....... 5",
            "第三章 目标 ....... 9");
        var sections = new List<DocumentSection>
        {
            Section(toc, 2, 100),
            Section("正文段落", 2, 600)
        };

        var result = LayoutTextCleaner.Clean(sections, Pages(3), 10);

        Assert.Contains(result.TocRetainedPages, page => page == 2);
        Assert.Contains(result.Sections, section => section.Text == toc);
    }

    [Fact]
    public void 中部跨页重复短文本应只标记疑似水印不删除()
    {
        var sections = new List<DocumentSection>
        {
            Section(Body(), 1, 300),
            Section("内部资料", 1, 400),
            Section(Body(), 2, 300),
            Section("内部资料", 2, 400),
            Section(Body(), 3, 300),
            Section("内部资料", 3, 400)
        };

        var result = LayoutTextCleaner.Clean(sections, Pages(3), 3);

        Assert.Equal(1, result.WatermarkSuspectCount);
        Assert.Equal(6, result.Sections.Count);
        Assert.Contains("疑似水印 1 处", LayoutCleanNote.Build(result), StringComparison.Ordinal);
    }

    [Fact]
    public void 剔除与保留判定应输出逐框审计明细()
    {
        var toc = "第一章 概述 ....... 1\n第二章 背景 ....... 5";
        var sections = new List<DocumentSection>
        {
            Section("保密文件", 1, 20),
            Section(Body(), 1, 40),
            Section("保密文件", 2, 20),
            Section("- 2 -", 2, 770),
            Section(Body(), 2, 400),
            Section("保密文件", 3, 20),
            Section(toc, 3, 100),
            Section("尾注", 3, 400)
        };

        var result = LayoutTextCleaner.Clean(sections, Pages(3), 10);

        var header = Assert.Single(result.AuditItems!,
            item => item.Reason == "repeated_header_footer" && item.Page == 2);
        Assert.Equal("保密文件", header.Preview);
        Assert.Equal(16, header.TextSha256.Length);
        Assert.Equal("page_number", Assert.Single(result.AuditItems!,
            item => item.Reason == "page_number").Reason);
        Assert.Contains(result.AuditItems!, item => item.Reason == "toc_line");
        Assert.Contains(result.AuditItems!, item => item.Reason == "toc_page_retained" && item.Page == 3);
    }

    [Fact]
    public void 目录行剔除致正文损失超阈值应整页回滚并恢复原文()
    {
        var tocLine = "第一章 节标题 " + new string('.', 20) + " 1";
        var body = new string('正', 40);
        var mixed = tocLine + "\n" + body;
        var sections = new List<DocumentSection>
        {
            Section(new string('说', 40), 2, 20),
            Section(mixed, 2, 100)
        };

        var result = LayoutTextCleaner.Clean(sections, Pages(3), 3);

        Assert.Contains(result.RollbackPages, page => page == 2);
        Assert.Contains(result.Sections, section => section.Page == 2 && section.Text == mixed);
    }

    [Fact]
    public void 不足三页出现的重复文本不得当作页眉剔除()
    {
        var sections = new List<DocumentSection>
        {
            Section("内部通知", 1, 20),
            Section("内部通知", 1, 30),
            Section("内部通知", 2, 20)
        };

        var result = LayoutTextCleaner.Clean(sections, Pages(3), 3);

        Assert.Equal(0, result.FilteredSpanCount);
        Assert.Equal(3, result.Sections.Count);
    }

    [Fact]
    public void 清洗剔除分段后行框组应同步收缩()
    {
        var sections = new List<DocumentSection>
        {
            Section("保密文件", 1, 20),
            Section("保密文件", 2, 20),
            Section("保密文件", 3, 20),
            Section(Body(), 1, 100),
            Section(Body(), 2, 100),
            Section(Body(), 3, 100)
        };
        var groups = new List<IReadOnlyList<DocumentLineBox>>
        {
            new List<DocumentLineBox> { new("页眉", 10, 20, 80, 30, 0.9) },
            new List<DocumentLineBox> { new("页眉", 10, 20, 80, 30, 0.9) },
            new List<DocumentLineBox> { new("页眉", 10, 20, 80, 30, 0.9) },
            new List<DocumentLineBox> { new("正文", 10, 100, 200, 120, 0.9) },
            new List<DocumentLineBox> { new("正文", 10, 100, 200, 120, 0.9) },
            new List<DocumentLineBox> { new("正文", 10, 100, 200, 120, 0.9) }
        };

        var result = LayoutTextCleaner.Clean(sections, Pages(3), 3, groups);

        Assert.Equal(4, result.Sections.Count);
        Assert.Equal(4, result.Groups.Count);
        Assert.Same(groups[0], result.Groups[0]);
        Assert.Same(groups[3], result.Groups[1]);
        Assert.Same(groups[4], result.Groups[2]);
        Assert.Same(groups[5], result.Groups[3]);
    }

    private static string Body() => new('甲', 200);

    private static DocumentSection Section(string text, int page, double top)
        => new(text, Page: page, Top: top);

    private static DocumentPageGeometry[] Pages(int count)
        => Enumerable.Range(1, count)
            .Select(page => new DocumentPageGeometry(page, 600, PageHeight))
            .ToArray();
}
