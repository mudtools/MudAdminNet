using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction;
using MudAdmin.SharedKernel.Options;
using MudAdmin.UnitTests.TestDoubles;

using SkiaSharp;

using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace MudAdmin.UnitTests;

/// <summary>
/// OCR 四级识别阶梯（PRD-17 FR-OCR-5/FR-OCR-9）：用假引擎驱动
/// 文字层 → 内嵌位图 → 整页渲染 → 不可读，覆盖引擎不可用不消费预算、
/// 预算按页去重（B9）与版面分析只跑文字层页（B6）。
/// </summary>
public sealed class DocumentTextExtractorOcrLadderTests
{
    private static readonly DocumentExtractionLimits Limits =
        new(10_000, 10, MaxOcrPages: 5, OcrBudgetSeconds: 30);

    [Fact]
    public async Task 引擎不可用时图片应返回引擎不可用分类且不调用识别()
    {
        var engine = new FakeOcrEngine();

        var result = await Create(engine).ExtractAsync(new byte[] { 1, 2, 3 }, "扫描.png", Limits);

        Assert.False(result.Success);
        Assert.Equal(DocumentOcrFailureKind.EngineUnavailable, result.OcrFailureKind);
        Assert.Contains("识别组件不可用", result.Error);
        Assert.Equal(0, engine.Calls);
    }

    [Fact]
    public async Task 图片未识别出文字应返回无文字分类()
    {
        var engine = new FakeOcrEngine { IsAvailable = true };

        var result = await Create(engine).ExtractAsync(new byte[] { 1, 2, 3 }, "模糊.png", Limits);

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

        var result = await Create(engine).ExtractAsync(new byte[] { 1, 2, 3 }, "报告.png", Limits);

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
        Assert.Equal(1, renderer.Calls);
    }

    [Fact]
    public async Task 引擎不可用时不渲染不识别PDF页()
    {
        var renderer = new PngPageRenderer();
        var engine = new FakeOcrEngine();

        var result = await Create(engine, renderer)
            .ExtractAsync(BuildPdf([null]), "扫描件.pdf", Limits);

        Assert.False(result.Success);
        Assert.Equal(DocumentOcrFailureKind.EngineUnavailable, result.OcrFailureKind);
        Assert.Contains("OCR 组件不可用", result.Error);
        Assert.Equal(0, renderer.Calls);
        Assert.Equal(0, engine.Calls);
        Assert.Empty(result.OcrPages);
    }

    [Fact]
    public async Task 内嵌位图识别成功应跳过整页渲染()
    {
        var renderer = new PngPageRenderer();
        var engine = new FakeOcrEngine
        {
            IsAvailable = true,
            Handler = _ => new OcrRecognitionResult("内嵌位图正文")
        };

        var result = await Create(engine, renderer)
            .ExtractAsync(BuildPdfWithImage(), "扫描件.pdf", Limits);

        Assert.True(result.Success, result.Error);
        Assert.Contains("内嵌位图正文", result.Text);
        Assert.Equal([1], result.OcrPages);
        Assert.Equal(1, engine.Calls);
        Assert.Equal(0, renderer.Calls);
    }

    [Fact]
    public async Task 内嵌位图无产出时同页整页渲染不重复计数预算()
    {
        var renderer = new PngPageRenderer();
        var engine = new FakeOcrEngine
        {
            IsAvailable = true,
            Handler = bytes =>
                // 只有整页渲染图的字节与内嵌位图不同：内嵌位图走“无文字”，渲染图才出文字
                bytes.AsSpan().SequenceEqual(PngPageRenderer.Image)
                    ? new OcrRecognitionResult("渲染兜底正文")
                    : new OcrRecognitionResult(null, DocumentOcrFailureKind.NoTextFound)
        };

        var result = await Create(engine, renderer)
            .ExtractAsync(BuildPdfWithImage(), "扫描件.pdf", Limits with { MaxOcrPages = 1 });

        Assert.True(result.Success, result.Error);
        Assert.Contains("渲染兜底正文", result.Text);
        Assert.Equal(1, renderer.Calls);
        Assert.Equal([1], result.OcrPages);
    }

    [Fact]
    public async Task 版面分析只接收文字层页()
    {
        var analyzer = new RecordingLayoutAnalyzer();

        var result = await Create(new FakeOcrEngine(), layoutAnalyzer: analyzer)
            .ExtractAsync(BuildPdf(["BODY", null]), "混合.pdf", Limits);

        Assert.True(result.Success, result.Error);
        Assert.Equal(1, analyzer.Calls);
        Assert.Equal([1], analyzer.Pages);
        Assert.Equal([2], result.UnreadablePages);
    }

    [Fact]
    public async Task 全篇无文字层时跳过版面分析()
    {
        var analyzer = new RecordingLayoutAnalyzer();

        var result = await Create(new FakeOcrEngine(), layoutAnalyzer: analyzer)
            .ExtractAsync(BuildPdf([null, null]), "扫描件.pdf", Limits);

        Assert.False(result.Success);
        Assert.Equal(0, analyzer.Calls);
        Assert.False(result.LayoutApplied);
    }

    private static DocumentTextExtractor Create(IDocumentOcrEngine engine,
        IDocumentPageRenderer? renderer = null, IPdfLayoutAnalyzer? layoutAnalyzer = null)
        => new(Options.Create(new AiOptions()), renderer ?? new PngPageRenderer(),
            layoutAnalyzer ?? new NoopPdfLayoutAnalyzer(), engine);

    /// <summary>整页渲染桩：对请求的每一页返回同一张 PNG（便于按字节区分来源）。</summary>
    private sealed class PngPageRenderer : IDocumentPageRenderer
    {
        public static readonly byte[] Image = Png.Create(16);

        public int Calls { get; private set; }

        public Task<IReadOnlyList<DocumentPageImage>> RenderAsync(ReadOnlyMemory<byte> content,
            IReadOnlyList<int> pages, int dpi, CancellationToken ct = default)
        {
            Calls++;
            IReadOnlyList<DocumentPageImage> images = pages
                .Select(page => new DocumentPageImage(page, "image/png", Image))
                .ToArray();
            return Task.FromResult(images);
        }
    }

    private sealed class RecordingLayoutAnalyzer : IPdfLayoutAnalyzer
    {
        public int Calls { get; private set; }
        public IReadOnlyList<int> Pages { get; private set; } = [];

        public bool IsAvailable => true;

        public PdfLayoutAnalysisResult Analyze(ReadOnlyMemory<byte> content, int maxPages,
            IReadOnlyCollection<int> pages, CancellationToken ct = default)
        {
            Calls++;
            Pages = pages.ToArray();
            return new PdfLayoutAnalysisResult(false);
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
