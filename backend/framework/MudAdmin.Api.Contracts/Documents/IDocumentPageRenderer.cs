namespace MudAdmin.Api.Contracts.Documents;

/// <summary>
/// 单页渲染图（PNG）+ 几何事实（docs/需求说明-06-AI知识库.md §6.2）。
/// <para>
/// <b>坐标基准</b>：<see cref="PageWidth"/>/<see cref="PageHeight"/> 是**渲染页的显示尺寸**（pt）。
/// PDF 侧直接取 PdfPig 的 <c>page.Width/Height</c>——它已按 <c>/Rotate</c> 交换过（实测 `/Rotate 90`
/// 的 A4 页返回 842×595），像素尺寸 = 显示尺寸 × <c>dpi/72</c>，两者自洽。
/// 调用方因此不需要再做旋转换算；所有对外坐标都以本记录的宽高为边界。
/// </para>
/// <para>
/// <b>未填几何</b>（页面宽高为 0）只允许出现在不参与坐标的场景（视觉模型转录）；
/// 参与坐标的调用方必须先确认 <see cref="HasGeometry"/>。
/// </para>
/// </summary>
/// <param name="Page">页码（从 1 开始，与 PDF 页号一致）</param>
/// <param name="MimeType">图片 MIME（当前恒为 <c>image/png</c>）</param>
/// <param name="Bytes">图片字节</param>
/// <param name="PixelWidth">渲染像素宽</param>
/// <param name="PixelHeight">渲染像素高</param>
/// <param name="PageWidth">显示页宽（pt）</param>
/// <param name="PageHeight">显示页高（pt）</param>
public sealed record DocumentPageImage(int Page, string MimeType, byte[] Bytes,
    int PixelWidth = 0, int PixelHeight = 0, double PageWidth = 0, double PageHeight = 0)
{
    /// <summary>是否带页面几何（参与坐标换算的必要条件）。</summary>
    public bool HasGeometry => PixelWidth > 0 && PixelHeight > 0 && PageWidth > 0 && PageHeight > 0;

    /// <summary>复制并替换几何（归一化旋转后宽高会交换）。</summary>
    public DocumentPageImage WithGeometry(int pixelWidth, int pixelHeight, double pageWidth, double pageHeight)
        => this with
        {
            PixelWidth = pixelWidth,
            PixelHeight = pixelHeight,
            PageWidth = pageWidth,
            PageHeight = pageHeight,
        };
}

/// <summary>
/// PDF 整页渲染端口（docs/需求说明-06-AI知识库.md §4.1 第 2 步）：
/// 把指定页渲染为位图 + 几何，供页面归一化、版面分析与 OCR 共用。
/// <para>
/// 实现见 <c>MudAdmin.Documents.Extraction.PdfPageRenderer</c>（PdfPig.Rendering.Skia）。
/// 渲染失败（加密/损坏/单页异常）返回空集合而不抛异常，由调用方按“该页不可读”处理；
/// 仅当用户取消时抛 <see cref="OperationCanceledException"/>。
/// </para>
/// <para>
/// <b>流式是主路径</b>：200 页文档一次性返回 PNG 列表会持有上百 MB，页面结构流水线必须逐页产出、
/// 逐页释放。<see cref="RenderAsync"/> 只是“视觉转录 ≤4 页”的便利方法，内部委托流式实现。
/// </para>
/// </summary>
public interface IDocumentPageRenderer
{
    /// <summary>
    /// 流式渲染指定页（页码越界/不存在的页自动跳过）；顺序按页号升序，逐页产出、逐页释放。
    /// </summary>
    /// <param name="content">PDF 原始字节</param>
    /// <param name="pages">页号集合（从 1 开始）；顺序不敏感</param>
    /// <param name="dpi">渲染分辨率，72 DPI 为 PDF 原生尺寸；整页位图覆盖 ≥80% 时按原生分辨率抬高（上限 300）</param>
    /// <param name="ct">取消令牌</param>
    IAsyncEnumerable<DocumentPageImage> RenderPagesAsync(ReadOnlyMemory<byte> content, IReadOnlyList<int> pages,
        int dpi, CancellationToken ct = default);

    /// <summary>批量渲染（视觉转录小集合便利方法）：内部消费 <see cref="RenderPagesAsync"/>，非兼容层。</summary>
    Task<IReadOnlyList<DocumentPageImage>> RenderAsync(ReadOnlyMemory<byte> content, IReadOnlyList<int> pages,
        int dpi, CancellationToken ct = default);
}
