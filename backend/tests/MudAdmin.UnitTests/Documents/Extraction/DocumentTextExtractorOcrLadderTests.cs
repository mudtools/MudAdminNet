using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction;
using MudAdmin.SharedKernel.Options;

using SkiaSharp;

using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

using MudAdmin.UnitTests.Testing.TestDoubles;
namespace MudAdmin.UnitTests.Documents.Extraction;

/// <summary>
/// 文本来源选择与识别预算（docs/需求说明-06-AI知识库.md /）：
/// 文字层零 OCR、无文字层走渲染 + 识别、渲染失败才退回内嵌位图、
/// 引擎不可用不消费预算、预算按页去重、版面只消费已渲染的页面图。
/// </summary>
public sealed class DocumentTextExtractorOcrLadderTests
{
    private static readonly DocumentExtractionLimits Limits =
        new(10_000, 10, MaxOcrPages: 5, OcrBudgetSeconds: 30);

    /// <summary>真实可解码的 PNG：图片分支会先读图头尺寸，假字节会被判为损坏。</summary>
    private static readonly byte[] TestImage = Png.Create(8);

    [Fact]
    public async Task 引擎不可用时图片应返回引擎不可用分类且不调用识别()
    {
        var engine = new FakeOcrEngine();

        var result = await Create(engine).ExtractAsync(TestImage, "扫描.png", Limits);

        Assert.False(result.Success);
        Assert.Equal(DocumentOcrFailureKind.EngineUnavailable, result.OcrFailureKind);
        Assert.Contains("识别组件不可用", result.Error);
        Assert.Equal(0, engine.Calls);
    }

    [Fact]
    public async Task 损坏图片应返回损坏分类()
    {
        var engine = new FakeOcrEngine { IsAvailable = true };

        var result = await Create(engine).ExtractAsync(new byte[] { 1, 2, 3 }, "坏图.png", Limits);

        Assert.False(result.Success);
        Assert.Equal(DocumentOcrFailureKind.Corrupted, result.OcrFailureKind);
        Assert.Contains("无法解码", result.Error);
        Assert.Equal(0, engine.Calls);
    }

    [Fact]
    public async Task 图片未识别出文字应返回无文字分类()
    {
        var engine = new FakeOcrEngine { IsAvailable = true };

        var result = await Create(engine).ExtractAsync(TestImage, "模糊.png", Limits);

        Assert.False(result.Success);
        Assert.Equal(DocumentOcrFailureKind.NoTextFound, result.OcrFailureKind);
        Assert.Contains("未识别出文本", result.Error);
    }

    [Fact]
    public async Task 图片识别成功应标记OCR页()
    {
        var engine = new FakeOcrEngine
        {
            IsAvailable = true,
            Handler = _ => new OcrRecognitionResult("2026 年度报告")
        };

        var result = await Create(engine).ExtractAsync(TestImage, "报告.png", Limits);

        Assert.True(result.Success, result.Error);
        Assert.True(result.OcrApplied);
        Assert.Equal([1], result.OcrPages);
        Assert.Contains("2026 年度报告", result.Text);
    }

    [Fact]
    public async Task 扫描PDF应经整页渲染OCR产出文本并标记OCR页()
    {
        var renderer = new PngPageRenderer();
        var engine = new FakeOcrEngine
        {
            IsAvailable = true,
            Handler = _ => new OcrRecognitionResult("渲染识别正文")
        };

        var result = await Create(engine, renderer)
            .ExtractAsync(BuildPdf([null]), "扫描件.pdf", Limits);

        Assert.True(result.Success, result.Error);
        Assert.True(result.OcrApplied);
        Assert.Equal([1], result.OcrPages);
        Assert.Contains("渲染识别正文", result.Text);
        // 每页最多渲染一次
        Assert.Equal(1, renderer.RenderCounts[1]);
    }

