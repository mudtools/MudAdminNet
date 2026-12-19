using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Layout;
using MudAdmin.Documents.Extraction.Pdf;

using MudAdmin.UnitTests.Testing.TestDoubles;

using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace MudAdmin.UnitTests.Documents.Extraction;

public sealed class PdfPageProcessorTests
{
    private static readonly DocumentExtractionLimits Limits = new(10_000, 10);

    [Fact]
    public async Task 引擎不可用时未渲染页不消费预算()
    {
        var engine = new FakeOcrEngine { IsAvailable = false };
        var processor = Build(engine);
        var budget = new PdfExtractionBudget(1, 30, TimeProvider.System);
        using var document = PdfDocument.Open(BuildPdf(null));
        var page = document.GetPage(1);

        var outcome = await processor.ProcessUnrenderedPageAsync(page, Limits, budget, default);

        Assert.Equal("None", outcome.TextSource);
        Assert.Contains("ocr-unavailable", outcome.Reasons());
        Assert.False(budget.HasConsumed(1));
    }

    [Fact]
    public async Task 预算耗尽时未渲染页标记预算跳过()
    {
        var engine = new FakeOcrEngine { IsAvailable = true };
        var processor = Build(engine);
        var budget = new PdfExtractionBudget(0, 30, TimeProvider.System);
        using var document = PdfDocument.Open(BuildPdf(null));
        var page = document.GetPage(1);

        var outcome = await processor.ProcessUnrenderedPageAsync(page, Limits, budget, default);

        Assert.Equal(1, outcome.BudgetSkipped);
        Assert.Contains("budget-exhausted", outcome.Reasons());
        Assert.Equal(0, engine.Calls);
    }

    [Fact]
    public async Task 未渲染页内嵌位图识别成功时来源为EmbeddedImage()
    {
        var engine = new FakeOcrEngine
        {
            IsAvailable = true,
            Handler = _ => new OcrRecognitionResult("扫描文字", DocumentOcrFailureKind.NoTextFound),
        };
        var processor = Build(engine);
        var budget = new PdfExtractionBudget(1, 30, TimeProvider.System);
        using var document = PdfDocument.Open(BuildPdfWithImage());
        var page = document.GetPage(1);

        var outcome = await processor.ProcessUnrenderedPageAsync(page, Limits, budget, default);

        Assert.Equal("EmbeddedImage", outcome.TextSource);
        Assert.Contains("扫描文字", outcome.Sections[0].Text);
        Assert.Contains("structure-unavailable", outcome.Reasons());
    }

    [Fact]
    public async Task 渲染页超过预算时进入预算跳过降级()
    {
        var engine = new FakeOcrEngine { IsAvailable = true };
        var processor = Build(engine);
        var budget = new PdfExtractionBudget(0, 30, TimeProvider.System);
        using var document = PdfDocument.Open(BuildPdf(null));
        var page = document.GetPage(1);
        var image = new DocumentPageImage(1, "image/png", [1], 100, 100, 100, 100);

        var outcome = await processor.ProcessRenderedPageAsync(page, image, Limits, budget, default);

        Assert.Equal(1, outcome.BudgetSkipped);
        Assert.Equal("None", outcome.TextSource);
        Assert.Contains("budget-exhausted", outcome.Reasons());
    }

    [Fact]
    public async Task 有文字层页不触发OCR且来源为TextLayer()
    {
        var engine = new FakeOcrEngine { IsAvailable = true };
        var processor = Build(engine);
        var budget = new PdfExtractionBudget(1, 30, TimeProvider.System);
        using var document = PdfDocument.Open(BuildPdf("contract body"));
        var page = document.GetPage(1);
        var image = new DocumentPageImage(1, "image/png", [1], 100, 100, 100, 100);

        var outcome = await processor.ProcessRenderedPageAsync(page, image, Limits, budget, default);

        Assert.Equal("TextLayer", outcome.TextSource);
        Assert.Equal(0, engine.Calls);
        Assert.Contains("contract body", outcome.Sections[0].Text);
    }

