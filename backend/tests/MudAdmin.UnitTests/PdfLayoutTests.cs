using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction;
using MudAdmin.Documents.Extraction.Layout;
using MudAdmin.Documents.Extraction.Tables;
using MudAdmin.SharedKernel.Options;
using MudAdmin.UnitTests.TestDoubles;

using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace MudAdmin.UnitTests;

/// <summary>
/// FR-A1/A2 版面阅读顺序、类别映射与表格结构：解码/排序/网格/回填全部用纯数据单测。
/// 内置 SimdPaddleOCR 模型体量大（加载约 1GB 内存），真实推理冒烟由环境变量显式开启。
/// </summary>
public sealed class PdfLayoutTests
{
    private static readonly DocumentExtractionLimits Limits =
        new(10_000, 10, MaxOcrPages: 0, OcrBudgetSeconds: 0);

    [Fact]
    public async Task 双栏页面应按左栏在前重排()
    {
        // 内容流顺序故意先右后左：不重排时 page.Text 为 “R1 R2L1 L2” 的绘制顺序
        var pdf = BuildPdf(("R1 R2", 320, 700), ("L1 L2", 25, 700));
        var analyzer = new FixedLayoutAnalyzer(new PdfLayoutAnalysisResult(true, null,
        [
            new PdfLayoutPage(1,
            [
                new PdfLayoutRegion("plain text", 0.9, 310, 125, 590, 165),
                new PdfLayoutRegion("plain text", 0.9, 20, 125, 300, 165)
            ])
        ]));

        var result = await CreateExtractor(analyzer).ExtractAsync(pdf, "双栏.pdf", Limits);

        Assert.True(result.Success, result.Error);
        Assert.True(result.LayoutApplied);
        Assert.Equal("L1 L2\nR1 R2", result.Text);
    }

    [Fact]
    public async Task 页眉区域应在重排时丢弃且正文保留()
    {
        var pdf = BuildPdf(("HEADER", 25, 800), ("BODY", 25, 700));
        var analyzer = new FixedLayoutAnalyzer(new PdfLayoutAnalysisResult(true, null,
        [
            new PdfLayoutPage(1,
            [
                new PdfLayoutRegion("abandon", 0.8, 10, 20, 585, 60),
                new PdfLayoutRegion("plain text", 0.9, 10, 120, 585, 700)
            ])
        ]));

        var result = await CreateExtractor(analyzer).ExtractAsync(pdf, "页眉.pdf", Limits);

        Assert.True(result.Success, result.Error);
        Assert.Equal("BODY", result.Text);
    }

    [Fact]
    public async Task 版面标题区域应写入结构化片段标题()
    {
        // A4 高 842pt：y=760 的标题在渲染坐标里位于页面顶部，y=700 的正文在其下方。
        var pdf = BuildPdf(("1.2 Background", 25, 760), ("BODY", 25, 700));
        var analyzer = new FixedLayoutAnalyzer(new PdfLayoutAnalysisResult(true, null,
        [
            new PdfLayoutPage(1,
            [
                new PdfLayoutRegion("title", 0.9, 20, 60, 300, 100),
                new PdfLayoutRegion("plain text", 0.9, 20, 120, 585, 700)
            ])
        ]));

        var result = await CreateExtractor(analyzer).ExtractAsync(pdf, "标题.pdf", Limits);

        Assert.True(result.Success, result.Error);
        var section = Assert.Single(result.Sections);
        Assert.Equal("1.2 Background", section.Heading);
        Assert.Equal(2, section.HeadingLevel);
        Assert.Contains("1.2 Background", section.Text);
        Assert.Contains("BODY", section.Text);
    }

    [Fact]
    public async Task 表格区域应输出Markdown片段并从正文摘除()
    {
        var pdf = BuildPdf(("hello pdf", 25, 700));
        var grid = new PdfTableGrid(1, 20, 125, 300, 165, 1, 2,
        [
            new PdfTableCell(0, 0, 1, 1, true, 20, 125, 160, 165),
            new PdfTableCell(0, 1, 1, 1, true, 160, 125, 300, 165)
        ]);
        var analyzer = new FixedLayoutAnalyzer(new PdfLayoutAnalysisResult(true, null,
            [new PdfLayoutPage(1, [new PdfLayoutRegion("table", 0.9, 20, 125, 300, 165)])],
            [grid]));

        var result = await CreateExtractor(analyzer).ExtractAsync(pdf, "表格.pdf", Limits);

        Assert.True(result.Success, result.Error);
        var section = Assert.Single(result.Sections);
        Assert.StartsWith("| hello pdf |", section.Text);
        Assert.Contains("| --- | --- |", section.Text);
        Assert.Equal(section.Text, result.Text);
    }

    [Fact]
    public void 跨栏标题应按标题左栏右栏排序()
    {
        var regions = new List<PdfLayoutRegion>
        {
            new("title", 0.9, 0, 0, 600, 40),
            new("plain text", 0.9, 0, 50, 280, 200),
            new("plain text", 0.9, 0, 210, 280, 400),
            new("plain text", 0.9, 320, 50, 600, 400)
        };

        var order = PdfReadingOrder.Order(regions);

        Assert.Equal([0, 1, 2, 3], order);
    }

    [Theory]
    [InlineData("doc_title", "title")]
    [InlineData("paragraph_title", "title")]
    [InlineData("text", "plain text")]
    [InlineData("seal", "plain text")]
    [InlineData("reference", "plain text")]
    [InlineData("table", "table")]
    [InlineData("image", "figure")]
    [InlineData("chart", "figure")]
    [InlineData("figure_title", "figure_caption")]
    [InlineData("header", "abandon")]
    [InlineData("footer", "abandon")]
    public void 版面类别应映射回抽取链路语义(string label, string expected)
        => Assert.Equal(expected, PdfLayoutAnalyzer.MapLabel(label));

    [Fact]
    public void 图注应改判为更近的表格标题()
    {
        var regions = new List<PdfLayoutRegion>
        {
            new("table", 0.9, 100, 200, 300, 260),
            new("figure", 0.9, 100, 600, 300, 660),
            new("figure_caption", 0.9, 100, 180, 300, 195),
            new("figure_caption", 0.9, 100, 670, 300, 685)
        };

        PdfLayoutAnalyzer.RelabelFigureTitles(regions);

        Assert.Equal("table_caption", regions[2].Label);
        Assert.Equal("figure_caption", regions[3].Label);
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

        var grid = TableGridBuilder.Build(1, cells, originLeft: 100, originTop: 200, ptPerPixel: 0.5);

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
        using var analyzer = new PdfLayoutAnalyzer(Options.Create(new AiOptions()),
            NullLogger<PdfLayoutAnalyzer>.Instance);

        var result = await CreateExtractor(analyzer).ExtractAsync(pdf, "双栏.pdf", Limits);

        Assert.True(result.Success, result.Error);
        Assert.True(result.LayoutApplied);
        Assert.Equal(
            "Left column first line\nLeft column second line\nRight column first line\nRight column second line",
            result.Text);
    }

    private static DocumentTextExtractor CreateExtractor(IPdfLayoutAnalyzer analyzer)
        => new(Options.Create(new AiOptions()), new NoopDocumentPageRenderer(), analyzer, new FakeOcrEngine());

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

    private sealed class FixedLayoutAnalyzer(PdfLayoutAnalysisResult result) : IPdfLayoutAnalyzer
    {
        public bool IsAvailable => true;

        public PdfLayoutAnalysisResult Analyze(ReadOnlyMemory<byte> content, int maxPages,
            IReadOnlyCollection<int> pages, CancellationToken ct = default) => result;
    }
}
