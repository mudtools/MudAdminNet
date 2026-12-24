using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Layout;
using MudAdmin.Documents.Extraction.Pdf;

namespace MudAdmin.UnitTests.Documents.Extraction;

/// <summary>
/// 区域装配直测：锁定 <see cref="PdfRegionAssembler"/> 的现有行为，作为后续拆分的等价基线。
/// 只覆盖纯函数与装配语义，不触模型推理（无需 Skip）。
/// </summary>
public sealed class PdfRegionAssemblerTests
{
    private static readonly DocumentExtractionLimits Limits = new(10_000, 10);

    private static readonly DocumentPageImage PageImage = new(1, "image/png", [], 100, 100, 100, 100);

    [Theory]
    [InlineData(DocumentRegionKind.Title, DocumentSectionKind.Title)]
    [InlineData(DocumentRegionKind.Table, DocumentSectionKind.Table)]
    [InlineData(DocumentRegionKind.Figure, DocumentSectionKind.Figure)]
    [InlineData(DocumentRegionKind.FigureCaption, DocumentSectionKind.FigureCaption)]
    [InlineData(DocumentRegionKind.TableCaption, DocumentSectionKind.TableCaption)]
    [InlineData(DocumentRegionKind.Formula, DocumentSectionKind.Formula)]
    [InlineData(DocumentRegionKind.VerticalText, DocumentSectionKind.VerticalText)]
    [InlineData(DocumentRegionKind.Seal, DocumentSectionKind.Seal)]
    [InlineData(DocumentRegionKind.Footnote, DocumentSectionKind.Footnote)]
    [InlineData(DocumentRegionKind.Reference, DocumentSectionKind.Reference)]
    [InlineData(DocumentRegionKind.Body, DocumentSectionKind.Body)]
    [InlineData(DocumentRegionKind.PageNumber, DocumentSectionKind.Body)]
    [InlineData(DocumentRegionKind.HeaderFooter, DocumentSectionKind.Body)]
    public void 区域语义应显式映射到片段语义(DocumentRegionKind regionKind, DocumentSectionKind expected)
        => Assert.Equal(expected, PdfRegionAssembler.ToSectionKind(regionKind));

    [Fact]
    public void 置信度应按字符数加权平均()
    {
        var section = PdfRegionAssembler.WithConfidence(
            new DocumentSection("ab"), [Span("ab", score: 0.5), Span("cde", score: 0.9)]);

        // (2*0.5 + 3*0.9) / 5 = 0.74
        Assert.Equal(0.74, section.Confidence!.Value, 4);
    }

    [Fact]
    public void 无分数的片段不参与置信度()
    {
        var section = PdfRegionAssembler.WithConfidence(new DocumentSection("abc"),
            [new TextSpan("abc", 0, 0, 10, 10)]);

        Assert.Null(section.Confidence);
    }

    [Fact]
    public void 无版面时整页退化为单段且坐标取首个片段()
    {
        TextSpan[] spans = [Span("后", top: 30, left: 50), Span("先", top: 10, left: 10)];

        var sections = Assemble(new PdfPageTally(), "整页文字", spans);

        var section = Assert.Single(sections);
        Assert.Equal("整页文字", section.Text);
        Assert.Equal(DocumentSectionKind.Body, section.Kind);
        Assert.Equal(10, section.Top);
        Assert.Equal(10, section.Left);
    }

    [Fact]
    public void 无版面且空文本时不产出片段()
        => Assert.Empty(Assemble(new PdfPageTally(), string.Empty));

    [Fact]
    public void 印章识别结果独立成段并从正文去重()
    {
        var tally = new PdfPageTally();
        var layout = Layout([Region(DocumentRegionKind.Seal, "seal", 0, 0, 50, 20)]);
        var seals = new Dictionary<int, string> { [0] = "合同专用章" };

        var sections = Assemble(tally, "正文", [Span("印章文字", 5, 5)], layout, seals);

        var section = Assert.Single(sections);
        Assert.Equal(DocumentSectionKind.Seal, section.Kind);
        Assert.Equal("合同专用章", section.Text);
        Assert.Equal(1, tally.SealCount);
    }

    [Fact]
    public void 图片与其下方图注应合并为一段()
    {
        var layout = Layout(
            [Region(DocumentRegionKind.Figure, "image", 0, 0, 60, 40),
             Region(DocumentRegionKind.FigureCaption, "figure_title", 0, 45, 60, 55)]);
        TextSpan[] spans = [Span("图注文字", top: 47, left: 2), Span("图形文字", top: 10, left: 2)];

        var sections = Assemble(new PdfPageTally(), "页文本", spans, layout);

        var section = Assert.Single(sections);
        Assert.Equal(DocumentSectionKind.Figure, section.Kind);
        Assert.Equal("图形文字\n图注文字", section.Text);
        Assert.Equal("图注文字", section.Heading);
    }