    [Fact]
    public async Task 乱码页OCR无产出时保留原文字层且不登记已清空()
    {
        var engine = new FakeOcrEngine
        {
            IsAvailable = true,
            Handler = _ => new OcrRecognitionResult(string.Empty, DocumentOcrFailureKind.NoTextFound),
        };
        var processor = Build(engine);
        var budget = new PdfExtractionBudget(1, 30, TimeProvider.System);
        using var document = PdfDocument.Open(BuildPdf("(cid:123)"));
        var page = document.GetPage(1);
        var image = new DocumentPageImage(1, "image/png", [1], 100, 100, 100, 100);

        var outcome = await processor.ProcessRenderedPageAsync(page, image, Limits, budget, default);

        Assert.Equal("TextLayer", outcome.TextSource);
        Assert.Contains("(cid:123)", outcome.Sections[0].Text);
        Assert.Contains("garbled-kept-original", outcome.Reasons());
        Assert.DoesNotContain("garbled-cleared", outcome.Reasons());
        Assert.Contains(1, outcome.Tally.GarbledKept);
    }

    [Fact]
    public async Task 乱码页预算耗尽时保留原文并标记预算跳过()
    {
        var engine = new FakeOcrEngine { IsAvailable = true };
        var processor = Build(engine);
        var budget = new PdfExtractionBudget(0, 30, TimeProvider.System);
        using var document = PdfDocument.Open(BuildPdf("(cid:123)"));
        var page = document.GetPage(1);
        var image = new DocumentPageImage(1, "image/png", [1], 100, 100, 100, 100);

        var outcome = await processor.ProcessRenderedPageAsync(page, image, Limits, budget, default);

        Assert.Equal(1, outcome.BudgetSkipped);
        Assert.Equal("TextLayer", outcome.TextSource);
        Assert.Contains("(cid:123)", outcome.Sections[0].Text);
        Assert.Contains("budget-exhausted", outcome.Reasons());
        Assert.Contains("garbled-kept-original", outcome.Reasons());
        Assert.Equal(0, engine.Calls);
    }

    [Fact]
    public void 表格预算不足时逐表降级并记录一次原因()
    {
        var budget = new PdfExtractionBudget(1, 0, TimeProvider.System);
        var tally = new PdfPageTally();
        var layout = new DocumentLayoutPage(1, [], [Table(1), Table(2)]);

        var filtered = PdfLayoutTablePipeline.ApplyTableBudget(layout, budget, tally);

        Assert.NotNull(filtered);
        Assert.Empty(filtered!.Tables!);
        Assert.Equal(["table-budget"], tally.Reasons);
    }

    [Fact]
    public async Task OCR页版面分析剩余预算不足时跳过()
    {
        var analyzer = new NoopDocumentLayoutAnalyzer();
        var pipeline = new PdfLayoutTablePipeline(new NoopPageNormalizer(), analyzer);
        var budget = new PdfExtractionBudget(1, 1, TimeProvider.System);
        var tally = new PdfPageTally();
        var image = new DocumentPageImage(1, "image/png", [1], 100, 100, 100, 100);

        var layout = await pipeline.AnalyzeForOcrAsync(image, Limits, budget, tally, default);

        Assert.Null(layout);
        Assert.Equal(0, analyzer.Calls);
        Assert.Contains("layout-skipped-budget", tally.Reasons);
    }

    private static PdfPageProcessor Build(FakeOcrEngine engine)
    {
        var pipeline = new PdfLayoutTablePipeline(new NoopPageNormalizer(), new NoopDocumentLayoutAnalyzer());
        var ladder = new PdfOcrLadder(engine);
        var seals = new PdfSealRecognizer(engine);
        var describer = new PdfRegionSemanticDescriber(new FakeRegionDescriber(),
            NullLogger<PdfRegionSemanticDescriber>.Instance);
        return new PdfPageProcessor(pipeline, ladder, seals, describer, TimeProvider.System);
    }

    private static DocumentLayoutTable Table(int page)
        => new(page, 0, 0, 100, 50, 1, 1, DocumentTableKind.Wired, []);

    private static byte[] BuildPdf(string? text)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);
        if (text is not null)
        {
            page.AddText(text, 12, new PdfPoint(25, 700), font);
        }
        return builder.Build();
    }

    private static byte[] BuildPdfWithImage()
    {
        var builder = new PdfDocumentBuilder();
        var page = builder.AddPage(PageSize.A4);
        page.AddPng(WhitePng(8), new PdfRectangle(25, 500, 225, 700));
        return builder.Build();
    }

    private static byte[] WhitePng(int size)
    {
        using var bitmap = new SkiaSharp.SKBitmap(size, size);
        using var canvas = new SkiaSharp.SKCanvas(bitmap);
        canvas.Clear(SkiaSharp.SKColors.White);
        using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 90);
        return data.ToArray();
    }
}

internal static class PdfPageOutcomeTestExtensions
{
    public static string Reasons(this PdfPageOutcome outcome)
        => string.Join(';', outcome.Tally.Reasons);
}
