using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Formats;
using MudAdmin.Documents.Extraction.Pdf;
using MudAdmin.Documents.Extraction.Regions;

using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Writer;

using MudAdmin.UnitTests.Testing.TestDoubles;

namespace MudAdmin.UnitTests.Documents.Extraction;

/// <summary>
/// PDF 页级流水线：页范围、并发结果按页号对齐、渲染缺失页主线程补齐、页数上限截断。
/// </summary>
public sealed class PdfPagePipelineTests
{
    private static readonly DocumentExtractionLimits Limits =
        new(10_000, 10, MaxOcrPages: 5, OcrBudgetSeconds: 30);

    [Fact]
    public async Task 单页应产出一份按页号对齐的结果()
    {
        var run = await RunAsync(BlankPdf(1), concurrency: 1);

        var outcome = Assert.Single(run.Outcomes);
        Assert.NotNull(outcome);
        Assert.Equal(1, outcome!.Page);
        Assert.Contains(1, run.RenderedPages);
        Assert.False(run.PageCountTruncated);
    }

    [Fact]
    public async Task 多页并发结果应按页号严格对齐()
    {
        var run = await RunAsync(BlankPdf(4), concurrency: 2);

        Assert.Equal(4, run.Outcomes.Length);
        Assert.All(run.Outcomes, outcome => Assert.NotNull(outcome));
        Assert.Equal([1, 2, 3, 4], run.Outcomes.Select(outcome => outcome!.Page));
    }

    [Fact]
    public async Task 渲染缺失的页应由主线程顺序补齐()
    {
        var renderer = new SkippingPageRenderer(new StubPageRenderer(), skip: 2);

        var run = await RunAsync(BlankPdf(3), concurrency: 2, renderer);

        Assert.Equal(3, run.Outcomes.Length);
        Assert.All(run.Outcomes, outcome => Assert.NotNull(outcome));
        Assert.Equal([1, 2, 3], run.Outcomes.Select(outcome => outcome!.Page));
        Assert.DoesNotContain(2, run.RenderedPages);
    }

    [Fact]
    public async Task 页数上限应截断处理范围并标记截断()
    {
        var run = await RunAsync(BlankPdf(3), concurrency: 1, maxPdfPages: 2);

        Assert.Equal(2, run.Outcomes.Length);
        Assert.True(run.PageCountTruncated);
    }

    private static async Task<PdfPipelineRun> RunAsync(byte[] pdf, int concurrency,
        IDocumentPageRenderer? renderer = null, int maxPdfPages = 10)
    {
        using var overflow = new CancellationTokenSource();
        var limits = Limits with
        {
            MaxPdfPages = maxPdfPages,
            Ocr = Limits.Ocr with { Concurrency = concurrency },
        };
        var budget = new PdfExtractionBudget(limits.MaxOcrPages, limits.OcrBudgetSeconds, TimeProvider.System);
        var pipeline = CreatePipeline(renderer ?? new StubPageRenderer());
        return await pipeline.RunAsync(pdf, limits, budget, overflow, CancellationToken.None);
    }

    private static PdfPagePipeline CreatePipeline(IDocumentPageRenderer renderer)
    {
        var engine = new FakeOcrEngine
        {
            IsAvailable = true,
            Handler = _ => new OcrRecognitionResult("文本"),
        };
        var layoutPipeline = new PdfLayoutTablePipeline(new NoopPageNormalizer(), new NoopDocumentLayoutAnalyzer());
        var ocrLadder = new PdfOcrLadder(engine);
        var sealRecognizer = new PdfSealRecognizer(engine);
        var describer = new PdfRegionSemanticDescriber(new FakeRegionDescriber(),
            NullLogger<PdfRegionSemanticDescriber>.Instance);
        var processor = new PdfPageProcessor(layoutPipeline, ocrLadder, sealRecognizer, describer,
            TimeProvider.System);
        return new PdfPagePipeline(renderer, processor, NullLogger.Instance);
    }

    /// <summary>N 页无文字层的 A4：全部走 OCR 页路径。</summary>
    private static byte[] BlankPdf(int pages)
    {
        var builder = new PdfDocumentBuilder();
        for (var index = 0; index < pages; index++)
        {
            builder.AddPage(PageSize.A4);
        }
        return builder.Build();
    }

    /// <summary>渲染替身：跳过指定页，模拟渲染失败/未产出后由主线程补齐。</summary>
    private sealed class SkippingPageRenderer(IDocumentPageRenderer inner, int skip) : IDocumentPageRenderer
    {
        public async IAsyncEnumerable<DocumentPageImage> RenderPagesAsync(ReadOnlyMemory<byte> content,
            IReadOnlyList<int> pages, int dpi,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
        {
            await foreach (var image in inner
                           .RenderPagesAsync(content, pages.Where(page => page != skip).ToList(), dpi, ct)
                           .ConfigureAwait(false))
            {
                yield return image;
            }
        }

        public Task<IReadOnlyList<DocumentPageImage>> RenderAsync(ReadOnlyMemory<byte> content,
            IReadOnlyList<int> pages, int dpi, CancellationToken ct = default)
            => inner.RenderAsync(content, pages, dpi, ct);
    }
}
