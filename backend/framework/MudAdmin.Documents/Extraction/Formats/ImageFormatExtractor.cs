using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Layout;
using MudAdmin.Documents.Extraction.Pdf;

namespace MudAdmin.Documents.Extraction.Formats;

/// <summary>
/// 图片文件：解码为单页光栅后走与 PDF 完全相同的归一化 → 版面 → 表格 → OCR 流程。
/// </summary>
internal sealed class ImageFormatExtractor(
    PdfLayoutTablePipeline layoutPipeline,
    PdfOcrLadder ocrLadder,
    PdfSealRecognizer sealRecognizer,
    PdfRegionSemanticDescriber regionDescriber) : IDocumentFormatExtractor
{
    private static readonly HashSet<string> ExtensionSet = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".webp", ".gif", ".tif", ".tiff"
    };

    public IReadOnlyCollection<string> Extensions { get; } = ExtensionSet;

    public Task<DocumentTextResult> ExtractAsync(ReadOnlyMemory<byte> content, string fileName,
        DocumentExtractionLimits limits, CancellationToken ct)
        => FromImageAsync(content.ToArray(), limits, ct);

    private async Task<DocumentTextResult> FromImageAsync(byte[] bytes, DocumentExtractionLimits limits,
        CancellationToken ct)
    {
        var (width, height) = BitmapOps.ReadSize(bytes);
        if (width <= 0 || height <= 0)
        {
            return DocumentTextResult.Fail(BuildImageError(DocumentOcrFailureKind.Corrupted)) with
            {
                OcrFailureKind = DocumentOcrFailureKind.Corrupted
            };
        }
        if (!ocrLadder.IsAvailable)
        {
            return DocumentTextResult.Fail(BuildImageError(DocumentOcrFailureKind.EngineUnavailable)) with
            {
                OcrFailureKind = DocumentOcrFailureKind.EngineUnavailable
            };
        }

        var tally = new PdfPageTally();
        // 图片输入的“pt”等价于像素：不做物理尺寸假设
        var image = new DocumentPageImage(1, "image/png", bytes, width, height, width, height);
        var normalized = await layoutPipeline.NormalizeAsync(image, limits, allowUnwarp: true, tally, ct)
            .ConfigureAwait(false);
        var layout = await layoutPipeline.AnalyzeAlwaysAsync(normalized.Page, tally, ct).ConfigureAwait(false);

        var ocr = await ocrLadder.RecognizePageAsync(normalized.Page, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(ocr.Text))
        {
            return DocumentTextResult.Fail(BuildImageError(ocr.FailureKind)) with
            {
                OcrFailureKind = ocr.FailureKind
            };
        }
        tally.OcrPages.Add(1);
        tally.AddConfidence(ocr.Lines, limits.Ocr.LowConfidenceThreshold);

        var spans = PdfRegionAssembler.MapOcrLines(ocr.Lines, normalized);
        var sealTexts = limits.SealRecognitionEnabled && layout is not null
            ? await sealRecognizer.RecognizeSealsAsync(layout, normalized.Page, ct).ConfigureAwait(false)
            : PdfSealRecognizer.EmptySeals;
        var imageDescriptions = await regionDescriber
            .DescribeAsync(layout: layout, spans: spans, image: normalized.Page, limits: limits, tally: tally, ct: ct).ConfigureAwait(false);
        var sections = PdfRegionAssembler.Assemble(new RegionAssemblyContext(
            ocr.Text.Trim(), spans, layout, normalized, 1, normalized.Page, limits,
            sealTexts, tally, imageDescriptions.Descriptions, imageDescriptions.Media));
        await sealRecognizer.AppendWholePageSealAsync(new SealAppendContext(sections, ocr.Text,
            normalized.Page, 1, tally), layout, sealTexts, ct).ConfigureAwait(false);
        tally.TextSource = "Ocr";

        var run = new PdfPageRun();
        run.Merge(PdfPageOutcome.Ocr(1, sections, 0, PdfPageTally.ConsolidateReason(tally), tally));
        var result = DocumentResultBuilder.BuildFromSections(sections, limits);
        return result.Success
            ? result with
            {
                OcrPages = [1],
                LayoutApplied = run.StructurePages > 0,
                Diagnostics = run.ToDiagnostics(limits),
            }
            : result;
    }

    private static string BuildImageError(DocumentOcrFailureKind failureKind) => failureKind switch
    {
        DocumentOcrFailureKind.EngineUnavailable =>
            "图片文字识别组件不可用（OCR 模型未加载），暂时无法读取图片内容，请联系管理员",
        DocumentOcrFailureKind.Corrupted =>
            "图片无法解码（可能已损坏或格式不受支持），请重新导出后上传",
        DocumentOcrFailureKind.Unsupported =>
            "图片格式暂不受支持，请转换为 PNG/JPEG 后重试",
        _ => "图片未识别出文本，请上传清晰、可辨识文字的图片"
    };
}
