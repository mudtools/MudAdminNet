using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Pdf;

namespace MudAdmin.Documents.Extraction.Formats;

/// <summary>
/// PDF 页面结构流水线：文本层判定 → 逐页渲染 → OCR 归一化/版面/印章/表结构 → 区域归属与阅读顺序 → 跨页合并（按 Kind 收窄）。
/// 坐标只在归一化空间排序与归属，输出到 <see cref="DocumentSection.Top"/>/<see cref="DocumentSection.Left"/>
/// 时才逆映射回原始显示坐标，否则横向页阅读顺序错乱；OCR 各阶段共享 <see cref="DocumentExtractionLimits.OcrBudgetSeconds"/>
/// 且每页复查，文字层页的版面成本不占识别预算。
/// <para>并发编排见 <see cref="PdfPagePipeline"/>，结果归并/诊断见 <see cref="PdfOutcomeMerger"/>。</para>
/// </summary>
internal sealed class PdfFormatExtractor(
    IDocumentPageRenderer pageRenderer,
    PdfPageProcessor pageProcessor,
    PdfOcrLadder ocrLadder,
    TimeProvider timeProvider,
    ILogger<PdfFormatExtractor> logger) : IDocumentFormatExtractor
{
    public IReadOnlyCollection<string> Extensions { get; } = [".pdf"];

    public Task<DocumentTextResult> ExtractAsync(ReadOnlyMemory<byte> content, string fileName,
        DocumentExtractionLimits limits, CancellationToken ct)
        => FromPdfAsync(content, limits, ct);

    private async Task<DocumentTextResult> FromPdfAsync(ReadOnlyMemory<byte> content,
        DocumentExtractionLimits limits, CancellationToken ct)
    {
        await Task.Yield();
        var runStart = timeProvider.GetTimestamp();
        var bytes = content.ToArray();
        var budget = new PdfExtractionBudget(limits.MaxOcrPages, limits.OcrBudgetSeconds, timeProvider);
        var engineAvailable = ocrLadder.IsAvailable;

        // 字符截断信号：达到 MaxChars 后停止继续渲染后续页（并发流水线下的“立即止损”）
        using var overflowCts = new CancellationTokenSource();
        var pipeline = new PdfPagePipeline(pageRenderer, pageProcessor, logger);
        var pipelineRun = await pipeline.RunAsync(bytes, limits, budget, overflowCts, ct).ConfigureAwait(false);

        var merger = new PdfOutcomeMerger(timeProvider, logger);
        return merger.Merge(pipelineRun, limits, engineAvailable, runStart, overflowCts);
    }
}
