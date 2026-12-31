using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Documents.Extraction.Pdf;

/// <summary>
/// 单页装配结果：worker 只写自己的槽位，消费端单线程合并。
/// </summary>
internal sealed record PdfPageOutcome(int Page, string TextSource, IReadOnlyList<DocumentSection> Sections,
    int BudgetSkipped, int ElapsedMs, string? Reason, bool Timeout, bool Corrupted, PdfPageTally Tally)
{
    /// <summary>行框快照数据（页几何 + 每段行框组）；未参与坐标的降级路径为空。</summary>
    public PdfSectionLines.PdfPageLineData? Lines { get; init; }

    /// <summary>文字层来源：正文取自 PDF 文字层（正常页 / 乱码保留 / 预算降级）。</summary>
    public static PdfPageOutcome TextLayer(int page, IReadOnlyList<DocumentSection> sections,
        int elapsedMs, string? reason, PdfPageTally tally, int budgetSkipped = 0, bool timeout = false)
        => new(page, "TextLayer", sections, budgetSkipped, elapsedMs, reason, timeout, false, tally);

    /// <summary>无正文来源：引擎不可用 / 无文本 / 识别失败 / 预算跳过。</summary>
    public static PdfPageOutcome None(int page, int elapsedMs, string? reason, PdfPageTally tally,
        int budgetSkipped = 0, bool timeout = false, bool corrupted = false)
        => new(page, "None", [], budgetSkipped, elapsedMs, reason, timeout, corrupted, tally);

    /// <summary>整页 OCR 来源。</summary>
    public static PdfPageOutcome Ocr(int page, IReadOnlyList<DocumentSection> sections,
        int elapsedMs, string? reason, PdfPageTally tally)
        => new(page, "Ocr", sections, 0, elapsedMs, reason, false, false, tally);

    /// <summary>混合页来源：可信文字层与乱码区域的识别结果按区块拼接。</summary>
    public static PdfPageOutcome Mixed(int page, IReadOnlyList<DocumentSection> sections,
        int elapsedMs, string? reason, PdfPageTally tally)
        => new(page, "Mixed", sections, 0, elapsedMs, reason, false, false, tally);

    /// <summary>内嵌位图 OCR 来源（无结构，纯文本）。</summary>
    public static PdfPageOutcome EmbeddedImage(int page, IReadOnlyList<DocumentSection> sections,
        int elapsedMs, string? reason, PdfPageTally tally)
        => new(page, "EmbeddedImage", sections, 0, elapsedMs, reason, false, false, tally);

    public static PdfPageOutcome SkippedForBudget(int page, int elapsedMs, string? reason, PdfPageTally tally)
        => None(page, elapsedMs, reason, tally, budgetSkipped: 1);

    /// <summary>渲染/处理失败：无正文，原因固定为 <c>page-failed</c>。</summary>
    public static PdfPageOutcome Failed(int page) => None(page, 0, "page-failed", new PdfPageTally());
}

/// <summary>
/// 全篇运行状态：单线程归并各页 <see cref="PdfPageOutcome"/>，产出诊断与日志，不参与任何业务判断；并发安全性由“只在消费端单线程写入”保证。
/// </summary>
internal sealed class PdfPageRun
{
    /// <summary>低置信页清单上限：只做提示，不做全量清单。</summary>
    private const int MaxLowConfidencePages = 50;

    /// <summary>异常页明细上限，避免大文档刷爆诊断 JSON。</summary>
    private const int MaxPageIssues = 100;

    private readonly List<string> _degraded = [];
    private readonly HashSet<string> _degradedSet = new(StringComparer.Ordinal);
    private readonly List<PageIssue> _pageIssues = [];
    private double _confidenceSum;
    private int _confidenceChars;
    private int _lowConfidenceLines;

    public HashSet<int> OcrPages { get; } = [];

    public List<int> GarbledCleared { get; } = [];

    public List<int> GarbledKept { get; } = [];

    public int StructurePages { get; private set; }

    public int TableCount { get; private set; }

    public int FigureCount { get; private set; }

    public int SealCount { get; private set; }

