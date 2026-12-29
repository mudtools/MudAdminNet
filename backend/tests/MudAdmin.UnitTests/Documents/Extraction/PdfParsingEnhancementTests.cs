using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction;
using MudAdmin.Documents.Extraction.Layout;
using MudAdmin.Documents.Extraction.Pdf;
using MudAdmin.Documents.Extraction.Tables;
using MudAdmin.SharedKernel.Options;

using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

using MudAdmin.UnitTests.Testing.TestDoubles;
namespace MudAdmin.UnitTests.Documents.Extraction;

/// <summary>
/// 解析增强：表格 HTML、图注合并、跨页合并、页内坐标与 OCR 行框换算。
/// 全部为纯构造用例（无 onnx 资产依赖），锁定契约行为（docs/需求说明-06-AI知识库.md / /）。
/// </summary>
public sealed class PdfParsingEnhancementTests
{
    private static readonly DocumentExtractionLimits Limits =
        new(10_000, 10, MaxOcrPages: 0, OcrBudgetSeconds: 0);

    /// <summary>扫描页坐标换算需要预算，单独一份（页数与时长都要给）。</summary>
    private static readonly DocumentExtractionLimits OcrLimits =
        new(10_000, 10, MaxOcrPages: 1, OcrBudgetSeconds: 30);

    [Fact]
    public void 表格官方合并应产出HTML并由同一HTML渲染文本()
    {
        // 三行两列：A 跨两列表头；(1,0) rowspan=2 独占左列两行；右列 1/2 行各一格
        var boxes = new List<DocumentTableCellBox>
        {
            new(0, 0, 200, 20),
            new(0, 20, 100, 60),
            new(100, 20, 200, 40),
            new(100, 40, 200, 60)
        };
        // decoder 分片流：无跨度 cell 为 <td></td>；跨格 cell 为 <td / 属性 / > / </td> 四段
        var tokens = new[]
        {
            "<html>", "<body>", "<table>",
            "<tr>", "<td", " colspan=\"2\"", ">", "</td>", "</tr>",
            "<tr>", "<td", " rowspan=\"2\"", ">", "</td>", "<td></td>", "</tr>",
            "<tr>", "<td></td>", "<td></td>", "</tr>",
            "</table>", "</body>", "</html>"
        };
        var table = new DocumentLayoutTable(1, 20, 125, 300, 260, 3, 2, DocumentTableKind.Wired,
        [
            new DocumentLayoutTableCell(0, 0, 1, 2, true, 20, 125, 300, 190),
            new DocumentLayoutTableCell(1, 0, 2, 1, false, 20, 190, 160, 260),
            new DocumentLayoutTableCell(1, 1, 1, 1, false, 160, 190, 300, 225),
            new DocumentLayoutTableCell(2, 1, 1, 1, false, 160, 225, 300, 260)
        ]) with
        {
            Structure = new DocumentTableStructure(tokens, boxes, 200, 60) { CropX = 20, CropY = 125 }
        };
        var spans = new List<TextSpan>
        {
            new("A", 60, 128, 80, 142),
            new("1", 60, 150, 80, 175),
            new("2", 160, 148, 180, 162),
            new("3", 160, 168, 180, 182)
        };

        var ok = TableOfficialRenderer.TryRender(table, spans,
            new PageGeometry(PageWidthPt: 320, PageHeightPt: 280, PixelWidth: 320, PixelHeight: 280),
            out var html, out var text);

        Assert.True(ok);
        // golden：官方 Merge 保留分片结构（无文本的 <td></td> 也原样输出），Text 由同一 HTML 渲染
        const string expectedHtml =
            "<html><body><table><tr><td colspan=\"2\">A</td></tr>" +
            "<tr><td rowspan=\"2\">1</td><td>2</td></tr>" +
            "<tr><td>3</td><td></td></tr></table></body></html>";
        Assert.Equal(expectedHtml, html);
        Assert.Equal("A\tA\n1\t2\n1\t3", text);
        Assert.Equal(text, TableHtmlText.Render(html));
    }

    [Fact]
    public void 表格文本渲染应尊重rowspan并跳过空单元格()
    {
        const string html = "<table><tr><td rowspan=\"2\">1</td><td>2</td></tr><tr><td>3</td></tr></table>";

        var text = TableHtmlText.Render(html);

        Assert.Equal("1\t2\n1\t3", text);
    }

