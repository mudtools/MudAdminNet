using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction;
using MudAdmin.Documents.Extraction.Layout;
using MudAdmin.Documents.Extraction.Tables;
using MudAdmin.SharedKernel.Options;

using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

using MudAdmin.UnitTests.Documents.Extraction;
using MudAdmin.UnitTests.Testing.TestDoubles;
namespace MudAdmin.UnitTests.Documents.Pdf;

/// <summary>
/// 版面阅读顺序、类别映射与表格结构（docs/需求说明-06-AI知识库.md/）：
/// 排序/映射/网格用纯数据单测；抽取链路用假渲染 + 假版面；
/// 真实模型冒烟由 <c>MUDADMIN_LAYOUT_MODEL_SMOKE=1</c> 显式开启（模型加载约 1GB 内存）。
/// </summary>
public sealed class PdfLayoutTests
{
    private const double A4Width = 595.28;
    private const double A4Height = 841.89;

    private static readonly DocumentExtractionLimits Limits =
        new(10_000, 10, MaxOcrPages: 0, OcrBudgetSeconds: 0);

    [Fact]
    public async Task 双栏页面应按左栏在前重排()
    {
        // 内容流顺序故意先右后左：不重排时 page.Text 为 “R1 R2L1 L2” 的绘制顺序
        var pdf = BuildPdf(("R1 R2", 320, 700), ("L1 L2", 25, 700));
        var analyzer = Layout(
            Region(DocumentRegionKind.Body, "plain text", 20, 125, 300, 165, order: 1),
            Region(DocumentRegionKind.Body, "plain text", 310, 125, 590, 165, order: 2));

        var result = await Create(analyzer).ExtractAsync(pdf, "双栏.pdf", Limits);

        Assert.True(result.Success, result.Error);
        Assert.True(result.LayoutApplied);
        Assert.Equal("L1 L2\nR1 R2", result.Text);
    }

    [Fact]
    public async Task 页眉区域应在重排时丢弃且正文保留()
    {
        var pdf = BuildPdf(("HEADER", 25, 800), ("BODY", 25, 700));
        var analyzer = Layout(
            Region(DocumentRegionKind.HeaderFooter, "header", 10, 20, 585, 60),
            Region(DocumentRegionKind.Body, "text", 10, 120, 585, 700, order: 1));

        var result = await Create(analyzer).ExtractAsync(pdf, "页眉.pdf", Limits);

        Assert.True(result.Success, result.Error);
        Assert.Equal("BODY", result.Text);
    }

    [Fact]
    public async Task 版面标题区域应独立成标题段()
    {
        // A4 高 842pt：y=760 的标题在渲染坐标里位于页面顶部，y=700 的正文在其下方。
        var pdf = BuildPdf(("1.2 Background", 25, 760), ("BODY", 25, 700));
        var analyzer = Layout(
            Region(DocumentRegionKind.Title, "paragraph_title", 20, 60, 300, 100, order: 1),
            Region(DocumentRegionKind.Body, "text", 20, 120, 585, 700, order: 2));

        var result = await Create(analyzer).ExtractAsync(pdf, "标题.pdf", Limits);

        Assert.True(result.Success, result.Error);
        Assert.Equal(2, result.Sections.Count);
        var title = result.Sections[0];
        Assert.Equal(DocumentSectionKind.Title, title.Kind);
        Assert.Equal("1.2 Background", title.Heading);
        Assert.Equal(2, title.HeadingLevel);
        Assert.Equal("1.2 Background\nBODY", result.Text);
    }

