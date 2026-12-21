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
        var garbled = hasTextLayer && PdfOcrLadder.IsGarbledPage(page, originalText);
        var engineAvailable = ocrLadder.IsAvailable;

        // 乱码页：本地 OCR 能表达就清空文字层走识别；不能表达则保留原文（内容优先，绝不因识别失败丢内容）
        if (garbled && !(engineAvailable && PdfGarbledTextDetector.CanOcrRepresent(originalText)))
        {
            return KeepGarbledTextLayer(originalText, pageNumber, start, tally);
        }

        // 文字层页：零 OCR、零归一化，只做版面结构（与改造前成本一致）
        if (!garbled && hasTextLayer)
        {
            var spans = PdfTextLines.ExtractWords(page);
            var layout = await layoutPipeline.AnalyzeAlwaysAsync(image, tally, ct).ConfigureAwait(false);
            var descriptions = await regionDescriber
                .DescribeAsync(layout: layout, spans: spans, image: image, limits: limits, tally: tally, ct: ct).ConfigureAwait(false);
            var pageSections = PdfRegionAssembler.Assemble(new RegionAssemblyContext(
                originalText, spans, layout, null, pageNumber, image, limits,
                PdfSealRecognizer.EmptySeals, tally, descriptions.Descriptions, descriptions.Media));
            tally.TextSource = "TextLayer";
            return PdfPageOutcome.TextLayer(pageNumber, pageSections, ElapsedMs(start),
                PdfPageTally.ConsolidateReason(tally), tally);
        }

        // OCR 页：先占页数预算；页数或时间任一耗尽则该页不再尝试
        if (!engineAvailable)
        {
            tally.Reason("ocr-unavailable");
            return PdfPageOutcome.None(pageNumber, ElapsedMs(start),
                PdfPageTally.ConsolidateReason(tally), tally);
        }
        if (budget.IsExhausted || !budget.TryConsume(pageNumber))
        {
            return SkipForBudget(originalText, garbled, pageNumber, start, tally);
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
                return SkipForBudget(originalText, garbled, pageNumber, start, tally);
            }

            var ocr = await ocrLadder.RecognizePageAsync(normalized.Page, pageCt).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(ocr.Text))
            {
                tally.Reason(ocr.FailureKind == DocumentOcrFailureKind.NoTextFound ? "ocr-no-text" : "ocr-failed");
                // 乱码页已清空文字层：OCR 无产出时不能丢内容，回退原文并注记
                if (garbled && originalText.Length > 0)
                {
                    return KeepGarbledTextLayer(originalText, pageNumber, start, tally);
                }
                return PdfPageOutcome.None(pageNumber, ElapsedMs(start),
                    PdfPageTally.ConsolidateReason(tally), tally,
                    corrupted: ocr.FailureKind == DocumentOcrFailureKind.Corrupted);
            }
            // 只有识别真正产出文本后才登记“已改用图像识别”，避免与保留原文的诊断矛盾
            if (garbled)
            {
                tally.Reason("garbled-cleared");
            }
            tally.OcrPages.Add(pageNumber);
            tally.AddConfidence(ocr.Lines, limits.Ocr.LowConfidenceThreshold);

            // 4 版面：剩余预算不足时整页按纯文本输出（正文已到手，结构是增强）
            var ocrLayout = await layoutPipeline
                .AnalyzeForOcrAsync(normalized.Page, limits, budget, tally, pageCt).ConfigureAwait(false);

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
                    ? await sealRecognizer.RecognizeSealsAsync(ocrLayout, normalized.Page, pageCt).ConfigureAwait(false)
                    : PdfSealRecognizer.EmptySeals;
            }

            // 6 表格结构：逐表预留，超限/超预算的表交回区域文本路径（内容不丢）
            ocrLayout = PdfLayoutTablePipeline.ApplyTableBudget(ocrLayout, budget, tally);

            var ocrSpans = PdfRegionAssembler.MapOcrLines(ocr.Lines, normalized);
            var ocrDescriptions = await regionDescriber
                .DescribeAsync(layout: ocrLayout, spans: ocrSpans, image: normalized.Page, limits: limits, tally: tally, ct: pageCt).ConfigureAwait(false);
            var ocrSections = PdfRegionAssembler.Assemble(new RegionAssemblyContext(
                ocr.Text.Trim(), ocrSpans, ocrLayout, normalized, pageNumber,
                normalized.Page, limits, sealTexts, tally, ocrDescriptions.Descriptions,
                ocrDescriptions.Media));
            await sealRecognizer.AppendWholePageSealAsync(new SealAppendContext(ocrSections, ocr.Text,
                normalized.Page, pageNumber, tally), ocrLayout, sealTexts, pageCt).ConfigureAwait(false);
            tally.TextSource = "Ocr";
            return PdfPageOutcome.Ocr(pageNumber, ocrSections, ElapsedMs(start),
                PdfPageTally.ConsolidateReason(tally), tally);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // 页级超时（协作式）：该页按“识别超时”降级，其余页不受影响
            tally.Reason("ocr-page-timeout");
            return TimeoutFallback(originalText, garbled, pageNumber, start, tally);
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

    /// <summary>预算耗尽时的降级：乱码页保留原文（内容不丢），其余页进入不可读。</summary>
    private PdfPageOutcome SkipForBudget(string originalText, bool garbled, int pageNumber,
        long start, PdfPageTally tally)
    {
        tally.BudgetSkipped = 1;
        tally.Reason("budget-exhausted");
        if (garbled && originalText.Length > 0)
        {
            return KeepGarbledTextLayer(originalText, pageNumber, start, tally, budgetSkipped: 1);
        }
        return PdfPageOutcome.SkippedForBudget(pageNumber, ElapsedMs(start),
            PdfPageTally.ConsolidateReason(tally), tally);
    }

    /// <summary>页级超时后的降级：乱码页保留原文，其余页进入不可读。</summary>
    private PdfPageOutcome TimeoutFallback(string originalText, bool garbled, int pageNumber, long start,
        PdfPageTally tally)
    {
        if (garbled && originalText.Length > 0)
        {
            return KeepGarbledTextLayer(originalText, pageNumber, start, tally, timeout: true);
        }
        return PdfPageOutcome.None(pageNumber, ElapsedMs(start),
            PdfPageTally.ConsolidateReason(tally), tally, timeout: true);
    }

    /// <summary>乱码页保底：保留原文字层并登记“已保留原文”，供预算跳过/超时/OCR 空产出复用。</summary>
    private PdfPageOutcome KeepGarbledTextLayer(string originalText, int pageNumber, long start,
        PdfPageTally tally, bool timeout = false, int budgetSkipped = 0)
    {
        tally.GarbledKept.Add(pageNumber);
        tally.Reason("garbled-kept-original");
        tally.TextSource = "TextLayer";
        return PdfPageOutcome.TextLayer(pageNumber,
            [new DocumentSection(originalText.Trim(), Page: pageNumber)], ElapsedMs(start),
            PdfPageTally.ConsolidateReason(tally), tally, timeout: timeout, budgetSkipped: budgetSkipped);
    }

    private int ElapsedMs(long start) => checked((int)timeProvider.GetElapsedTime(start).TotalMilliseconds);
}
