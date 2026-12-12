using MudAdmin.Api.Contracts.Documents;

using SkiaSharp;

namespace MudAdmin.UnitTests.Testing.TestDoubles;

/// <summary>
/// 渲染桩：对请求的每一页产出一张带几何的固定 PNG（默认 A4），并记录"每页渲染了几次"。
/// <para>
/// 像素尺寸必须与声明的页面几何**成比例**（默认 1/5 缩放：595.28×841.89pt → 119×168px）：
/// 印章识别会按 <c>像素宽 / 页面宽</c> 把版面框换算成裁剪窗，两者不匹配时裁剪窗会缩到 1~2 像素
/// 并被"最小裁剪尺寸"守卫丢弃，导致印章用例假失败。
/// </para>
/// <para>
/// 页面结构流水线要求"文字层页也要渲染一次才能拿到版面"，因此验证版面/坐标的用例必须用它；
/// 只验证"不渲染"的用例则用 <see cref="NoopDocumentPageRenderer"/>。
/// </para>
/// </summary>
internal sealed class StubPageRenderer : IDocumentPageRenderer
{
    private readonly double _pageWidth;
    private readonly double _pageHeight;
    private readonly int _pixelWidth;
    private readonly int _pixelHeight;
    private readonly byte[] _png;

    public StubPageRenderer(double pageWidth = 595.28, double pageHeight = 841.89,
        int pixelWidth = 119, int pixelHeight = 168)
    {
        _pageWidth = pageWidth;
        _pageHeight = pageHeight;
        _pixelWidth = pixelWidth;
        _pixelHeight = pixelHeight;
        _png = CreatePng(pixelWidth, pixelHeight);
    }

    /// <summary>每页被渲染的次数（断言"每页渲染 1 次"）。</summary>
    public Dictionary<int, int> RenderCounts { get; } = [];

    /// <summary>批量渲染被调用的次数。</summary>
    public int Calls { get; private set; }

    /// <inheritdoc />
    public async IAsyncEnumerable<DocumentPageImage> RenderPagesAsync(ReadOnlyMemory<byte> content,
        IReadOnlyList<int> pages, int dpi,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        await Task.CompletedTask;
        Calls++;
        foreach (var page in pages.Where(page => page > 0).Distinct().Order())
        {
            RenderCounts[page] = RenderCounts.GetValueOrDefault(page) + 1;
            yield return new DocumentPageImage(page, "image/png", _png,
                _pixelWidth, _pixelHeight, _pageWidth, _pageHeight);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DocumentPageImage>> RenderAsync(ReadOnlyMemory<byte> content,
        IReadOnlyList<int> pages, int dpi, CancellationToken ct = default)
    {
        var images = new List<DocumentPageImage>();
        await foreach (var image in RenderPagesAsync(content, pages, dpi, ct))
        {
            images.Add(image);
        }
        return images;
    }

    private static byte[] CreatePng(int width, int height)
    {
        using var bitmap = new SKBitmap(Math.Max(1, width), Math.Max(1, height),
            SKColorType.Bgra8888, SKAlphaType.Opaque);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 90);
        return data.ToArray();
    }
}
