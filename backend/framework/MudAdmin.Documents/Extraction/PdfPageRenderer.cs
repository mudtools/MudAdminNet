using MudAdmin.Api.Contracts.Documents;

using UglyToad.PdfPig;
using UglyToad.PdfPig.Rendering.Skia;

namespace MudAdmin.Documents.Extraction;

/// <summary>
/// PDF 整页渲染（PdfPig.Rendering.Skia）：把指定页渲染为 PNG，供 OCR 兜底与视觉模型转录
/// （docs/PRD/PRD-13-扫描件与转曲PDF识别能力完善-v1.0.md §4.1）。
/// <para>
/// <b>为什么需要渲染</b>：文字转曲（text-as-outlines）的 PDF 既没有文字层，也没有可解的内嵌位图，
/// 只靠 <c>page.Text</c> 与 <c>page.GetImages()</c> 永远读不出内容；整页栅格化后交给 OCR 才有结果。
/// </para>
/// <para>
/// <b>失败不扩散</b>：打开失败、页号越界、单页渲染异常一律跳过该页返回空结果，
/// 绝不抛出中断整篇抽取；仅用户取消时抛 <see cref="OperationCanceledException"/>。
/// </para>
/// </summary>
public sealed class PdfPageRenderer : IDocumentPageRenderer
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<DocumentPageImage>> RenderAsync(ReadOnlyMemory<byte> content,
        IReadOnlyList<int> pages, int dpi, CancellationToken ct = default)
    {
        if (content.IsEmpty || pages is null || pages.Count == 0)
        {
            return [];
        }
        // 同步 CPU 密集渲染：先让出当前线程，避免在请求线程上直接阻塞
        await Task.Yield();

        var targets = pages.Where(page => page > 0).Distinct().Order().ToList();
        var images = new List<DocumentPageImage>(targets.Count);
        var scale = (dpi <= 0 ? 72 : dpi) / 72f;

        try
        {
            var bytes = content.ToArray();
            using var document = PdfDocument.Open(bytes, SkiaRenderingParsingOptions.Instance);
            // 页面工厂替换为 Skia 实现后才可栅格化；文字层解析在另一遍独立打开，互不影响
            document.AddSkiaPageFactory();

            foreach (var pageNumber in targets)
            {
                ct.ThrowIfCancellationRequested();
                if (pageNumber > document.NumberOfPages)
                {
                    continue;
                }
                try
                {
                    using var png = document.GetPageAsPng(pageNumber, scale, 100);
                    var pngBytes = png.ToArray();
                    if (pngBytes.Length > 0)
                    {
                        images.Add(new DocumentPageImage(pageNumber, "image/png", pngBytes));
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    // 单页渲染失败跳过：其余页不受影响，调用方按“该页不可读”处理
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // 打开失败（加密/损坏）按“无渲染结果”处理，由调用方给出可读文案
            return [];
        }

        return images;
    }
}
