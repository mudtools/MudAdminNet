using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction;
using MudAdmin.Documents.Extraction.Layout;
using MudAdmin.Documents.Extraction.Tables;
using MudAdmin.SharedKernel.Options;
using MudAdmin.UnitTests.TestDoubles;

using SkiaSharp;

using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace MudAdmin.UnitTests;

/// <summary>
/// PRD-20 迭代 D 解析增强：表格 HTML、图注合并、跨页合并与页内坐标。
/// 全部为纯构造用例（无 onnx 资产依赖），锁定契约行为。
/// </summary>
public sealed class PdfParsingEnhancementTests
{
    private static readonly DocumentExtractionLimits Limits =
        new(10_000, 10, MaxOcrPages: 0, OcrBudgetSeconds: 0);

    [Fact]
    public void 表格HTML应输出colspan_rowspan_caption并省略被合并格()
    {
        // 三行两列：A 跨两列表头；(1,0) rowspan=2 独占左列两行；右列 1/2 行各一格
        var grid = new PdfTableGrid(1, 20, 125, 300, 260, 3, 2,
        [
            new PdfTableCell(0, 0, 1, 2, true, 20, 125, 300, 190),
            new PdfTableCell(1, 0, 2, 1, false, 20, 190, 160, 260),
            new PdfTableCell(1, 1, 1, 1, false, 160, 190, 300, 225),
            new PdfTableCell(2, 1, 1, 1, false, 160, 225, 300, 260)
        ]);
        var words = new List<PdfTextWord>
        {
            new("A", 60, 140, 80, 160),
            new("1", 60, 200, 80, 220),
            new("2", 200, 200, 220, 220),
            new("3", 200, 230, 220, 250)
        };

        var html = TableHtmlWriter.Write(grid, words, "表 1 示例");

        Assert.NotNull(html);
        Assert.StartsWith("<table><caption>表 1 示例</caption>", html);
        Assert.Contains("<tr><td colspan=\"2\">A</td></tr>", html);
        // (1,0) 是 rowspan=2 的起点；(2,0) 被覆盖省略，(2,1) 保留
        Assert.Contains("<tr><td rowspan=\"2\">1</td><td>2</td></tr>", html);
        Assert.Contains("<tr><td>3</td></tr>", html);
        Assert.EndsWith("</table>", html);
    }

    [Fact]
    public async Task 图与图注应合并为单个结构化片段()
    {
        // A4 高 842：y=700 的文字在 y 向下坐标约 133~142；y=640 约 193~202
        var pdf = BuildPdf(("IMG", 25, 700), ("Figure 1 sample", 25, 640));
        var analyzer = new FixedLayoutAnalyzer(new PdfLayoutAnalysisResult(true, null,
        [
            new PdfLayoutPage(1,
            [
                new PdfLayoutRegion("figure", 0.9, 10, 120, 585, 200),
                new PdfLayoutRegion("figure_caption", 0.9, 10, 185, 585, 225)
            ])
        ]));

        var result = await CreateExtractor(analyzer).ExtractAsync(pdf, "图注.pdf", Limits);

        Assert.True(result.Success, result.Error);
        var section = Assert.Single(result.Sections);
        Assert.Equal("IMG\nFigure 1 sample", section.Text);
        Assert.Equal("Figure 1 sample", section.Heading);
        Assert.Equal(1, section.Page);
        Assert.NotNull(section.Top);
        Assert.NotNull(section.Left);
    }

    [Fact]
    public async Task 文字层片段应落页内起始坐标()
    {
        var pdf = BuildPdf(("BODY", 25, 700));
        var analyzer = new FixedLayoutAnalyzer(new PdfLayoutAnalysisResult(true, null,
        [
            new PdfLayoutPage(1, [new PdfLayoutRegion("plain text", 0.9, 10, 120, 585, 700)])
        ]));

        var result = await CreateExtractor(analyzer).ExtractAsync(pdf, "坐标.pdf", Limits);

        Assert.True(result.Success, result.Error);
        var section = Assert.Single(result.Sections);
        Assert.NotNull(section.Top);
        Assert.NotNull(section.Left);
        Assert.InRange(section.Left!.Value, 20, 30);
        Assert.InRange(section.Top!.Value, 125, 145);
    }

