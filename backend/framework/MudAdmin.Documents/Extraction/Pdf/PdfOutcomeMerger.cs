using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Documents.Extraction.Pdf;

/// <summary>
/// PDF 抽取结果归并器：按页号有序归并 → 字符截断判定 → 可读页统计 → 跨页合并 → 诊断与结果构建。
/// <para>单线程消费 <see cref="PdfPipelineRun.Outcomes"/>，不接触并发状态。</para>
/// </summary>
internal sealed partial class PdfOutcomeMerger(TimeProvider timeProvider, ILogger logger)
{
    public DocumentTextResult Merge(PdfPipelineRun pipelineRun, DocumentExtractionLimits limits,
        bool engineAvailable, long runStart, CancellationTokenSource overflowCts)
    {
        var pageNumbers = Enumerable.Range(1, pipelineRun.Outcomes.Length).ToList();
        var run = new PdfPageRun();
        var sections = new List<DocumentSection>();
        var pages = new List<DocumentPageGeometry>();
        var lineGroups = new List<IReadOnlyList<DocumentLineBox>>();
        // 只承载字符截断止损；页数上限标记由最终结果表达式单独引用，不能短路归并
        var truncated = false;
        var budgetSkipped = 0;
        var producedChars = 0;

        // 按页号有序归并（单线程，杜绝共享可变状态）
        foreach (var outcome in pipelineRun.Outcomes)
        {
            if (outcome is null)
            {
                continue;
            }
            if (truncated)
            {
                // 已达字符上限：后续页不再计入（与串行 break 语义一致）
                break;
            }
            run.Merge(outcome);
            budgetSkipped += outcome.BudgetSkipped;
            sections.AddRange(outcome.Sections);
            if (outcome.Lines?.Geometry is not null)
            {
                pages.Add(outcome.Lines.Geometry);
            }
            lineGroups.AddRange(PdfSectionLines.FromPageOutcome(outcome));
            producedChars += outcome.Sections.Sum(section => section.Text.Length);
            if (producedChars > limits.MaxChars)
            {
                truncated = true;
                overflowCts.Cancel();
            }
        }

        // 不可读页 = 该页没有产出任何非空片段：引擎不可用、预算耗尽、
        // 渲染/识别失败、没有文字层也没有可解内嵌位图，都归入此列，
        // 由消费方决定是否补一次视觉模型转录（不能只统计“产出了空片段”的页，
        // 否则预算跳过的页会静默消失，扫描件看起来像“只有 1 页不可读”）。
        var unreadable = PdfReadablePageStats.Unreadable(sections, pageNumbers);
        var distinctOcrPages = run.OcrPages.Order().ToList();

        // 跨页元素合并：只让 Body 参与段落续接、Table 参与表头续接；行框组同步合并，保持与段下标一一对应
        if (sections.Count > 1)
        {
            var merged = CrossPageSectionMerger.Merge(sections, lineGroups);
            sections = [.. merged.Sections]; lineGroups = [.. merged.LineGroups];
        }

        // 同页区域去重：去重后才做栏归属无关的文本重叠判定，行框组随片段同步收缩保持下标对齐。
        var dedup = LayoutRegionDeduplicator.Dedupe(sections, lineGroups);
        sections = [.. dedup.Sections];
        lineGroups = [.. dedup.Groups];

        // 版面护栏清洗放在跨页合并与区域去重之后，避免行框组与分段下标错位；仍早于最终全文构建。
        // 清洗会剔除整段，行框组必须同步收缩，否则最终快照因“组数 != 段数”被丢弃。
        var layoutClean = LayoutTextCleaner.Clean(sections, pages, pipelineRun.Outcomes.Length, lineGroups);
        sections = [.. layoutClean.Sections];
        lineGroups = [.. layoutClean.Groups];
        var auditItems = new List<LayoutFilterAuditItem>(dedup.AuditItems.Count
            + (layoutClean.AuditItems?.Count ?? 0));
        auditItems.AddRange(dedup.AuditItems);
        if (layoutClean.AuditItems is not null)
        {
            auditItems.AddRange(layoutClean.AuditItems);
        }

        if (auditItems.Count > 0 && logger.IsEnabled(LogLevel.Debug))
        {
            var auditJson = System.Text.Json.JsonSerializer.Serialize(
                auditItems, MudAdmin.SharedKernel.Serialization.JsonDefaults.Web);
            Log.LayoutCleanAudit(logger, auditJson);
        }

        if (logger.IsEnabled(LogLevel.Information))
        {
            var ocrModelSize = limits.OcrModelSize.ToString();
            var elapsedMs = ElapsedMs(runStart);
            Log.ExtractionCompleted(logger, ocrModelSize, limits.Ocr.Concurrency,
                limits.Ocr.DigestKey, pipelineRun.Outcomes.Length, distinctOcrPages.Count, run.StructurePages,
                run.OcrAverageConfidence, elapsedMs);
        }

        if (sections.All(section => string.IsNullOrWhiteSpace(section.Text)))
        {
            // 全篇无可读文本：按真实失败原因给可操作文案，不谎称“已尝试识别”。
            var failureKind = PdfOcrLadder.ResolveNoTextFailureKind(engineAvailable, budgetSkipped,
                distinctOcrPages, run);
            return DocumentTextResult.Fail(PdfOcrLadder.BuildNoTextError(failureKind)) with
            {
                UnreadablePages = unreadable,
                OcrFailureKind = failureKind,
                Diagnostics = run.ToDiagnostics(limits),
            };
        }

        var result = DocumentResultBuilder.BuildFromSections(sections, limits, mergeHyphens: true);
        var layoutNote = LayoutCleanNote.Build(layoutClean);
        return result with
        {
            LineSnapshot = truncated ? null : PdfSectionLines.BuildSnapshot(result.Sections, pages, lineGroups),
            Truncated = pipelineRun.PageCountTruncated || truncated || result.Truncated,
            OcrPages = distinctOcrPages,
            LayoutApplied = run.StructurePages > 0,
            UnreadablePages = unreadable,
            Note = LayoutCleanNote.Combine(PdfOcrLadder.BuildNote(unreadable, budgetSkipped, run,
                pipelineRun.PageCountTruncated, limits.MaxPdfPages, truncated), layoutNote),
            Diagnostics = run.ToDiagnostics(limits,
                layoutClean.FilteredSpanCount + dedup.RemovedSpanCount,
                layoutClean.FilteredCharCount + dedup.RemovedCharCount,
                layoutClean.RollbackPages, layoutClean.TocRetainedPages,
                layoutClean.BodyTextRetentionRatio),
        };
    }

    private int ElapsedMs(long start) => checked((int)timeProvider.GetElapsedTime(start).TotalMilliseconds);

    /// <summary>PDF 抽取链路结构化日志（[LoggerMessage] 源生成，禁止手写 LogXxx）。</summary>
    private static partial class Log
    {
        [LoggerMessage(EventId = 1003, Level = LogLevel.Information,
            Message = "文档抽取完成：模型={OcrModelSize} 并发={Concurrency} 档位摘要={DigestKey} "
                      + "总页数={PageCount} OCR 页数={OcrPages} 结构页={StructurePages} "
                      + "平均置信度={AverageConfidence} 耗时={ElapsedMs}ms")]
        public static partial void ExtractionCompleted(ILogger logger, string ocrModelSize, int concurrency,
            string digestKey, int pageCount, int ocrPages, int structurePages, double? averageConfidence,
            int elapsedMs);

        [LoggerMessage(EventId = 1004, Level = LogLevel.Debug,
            Message = "版面清洗逐框审计明细：{AuditItems}")]
        public static partial void LayoutCleanAudit(ILogger logger, string auditItems);
    }
}
