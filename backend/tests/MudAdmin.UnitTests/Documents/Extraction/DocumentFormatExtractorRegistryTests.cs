using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Formats;
using MudAdmin.Documents.Extraction.Pdf;
using MudAdmin.SharedKernel.Options;

using MudAdmin.UnitTests.Testing.TestDoubles;

namespace MudAdmin.UnitTests.Documents.Extraction;

public sealed class DocumentFormatExtractorRegistryTests
{
    [Fact]
    public void 空注册表应显式失败()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => new DocumentFormatExtractorRegistry([]));
        Assert.Contains("未注册任何文档格式抽取器", exception.Message);
    }

    [Fact]
    public void 重复扩展名应显式失败()
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            new DocumentFormatExtractorRegistry([new StubExtractor([".txt"]), new StubExtractor([".TXT"])]));
        Assert.Contains("重复声明扩展名", exception.Message);
    }

    [Fact]
    public void 声明空扩展名应显式失败()
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            new DocumentFormatExtractorRegistry([new StubExtractor([" "])]));
        Assert.Contains("空扩展名", exception.Message);
    }

    [Fact]
    public void 扩展名查找忽略大小写且未知扩展名返回否()
    {
        var extractor = new StubExtractor([".DOCX"]);
        var registry = new DocumentFormatExtractorRegistry([extractor]);

        Assert.True(registry.TryGet(".docx", out var resolved));
        Assert.Same(extractor, resolved);
        Assert.False(registry.TryGet(".pdf", out _));
        Assert.Equal([".docx"], registry.SupportedExtensions);
    }

    [Fact]
    public void 默认格式抽取器支持清单与装配一致()
    {
        var registry = new DocumentFormatExtractorRegistry(BuildDefaultExtractors());

        Assert.Equal(25, registry.SupportedExtensions.Count);
        Assert.Equal(
            [
                ".bmp", ".csv", ".docx", ".gif", ".htm", ".html", ".jpeg", ".jpg", ".json", ".jsonl",
                ".log", ".markdown", ".md", ".ndjson", ".pdf", ".png", ".pptx", ".tif", ".tiff", ".txt",
                ".webp", ".xlsx", ".xml", ".yaml", ".yml"
            ],
            registry.SupportedExtensions.Order().ToList());
    }

    internal static IReadOnlyList<IDocumentFormatExtractor> BuildDefaultExtractors()
    {
        var normalizer = new NoopPageNormalizer();
        var analyzer = new NoopDocumentLayoutAnalyzer();
        var engine = new FakeOcrEngine();
        var pipeline = new PdfLayoutTablePipeline(normalizer, analyzer);
        var ladder = new PdfOcrLadder(engine);
        var seals = new PdfSealRecognizer(engine);
        var describer = new PdfRegionSemanticDescriber(new FakeRegionDescriber(),
            NullLogger<PdfRegionSemanticDescriber>.Instance);
        var processor = new PdfPageProcessor(pipeline, ladder, seals, describer, TimeProvider.System);
        return
        [
            new PlainTextFormatExtractor(),
            new HtmlFormatExtractor(),
            new JsonlFormatExtractor(Options.Create(new AiOptions())),
            new WordFormatExtractor(),
            new ExcelFormatExtractor(),
            new PowerPointFormatExtractor(),
            new PdfFormatExtractor(new NoopDocumentPageRenderer(), processor, ladder, TimeProvider.System,
                NullLogger<PdfFormatExtractor>.Instance),
            new ImageFormatExtractor(pipeline, ladder, seals, describer),
        ];
    }

    private sealed class StubExtractor(string[] extensions) : IDocumentFormatExtractor
    {
        public IReadOnlyCollection<string> Extensions { get; } = extensions;

        public Task<DocumentTextResult> ExtractAsync(ReadOnlyMemory<byte> content, string fileName,
            DocumentExtractionLimits limits, CancellationToken ct)
            => Task.FromResult(DocumentTextResult.Ok("stub", [new DocumentSection("stub")]));
    }
}
