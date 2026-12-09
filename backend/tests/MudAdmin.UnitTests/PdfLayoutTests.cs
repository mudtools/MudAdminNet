using Microsoft.Extensions.Logging.Abstractions;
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
/// FR-A1/A2 版面阅读顺序与表格结构：解码/排序/网格/回填全部用纯数据单测；
/// 真模型用例按“仓库根 onnx/ 资产存在”跳过，资产按部署注入、不入 git。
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
    public void YoloV10端到端解码应过滤低分并把坐标还原到页面()
    {
        var input = new YoloInput(new float[1], 100, 0.5f, 10, 5);
        var output = new float[]
        {
            10, 5, 110, 55, 0.9f, 5,
            10, 5, 110, 55, 0.1f, 5
        };

        var boxes = YoloVision.DecodeEndToEnd(output, 2, 6, input, 0.4f, 1000, 800);

        var box = Assert.Single(boxes);
        Assert.Equal(5, box.ClassId);
        Assert.Equal(0, box.Left, 3);
        Assert.Equal(0, box.Top, 3);
        Assert.Equal(200, box.Right, 3);
        Assert.Equal(100, box.Bottom, 3);
    }

    [Fact]
    public void YoloV8锚点解码应按类做NMS()
    {
        const int channels = 6;
        const int anchors = 3;
        var input = new YoloInput(new float[1], 100, 1f, 0, 0);
        var output = new float[channels * anchors];
        // 锚点 0：类 0 高分；锚点 1：与锚点 0 重叠，类 0 低分被抑制；锚点 2：类 1 保留
        Set(output, channels, anchors, anchor: 0, channel: 0, 50);
        Set(output, channels, anchors, anchor: 0, channel: 1, 50);
        Set(output, channels, anchors, anchor: 0, channel: 2, 20);
        Set(output, channels, anchors, anchor: 0, channel: 3, 20);
        Set(output, channels, anchors, anchor: 0, channel: 4, 0.9f);
        Set(output, channels, anchors, anchor: 1, channel: 0, 51);
        Set(output, channels, anchors, anchor: 1, channel: 1, 51);
        Set(output, channels, anchors, anchor: 1, channel: 2, 20);
        Set(output, channels, anchors, anchor: 1, channel: 3, 20);
        Set(output, channels, anchors, anchor: 1, channel: 4, 0.8f);
        Set(output, channels, anchors, anchor: 2, channel: 0, 52);
        Set(output, channels, anchors, anchor: 2, channel: 1, 52);
        Set(output, channels, anchors, anchor: 2, channel: 2, 20);
        Set(output, channels, anchors, anchor: 2, channel: 3, 20);
        Set(output, channels, anchors, anchor: 2, channel: 5, 0.7f);

        var boxes = YoloVision.DecodeAnchorBased(output, channels, anchors, 2, input, 0.4f, 200, 200);

        Assert.Equal(2, boxes.Count);
        Assert.Contains(boxes, box => box.ClassId == 0 && Math.Abs(box.Score - 0.9f) < 1e-6);
        Assert.Contains(boxes, box => box.ClassId == 1);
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

    [Fact]
    public void 表格网格应按行列带聚类并只输出表头与正文()
    {
        var boxes = new List<YoloBox>();
        foreach (var left in new[] { 100f, 400f, 700f })
        {
            boxes.Add(new YoloBox(1, 0.9f, left, 0, left + 300, 500));
            boxes.Add(new YoloBox(3, 0.9f, left, 0, left + 300, 250));
            foreach (var top in new[] { 0f, 250f })
            {
                boxes.Add(new YoloBox(6, 0.9f, left, top, left + 300, top + 250));
            }
        }
        boxes.Add(new YoloBox(2, 0.9f, 0, 0, 1000, 250));
        boxes.Add(new YoloBox(2, 0.9f, 0, 250, 1000, 500));

        var grid = TableGridBuilder.Build(1, boxes, 100, 0, 1000, 500);

        Assert.NotNull(grid);
        Assert.Equal(2, grid.RowCount);
        Assert.Equal(3, grid.ColumnCount);

        var words = new List<PdfTextWord>
        {
            new("A", 240, 115, 260, 135),
            new("B", 540, 115, 560, 135),
            new("C", 840, 115, 860, 135),
            new("1", 240, 365, 260, 385),
            new("2", 540, 365, 560, 385),
            new("3", 840, 365, 860, 385)
        };
        var markdown = TableMarkdownWriter.Write(grid, words);

        Assert.Equal("| A | B | C |\n| --- | --- | --- |\n| 1 | 2 | 3 |", markdown);
    }

    [SkippableFact]
    public async Task 版面模型应把双栏页面重排为左栏在前()
    {
        var layoutPath = FindAsset("layout.onnx");
        Skip.If(layoutPath is null, "仓库根 onnx/layout.onnx 缺失（资产按部署注入，不入 git）");
        // 内容流故意先右栏后左栏：只有模型生效才能得到左栏在前的阅读顺序
        var pdf = BuildPdf(
            ("Right column first line", 320, 700),
            ("Right column second line", 320, 680),
            ("Left column first line", 25, 700),
            ("Left column second line", 25, 680));

        var result = await CreateExtractor(CreateAnalyzer(layoutPath!, null))
            .ExtractAsync(pdf, "双栏.pdf", Limits);

        Assert.True(result.Success, result.Error);
        Assert.True(result.LayoutApplied);
        Assert.Equal(
            "Left column first line\nLeft column second line\nRight column first line\nRight column second line",
            result.Text);
    }

    [SkippableFact]
    public void 表格模型应对合成网格图完成推理()
    {
        var tsrPath = FindAsset("tsr.onnx");
        Skip.If(tsrPath is null, "仓库根 onnx/tsr.onnx 缺失（资产按部署注入，不入 git）");
        using var model = YoloModelSession.Load(tsrPath!, 640);
        using var bitmap = DrawTable();

        var grid = PdfLayoutAnalyzer.DetectTable(model, bitmap, 1,
            new PdfLayoutRegion("table", 0.9, 0, 0, bitmap.Width, bitmap.Height), 1f, 1f);

        Assert.NotNull(grid);
        // 3×3 网格线（800×600）应还原为多行多列；允许模型多检出一行表头带
        Assert.InRange(grid.RowCount, 3, 8);
        Assert.InRange(grid.ColumnCount, 3, 6);
        Assert.NotEmpty(grid.Cells);
    }

    [SkippableFact]
    public async Task 表格PDF应还原为Markdown表格段()
    {
        var layoutPath = FindAsset("layout.onnx");
        var tsrPath = FindAsset("tsr.onnx");
        Skip.If(layoutPath is null || tsrPath is null, "仓库根 onnx/ 资产缺失（资产按部署注入，不入 git）");
        var pdf = BuildTablePdf();

        var result = await CreateExtractor(CreateAnalyzer(layoutPath!, tsrPath!))
            .ExtractAsync(pdf, "表格.pdf", Limits);

        Assert.True(result.Success, result.Error);
        Assert.Contains("| Name | Age | City |", result.Text);
        Assert.Contains("| Alice | 30 | Paris |", result.Text);
        Assert.Contains("| Bob | 25 | Rome |", result.Text);
        // 表格文字只出现在 Markdown 片段里，不与纯文本行重复
        Assert.DoesNotContain("Name Age City", result.Text);
        Assert.Single(result.Sections);
    }

    private static DocumentTextExtractor CreateExtractor(IPdfLayoutAnalyzer analyzer)
        => new(Options.Create(new AiOptions()), new NoopDocumentPageRenderer(), analyzer, new FakeOcrEngine());

    private static PdfLayoutAnalyzer CreateAnalyzer(string layoutPath, string? tablePath)
        => new(Options.Create(new AiOptions
        {
            Rag = new AiRagOptions
            {
                LayoutAnalysisEnabled = true,
                LayoutModelPath = layoutPath,
                TableModelPath = tablePath ?? "deepdoc-models/tsr.onnx"
            }
        }), NullLogger<PdfLayoutAnalyzer>.Instance);

    private static void Set(float[] output, int channels, int anchors, int anchor, int channel, float value)
        => output[channel * anchors + anchor] = value;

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

    /// <summary>3×3 三线表：姓名/年龄/城市，用于验证「布局命中表格 → 裁剪 → tsr → Markdown」全链路。</summary>
    private static byte[] BuildTablePdf()
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);
        var xs = new[] { 60d, 226d, 393d, 560d };
        var ys = new[] { 300d, 373d, 446d, 520d };
        foreach (var x in xs)
        {
            page.DrawLine(new PdfPoint(x, ys[0]), new PdfPoint(x, ys[^1]), 1.2);
        }
        foreach (var y in ys)
        {
            page.DrawLine(new PdfPoint(xs[0], y), new PdfPoint(xs[^1], y), 1.2);
        }
        string[][] rows =
        [
            ["Name", "Age", "City"],
            ["Alice", "30", "Paris"],
            ["Bob", "25", "Rome"]
        ];
        for (var row = 0; row < rows.Length; row++)
        {
            for (var column = 0; column < rows[row].Length; column++)
            {
                page.AddText(rows[row][column], 11, new PdfPoint(xs[column] + 6, ys[2 - row] - 25), font);
            }
        }
        return builder.Build();
    }

    /// <summary>仓库根 onnx/ 下的模型资产；找不到仓库根时返回 null（用例跳过）。</summary>
    private static string? FindAsset(string name)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "MudAdmin.slnx")))
        {
            directory = directory.Parent;
        }
        if (directory is null)
        {
            return null;
        }
        var path = Path.Combine(directory.FullName, "..", "onnx", name);
        return File.Exists(path) ? Path.GetFullPath(path) : null;
    }

    private static SKBitmap DrawTable()
    {
        var bitmap = new SKBitmap(800, 600, SKColorType.Rgba8888, SKAlphaType.Opaque);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        using var paint = new SKPaint { Color = SKColors.Black, StrokeWidth = 3, IsAntialias = false };
        for (var x = 0; x <= 800; x += 200)
        {
            canvas.DrawLine(x, 0, x, 600, paint);
        }
        for (var y = 0; y <= 600; y += 150)
        {
            canvas.DrawLine(0, y, 800, y, paint);
        }
        return bitmap;
    }

    private sealed class FixedLayoutAnalyzer(PdfLayoutAnalysisResult result) : IPdfLayoutAnalyzer
    {
        public bool IsAvailable => true;

        public PdfLayoutAnalysisResult Analyze(ReadOnlyMemory<byte> content, int maxPages,
            IReadOnlyCollection<int> pages, CancellationToken ct = default) => result;
    }
}
