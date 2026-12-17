using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Documents.Extraction.Pdf;

/// <summary>
/// 页面归一化 / 版面 / 表格预算的阶段编排：只按既有顺序调用端口与登记降级原因，不重写版面与表格算法。
/// </summary>
internal sealed class PdfLayoutTablePipeline(IDocumentPageNormalizer normalizer, IDocumentLayoutAnalyzer layoutAnalyzer)
{
    /// <summary>归一化选项（方向校正总按限值，展平由预算决定）</summary>
    internal static DocumentNormalizationOptions NormalizationOf(DocumentExtractionLimits limits, bool allowUnwarp)
        => new(limits.OrientationCorrectionEnabled, allowUnwarp);

    /// <summary>方向校正/展平并回写方向与展平计数、归一化备注</summary>
    public async Task<DocumentNormalizedPage> NormalizeAsync(DocumentPageImage image,
        DocumentExtractionLimits limits, bool allowUnwarp, PdfPageTally tally, CancellationToken ct)
    {
        var normalized = await normalizer.NormalizeAsync(image, NormalizationOf(limits, allowUnwarp), ct)
            .ConfigureAwait(false);
        tally.OrientationPages = normalized.OrientationDegrees != 0 ? 1 : 0;
        tally.UnwarpPages = normalized.Unwarped ? 1 : 0;
        foreach (var note in (normalized.Note ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            tally.Reason(note);
        }
        return normalized;
    }

    /// <summary>
    /// 无论版面开关与预算都执行一次版面分析（文字层页与图片直通共用）：文字层页零 OCR 成本，图片入口无 OCR 预算概念。
    /// </summary>
    public async Task<DocumentLayoutPage?> AnalyzeAlwaysAsync(DocumentPageImage image, PdfPageTally tally,
        CancellationToken ct)
    {
        var layout = await layoutAnalyzer.AnalyzeAsync(image, ct).ConfigureAwait(false);
        RecordLayout(layout, tally);
        return layout;
    }

    /// <summary>OCR 页版面分析：关闭开关或剩余预算不足时跳过并登记原因，正文已到手、结构只是增强。</summary>
    public async Task<DocumentLayoutPage?> AnalyzeForOcrAsync(DocumentPageImage image,
        DocumentExtractionLimits limits, PdfExtractionBudget budget, PdfPageTally tally, CancellationToken ct)
    {
        if (!limits.LayoutAnalysisEnabled)
        {
            tally.Reason("layout-disabled");
            return null;
        }
        if (budget.Remaining <= PdfExtractionBudget.LayoutReserve)
        {
            tally.Reason("layout-skipped-budget");
            return null;
        }
        var layout = await layoutAnalyzer.AnalyzeAsync(image, ct).ConfigureAwait(false);
        RecordLayout(layout, tally);
        return layout;
    }

    /// <summary>
    /// 逐表预留：剩余预算不足的表不再做结构还原，交回区域文本路径（内容不丢），并记录一次 <c>table-budget</c> 降级原因。
    /// </summary>
    public static DocumentLayoutPage? ApplyTableBudget(DocumentLayoutPage? layout, PdfExtractionBudget budget,
        PdfPageTally tally)
    {
        if (layout?.Tables is not { Count: > 0 } tables)
        {
            return layout;
        }
        var kept = new List<DocumentLayoutTable>(tables.Count);
        foreach (var table in tables)
        {
            if (budget.Remaining <= PdfExtractionBudget.TableReserve)
            {
                tally.Reason("table-budget");
                continue;
            }
            kept.Add(table);
        }
        return kept.Count == tables.Count ? layout : layout with { Tables = kept };
    }

    private void RecordLayout(DocumentLayoutPage? layout, PdfPageTally tally)
    {
        if (layout is null)
        {
            tally.Reason(layoutAnalyzer.UnavailableReason ?? "layout-unavailable");
            return;
        }
        tally.StructurePages = 1;
        if (layout.Note is { Length: > 0 } note)
        {
            tally.Reason(note);
        }
    }
}
