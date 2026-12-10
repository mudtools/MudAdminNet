namespace MudAdmin.Api.Contracts.Documents;

/// <summary>
/// PDF 版面/表格分析端口（FR-A1/A2）。模型随 SimdPaddleOCR 包内置；模型加载失败或部署关闭时
/// 必须整体降级为 <see cref="PdfLayoutAnalysisResult.Applied"/> = false，<b>绝不伪造版面结果</b>。
/// <para>
/// 所有坐标统一为<b>页面坐标</b>：单位 pt，左上角为原点，y 轴向下（与渲染图像素按比例缩放后一致），
/// 调用方无需感知 DPI 与 letterbox。
/// </para>
/// </summary>
public interface IPdfLayoutAnalyzer
{
    /// <summary>版面分析是否启用；false 时调用方按原文顺序继续，不做任何重排。</summary>
    bool IsAvailable { get; }

    /// <summary>
    /// 只分析 <paramref name="pages"/>（有文字层、将参与重排的页）中不超过 <paramref name="maxPages"/> 的页；
    /// 空集合表示无需分析，<b>不付任何渲染成本</b>（FR-OCR-5）。
    /// 失败/未配置返回未应用结果，不抛业务异常；旋转页（90/180/270）跳过区域输出：
    /// 文字坐标与渲染坐标不共线，重排会破坏顺序。
    /// </summary>
    PdfLayoutAnalysisResult Analyze(ReadOnlyMemory<byte> content, int maxPages,
        IReadOnlyCollection<int> pages, CancellationToken ct = default);
}

/// <param name="Applied">是否实际执行了版面分析；false 表示降级（原文顺序保持）。</param>
/// <param name="Note">降级原因（模型加载失败/部署关闭等），供日志与诊断。</param>
/// <param name="Pages">逐页区域；仅含页内检测到区域的页。</param>
/// <param name="Tables">表格结构网格（FR-A2）；表格模型缺失或未命中时为空。</param>
public sealed record PdfLayoutAnalysisResult(
    bool Applied,
    string? Note = null,
    IReadOnlyList<PdfLayoutPage>? Pages = null,
    IReadOnlyList<PdfTableGrid>? Tables = null);

/// <summary>单页面版区域。坐标见 <see cref="IPdfLayoutAnalyzer"/>。</summary>
public sealed record PdfLayoutPage(int Page, IReadOnlyList<PdfLayoutRegion> Regions);

/// <param name="Label">模型类别标签（title/plain text/table/abandon/figure…）。</param>
public sealed record PdfLayoutRegion(
    string Label,
    double Score,
    double Left,
    double Top,
    double Right,
    double Bottom);

/// <summary>表格网格；行/列从 0 起，Span ≥ 1。</summary>
public sealed record PdfTableGrid(
    int Page,
    double Left,
    double Top,
    double Right,
    double Bottom,
    int RowCount,
    int ColumnCount,
    IReadOnlyList<PdfTableCell> Cells);

/// <param name="IsHeader">是否表头单元格（列标题/投影行标题所在行）。</param>
public sealed record PdfTableCell(
    int Row,
    int Column,
    int RowSpan,
    int ColumnSpan,
    bool IsHeader,
    double Left,
    double Top,
    double Right,
    double Bottom);