    [Fact]
    public async Task 表格区域应输出HTML片段并由同一HTML渲染文本()
    {
        var pdf = BuildPdf(("hello", 25, 700), ("world", 180, 700));
        // 2×2 网格；结构快照按渲染桩几何（A4 → 595×842px，比例≈1）以裁剪相对像素给出
        var tokens = new[]
        {
            "<html>", "<body>", "<table>",
            "<tr>", "<td></td>", "<td></td>", "</tr>",
            "<tr>", "<td></td>", "<td></td>", "</tr>",
            "</table>", "</body>", "</html>"
        };
        var boxes = new List<DocumentTableCellBox>
        {
            new(0, 0, 140, 40),
            new(140, 0, 280, 40),
            new(0, 40, 140, 80),
            new(140, 40, 280, 80)
        };
        var table = new DocumentLayoutTable(1, 20, 125, 300, 205, 2, 2, DocumentTableKind.Wired,
        [
            new DocumentLayoutTableCell(0, 0, 1, 1, true, 20, 125, 160, 165),
            new DocumentLayoutTableCell(0, 1, 1, 1, true, 160, 125, 300, 165),
            new DocumentLayoutTableCell(1, 0, 1, 1, false, 20, 165, 160, 205),
            new DocumentLayoutTableCell(1, 1, 1, 1, false, 160, 165, 300, 205)
        ]) with
        {
            Structure = new DocumentTableStructure(tokens, boxes, 280, 80) { CropX = 20, CropY = 125 }
        };
        var analyzer = Layout(table,
            Region(DocumentRegionKind.Table, "table", 20, 125, 300, 205));

        var result = await Create(analyzer,
            new StubPageRenderer(pixelWidth: 595, pixelHeight: 842))
            .ExtractAsync(pdf, "表格.pdf", Limits);

        Assert.True(result.Success, result.Error);
        var section = Assert.Single(result.Sections);
        Assert.Equal(DocumentSectionKind.Table, section.Kind);
        Assert.Equal("hello\tworld", section.Text);
        Assert.Contains("<td>hello</td>", section.Html);
        // 表格区域内的单词已被结构化片段吸收，不再重复进正文
        Assert.Equal(section.Text, result.Text);
    }

    [Fact]
    public async Task 无结构有线表格应降级为区域文本且不丢内容()
    {
        var pdf = BuildPdf(("hello", 25, 700), ("world", 180, 700));
        // 结构不可用（模型未产出或行列退化）：退化为区域文本，内容不丢
        var table = new DocumentLayoutTable(1, 20, 125, 300, 205, 2, 2, DocumentTableKind.Wired,
        [
            new DocumentLayoutTableCell(0, 0, 1, 1, true, 20, 125, 160, 165),
            new DocumentLayoutTableCell(0, 1, 1, 1, true, 160, 125, 300, 165),
            new DocumentLayoutTableCell(1, 0, 1, 1, false, 20, 165, 160, 205),
            new DocumentLayoutTableCell(1, 1, 1, 1, false, 160, 165, 300, 205)
        ]);
        var analyzer = Layout(table,
            Region(DocumentRegionKind.Table, "table", 20, 125, 300, 205));

        var result = await Create(analyzer).ExtractAsync(pdf, "表格降级.pdf", Limits);

        Assert.True(result.Success, result.Error);
        var section = Assert.Single(result.Sections);
        Assert.Equal(DocumentSectionKind.Table, section.Kind);
        Assert.Equal("hello world", section.Text);
        Assert.Null(section.Html);
    }

    [Fact]
    public void 跨栏标题应按标题左栏右栏排序()
    {
        var regions = new List<DocumentLayoutRegion>
        {
            Region(DocumentRegionKind.Title, "doc_title", 0, 0, 600, 40),
            Region(DocumentRegionKind.Body, "text", 0, 50, 280, 200),
            Region(DocumentRegionKind.Body, "text", 0, 210, 280, 400),
            Region(DocumentRegionKind.Body, "text", 320, 50, 600, 400)
        };

        var order = PdfReadingOrder.Order(regions);

        Assert.Equal([0, 1, 2, 3], order);
    }

    [Theory]
    [InlineData("doc_title", DocumentRegionKind.Title)]
    [InlineData("paragraph_title", DocumentRegionKind.Title)]
    [InlineData("text", DocumentRegionKind.Body)]
    [InlineData("aside_text", DocumentRegionKind.Body)]
    [InlineData("seal", DocumentRegionKind.Seal)]
    [InlineData("reference", DocumentRegionKind.Reference)]
    [InlineData("table", DocumentRegionKind.Table)]
    [InlineData("image", DocumentRegionKind.Figure)]
    [InlineData("chart", DocumentRegionKind.Figure)]
    [InlineData("figure_title", DocumentRegionKind.FigureCaption)]
    [InlineData("display_formula", DocumentRegionKind.Formula)]
    [InlineData("vertical_text", DocumentRegionKind.VerticalText)]
    [InlineData("footnote", DocumentRegionKind.Footnote)]
    [InlineData("number", DocumentRegionKind.PageNumber)]
    [InlineData("header", DocumentRegionKind.HeaderFooter)]
    public void 版面类别应映射为区域语义(string label, DocumentRegionKind expected)
        => Assert.Equal(expected, LayoutLabelMapper.MapLabel(label));

    [Theory]
    [InlineData("doc_title", 1)]
    [InlineData("paragraph_title", 2)]
    [InlineData("text", 2)]
    public void 标题层级应按原始标签推断(string label, int expected)
        => Assert.Equal(expected, LayoutLabelMapper.TitleLevel(label));

