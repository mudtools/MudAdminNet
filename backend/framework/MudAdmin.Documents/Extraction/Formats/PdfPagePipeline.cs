using System.Threading.Channels;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Pdf;

using UglyToad.PdfPig;

namespace MudAdmin.Documents.Extraction.Formats;

/// <summary>
/// PDF 页级并发流水线：打开文档 → 页范围 → Channel 生产渲染页 → N worker 处理 → 主线程补齐未渲染页。
/// <para>只负责产出按页号对齐的结果，不判断字符截断、不做跨页合并（见 <see cref="PdfOutcomeMerger"/>）。</para>
/// </summary>
internal sealed partial class PdfPagePipeline(
    IDocumentPageRenderer pageRenderer,
    PdfPageProcessor pageProcessor,
    ILogger logger)
{
    public async Task<PdfPipelineRun> RunAsync(byte[] bytes, DocumentExtractionLimits limits,
        PdfExtractionBudget budget, CancellationTokenSource overflowCts, CancellationToken ct)
    {
        using var textDocument = PdfDocument.Open(bytes, PdfParsingOptions.Options);
        var pageCount = Math.Min(textDocument.NumberOfPages, Math.Max(1, limits.MaxPdfPages));
        var pageCountTruncated = textDocument.NumberOfPages > limits.MaxPdfPages;
        var pageNumbers = Enumerable.Range(1, pageCount).ToList();

        // 页面流水线：渲染端流式产出，N 个 worker 并发处理，
        // 消费端按页号顺序归并——Sections 顺序、MaxChars 截断点与串行完全一致。
        var workerCount = Math.Max(1, Math.Min(Math.Clamp(limits.Ocr.Concurrency, 1, 16), pageCount));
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

        return new PdfPipelineRun(outcomes, rendered, pageCountTruncated);
    }

    private static partial class Log
    {
        [LoggerMessage(EventId = 1001, Level = LogLevel.Warning,
            Message = "PDF 页面渲染失败，该页将走文字层/内嵌位图兜底")]
        public static partial void RenderFailed(ILogger logger, Exception exception);

        [LoggerMessage(EventId = 1002, Level = LogLevel.Warning,
            Message = "PDF 第 {Page} 页处理失败，该页降级为无产出")]
        public static partial void PageProcessingFailed(ILogger logger, int page, Exception exception);
    }
}