    [Fact]
    public async Task 引擎不可用时不调用识别但页面仍渲染一次()
    {
        var renderer = new PngPageRenderer();
        var engine = new FakeOcrEngine();

        var result = await Create(engine, renderer)
            .ExtractAsync(BuildPdf([null]), "扫描件.pdf", Limits);

        Assert.False(result.Success);
        Assert.Equal(DocumentOcrFailureKind.EngineUnavailable, result.OcrFailureKind);
        Assert.Contains("OCR 组件不可用", result.Error);
        // 版面结构来自光栅，因此无文字层页也要渲染一次；但绝不做推理
        Assert.Equal(1, renderer.RenderCounts[1]);
        Assert.Equal(0, engine.Calls);
        Assert.Empty(result.OcrPages);
        Assert.Equal([1], result.UnreadablePages);
    }

    [Fact]
    public async Task 文字层页不应调用识别()
    {
        var renderer = new PngPageRenderer();
        var engine = new FakeOcrEngine
        {
            IsAvailable = true,
            Handler = _ => new OcrRecognitionResult("不应出现的识别文本")
        };

        var result = await Create(engine, renderer).ExtractAsync(BuildPdf(["BODY"]), "数字版.pdf", Limits);

        Assert.True(result.Success, result.Error);
        Assert.Contains("BODY", result.Text);
        Assert.DoesNotContain("不应出现的识别文本", result.Text);
        Assert.Equal(0, engine.Calls);
        Assert.Empty(result.OcrPages);
        Assert.Empty(result.UnreadablePages);
    }

    [Fact]
    public async Task 渲染失败时退回内嵌位图识别()
    {
        var engine = new FakeOcrEngine
        {
            IsAvailable = true,
            Handler = _ => new OcrRecognitionResult("内嵌位图正文")
        };

        // 渲染端拿不到任何页面图（加密/损坏/单页异常）：文字源退回内嵌位图，不许整页丢失
        var extractor = Create(engine, new NoopDocumentPageRenderer());

        var result = await extractor.ExtractAsync(BuildPdfWithImage(), "扫描件.pdf", Limits);

        Assert.True(result.Success, result.Error);
        Assert.Contains("内嵌位图正文", result.Text);
        Assert.Equal([1], result.OcrPages);
        Assert.Equal(1, engine.Calls);
    }

    [Fact]
    public async Task 预算按页去重且超出页数的页计入不可读()
    {
        var renderer = new PngPageRenderer();
        var engine = new FakeOcrEngine
        {
            IsAvailable = true,
            Handler = _ => new OcrRecognitionResult("第 N 页识别正文")
        };

        var result = await Create(engine, renderer)
            .ExtractAsync(BuildPdf([null, null, null]), "三页扫描件.pdf", Limits with { MaxOcrPages = 2 });

        Assert.True(result.Success, result.Error);
        Assert.Equal(2, result.OcrPages.Count);
        Assert.Equal(2, engine.Calls);
        // 同一页不会被重复识别，也不会被重复计入预算；哪两页先抢到预算由并发调度时序决定，
        // 因此只约束“恰好 2 页、无重复、剩余页进不可读”，不承诺具体页序。
        Assert.Equal(2, result.OcrPages.Distinct().Count());
        Assert.Equal([1, 2, 3], result.OcrPages.Concat(result.UnreadablePages).Order());
        Assert.Single(result.UnreadablePages);
    }

    [Fact]
    public async Task 版面分析只消费已渲染的页面图且每页一次()
    {
        var analyzer = new RecordingLayoutAnalyzer();
        var engine = new FakeOcrEngine { IsAvailable = true };

        var result = await Create(engine, new PngPageRenderer(), analyzer)
            .ExtractAsync(BuildPdf(["BODY", null]), "混合.pdf", Limits);

        // 文字层页只做版面（每页一次、输入带几何）；无正文的 OCR 页按分级降级跳过版面，
        // 不再为“没有内容可增强”的页消耗版面预算（docs/需求说明-06-AI知识库.md）。
        Assert.True(result.Success, result.Error);
        Assert.Equal(1, analyzer.Calls);
        Assert.Equal([1], analyzer.Pages);
        Assert.All(analyzer.HasGeometry, has => Assert.True(has));
        // 第 2 页引擎可用但无文字产出 → 计入不可读；第 1 页有文字层
        Assert.Empty(result.OcrPages);
        Assert.Equal([2], result.UnreadablePages);
    }

