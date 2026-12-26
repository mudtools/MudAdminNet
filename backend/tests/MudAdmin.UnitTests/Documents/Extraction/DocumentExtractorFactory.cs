using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction;
using MudAdmin.Documents.Extraction.Formats;
using MudAdmin.Documents.Extraction.Pdf;
using MudAdmin.Documents.Extraction.Regions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Documents.Extraction;

/// <summary>
/// 抽取器构造工厂：按生产装配关系组装格式抽取器、调度器与门面，测试只替换端口替身。
/// 默认不提供区域描述器（会话为空），需要验证描述链路的用例显式注入 <see cref="IPdfRegionDescriber"/>。
/// </summary>
internal static class DocumentExtractorFactory
{
    public static DocumentTextExtractor Create(
        IOptions<AiOptions> options,
        IDocumentPageRenderer renderer,
        IDocumentPageNormalizer normalizer,
        IDocumentLayoutAnalyzer layoutAnalyzer,
        IDocumentOcrEngine ocrEngine,
        IPdfRegionDescriber? regionDescriber = null,
        TimeProvider? timeProvider = null)
    {
        var clock = timeProvider ?? TimeProvider.System;
        var pipeline = new PdfLayoutTablePipeline(normalizer, layoutAnalyzer);
        var ocrLadder = new PdfOcrLadder(ocrEngine);
        var sealRecognizer = new PdfSealRecognizer(ocrEngine);
        var semanticDescriber = new PdfRegionSemanticDescriber(
            regionDescriber ?? NoopRegionDescriber.Instance,
            NullLogger<PdfRegionSemanticDescriber>.Instance);
        var pageProcessor = new PdfPageProcessor(pipeline, ocrLadder, sealRecognizer, semanticDescriber, clock);
        var pdfExtractor = new PdfFormatExtractor(renderer, pageProcessor, ocrLadder, clock,
            NullLogger<PdfFormatExtractor>.Instance);
        IDocumentFormatExtractor[] extractors =
        [
            new PlainTextFormatExtractor(),
            new HtmlFormatExtractor(),
            new JsonlFormatExtractor(options),
            new WordFormatExtractor(),
            new ExcelFormatExtractor(),
            new PowerPointFormatExtractor(),
            pdfExtractor,
            new ImageFormatExtractor(pipeline, ocrLadder, sealRecognizer, semanticDescriber)
        ];
        var registry = new DocumentFormatExtractorRegistry(extractors);
        var dispatcher = new DocumentExtractionDispatcher(registry,
            NullLogger<DocumentExtractionDispatcher>.Instance);
        return new DocumentTextExtractor(dispatcher, options);
    }

    /// <summary>无区域描述器实现时的替身：会话为空，语义描述直接跳过。</summary>
    private sealed class NoopRegionDescriber : IPdfRegionDescriber
    {
        public static NoopRegionDescriber Instance { get; } = new();

        public IPdfRegionDescribeSession? OpenSession() => null;
    }
}