    [Fact]
    public void 页眉页脚一律丢弃()
    {
        var layout = Layout([Region(DocumentRegionKind.HeaderFooter, "header", 0, 0, 60, 10)]);

        var sections = Assemble(new PdfPageTally(), "页眉文字", [Span("页眉文字", 2, 2)], layout);

        Assert.Empty(sections);
    }

    [Fact]
    public void 页面中部的数字即使被标为页码也保留为正文()
    {
        var layout = Layout([Region(DocumentRegionKind.PageNumber, "number", 0, 50, 20, 60)]);

        var sections = Assemble(new PdfPageTally(), "2024", [Span("2024", 2, 52)], layout);

        var section = Assert.Single(sections);
        Assert.Equal("2024", section.Text);
        Assert.Equal(DocumentSectionKind.Body, section.Kind);
    }

    [Fact]
    public void 标题区域推断首行作为标题()
    {
        var layout = Layout([Region(DocumentRegionKind.Title, "doc_title", 0, 0, 60, 30)]);

        var sections = Assemble(new PdfPageTally(), "第一章 总则", [Span("第一章 总则", 2, 2)], layout);

        var section = Assert.Single(sections);
        Assert.Equal(DocumentSectionKind.Title, section.Kind);
        Assert.Equal("第一章 总则", section.Heading);
    }

    [Fact]
    public void 未归属区域的片段追加到页尾且不丢弃()
    {
        var layout = Layout([Region(DocumentRegionKind.Body, "paragraph_text", 0, 0, 50, 50)]);
        TextSpan[] spans = [Span("正文", top: 2), Span("孤儿", top: 80)];

        var sections = Assemble(new PdfPageTally(), "页文本", spans, layout);

        Assert.Equal(2, sections.Count);
        Assert.Contains(sections, section => section.Text == "正文");
        Assert.Contains(sections, section => section.Text == "孤儿");
    }

    [Fact]
    public void 表格区域无结构时仍产出表格片段()
    {
        var tally = new PdfPageTally();
        var layout = Layout([Region(DocumentRegionKind.Table, "table", 0, 0, 60, 40)], tables: null);

        var sections = Assemble(tally, "单元格文字", [Span("单元格文字", 2, 2)], layout);

        var section = Assert.Single(sections);
        Assert.Equal(DocumentSectionKind.Table, section.Kind);
        Assert.Equal("单元格文字", section.Text);
        Assert.Contains("table-structure-unavailable", tally.Reasons);
    }

    [Fact]
    public void 表格结构不可用时降级为区域文本()
    {
        var tally = new PdfPageTally();
        var table = new DocumentLayoutTable(1, 0, 0, 60, 40, 1, 1, DocumentTableKind.Wired, []);
        var layout = Layout([Region(DocumentRegionKind.Table, "table", 0, 0, 60, 40)], [table]);

        var sections = Assemble(tally, "单元格文字", [Span("单元格文字", 2, 2)], layout);

        Assert.Contains("table-degraded", tally.Reasons);
        Assert.Contains(sections, section => section.Kind == DocumentSectionKind.Table
            && section.Text == "单元格文字");
    }

    [Fact]
    public void 找与表格重叠面积最大的区域()
    {
        var regions = new[]
        {
            Region(DocumentRegionKind.Body, "paragraph_text", 0, 0, 10, 10),
            Region(DocumentRegionKind.Table, "table", 0, 0, 50, 50),
            Region(DocumentRegionKind.Table, "table", 60, 0, 110, 50),
        };
        var table = new DocumentLayoutTable(1, 60, 0, 110, 50, 2, 2, DocumentTableKind.Wired, []);

        Assert.Equal(2, PdfRegionAssembler.FindTableRegion(regions, table));
        Assert.Equal(-1, PdfRegionAssembler.FindTableRegion(regions, new DocumentLayoutTable(1, 200, 200, 260, 240, 2, 2, DocumentTableKind.Wired, [])));
    }

    [Fact]
    public void 图注只与阅读序相邻的上方图片配对()
    {
        var regions = new[]
        {
            Region(DocumentRegionKind.Figure, "image", 0, 0, 50, 50, order: 1),
            Region(DocumentRegionKind.FigureCaption, "figure_title", 0, 60, 50, 70, order: 2),
        };
        var position = new[] { 0, 1 };

        Assert.Equal(0, PdfRegionAssembler.MatchFigure(regions, 1, position));

        var distant = new[] { 0, 5 };
        Assert.Equal(-1, PdfRegionAssembler.MatchFigure(regions, 1, distant));
    }

    [Fact]
    public void 框内判定包含边界且取首个非空行()
    {
        Assert.True(PdfRegionAssembler.InBox(0, 0, 0, 0, 10, 10));
        Assert.False(PdfRegionAssembler.InBox(11, 0, 0, 0, 10, 10));
        Assert.Equal("第一行", PdfRegionAssembler.FirstLine("\n   \n第一行\n第二行"));
    }