    public int OrientationPages { get; private set; }

    public int UnwarpPages { get; private set; }

    public int DescribedRegionCount { get; private set; }

    public int SkippedRegionCount { get; private set; }

    public int TimeoutPages { get; private set; }

    public int CorruptedPages { get; private set; }

    /// <summary>全篇 OCR 平均置信度（按字符数加权，无 OCR 行时为 null）。</summary>
    public double? OcrAverageConfidence => _confidenceChars > 0 ? _confidenceSum / _confidenceChars : null;

    public int LowConfidenceLines => _lowConfidenceLines;

    public void Merge(PdfPageOutcome outcome)
    {
        var tally = outcome.Tally;
        OcrPages.UnionWith(tally.OcrPages);
        GarbledCleared.AddRange(tally.GarbledCleared);
        GarbledKept.AddRange(tally.GarbledKept);
        StructurePages += tally.StructurePages;
        TableCount += tally.TableCount;
        FigureCount += tally.FigureCount;
        SealCount += tally.SealCount;
        OrientationPages += tally.OrientationPages;
        UnwarpPages += tally.UnwarpPages;
        DescribedRegionCount += tally.DescribedRegionCount;
        SkippedRegionCount += tally.SkippedRegionCount;
        if (outcome.Timeout)
        {
            TimeoutPages++;
        }
        if (outcome.Corrupted)
        {
            CorruptedPages++;
        }

        _confidenceSum += tally.ConfidenceSum;
        _confidenceChars += tally.ConfidenceChars;
        _lowConfidenceLines += tally.LowConfidenceLines;

        foreach (var reason in tally.Reasons)
        {
            if (_degradedSet.Add(reason))
            {
                _degraded.Add(reason);
            }
        }

        var pageConfidence = tally.ConfidenceChars > 0
            ? tally.ConfidenceSum / tally.ConfidenceChars
            : (double?)null;
        _pageIssues.Add(new PageIssue(outcome.Page, outcome.TextSource, outcome.ElapsedMs,
            pageConfidence, outcome.Reason, tally.LowConfidenceLines > 0));
    }

    /// <summary>低置信页集合（按页号升序去重，最多 50 个——只用于治理提示，不做全量清单）。</summary>
    public IReadOnlyList<int> LowConfidencePages => _pageIssues
        .Where(issue => issue.LowConfidence)
        .Select(issue => issue.Page)
        .Distinct()
        .Order()
        .Take(MaxLowConfidencePages)
        .ToList();

    /// <summary>异常页明细（仅降级/低置信页，按页号升序，最多 100 条）。</summary>
    public IReadOnlyList<DocumentPageDiagnostic> PageIssues => _pageIssues
        .Where(issue => issue.Reason is not null || issue.LowConfidence)
        .OrderBy(issue => issue.Page)
        .Take(MaxPageIssues)
        .Select(issue => new DocumentPageDiagnostic(issue.Page, issue.TextSource, issue.ElapsedMs,
            issue.Confidence, issue.Reason))
        .ToList();

    public DocumentExtractionDiagnostics ToDiagnostics(DocumentExtractionLimits limits,
        int layoutFilteredSpanCount = 0, int layoutFilteredCharCount = 0,
        IReadOnlyList<int>? layoutFilterRollbackPages = null, IReadOnlyList<int>? tocRetainedPages = null,
        double? bodyTextRetentionRatio = null)
        => new(DocumentExtractionPipeline.Version, limits.OcrModelSize.ToString(), limits.Ocr.DigestKey,
            StructurePages, TableCount, FigureCount, SealCount, OrientationPages, UnwarpPages,
            OcrAverageConfidence, LowConfidenceLines, LowConfidencePages, PageIssues, [.. _degraded],
            DescribedRegionCount, SkippedRegionCount, layoutFilteredSpanCount, layoutFilteredCharCount,
            layoutFilterRollbackPages, tocRetainedPages, bodyTextRetentionRatio);

    private sealed record PageIssue(int Page, string TextSource, int ElapsedMs, double? Confidence,
        string? Reason, bool LowConfidence);
}