    [Fact]
    public void 图注应改判为更近的表格标题()
    {
        var regions = new List<DocumentLayoutRegion>
        {
            Region(DocumentRegionKind.Table, "table", 100, 200, 300, 260),
            Region(DocumentRegionKind.Figure, "image", 100, 600, 300, 660),
            Region(DocumentRegionKind.FigureCaption, "figure_title", 100, 180, 300, 195),
            Region(DocumentRegionKind.FigureCaption, "figure_title", 100, 670, 300, 685)
        };

        LayoutLabelMapper.RelabelFigureTitles(regions);

        Assert.Equal(DocumentRegionKind.TableCaption, regions[2].Kind);
        Assert.Equal(DocumentRegionKind.FigureCaption, regions[3].Kind);
    }

    [Fact]
    public void 结构模型单元格应按起点聚类出行列与跨度()
    {
        var cells = new List<TableCellBox>
        {
            new(0, 0, 200, 30),
            new(0, 30, 100, 60),
            new(100, 30, 200, 60),
            new(0, 60, 100, 90),
            new(100, 60, 200, 90)
        };

        var grid = TableGeometryGrid.Build(1, cells, originLeft: 100, originTop: 200,
            scaleX: 0.5, scaleY: 0.5, DocumentTableKind.Wired);

        Assert.NotNull(grid);
        Assert.Equal(3, grid.RowCount);
        Assert.Equal(2, grid.ColumnCount);
        Assert.Equal(5, grid.Cells.Count);
        var header = Assert.Single(grid.Cells, cell => cell.Row == 0);
        Assert.Equal(2, header.ColumnSpan);
        Assert.Equal(1, header.RowSpan);
        Assert.True(header.IsHeader);
        Assert.Equal(100, grid.Left, 3);
        Assert.Equal(200, grid.Top, 3);
        Assert.Equal(200, grid.Right, 3);
        Assert.Equal(245, grid.Bottom, 3);
    }

    [SkippableFact]
    public async Task 内置版面模型应把双栏页面重排为左栏在前()
    {
        Skip.If(Environment.GetEnvironmentVariable("MUDADMIN_LAYOUT_MODEL_SMOKE") != "1",
            "未设置 MUDADMIN_LAYOUT_MODEL_SMOKE=1，跳过内置版面模型冒烟（模型加载约 1GB 内存）");
        // 内容流故意先右栏后左栏：只有模型生效才能得到左栏在前的阅读顺序
        var pdf = BuildPdf(
            ("Right column first line", 320, 700),
            ("Right column second line", 320, 680),
            ("Left column first line", 25, 700),
            ("Left column second line", 25, 680));
        using var analyzer = new DocumentLayoutAnalyzer(Options.Create(new AiOptions()),
            NullLogger<DocumentLayoutAnalyzer>.Instance);

        var result = await Create(analyzer).ExtractAsync(pdf, "双栏.pdf", Limits);

        Assert.True(result.Success, result.Error);
        Assert.True(result.LayoutApplied);
        Assert.Equal(
            "Left column first line\nLeft column second line\nRight column first line\nRight column second line",
            result.Text);
    }

    /// <summary>构造抽取器：真实渲染（A4 几何）+ 假归一化 + 指定版面 + 不可用 OCR。</summary>
    private static DocumentTextExtractor Create(IDocumentLayoutAnalyzer analyzer,
        IDocumentPageRenderer? renderer = null)
        => DocumentExtractorFactory.Create(Options.Create(new AiOptions()), renderer ?? new StubPageRenderer(),
            new NoopPageNormalizer(), analyzer, new FakeOcrEngine());

    private static DocumentLayoutRegion Region(DocumentRegionKind kind, string rawLabel,
        double left, double top, double right, double bottom, int? order = null)
        => new(kind, rawLabel, 0.9, left, top, right, bottom, order);

    private static NoopDocumentLayoutAnalyzer Layout(params DocumentLayoutRegion[] regions)
        => Layout(null, regions);

    private static NoopDocumentLayoutAnalyzer Layout(DocumentLayoutTable? table,
        params DocumentLayoutRegion[] regions)
        => new()
        {
            IsAvailable = true,
            Handler = page => new DocumentLayoutPage(page.Page, regions,
                table is null ? null : [table]),
        };

    private static byte[] BuildPdf(params (string Text, double X, double Y)[] items)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);
        foreach (var (text, x, y) in items)
        {
            page.AddText(text, 12, new PdfPoint(x, y), font);
        }
        return builder.Build();
    }
}