    [Fact]
    public void 空表格区域无文字时仍产出并计入跳过诊断()
    {
        var tally = new PdfPageTally();
        var layout = Layout([Region(DocumentRegionKind.Table, "table", 0, 0, 60, 40)], tables: null);

        var sections = Assemble(tally, string.Empty, [], layout);

        var section = Assert.Single(sections);
        Assert.Equal(DocumentSectionKind.Table, section.Kind);
        Assert.Equal(string.Empty, section.Text);
        Assert.Equal("table", section.RegionLabel);
        Assert.Equal(1, tally.SkippedRegionCount);
    }

    [Fact]
    public void 页眉带内的短数字应作为页码丢弃()
    {
        var layout = Layout([Region(DocumentRegionKind.PageNumber, "number", 0, 0, 20, 10)]);

        var sections = Assemble(new PdfPageTally(), "8", [Span("8", 0, 0)], layout);

        Assert.Empty(sections);
    }

    [Fact]
    public void 装配片段池应与输出段一一对应且含表格区域行()
    {
        var layout = Layout(
            [Region(DocumentRegionKind.Body, "paragraph_text", 0, 0, 50, 20),
             Region(DocumentRegionKind.Table, "table", 0, 30, 50, 50)], tables: null);
        TextSpan[] spans = [Span("正文", top: 2), Span("单元格", top: 32)];

        var assembly = PdfRegionAssembler.AssembleDetailed(new RegionAssemblyContext(
            "页文本", spans, layout, null, 1, PageImage, Limits,
            new Dictionary<int, string>(), new PdfPageTally(), null));

        Assert.Equal(assembly.Sections.Count, assembly.Groups.Count);
        Assert.Contains(assembly.Groups, group => group.Any(span => span.Text == "单元格"));
    }

    [Fact]
    public void 行框应按旋转角度逆映射回显示坐标()
    {
        // 原始显示页 100×200，正向光栅 100×100；归一化坐标 (10,20)-(30,40)
        var raster = new DocumentPageImage(1, "image/png", [], 100, 100, 100, 100);
        var normalized = new DocumentNormalizedPage(raster, 100, 200, 90, false);
        var display = new DocumentPageImage(1, "image/png", [], 100, 200, 100, 200);
        var ctx = new RegionAssemblyContext("字",
            [new TextSpan("字", 10, 20, 30, 40)], null, normalized, 1, display, Limits,
            new Dictionary<int, string>(), new PdfPageTally(), null);

        var lines = PdfSectionLines.FromGroups(ctx,
            [new DocumentSection("字", Page: 1)], [[new TextSpan("字", 10, 20, 30, 40)]]);

        var box = Assert.Single(Assert.Single(lines));
        Assert.Equal("字", box.Text);
        Assert.Equal(20, box.Left);
        Assert.Equal(170, box.Top);
        Assert.Equal(40, box.Right);
        Assert.Equal(190, box.Bottom);
        Assert.Null(box.Score);
    }

    [Fact]
    public void 行框应钳制在页几何内()
    {
        var ctx = new RegionAssemblyContext("越界",
            [new TextSpan("越界", -5, -5, 200, 200)], null, null, 1, PageImage, Limits,
            new Dictionary<int, string>(), new PdfPageTally(), null);

        var box = Assert.Single(Assert.Single(PdfSectionLines.FromGroups(ctx,
            [new DocumentSection("越界", Page: 1)],
            [[new TextSpan("越界", -5, -5, 200, 200)]])));

        Assert.Equal(0, box.Left);
        Assert.Equal(0, box.Top);
        Assert.Equal(100, box.Right);
        Assert.Equal(100, box.Bottom);
    }

    private static List<DocumentSection> Assemble(PdfPageTally tally, string pageText,
        IReadOnlyList<TextSpan>? spans = null, DocumentLayoutPage? layout = null,
        IReadOnlyDictionary<int, string>? seals = null,
        Dictionary<DocumentLayoutRegion, string>? descriptions = null)
        => PdfRegionAssembler.Assemble(new RegionAssemblyContext(
            pageText, spans ?? [], layout, null, 1, PageImage, Limits,
            seals ?? new Dictionary<int, string>(), tally, descriptions));

    private static DocumentLayoutPage Layout(IReadOnlyList<DocumentLayoutRegion> regions,
        IReadOnlyList<DocumentLayoutTable>? tables = null)
        => new(1, regions, tables);

    private static DocumentLayoutRegion Region(DocumentRegionKind kind, string label,
        double left, double top, double right, double bottom, int? order = null)
        => new(kind, label, 0.9, left, top, right, bottom, order);

    private static TextSpan Span(string text, double top = 0, double left = 0, double? score = null)
        => new(text, left, top, left + 10, top + 10, score);
}