    [Fact]
    public async Task 图与图注应合并为单个结构化片段()
    {
        // 高 842：y=700 的文字在 y 向下坐标约 133~142；y=640 约 193~202
        var pdf = BuildPdf(("IMG", 25, 700), ("Figure 1 sample", 25, 640));
        var analyzer = new FixedLayoutAnalyzer(new DocumentLayoutPage(1,
        [
            new DocumentLayoutRegion(DocumentRegionKind.Figure, "figure", 0.9, 10, 120, 585, 180),
            new DocumentLayoutRegion(DocumentRegionKind.FigureCaption, "figure_caption", 0.9, 10, 185, 585, 225)
        ]));

        var result = await CreateExtractor(analyzer).ExtractAsync(pdf, "图注.pdf", Limits);

        Assert.True(result.Success, result.Error);
        var section = Assert.Single(result.Sections);
        Assert.Equal("IMG\nFigure 1 sample", section.Text);
        Assert.Equal("Figure 1 sample", section.Heading);
        Assert.Equal(DocumentSectionKind.Figure, section.Kind);
        Assert.Equal(1, section.Page);
        Assert.NotNull(section.Top);
        Assert.NotNull(section.Left);
    }

    [Fact]
    public async Task 文字层片段应落页内起始坐标()
    {
        var pdf = BuildPdf(("BODY", 25, 700));
        var analyzer = new FixedLayoutAnalyzer(new DocumentLayoutPage(1,
        [
            new DocumentLayoutRegion(DocumentRegionKind.Body, "plain text", 0.9, 10, 120, 585, 700)
        ]));

        var result = await CreateExtractor(analyzer).ExtractAsync(pdf, "坐标.pdf", Limits);

        Assert.True(result.Success, result.Error);
        var section = Assert.Single(result.Sections);
        // Body 片段坐标取“区域左上角”：比首个单词更稳定（无文字的正文区域也有位置）
        Assert.Equal(10, section.Left);
        Assert.Equal(120, section.Top);
    }

    [Theory]
    [InlineData(700, 100, 200, 80, 60)]
    [InlineData(700, 100, 80, 200, 60)]
    [InlineData(700, 200, 100, 80, 60)]
    [InlineData(700, 200, 80, 100, 60)]
    public void 文字层框换算应把旋转文字的颠倒边归一为正宽高(
        double pageHeight, double left, double top, double right, double bottom)
    {
        var box = PdfTextLines.ToDisplayBox(pageHeight, left, top, right, bottom);

        Assert.Equal(Math.Min(left, right), box.Left);
        Assert.Equal(Math.Max(left, right), box.Right);
        Assert.True(box.Top < box.Bottom);
    }

    [Fact]
    public async Task 无版面时页眉页脚不会丢正文()
    {
        // 版面不可用（模型缺失/关闭）：整页文本单段保留，不做任何丢弃
        var pdf = BuildPdf(("HEADER", 25, 800), ("BODY", 25, 700), ("1", 300, 40));

        var result = await CreateExtractor(new NoopDocumentLayoutAnalyzer())
            .ExtractAsync(pdf, "无版面.pdf", Limits);

        Assert.True(result.Success, result.Error);
        var section = Assert.Single(result.Sections);
        Assert.Contains("HEADER", section.Text);
        Assert.Contains("BODY", section.Text);
        Assert.Null(section.Heading);
    }

    [Fact]
    public async Task 渲染OCR页应按行框换算页内坐标()
    {
        var builder = new PdfDocumentBuilder();
        builder.AddPage(PageSize.A4);
        var pdf = builder.Build();

        var renderer = new FixedPageRenderer();
        var ocr = new FakeOcrEngine
        {
            IsAvailable = true,
            Handler = _ => new OcrRecognitionResult("扫描件正文", DocumentOcrFailureKind.None,
            [
                new OcrTextLine("扫描件正文", 0.1, 0.2, 0.3, 0.35, 0.93)
            ])
        };
        var extractor = DocumentExtractorFactory.Create(Options.Create(new AiOptions()), renderer,
            new NoopPageNormalizer(), new NoopDocumentLayoutAnalyzer(), ocr);

        var result = await extractor.ExtractAsync(pdf, "扫描.pdf", OcrLimits);

        Assert.True(result.Success, result.Error);
        var section = Assert.Single(result.Sections);
        Assert.Equal("扫描件正文", section.Text);
        Assert.NotNull(section.Top);
        Assert.NotNull(section.Left);
        // = 595.28 × 841.89 pt；行框 (0.1, 0.2) → (59.5, 168.4)
        Assert.InRange(section.Left!.Value, 55, 65);
        Assert.InRange(section.Top!.Value, 160, 175);
    }

