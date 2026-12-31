namespace MudAdmin.Api.Contracts.Documents;

/// <summary>
/// 页面上的一个点（显示坐标：pt，左上原点、y 向下）。
/// </summary>
public sealed record DocumentPoint(double X, double Y);

/// <summary>
/// 版面区域语义（docs/需求说明-06-AI知识库.md）。<see cref="Body"/> 是保守回退。
/// </summary>
public enum DocumentRegionKind
{
    Body = 0,
    Title = 1,
    Table = 2,
    Figure = 3,
    FigureCaption = 4,
    TableCaption = 5,
    Formula = 6,
    VerticalText = 7,
    Seal = 8,
    Footnote = 9,
    Reference = 10,

    /// <summary>页码：需过形状守卫后才丢弃（见抽取器）。</summary>
    PageNumber = 11,

    /// <summary>页眉/页脚：一律丢弃。</summary>
    HeaderFooter = 12,
}

/// <summary>表格有线/无线分类（只用于诊断与退化判定，不改变填充路径）。</summary>
public enum DocumentTableKind
{
    Unknown = 0,
    Wired = 1,
    Wireless = 2,
}

/// <summary>
/// 版面区域：语义 + 几何 + 阅读顺序。
/// <para>
/// 坐标为**渲染页显示坐标**；方向校正过的页在离开归一化阶段前必须已逆映射回显示坐标。
/// </para>
/// </summary>
/// <param name="Kind">语义类别</param>
/// <param name="RawLabel">模型原始标签（保留供诊断，映射关系见分析器）</param>
/// <param name="Score">模型置信度</param>
/// <param name="Order">模型给出的阅读顺序（标题/正文/公式等有序标签才有；无则 null）</param>
/// <param name="Polygon">区域四角（形变矫正裁剪用）；模型未给出时退化为包围盒四角</param>
public sealed record DocumentLayoutRegion(
    DocumentRegionKind Kind,
    string RawLabel,
    double Score,
    double Left,
    double Top,
    double Right,
    double Bottom,
    int? Order = null,
    IReadOnlyList<DocumentPoint>? Polygon = null,
    /// <summary>栏归属：0=通栏/未分栏，1..n 为从左到右栏号；由版面分析阶段赋值。</summary>
    int ColumnIndex = 0)
{
    /// <summary>包围盒面积（pt²）：表格裁剪排序、区域归属打分共用。</summary>
    public double Area => Math.Max(0, Right - Left) * Math.Max(0, Bottom - Top);

    /// <summary>中心点（区域配对与阅读顺序锚点用）。</summary>
    public double CenterX => (Left + Right) / 2;

    /// <summary>中心点（区域配对与阅读顺序锚点用）。</summary>
    public double CenterY => (Top + Bottom) / 2;
}

/// <summary>单页版面：区域集合 + 表格网格；<see cref="Note"/> 记录该页降级原因。</summary>
public sealed record DocumentLayoutPage(
    int Page,
    IReadOnlyList<DocumentLayoutRegion> Regions,
    IReadOnlyList<DocumentLayoutTable>? Tables = null,
    string? Note = null);

/// <summary>表格结构网格；行/列从 0 起，Span ≥ 1。</summary>
/// <param name="Kind">有线/无线分类结果</param>
/// <param name="Structure">
/// 官方结构识别的原始快照（docs/需求说明-06-AI知识库.md）：识别成功时由分析器回填，
/// 供表格还原走组件 <c>PaddleOcrTableRecognition.Merge</c>；
/// <c>null</c> 表示结构不可用（识别失败/未启用），调用方按区域文本或聚类回退。
/// </param>
public sealed record DocumentLayoutTable(
    int Page,
    double Left,
    double Top,
    double Right,
    double Bottom,
    int RowCount,
    int ColumnCount,
    DocumentTableKind Kind,
    IReadOnlyList<DocumentLayoutTableCell> Cells,
    DocumentTableStructure? Structure = null);

/// <param name="IsHeader">是否表头单元格（列标题/投影行标题所在行）。</param>
public sealed record DocumentLayoutTableCell(
    int Row,
    int Column,
    int RowSpan,
    int ColumnSpan,
    bool IsHeader,
    double Left,
    double Top,
    double Right,
    double Bottom);

/// <summary>
/// 版面/表格分析端口：<b>光栅输入、结构输出</b>。
/// <para>
/// 与旧 <c>IPdfLayoutAnalyzer</c> 的关键差异：不再接收 PDF 字节、不自行渲染、不打开 PdfPig。
/// 渲染是渲染端口的唯一职责（每页 1 次），版面只消费已渲染的页面图。
/// </para>
/// <para>
/// <b>失败不伪造</b>：模型缺失/加载失败/单页推理失败返回 <c>null</c>，由调用方按纯文本处理并注记；
/// 绝不返回空的“成功结构”。
/// </para>
/// </summary>
public interface IDocumentLayoutAnalyzer
{
    /// <summary>版面分析是否启用（部署开关）。</summary>
    bool IsAvailable { get; }

    /// <summary>不可用原因（配置关闭/模型加载失败），供日志与诊断。</summary>
    string? UnavailableReason { get; }

    /// <summary>
    /// 分析一页：返回区域 + 表格网格；<c>null</c> 表示该页无结构（关闭/失败/无检测结果）。
    /// 表格网格随区域一并返回，避免调用方二次裁切推理。
    /// </summary>
    Task<DocumentLayoutPage?> AnalyzeAsync(DocumentPageImage page, CancellationToken ct = default);
}
