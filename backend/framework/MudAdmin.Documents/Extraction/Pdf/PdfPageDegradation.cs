using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Documents.Extraction.Pdf;

/// <summary>
/// 单页降级兜底工厂：乱码保留、混合页退回可信文字层、预算跳过、超时与识别空产出的统一出口。
/// 只负责按既有文本产出降级页结果，不参与阶段编排与预算扣减。
/// </summary>
internal static class PdfPageDegradation
{
    /// <summary>OCR 无产出时的降级：乱码/混合页依赖识别补足，回退原文；其余页进入不可读。</summary>
    internal static PdfPageOutcome OcrNoTextFallback(string originalText, bool garbled, bool mixed,
        DocumentOcrFailureKind failureKind, int pageNumber, int elapsedMs, PdfPageTally tally)
    {
        tally.Reason(failureKind == DocumentOcrFailureKind.NoTextFound ? "ocr-no-text" : "ocr-failed");
        if ((garbled || mixed) && originalText.Length > 0)
        {
            return mixed
                ? KeepOriginalText(originalText, pageNumber, elapsedMs, tally, "mixed-kept-original")
                : KeepGarbledTextLayer(originalText, pageNumber, elapsedMs, tally);
        }
        return PdfPageOutcome.None(pageNumber, elapsedMs,
            PdfPageTally.ConsolidateReason(tally), tally,
            corrupted: failureKind == DocumentOcrFailureKind.Corrupted);
    }

    /// <summary>预算耗尽时的降级：乱码页保留原文（内容不丢），混合页退回可信文字层，其余页进入不可读。</summary>
    internal static PdfPageOutcome SkipForBudget(string originalText, bool garbled, bool mixed,
        int pageNumber, int elapsedMs, PdfPageTally tally)
    {
        tally.BudgetSkipped = 1;
        tally.Reason("budget-exhausted");
        if (garbled && originalText.Length > 0)
        {
            return KeepGarbledTextLayer(originalText, pageNumber, elapsedMs, tally, budgetSkipped: 1);
        }
        if (mixed && originalText.Length > 0)
        {
            return KeepOriginalText(originalText, pageNumber, elapsedMs, tally, "mixed-kept-original",
                budgetSkipped: 1);
        }
        return PdfPageOutcome.SkippedForBudget(pageNumber, elapsedMs,
            PdfPageTally.ConsolidateReason(tally), tally);
    }

    /// <summary>页级超时后的降级：乱码页保留原文，混合页退回可信文字层，其余页进入不可读。</summary>
    internal static PdfPageOutcome TimeoutFallback(string originalText, bool garbled, bool mixed,
        int pageNumber, int elapsedMs, PdfPageTally tally)
    {
        if (garbled && originalText.Length > 0)
        {
            return KeepGarbledTextLayer(originalText, pageNumber, elapsedMs, tally, timeout: true);
        }
        if (mixed && originalText.Length > 0)
        {
            return KeepOriginalText(originalText, pageNumber, elapsedMs, tally, "mixed-kept-original", timeout: true);
        }
        return PdfPageOutcome.None(pageNumber, elapsedMs,
            PdfPageTally.ConsolidateReason(tally), tally, timeout: true);
    }

    /// <summary>乱码页保底：保留原文字层并登记“已保留原文”，供预算跳过/超时/OCR 空产出复用。</summary>
    internal static PdfPageOutcome KeepGarbledTextLayer(string originalText, int pageNumber,
        int elapsedMs, PdfPageTally tally, bool timeout = false, int budgetSkipped = 0)
    {
        tally.GarbledKept.Add(pageNumber);
        return KeepOriginalText(originalText, pageNumber, elapsedMs, tally, "garbled-kept-original",
            timeout, budgetSkipped);
    }

    /// <summary>保留原文字层的通用兜底（乱码页/混合页共用，仅原因串不同）。</summary>
    internal static PdfPageOutcome KeepOriginalText(string originalText, int pageNumber,
        int elapsedMs, PdfPageTally tally, string reason, bool timeout = false, int budgetSkipped = 0)
    {
        tally.Reason(reason);
        tally.TextSource = "TextLayer";
        return PdfPageOutcome.TextLayer(pageNumber,
            [new DocumentSection(originalText.Trim(), Page: pageNumber)], elapsedMs,
            PdfPageTally.ConsolidateReason(tally), tally, timeout: timeout, budgetSkipped: budgetSkipped);
    }
}