    [Fact]
    public void 跨页表格应按相同表头续接且页码取起始页()
    {
        var sections = new List<DocumentSection>
        {
            new("A\tB\n1\t2", Page: 1,
                Html: "<html><body><table><tr><td>A</td><td>B</td></tr><tr><td>1</td><td>2</td></tr></table></body></html>",
                Kind: DocumentSectionKind.Table),
            new("A\tB\n3\t4", Page: 2,
                Html: "<html><body><table><tr><td>A</td><td>B</td></tr><tr><td>3</td><td>4</td></tr></table></body></html>",
                Kind: DocumentSectionKind.Table)
        };

        var merged = CrossPageSectionMerger.Merge(sections);

        var section = Assert.Single(merged);
        Assert.Equal(1, section.Page);
        Assert.Contains("1\t2", section.Text);
        Assert.Contains("3\t4", section.Text);
        // 续页表头只保留一次，数据行全部保留
        Assert.Equal(1, section.Text.Split('\n').Count(line => line == "A\tB"));
        var htmlRows = TableRowMatches(section.Html!).ToList();
        Assert.Equal(3, htmlRows.Count);
        Assert.Single(htmlRows, row => row.Contains("<td>A</td>"));
        Assert.Contains("<tr><td>3</td><td>4</td></tr>", htmlRows);
    }

    [Fact]
    public void 跨页表格应连续续接三页()
    {
        var sections = new List<DocumentSection>
        {
            TableSection(1, "1\t2"),
            TableSection(2, "3\t4"),
            TableSection(3, "5\t6")
        };

        var merged = CrossPageSectionMerger.Merge(sections);

        var section = Assert.Single(merged);
        Assert.Equal(1, section.Page);
        Assert.Contains("1\t2", section.Text);
        Assert.Contains("3\t4", section.Text);
        Assert.Contains("5\t6", section.Text);
        // 三页表头只保留一次，三行数据全部保留（HTML 共 4 行 = 1 表头 + 3 数据行）
        Assert.Equal(1, section.Text.Split('\n').Count(line => line == "A\tB"));
        Assert.Equal(4, TableRowMatches(section.Html!).Count());
    }

    [Fact]
    public void 表头不一致或页码不连续时不应跨页合并()
    {
        var mismatched = new List<DocumentSection>
        {
            TableSection(1, "1\t2"),
            new("C\tD\n3\t4", Page: 2,
                Html: "<html><body><table><tr><td>C</td><td>D</td></tr><tr><td>3</td><td>4</td></tr></table></body></html>",
                Kind: DocumentSectionKind.Table)
        };
        Assert.Equal(2, CrossPageSectionMerger.Merge(mismatched).Count);

        var nonAdjacent = new List<DocumentSection> { TableSection(1, "1\t2"), TableSection(3, "5\t6") };
        Assert.Equal(2, CrossPageSectionMerger.Merge(nonAdjacent).Count);
    }

    [Fact]
    public void 跨页表格合并应同步合并行框组()
    {
        var sections = new List<DocumentSection> { TableSection(1, "1\t2"), TableSection(2, "3\t4") };
        var groups = new List<IReadOnlyList<DocumentLineBox>>
        {
            new List<DocumentLineBox> { new("A", 0, 0, 10, 10, null), new("1", 0, 20, 10, 30, null) },
            new List<DocumentLineBox> { new("A", 0, 0, 10, 10, null), new("3", 0, 20, 10, 30, null) }
        };

        var merged = CrossPageSectionMerger.Merge(sections, groups);

        Assert.Single(merged.Sections);
        Assert.Equal(["A", "1", "A", "3"], Assert.Single(merged.LineGroups).Select(line => line.Text));
    }

