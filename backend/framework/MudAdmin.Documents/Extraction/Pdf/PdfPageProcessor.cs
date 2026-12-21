using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Layout;

using UglyToad.PdfPig.Content;

namespace MudAdmin.Documents.Extraction.Pdf;

/// <summary>
/// 单页处理：文字层页/OCR 页/未渲染页三条入口，固定阶段顺序与降级优先级，并负责预算跳过与超时兜底。
/// 降级优先级（先砍谁）固定：印章 → 表格结构 → 版面 → 整页 OCR；页级超时只能阻断阶段之间
/// （同步 P/Invoke 推理不可抢占，语义为止损而非中断）；乱码原文先备份，OCR 成功才覆盖，失败/跳过保留原文并注记。
/// </summary>
internal sealed class PdfPageProcessor(
    PdfLayoutTablePipeline layoutPipeline,
    PdfOcrLadder ocrLadder,
    PdfSealRecognizer sealRecognizer,
    PdfRegionSemanticDescriber regionDescriber,
    TimeProvider timeProvider)
{
    /// <summary>
    /// 处理一张已渲染的 PDF 页：方向校正 → 展平 → 整页 OCR → 版面 → 印章 → 表格结构。
    /// </summary>
    public async Task<PdfPageOutcome> ProcessRenderedPageAsync(Page page, DocumentPageImage image,
        DocumentExtractionLimits limits, PdfExtractionBudget budget, CancellationToken ct)
    {
        var pageNumber = image.Page;
        var tally = new PdfPageTally();
        var start = timeProvider.GetTimestamp();
        var originalText = page.Text ?? string.Empty;
        var hasTextLayer = !string.IsNullOrWhiteSpace(originalText);
        var textSpans = hasTextLayer ? PdfTextLines.ExtractWords(page) : [];
        var garbled = hasTextLayer && PdfOcrLadder.IsGarbledPage(page, originalText);
        // 混合页：整页未判乱码，但存在可信与乱码并存的文字行（含字体编码损坏），需要整页识别补足乱码块
        var mixed = !garbled && PdfMixedPageText.IsMixed(page, textSpans);
        var engineAvailable = ocrLadder.IsAvailable;

        // 乱码页：本地 OCR 能表达就清空文字层走识别；不能表达则保留原文（内容优先，绝不因识别失败丢内容）
        if (garbled && !(engineAvailable && PdfGarbledTextDetector.CanOcrRepresent(originalText)))
        {
            return KeepGarbledTextLayer(originalText, pageNumber, start, tally);
        }

        // 文字层页（含识别不可用的混合页）：零 OCR、零归一化，只做版面结构（与改造前成本一致）
        if (!garbled && hasTextLayer && !(mixed && engineAvailable))
        {
            if (mixed)
            {
                return KeepOriginalText(originalText, pageNumber, start, tally, "mixed-kept-original");
            }
            return await BuildTextLayerOutcomeAsync(image, textSpans, originalText, pageNumber, start,
                limits, tally, ct).ConfigureAwait(false);
        }

        // OCR 页：引擎不可用或预算耗尽时该页不再尝试
        if (!engineAvailable)
        {
            tally.Reason("ocr-unavailable");
            return PdfPageOutcome.None(pageNumber, ElapsedMs(start),
                PdfPageTally.ConsolidateReason(tally), tally);
        }
        if (budget.IsExhausted || !budget.TryConsume(pageNumber))
        {
            return SkipForBudget(originalText, garbled, mixed, pageNumber, start, tally);
        }

        using var pageCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (limits.Ocr.PageTimeoutSeconds > 0)
        {
            pageCts.CancelAfter(TimeSpan.FromSeconds(limits.Ocr.PageTimeoutSeconds));
        }
        var pageCt = pageCts.Token;

        try
        {
            // 1+2 方向校正 / 展平：展平是全尺寸推理，仅在剩余预算高于预留时执行
            var allowUnwarp = limits.UnwarpEnabled && budget.Remaining > PdfExtractionBudget.UnwarpReserve;
            if (limits.UnwarpEnabled && !allowUnwarp)
            {
                tally.Reason("unwarp-skipped-budget");
            }
            var normalized = await layoutPipeline.NormalizeAsync(image, limits, allowUnwarp, tally, pageCt)
                .ConfigureAwait(false);

            // 3 整页 OCR（必须）：执行顺序在版面之前，文字先拿到、结构再补
            if (budget.Level == PdfBudgetLevel.Exhausted)
            {
                return SkipForBudget(originalText, garbled, mixed, pageNumber, start, tally);
            }
            var ocr = await ocrLadder.RecognizePageAsync(normalized.Page, pageCt).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(ocr.Text))
            {
                return OcrNoTextFallback(originalText, garbled, mixed, ocr.FailureKind, pageNumber, start, tally);
            }

            // 只有识别真正产出文本后才登记“已改用图像识别”，避免与保留原文的诊断矛盾
            if (garbled)
            {
                tally.Reason("garbled-cleared");
            }
            tally.OcrPages.Add(pageNumber);
            tally.AddConfidence(ocr.Lines, limits.Ocr.LowConfidenceThreshold);
            return await BuildOcrOutcomeAsync(page, normalized, ocr, textSpans, mixed, pageNumber, start,
                limits, budget, tally, pageCt).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // 页级超时（协作式）：该页按“识别超时”降级，其余页不受影响
            tally.Reason("ocr-page-timeout");
            return TimeoutFallback(originalText, garbled, mixed, pageNumber, start, tally);
        }
    }

    /// <summary>渲染失败的页：有文字层直接用文字层；否则退回内嵌位图 OCR（无结构，纯文本）。</summary>
    public async Task<PdfPageOutcome> ProcessUnrenderedPageAsync(Page page, DocumentExtractionLimits limits,
        PdfExtractionBudget budget, CancellationToken ct)
    {
        var pageNumber = page.Number;
        var tally = new PdfPageTally();
        var start = timeProvider.GetTimestamp();
        var text = page.Text ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(text) && !PdfOcrLadder.IsGarbledPage(page, text))
        {
            tally.Reason("render-failed");
            tally.TextSource = "TextLayer";
            return PdfPageOutcome.TextLayer(pageNumber, [new DocumentSection(text.Trim(), Page: pageNumber)],
                ElapsedMs(start), PdfPageTally.ConsolidateReason(tally), tally);
        }
        if (!ocrLadder.IsAvailable)
        {
            tally.Reason("ocr-unavailable");
            return PdfPageOutcome.None(pageNumber, ElapsedMs(start),
                PdfPageTally.ConsolidateReason(tally), tally);
        }
        if (budget.IsExhausted || !budget.TryConsume(pageNumber))
        {
            tally.BudgetSkipped = 1;
            tally.Reason("budget-exhausted");
            return PdfPageOutcome.SkippedForBudget(pageNumber, ElapsedMs(start),
                PdfPageTally.ConsolidateReason(tally), tally);
        }

        var ocrText = await ocrLadder.RecognizeEmbeddedImagesAsync(page, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(ocrText))
        {
            tally.Reason("ocr-no-text");
            return PdfPageOutcome.None(pageNumber, ElapsedMs(start),
                PdfPageTally.ConsolidateReason(tally), tally);
        }
        tally.OcrPages.Add(pageNumber);
        tally.TextSource = "EmbeddedImage";
        tally.Reason("structure-unavailable");
        return PdfPageOutcome.EmbeddedImage(pageNumber, [new DocumentSection(ocrText.Trim(), Page: pageNumber)],
            ElapsedMs(start), PdfPageTally.ConsolidateReason(tally), tally);
    }

    /// <summary>文字层页结果：版面 + 区域描述 + 阅读序装配，不做任何识别。</summary>
    private async Task<PdfPageOutcome> BuildTextLayerOutcomeAsync(DocumentPageImage image,
        IReadOnlyList<TextSpan> spans, string originalText, int pageNumber, long start,
        DocumentExtractionLimits limits, PdfPageTally tally, CancellationToken ct)
    {
        var layout = await layoutPipeline.AnalyzeAlwaysAsync(image, tally, ct).ConfigureAwait(false);
        var descriptions = await regionDescriber
            .DescribeAsync(layout: layout, spans: spans, image: image, limits: limits, tally: tally, ct: ct)
            .ConfigureAwait(false);
        var sections = PdfRegionAssembler.Assemble(new RegionAssemblyContext(
            originalText, spans, layout, null, pageNumber, image, limits,
            PdfSealRecognizer.EmptySeals, tally, descriptions.Descriptions, descriptions.Media));
        tally.TextSource = "TextLayer";
        return PdfPageOutcome.TextLayer(pageNumber, sections, ElapsedMs(start),
            PdfPageTally.ConsolidateReason(tally), tally);
    }

    /// <summary>OCR 页结果：版面 → 印章 → 表格结构 → 区域描述 → 阅读序装配，混合页在此合并可信文字。</summary>
    private async Task<PdfPageOutcome> BuildOcrOutcomeAsync(Page page, DocumentNormalizedPage normalized,
        OcrRecognitionResult ocr, IReadOnlyList<TextSpan> textSpans, bool mixed, int pageNumber, long start,
        DocumentExtractionLimits limits, PdfExtractionBudget budget, PdfPageTally tally, CancellationToken ct)
    {
        // 4 版面：剩余预算不足时整页按纯文本输出（正文已到手，结构是增强）
        var ocrLayout = await layoutPipeline
            .AnalyzeForOcrAsync(normalized.Page, limits, budget, tally, ct).ConfigureAwait(false);

        // 5 印章：剩余预算不足时印章区域按正文保留（不丢文字）
        IReadOnlyDictionary<int, string> sealTexts;
        if (!limits.SealRecognitionEnabled)
        {
            sealTexts = PdfSealRecognizer.EmptySeals;
        }
        else if (budget.Remaining <= PdfExtractionBudget.SealReserve)
        {
            tally.Reason("seal-skipped-budget");
            sealTexts = PdfSealRecognizer.EmptySeals;
        }
        else
        {
            sealTexts = ocrLayout is not null
                ? await sealRecognizer.RecognizeSealsAsync(ocrLayout, normalized.Page, ct).ConfigureAwait(false)
                : PdfSealRecognizer.EmptySeals;
        }

        // 6 表格结构：逐表预留，超限/超预算的表交回区域文本路径（内容不丢）
        ocrLayout = PdfLayoutTablePipeline.ApplyTableBudget(ocrLayout, budget, tally);

        var ocrSpans = PdfRegionAssembler.MapOcrLines(ocr.Lines, normalized);
        if (mixed)
        {
            tally.Reason("mixed-page");
        }
        var pageSpans = mixed ? PdfMixedPageText.Merge(page, textSpans, ocrSpans) : ocrSpans;
        var pageText = mixed ? PdfMixedPageText.BuildPageText(pageSpans) : ocr.Text.Trim();
        var descriptions = await regionDescriber
            .DescribeAsync(layout: ocrLayout, spans: pageSpans, image: normalized.Page, limits: limits,
                tally: tally, ct: ct).ConfigureAwait(false);
        var sections = PdfRegionAssembler.Assemble(new RegionAssemblyContext(
            pageText, pageSpans, ocrLayout, normalized, pageNumber, normalized.Page, limits, sealTexts,
            tally, descriptions.Descriptions, descriptions.Media));
        await sealRecognizer.AppendWholePageSealAsync(new SealAppendContext(sections, pageText,
            normalized.Page, pageNumber, tally), ocrLayout, sealTexts, ct).ConfigureAwait(false);
        tally.TextSource = mixed ? "Mixed" : "Ocr";
        return mixed
            ? PdfPageOutcome.Mixed(pageNumber, sections, ElapsedMs(start),
                PdfPageTally.ConsolidateReason(tally), tally)
            : PdfPageOutcome.Ocr(pageNumber, sections, ElapsedMs(start),
                PdfPageTally.ConsolidateReason(tally), tally);
    }

    /// <summary>OCR 无产出时的降级：乱码/混合页依赖识别补足，回退原文；其余页进入不可读。</summary>
    private PdfPageOutcome OcrNoTextFallback(string originalText, bool garbled, bool mixed,
        DocumentOcrFailureKind failureKind, int pageNumber, long start, PdfPageTally tally)
    {
        tally.Reason(failureKind == DocumentOcrFailureKind.NoTextFound ? "ocr-no-text" : "ocr-failed");
        if ((garbled || mixed) && originalText.Length > 0)
        {
            return mixed
                ? KeepOriginalText(originalText, pageNumber, start, tally, "mixed-kept-original")
                : KeepGarbledTextLayer(originalText, pageNumber, start, tally);
        }
        return PdfPageOutcome.None(pageNumber, ElapsedMs(start),
            PdfPageTally.ConsolidateReason(tally), tally,
            corrupted: failureKind == DocumentOcrFailureKind.Corrupted);
    }

    /// <summary>预算耗尽时的降级：乱码页保留原文（内容不丢），混合页退回可信文字层，其余页进入不可读。</summary>
    private PdfPageOutcome SkipForBudget(string originalText, bool garbled, bool mixed, int pageNumber,
        long start, PdfPageTally tally)
    {
        tally.BudgetSkipped = 1;
        tally.Reason("budget-exhausted");
        if (garbled && originalText.Length > 0)
        {
            return KeepGarbledTextLayer(originalText, pageNumber, start, tally, budgetSkipped: 1);
        }
        if (mixed && originalText.Length > 0)
        {
            return KeepOriginalText(originalText, pageNumber, start, tally, "mixed-kept-original", budgetSkipped: 1);
        }
        return PdfPageOutcome.SkippedForBudget(pageNumber, ElapsedMs(start),
            PdfPageTally.ConsolidateReason(tally), tally);
    }

    /// <summary>页级超时后的降级：乱码页保留原文，混合页退回可信文字层，其余页进入不可读。</summary>
    private PdfPageOutcome TimeoutFallback(string originalText, bool garbled, bool mixed, int pageNumber, long start,
        PdfPageTally tally)
    {
        if (garbled && originalText.Length > 0)
        {
            return KeepGarbledTextLayer(originalText, pageNumber, start, tally, timeout: true);
        }
        if (mixed && originalText.Length > 0)
        {
            return KeepOriginalText(originalText, pageNumber, start, tally, "mixed-kept-original", timeout: true);
        }
        return PdfPageOutcome.None(pageNumber, ElapsedMs(start),
            PdfPageTally.ConsolidateReason(tally), tally, timeout: true);
    }

    /// <summary>乱码页保底：保留原文字层并登记“已保留原文”，供预算跳过/超时/OCR 空产出复用。</summary>
    private PdfPageOutcome KeepGarbledTextLayer(string originalText, int pageNumber, long start,
        PdfPageTally tally, bool timeout = false, int budgetSkipped = 0)
    {
        tally.GarbledKept.Add(pageNumber);
        return KeepOriginalText(originalText, pageNumber, start, tally, "garbled-kept-original",
            timeout, budgetSkipped);
    }

    /// <summary>保留原文字层的通用兜底（乱码页/混合页共用，仅原因串不同）。</summary>
    private PdfPageOutcome KeepOriginalText(string originalText, int pageNumber, long start,
        PdfPageTally tally, string reason, bool timeout = false, int budgetSkipped = 0)
    {
        tally.Reason(reason);
        tally.TextSource = "TextLayer";
        return PdfPageOutcome.TextLayer(pageNumber,
            [new DocumentSection(originalText.Trim(), Page: pageNumber)], ElapsedMs(start),
            PdfPageTally.ConsolidateReason(tally), tally, timeout: timeout, budgetSkipped: budgetSkipped);
    }

    private int ElapsedMs(long start) => checked((int)timeProvider.GetElapsedTime(start).TotalMilliseconds);
}