    [Fact]
    public async Task 全篇无文字层且引擎不可用时不做版面分析()
    {
        var analyzer = new RecordingLayoutAnalyzer();

        var result = await Create(new FakeOcrEngine(), new PngPageRenderer(), analyzer)
            .ExtractAsync(BuildPdf([null, null]), "扫描件.pdf", Limits);

        Assert.False(result.Success);
        Assert.Equal(0, analyzer.Calls);
        Assert.False(result.LayoutApplied);
        Assert.Equal([1, 2], result.UnreadablePages);
    }

    private static DocumentTextExtractor Create(IDocumentOcrEngine engine,
        IDocumentPageRenderer? renderer = null, IDocumentLayoutAnalyzer? layoutAnalyzer = null)
        => new(Options.Create(new AiOptions()), renderer ?? new PngPageRenderer(), new NoopPageNormalizer(),
            layoutAnalyzer ?? new NoopDocumentLayoutAnalyzer(), engine,
            NullLogger<DocumentTextExtractor>.Instance);

    /// <summary>整页渲染桩：对请求的每一页返回同一张带几何的 PNG，并记录每页渲染次数。</summary>
    private sealed class PngPageRenderer : IDocumentPageRenderer
    {
        public static readonly byte[] Image = Png.Create(16);

        public Dictionary<int, int> RenderCounts { get; } = [];

        public async IAsyncEnumerable<DocumentPageImage> RenderPagesAsync(ReadOnlyMemory<byte> content,
            IReadOnlyList<int> pages, int dpi,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            foreach (var page in pages.Where(page => page > 0).Distinct().Order())
            {
                RenderCounts[page] = RenderCounts.GetValueOrDefault(page) + 1;
                // A4 @150DPI：595.28×841.89pt → 1240×1754px
                yield return new DocumentPageImage(page, "image/png", Image, 1240, 1754, 595.28, 841.89);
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

    /// <summary>版面分析桩：记录被分析的页号与“是否带几何”。</summary>
    private sealed class RecordingLayoutAnalyzer : IDocumentLayoutAnalyzer
    {
        private readonly object _gate = new();

        private readonly List<int> _pages = [];

        public IReadOnlyList<int> Pages { get { lock (_gate) return [.. _pages]; } }

        public List<bool> HasGeometry { get; } = [];

        private int _calls;

        /// <summary>分析次数（并发安全：多个 OCR worker 会同时调用）。</summary>
        public int Calls => Volatile.Read(ref _calls);

        public bool IsAvailable => true;

        public string? UnavailableReason => null;

        public Task<DocumentLayoutPage?> AnalyzeAsync(DocumentPageImage page, CancellationToken ct = default)
        {
            Interlocked.Increment(ref _calls);
            lock (_gate)
            {
                _pages.Add(page.Page);
                HasGeometry.Add(page.HasGeometry);
            }
            return Task.FromResult<DocumentLayoutPage?>(null);
        }
    }

    private static class Png
    {
        public static byte[] Create(int size)
        {
            using var bitmap = new SKBitmap(size, size);
            using var canvas = new SKCanvas(bitmap);
            canvas.Clear(SKColors.White);
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Png, 90);
            return data.ToArray();
        }
    }

    private static byte[] BuildPdf(params string?[] texts)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        foreach (var text in texts)
        {
            var page = builder.AddPage(PageSize.A4);
            if (text is not null)
            {
                page.AddText(text, 12, new PdfPoint(25, 700), font);
            }
        }
        return builder.Build();
    }

    /// <summary>单页、无文字层、内嵌一张位图的扫描页。</summary>
    private static byte[] BuildPdfWithImage()
    {
        var builder = new PdfDocumentBuilder();
        var page = builder.AddPage(PageSize.A4);
        page.AddPng(Png.Create(8), new PdfRectangle(25, 500, 225, 700));
        return builder.Build();
    }
}