    [Fact]
    public void 跨页段落合并应同步合并行框组()
    {
        var sections = new List<DocumentSection>
        {
            new("第一页末尾没有标点符号", Page: 1),
            new("续接的第二页内容", Page: 2)
        };
        var groups = new List<IReadOnlyList<DocumentLineBox>>
        {
            new List<DocumentLineBox> { new("甲", 0, 0, 5, 5, null) },
            new List<DocumentLineBox> { new("乙", 0, 0, 5, 5, null) }
        };

        var merged = CrossPageSectionMerger.Merge(sections, groups);

        Assert.Single(merged.Sections);
        Assert.Equal(["甲", "乙"], Assert.Single(merged.LineGroups).Select(line => line.Text));
    }

    [Fact]
    public void 未提供行框组时按段数补空组()
    {
        var sections = new List<DocumentSection> { TableSection(1, "1\t2"), TableSection(2, "3\t4") };

        var merged = CrossPageSectionMerger.Merge(sections, null);

        Assert.Single(merged.Sections);
        Assert.Empty(Assert.Single(merged.LineGroups));
    }

    private static DocumentSection TableSection(int page, string row)
        => new($"A\tB\n{row}", Page: page,
            Html: "<html><body><table><tr><td>A</td><td>B</td></tr><tr><td>"
                  + row.Replace("\t", "</td><td>") + "</td></tr></table></body></html>",
            Kind: DocumentSectionKind.Table);

    private static IEnumerable<string> TableRowMatches(string html)
        => System.Text.RegularExpressions.Regex.Matches(html, @"<tr\b[^>]*>.*?</tr>",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase
            | System.Text.RegularExpressions.RegexOptions.Singleline)
            .Select(match => match.Value);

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
    public void 标题与印章不应跨页合并()
    {
        //：只有 Body 续接段落、Table 续接表头；标题/印章原样保留
        var sections = new List<DocumentSection>
        {
            new("第一章", "第一章", 1, 1, Kind: DocumentSectionKind.Title),
            new("第二章", "第二章", 1, 2, Kind: DocumentSectionKind.Title),
            new("印章甲", Page: 1, Kind: DocumentSectionKind.Seal),
            new("印章乙", Page: 2, Kind: DocumentSectionKind.Seal)
        };

        var merged = CrossPageSectionMerger.Merge(sections);

        Assert.Equal(4, merged.Count);
    }

    private static DocumentTextExtractor CreateExtractor(IDocumentLayoutAnalyzer analyzer)
        => DocumentExtractorFactory.Create(Options.Create(new AiOptions()), new StubPageRenderer(),
            new NoopPageNormalizer(), analyzer, new FakeOcrEngine());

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

    /// <summary>版面桩：无论哪一页都返回同一份假版面（用例只关心单页装配）。</summary>
    private sealed class FixedLayoutAnalyzer(DocumentLayoutPage page) : IDocumentLayoutAnalyzer
    {
        public bool IsAvailable => true;

        public string? UnavailableReason => null;

        public Task<DocumentLayoutPage?> AnalyzeAsync(DocumentPageImage image, CancellationToken ct = default)
            => Task.FromResult<DocumentLayoutPage?>(page with { Page = image.Page });
    }

    /// <summary>渲染桩：产出一张 A4 几何的固定图片，供 OCR 路径用例驱动。</summary>
    private sealed class FixedPageRenderer : IDocumentPageRenderer
    {
        public async IAsyncEnumerable<DocumentPageImage> RenderPagesAsync(ReadOnlyMemory<byte> content,
            IReadOnlyList<int> pages, int dpi,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            foreach (var page in pages.Where(page => page > 0).Distinct().Order())
            {
                yield return new DocumentPageImage(page, "image/png", [1, 2, 3], 1240, 1754, 595.28, 841.89);
            }
        }

        public async Task<IReadOnlyList<DocumentPageImage>> RenderAsync(ReadOnlyMemory<byte> content,
            IReadOnlyList<int> pages, int dpi, CancellationToken ct = default)
        {
            var images = new List<DocumentPageImage>();
            await foreach (var image in RenderPagesAsync(content, pages, dpi, ct))
            {
                images.Add(image);
            }
            return images;
        }
    }
}
