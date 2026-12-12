namespace MudAdmin.Api.Contracts.Documents;

/// <summary>
/// 页面归一化选项（docs/需求说明-06-AI知识库.md §5.1）：只作用于**需要 OCR 的页**。
/// </summary>
/// <param name="CorrectOrientation">是否做整页方向分类并转正（默认开）。</param>
/// <param name="Unwarp">是否做 UVDoc 文档展平（默认关：30MB 模型 + 全尺寸推理）。</param>
public sealed record DocumentNormalizationOptions(bool CorrectOrientation = true, bool Unwarp = false);

/// <summary>
/// 归一化结果：<see cref="Page"/> 是**正向光栅**（像素尺寸 = 正向页宽高 × dpi/72）。
/// <para>
/// 所有对外坐标仍必须是原始显示坐标，因此正向光栅上的坐标必须经 <see cref="ToSource"/>
/// 逆映射后才能进入区域/表格/行框。这是全链路**唯一**的逆映射实现：版面分析器、表格填充器、
/// 抽取器都不允许再出现 <c>if (degrees == 90)</c> 这类分支。
/// </para>
/// <para>
/// 90°/270° 会让宽高交换：<see cref="Page"/> 的 <see cref="DocumentPageImage.PageWidth"/> 是
/// 正向宽（= 原始高），逆映射回到 <see cref="SourceWidth"/>/<see cref="SourceHeight"/> 边界内。
/// </para>
/// </summary>
/// <param name="Page">正向光栅 + 正向几何</param>
/// <param name="SourceWidth">原始渲染页显示宽（pt）</param>
/// <param name="SourceHeight">原始渲染页显示高（pt）</param>
/// <param name="OrientationDegrees">为转正所做的顺时针角度（0/90/180/270）</param>
/// <param name="Unwarped">是否做过展平（坐标视为近似值）</param>
/// <param name="FailureKind">归一化失败分类（失败时返回原光栅，不阻断抽取）</param>
/// <param name="Note">降级原因</param>
public sealed record DocumentNormalizedPage(
    DocumentPageImage Page,
    double SourceWidth,
    double SourceHeight,
    int OrientationDegrees,
    bool Unwarped,
    DocumentOcrFailureKind FailureKind = DocumentOcrFailureKind.None,
    string? Note = null)
{
    /// <summary>把正向光栅上的点（pt）逆映射回原始显示坐标。</summary>
    public DocumentPoint ToSource(double x, double y) => OrientationDegrees switch
    {
        90 => new DocumentPoint(y, SourceHeight - x),
        180 => new DocumentPoint(SourceWidth - x, SourceHeight - y),
        270 => new DocumentPoint(SourceWidth - y, x),
        _ => new DocumentPoint(x, y),
    };

    /// <summary>把正向光栅上的归一化坐标（0..1）逆映射回原始显示坐标。</summary>
    public DocumentPoint ToSourceNormalized(double u, double v)
        => ToSource(u * Page.PageWidth, v * Page.PageHeight);

    /// <summary>
    /// 把正向光栅上的轴对齐矩形逆映射为原始显示坐标下的包围盒
    /// （旋转后四角不再轴对齐，取外接包围盒）。
    /// </summary>
    public (double Left, double Top, double Right, double Bottom) ToSourceBounds(
        double left, double top, double right, double bottom)
    {
        if (OrientationDegrees is 0)
        {
            return (left, top, right, bottom);
        }
        var a = ToSource(left, top);
        var b = ToSource(right, top);
        var c = ToSource(right, bottom);
        var d = ToSource(left, bottom);
        return (Math.Min(Math.Min(a.X, b.X), Math.Min(c.X, d.X)),
            Math.Min(Math.Min(a.Y, b.Y), Math.Min(c.Y, d.Y)),
            Math.Max(Math.Max(a.X, b.X), Math.Max(c.X, d.X)),
            Math.Max(Math.Max(a.Y, b.Y), Math.Max(c.Y, d.Y)));
    }
}

/// <summary>
/// 页面归一化端口（docs/需求说明-06-AI知识库.md §4.3）：方向校正 + 可选展平。
/// <para>
/// 与版面分析拆开的理由：<c>LayoutAnalysisEnabled=false</c> 是部署可选项，但方向校正对 OCR 仍有价值；
/// 归一化解决“看得正”，版面解决“看得懂”，两者开关与失败互不绑架。
/// </para>
/// <para>
/// <b>失败降级</b>：方向/展平模型加载或推理失败 → 返回原光栅 + 角度 0 + <see cref="DocumentNormalizedPage.Note"/>，
/// 不阻断抽取、不抛业务异常。
/// </para>
/// </summary>
public interface IDocumentPageNormalizer
{
    Task<DocumentNormalizedPage> NormalizeAsync(DocumentPageImage page, DocumentNormalizationOptions options,
        CancellationToken ct = default);
}