    [Fact]
    public async Task 渲染OCR页应按字符框换算页内坐标()
    {
        var builder = new PdfDocumentBuilder();
        builder.AddPage(PageSize.A4);
        var pdf = builder.Build();

        var renderer = new FakePageRenderer();
        var ocr = new FakeOcrEngine
        {
            IsAvailable = true,
            Handler = _ => new OcrRecognitionResult("扫描件正文", DocumentOcrFailureKind.None,
            [
                new OcrTextBox("扫", 0.1, 0.2, 0.2, 0.35),
                new OcrTextBox("描", 0.2, 0.2, 0.3, 0.35)
            ])
        };
        var limits = new DocumentExtractionLimits(10_000, 10, MaxOcrPages: 1, OcrBudgetSeconds: 30);
        var extractor = new DocumentTextExtractor(Options.Create(new AiOptions()), renderer,
            new FixedLayoutAnalyzer(new PdfLayoutAnalysisResult(false, "无文字层")), ocr);

        var result = await extractor.ExtractAsync(pdf, "扫描.pdf", limits);

        Assert.True(result.Success, result.Error);
        var section = Assert.Single(result.Sections);
        Assert.Equal("扫描件正文", section.Text);
        Assert.NotNull(section.Top);
        Assert.NotNull(section.Left);
        // A4 = 595.28 × 841.89 pt；归一化框 (0.1, 0.2) → (59.5, 168.4)
        Assert.InRange(section.Left!.Value, 55, 65);
        Assert.InRange(section.Top!.Value, 160, 175);
    }

    [Fact]
    public void 跨页表格应按相同表头续接且页码取起始页()
    {
        var sections = new List<DocumentSection>
        {
            new("| A | B |\n| --- | --- |\n| 1 | 2 |", Page: 1, Html: "<table><tr><td>A</td><td>B</td></tr></table>"),
            new("| A | B |\n| --- | --- |\n| 3 | 4 |", Page: 2, Html: "<table><tr><td>A</td><td>B</td></tr></table>")
        };

        var merged = CrossPageSectionMerger.Merge(sections);

        var section = Assert.Single(merged);
        Assert.Equal(1, section.Page);
        Assert.Contains("| 1 | 2 |", section.Text);
        Assert.Contains("| 3 | 4 |", section.Text);
        Assert.DoesNotContain("| --- | --- |\n| 3 | 4 |", section.Text);
    }

    [Fact]
    public void 跨页段落应按断词形态续接()
    {
        var sections = new List<DocumentSection>
        {
            new("第一页末尾没有标点符号", Page: 1),
            new("续接的第二页内容", Page: 2)
        };

        var merged = CrossPageSectionMerger.Merge(sections);

        var section = Assert.Single(merged);
        Assert.Equal("第一页末尾没有标点符号续接的第二页内容", section.Text);
        Assert.Equal(1, section.Page);
    }

    [Fact]
    public void 句末已收尾的相邻页不应误合并()
    {
        var sections = new List<DocumentSection>
        {
            new("第一段已经结束。", Page: 1),
            new("第二段正常开始", Page: 2)
        };

        var merged = CrossPageSectionMerger.Merge(sections);

        Assert.Equal(2, merged.Count);
    }

    [Fact]
    public void OCR字符对齐应按字符顺序映射到框()
    {
        var boxes = new List<OcrTextBox>
        {
            new("扫", 0.1, 0.2, 0.2, 0.3),
            new("描", 0.2, 0.2, 0.3, 0.3),
            new("件", 0.3, 0.2, 0.4, 0.3)
        };

        var matched = OcrCharBoxMatcher.MatchCharsToBoxes("扫描件", boxes);

        Assert.Equal(boxes[0], matched[0]);
        Assert.Equal(boxes[1], matched[1]);
        Assert.Equal(boxes[2], matched[2]);
    }

    [Fact]
    public void OCR字符对齐应容忍空白并跳过无法对应的字符()
    {
        var boxes = new List<OcrTextBox> { new("A", 0, 0, 0.1, 0.1), new("B", 0.1, 0, 0.2, 0.1) };

        var matched = OcrCharBoxMatcher.MatchCharsToBoxes(" A?B ", boxes);

        Assert.Null(matched[0]);
        Assert.Equal(boxes[0], matched[1]);
        Assert.Null(matched[2]);
        Assert.Equal(boxes[1], matched[3]);
        Assert.Null(matched[4]);
        Assert.Same(boxes[0], OcrCharBoxMatcher.FirstCharBox(" A", boxes));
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

    /// <summary>渲染桩：产出一张固定尺寸 PNG，供 OCR 路径用例驱动三级识别。</summary>
    private sealed class FakePageRenderer : IDocumentPageRenderer
    {
        public Task<IReadOnlyList<DocumentPageImage>> RenderAsync(ReadOnlyMemory<byte> content,
            IReadOnlyList<int> pages, int dpi, CancellationToken ct = default)
        {
            using var bitmap = new SKBitmap(100, 200, SKColorType.Rgba8888, SKAlphaType.Opaque);
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            var bytes = data.ToArray();
            return Task.FromResult<IReadOnlyList<DocumentPageImage>>(
                pages.Select(page => new DocumentPageImage(page, "image/png", bytes)).ToArray());
        }
    }
}
