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
            return PdfPageDegradation.KeepGarbledTextLayer(originalText, pageNumber, ElapsedMs(start), tally);
        }

        // 文字层页（含识别不可用的混合页）：零 OCR、零归一化，只做版面结构（与改造前成本一致）
        if (!garbled && hasTextLayer && !(mixed && engineAvailable))
        {
            if (mixed)
            {
                return PdfPageDegradation.KeepOriginalText(originalText, pageNumber, ElapsedMs(start), tally,
                    "mixed-kept-original");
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
            return PdfPageDegradation.SkipForBudget(originalText, garbled, mixed, pageNumber,
                ElapsedMs(start), tally);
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
                return PdfPageDegradation.SkipForBudget(originalText, garbled, mixed, pageNumber,
                    ElapsedMs(start), tally);
            }
            var ocr = await ocrLadder.RecognizePageAsync(normalized.Page, pageCt).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(ocr.Text))
            {
                return PdfPageDegradation.OcrNoTextFallback(originalText, garbled, mixed, ocr.FailureKind,
                    pageNumber, ElapsedMs(start), tally);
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
            return PdfPageDegradation.TimeoutFallback(originalText, garbled, mixed, pageNumber,
                ElapsedMs(start), tally);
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
        var ctx = new RegionAssemblyContext(
            originalText, spans, layout, null, pageNumber, image, limits, PdfSealRecognizer.EmptySeals,
            tally, descriptions.Descriptions, descriptions.Media);
        var assembly = PdfRegionAssembler.AssembleDetailed(ctx);
        tally.TextSource = "TextLayer";
        return PdfSectionLines.Attach(
            PdfPageOutcome.TextLayer(pageNumber, assembly.Sections, ElapsedMs(start),
                PdfPageTally.ConsolidateReason(tally), tally),
            ctx, assembly.Sections, assembly.Groups,
            new DocumentPageGeometry(image.Page, image.PageWidth, image.PageHeight));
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
        var pageText = mixed ? PdfMixedPageText.BuildPageText(pageSpans) : (ocr.Text ?? string.Empty).Trim();
        var descriptions = await regionDescriber
            .DescribeAsync(layout: ocrLayout, spans: pageSpans, image: normalized.Page, limits: limits,
                tally: tally, ct: ct).ConfigureAwait(false);
        var ctx = new RegionAssemblyContext(
            pageText, pageSpans, ocrLayout, normalized, pageNumber, normalized.Page, limits, sealTexts,
            tally, descriptions.Descriptions, descriptions.Media);
        var assembly = PdfRegionAssembler.AssembleDetailed(ctx);
        await sealRecognizer.AppendWholePageSealAsync(new SealAppendContext(assembly.Sections, pageText,
            normalized.Page, pageNumber, tally), ocrLayout, sealTexts, ct).ConfigureAwait(false);
        tally.TextSource = mixed ? "Mixed" : "Ocr";
        var outcome = mixed
            ? PdfPageOutcome.Mixed(pageNumber, assembly.Sections, ElapsedMs(start),
                PdfPageTally.ConsolidateReason(tally), tally)
            : PdfPageOutcome.Ocr(pageNumber, assembly.Sections, ElapsedMs(start),
                PdfPageTally.ConsolidateReason(tally), tally);
        return PdfSectionLines.Attach(outcome, ctx, assembly.Sections, assembly.Groups,
            new DocumentPageGeometry(normalized.Page.Page, normalized.SourceWidth, normalized.SourceHeight));
    }

    private int ElapsedMs(long start) => checked((int)timeProvider.GetElapsedTime(start).TotalMilliseconds);
}
