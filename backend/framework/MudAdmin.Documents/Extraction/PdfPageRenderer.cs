using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Layout;

using SkiaSharp;

using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Rendering.Skia;

namespace MudAdmin.Documents.Extraction;

/// <summary>
/// PDF 整页渲染（PdfPig.Rendering.Skia）：把指定页渲染为 PNG + 页面几何，
/// 供页面归一化、版面分析与 OCR 共用（docs/需求说明-06-AI知识库.md §4.1 第 2 步）。
/// <para>
/// <b>每页只渲染一次</b>：旧链路是“版面分析器内部 144 DPI 渲染一次 + OCR 渲染器 150/300 DPI 一次”，
/// 同一页白付两遍 CPU 与内存；本实现把渲染收到唯一入口，下游只消费结果。
/// </para>
/// <para>
/// <b>几何即显示坐标</b>：PdfPig 的 <c>page.Width/Height</c> 已按 <c>/Rotate</c> 交换（实测 `/Rotate 90`
/// 的 A4 页返回 842×595），渲染 PNG 像素 = 显示尺寸 × <c>dpi/72</c>，因此下游不需要再做旋转换算。
/// </para>
/// <para>
/// <b>整页位图抬 DPI</b>：扫描页常把整页存成一张位图；按基础档 150 DPI 重新栅格化会把原生
/// 300 DPI 的扫描件降采样成 150 DPI，识别质量直接回退。页面被单个位图覆盖 ≥80% 时，
/// 渲染 DPI 抬到 <c>min(原生 DPI, 300)</c> 且不低于基础档。
/// </para>
/// <para>
/// <b>失败不扩散</b>：打开失败、页号越界、单页渲染异常一律跳过该页，绝不抛出中断整篇抽取；
/// 仅用户取消时抛 <see cref="OperationCanceledException"/>。
/// </para>
/// </summary>
public sealed partial class PdfPageRenderer(ILogger<PdfPageRenderer> logger) : IDocumentPageRenderer
{
    /// <summary>基础档 DPI 上限：再高的渲染对 OCR 无增益，只增内存。</summary>
    private const int MaxRenderDpi = 300;

    /// <summary>整页位图覆盖率阈值：达到即视为“扫描页”，按原生分辨率渲染。</summary>
    private const double FullPageBitmapCoverage = 0.8;

    /// <inheritdoc />
    public async IAsyncEnumerable<DocumentPageImage> RenderPagesAsync(ReadOnlyMemory<byte> content,
        IReadOnlyList<int> pages, int dpi,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        if (content.IsEmpty || pages is null || pages.Count == 0)
        {
            yield break;
        }
        var targets = pages.Where(page => page > 0).Distinct().Order().ToList();
        if (targets.Count == 0)
        {
            yield break;
        }

        // 同步 CPU 密集渲染：先让出当前线程，避免在请求线程上直接阻塞
        await Task.Yield();

        PdfDocument document;
        try
        {
            document = PdfDocument.Open(content.ToArray(), SkiaRenderingParsingOptions.Instance);
            // 页面工厂替换为 Skia 实现后才可栅格化；文字层解析在另一遍独立打开，互不影响
            document.AddSkiaPageFactory();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            Log.OpenFailed(logger, exception);
            yield break;
        }

        try
        {
            var baseDpi = dpi <= 0 ? 72 : dpi;
            foreach (var pageNumber in targets)
            {
                ct.ThrowIfCancellationRequested();
                if (pageNumber > document.NumberOfPages)
                {
                    continue;
                }

                DocumentPageImage? image = null;
                try
                {
                    image = RenderPage(document, pageNumber, baseDpi);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    // 单页渲染失败跳过：其余页不受影响，调用方按“该页不可读”处理
                    Log.PageRenderFailed(logger, pageNumber, exception);
                }
                if (image is not null)
                {
                    yield return image;
                }
            }
        }
        finally
        {
            document.Dispose();
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DocumentPageImage>> RenderAsync(ReadOnlyMemory<byte> content,
        IReadOnlyList<int> pages, int dpi, CancellationToken ct = default)
    {
        var images = new List<DocumentPageImage>(pages?.Count ?? 0);
        await foreach (var image in RenderPagesAsync(content, pages ?? [], dpi, ct).ConfigureAwait(false))
        {
            images.Add(image);
        }
        return images;
    }

    /// <summary>渲染单页：几何取显示尺寸，DPI 按整页位图覆盖率抬高。</summary>
    private static DocumentPageImage? RenderPage(PdfDocument document, int pageNumber, int baseDpi)
    {
        var page = document.GetPage(pageNumber);
        var pageWidth = page.Width;
        var pageHeight = page.Height;
        if (pageWidth <= 0 || pageHeight <= 0)
        {
            return null;
        }

        var effectiveDpi = Math.Max(baseDpi, NativeBitmapDpi(page, pageWidth));
        var scale = effectiveDpi / 72f;
        using var png = document.GetPageAsPng(pageNumber, scale, 100);
        var bytes = png.ToArray();
        if (bytes.Length == 0)
        {
            return null;
        }
        var (pixelWidth, pixelHeight) = BitmapOps.ReadSize(bytes);
        return new DocumentPageImage(pageNumber, "image/png", bytes,
            pixelWidth, pixelHeight, pageWidth, pageHeight);
    }

    /// <summary>
    /// 整页位图的原生 DPI：单个位图覆盖 ≥80% 页面时返回其原生分辨率（上限 <see cref="MaxRenderDpi"/>），
    /// 否则返回 0（保持基础档）。位图信息不可得时静默返回 0——抬高 DPI 是优化，不是正确性前提。
    /// </summary>
    private static int NativeBitmapDpi(Page page, double pageWidth)
    {
        try
        {
            var pageArea = pageWidth * page.Height;
            if (pageArea <= 0)
            {
                return 0;
            }
            IPdfImage? largest = null;
            var largestArea = 0d;
            foreach (var image in page.GetImages())
            {
                if (image.WidthInSamples <= 0 || image.HeightInSamples <= 0)
                {
                    continue;
                }
                var bounds = image.BoundingBox;
                var area = Math.Abs((bounds.Right - bounds.Left) * (bounds.Top - bounds.Bottom));
                if (area > largestArea)
                {
                    largestArea = area;
                    largest = image;
                }
            }
            if (largest is null || largestArea / pageArea < FullPageBitmapCoverage)
            {
                return 0;
            }
            // 位图占据的页面宽度（pt）→ 原生 DPI = 像素宽 / 该宽度（英寸）
            var bounds2 = largest.BoundingBox;
            var coveredWidthPt = Math.Abs(bounds2.Right - bounds2.Left);
            if (coveredWidthPt <= 0)
            {
                return 0;
            }
            var nativeDpi = (int)Math.Round(largest.WidthInSamples / (coveredWidthPt / 72d));
            return Math.Clamp(nativeDpi, 0, MaxRenderDpi);
        }
        catch
        {
            // 位图信息解析失败（非常规页面结构）：按基础档渲染即可
            return 0;
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "PDF 打开失败（加密/损坏），整页渲染不可用")]
        public static partial void OpenFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Debug, Message = "第 {Page} 页渲染失败，该页按不可读处理")]
        public static partial void PageRenderFailed(ILogger logger, int page, Exception exception);
    }
}
