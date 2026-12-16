using System.Threading.Channels;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Pdf;

using UglyToad.PdfPig;

namespace MudAdmin.Documents.Extraction.Formats;

/// <summary>
/// PDF 页面结构流水线：文本层判定 → 逐页渲染 → OCR 归一化/版面/印章/表结构 → 区域归属与阅读顺序 → 跨页合并（按 Kind 收窄）。
/// 坐标只在归一化空间排序与归属，输出到 <see cref="DocumentSection.Top"/>/<see cref="DocumentSection.Left"/>
/// 时才逆映射回原始显示坐标，否则横向页阅读顺序错乱；OCR 各阶段共享 <see cref="DocumentExtractionLimits.OcrBudgetSeconds"/>
/// 且每页复查，文字层页的版面成本不占识别预算。
/// </summary>
internal sealed partial class PdfFormatExtractor(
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
        var run = new PdfPageRun();
        var sections = new List<DocumentSection>();
        var truncated = false;
        var budgetSkipped = 0;
        var producedChars = 0;

        using var textDocument = PdfDocument.Open(bytes, PdfParsingOptions.Options);
        var pageCount = Math.Min(textDocument.NumberOfPages, Math.Max(1, limits.MaxPdfPages));
        if (textDocument.NumberOfPages > limits.MaxPdfPages)
        {
            truncated = true;
        }
        var pageNumbers = Enumerable.Range(1, pageCount).ToList();

        // 页面流水线：渲染端流式产出，N 个 worker 并发处理，
        // 消费端按页号顺序归并——Sections 顺序、MaxChars 截断点与串行完全一致。
        var workerCount = Math.Max(1, Math.Min(Math.Clamp(limits.Ocr.Concurrency, 1, 16), pageCount));
        // 字符截断信号：达到 MaxChars 后停止继续渲染后续页（并发流水线下的“立即止损”）
        using var overflowCts = new CancellationTokenSource();
        var channel = Channel.CreateBounded<DocumentPageImage>(new BoundedChannelOptions(workerCount * 2)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = false,
            SingleWriter = true,
        });
        var outcomes = new PdfPageOutcome?[pageCount];
        var renderedPages = new HashSet<int>();

        var producer = Task.Run(async () =>
        {
            try
            {
                await foreach (var image in pageRenderer
                               .RenderPagesAsync(bytes, pageNumbers, limits.RenderDpi, ct)
                               .ConfigureAwait(false))
                {
                    await channel.Writer.WriteAsync(image, overflowCts.Token).ConfigureAwait(false);
                    lock (renderedPages)
                    {
                        renderedPages.Add(image.Page);
                    }
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // 字符截断：正常停止渲染（非错误，不记日志）
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                // 渲染异常不阻断已在途的页；记录首个异常供全篇无产出时归类
                Log.RenderFailed(logger, exception);
            }
            finally
            {
                channel.Writer.Complete();
            }
        }, ct);

        var workers = Enumerable.Range(0, workerCount)
            .Select(_ => Task.Run(async () =>
            {
                // PdfPig 文档实例非线程安全：每个 worker 独立打开同一份只读字节，避免共享解析状态
                using var workerDocument = PdfDocument.Open(bytes, PdfParsingOptions.Options);
                try
                {
                    await foreach (var image in channel.Reader.ReadAllAsync(ct).ConfigureAwait(false))
                    {
                        PdfPageOutcome outcome;
                        try
                        {
                            outcome = await pageProcessor
                                .ProcessRenderedPageAsync(workerDocument.GetPage(image.Page), image, limits,
                                    budget, ct)
                                .ConfigureAwait(false);
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch (Exception exception)
                        {
                            // 单页异常降级为“该页无产出”，其余页继续（不做整篇否决）
                            Log.PageProcessingFailed(logger, image.Page, exception);
                            outcome = PdfPageOutcome.Failed(image.Page);
                        }
                        outcomes[image.Page - 1] = outcome;
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
            }, ct))
            .ToArray();

        await producer.ConfigureAwait(false);
        await Task.WhenAll(workers).ConfigureAwait(false);

        HashSet<int> rendered;
        lock (renderedPages)
        {
            rendered = [.. renderedPages];
        }

        // 渲染失败/被跳过的页：主线程顺序补齐（渲染失败的页通常极少，保持与串行一致的顺序语义）
        foreach (var pageNumber in pageNumbers.Where(page => !rendered.Contains(page)).OrderBy(page => page))
        {
            ct.ThrowIfCancellationRequested();
            var outcome = await pageProcessor
                .ProcessUnrenderedPageAsync(textDocument.GetPage(pageNumber), limits, budget, ct)
                .ConfigureAwait(false);
            outcomes[pageNumber - 1] = outcome;
        }

        // 按页号有序归并（单线程，杜绝共享可变状态）
        foreach (var outcome in outcomes)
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
            producedChars += CharsOf(outcome.Sections);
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
        var readablePages = sections
            .Where(section => !string.IsNullOrWhiteSpace(section.Text))
            .Select(section => section.Page ?? 0)
            .Where(page => page > 0)
            .ToHashSet();
        var unreadable = pageNumbers
            .Where(page => !readablePages.Contains(page))
            .ToList();
        var distinctOcrPages = run.OcrPages.Order().ToList();

        // 跨页元素合并：只让 Body 参与段落续接、Table 参与表头续接
        if (sections.Count > 1)
        {
            sections = [.. CrossPageSectionMerger.Merge(sections)];
        }

        if (logger.IsEnabled(LogLevel.Information))
        {
            var ocrModelSize = limits.OcrModelSize.ToString();
            var elapsedMs = ElapsedMs(runStart);
            Log.ExtractionCompleted(logger, ocrModelSize, limits.Ocr.Concurrency,
                limits.Ocr.DigestKey, pageCount, distinctOcrPages.Count, run.StructurePages,
                run.OcrAverageConfidence, elapsedMs);
        }

        if (sections.All(section => string.IsNullOrWhiteSpace(section.Text)))
        {
            // 全篇无可读文本：按真实失败原因给可操作文案，不谎称“已尝试识别”（FR-OCR-4）。
            var failureKind = PdfOcrLadder.ResolveNoTextFailureKind(engineAvailable, budgetSkipped,
                distinctOcrPages, run);
            return DocumentTextResult.Fail(PdfOcrLadder.BuildNoTextError(failureKind)) with
            {
                UnreadablePages = unreadable,
                OcrFailureKind = failureKind,
                Diagnostics = run.ToDiagnostics(limits),
            };
        }

        var result = DocumentResultBuilder.BuildFromSections(sections, limits);
        return result with
        {
            Truncated = truncated || result.Truncated,
            OcrPages = distinctOcrPages,
            LayoutApplied = run.StructurePages > 0,
            UnreadablePages = unreadable,
            Note = PdfOcrLadder.BuildNote(unreadable, budgetSkipped, run),
            Diagnostics = run.ToDiagnostics(limits),
        };
    }

    private static int CharsOf(IReadOnlyList<DocumentSection> sections)
        => sections.Sum(section => section.Text.Length);

    private int ElapsedMs(long start) => checked((int)timeProvider.GetElapsedTime(start).TotalMilliseconds);

    /// <summary>PDF 抽取链路结构化日志（[LoggerMessage] 源生成，禁止手写 LogXxx）。</summary>
    private static partial class Log
    {
        [LoggerMessage(EventId = 1001, Level = LogLevel.Warning,
            Message = "PDF 页面渲染失败，该页将走文字层/内嵌位图兜底")]
        public static partial void RenderFailed(ILogger logger, Exception exception);

        [LoggerMessage(EventId = 1002, Level = LogLevel.Warning,
            Message = "PDF 第 {Page} 页处理失败，该页降级为无产出")]
        public static partial void PageProcessingFailed(ILogger logger, int page, Exception exception);

        [LoggerMessage(EventId = 1003, Level = LogLevel.Information,
            Message = "文档抽取完成：模型={OcrModelSize} 并发={Concurrency} 档位摘要={DigestKey} "
                      + "总页数={PageCount} OCR 页数={OcrPages} 结构页={StructurePages} "
                      + "平均置信度={AverageConfidence} 耗时={ElapsedMs}ms")]
        public static partial void ExtractionCompleted(ILogger logger, string ocrModelSize, int concurrency,
            string digestKey, int pageCount, int ocrPages, int structurePages, double? averageConfidence,
            int elapsedMs);
    }
}
