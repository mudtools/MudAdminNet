using System.Globalization;

namespace MudAdmin.Api.Contracts.Documents;

/// <summary>
/// 表格结构快照：在契约层与 Documents 适配器之间传递，不引用 Sdcb 类型。
/// <see cref="Tokens"/> 含 html/body/table 包裹与 colspan/rowspan；<see cref="Cells"/> 与 td 一一对应。
/// </summary>
public sealed record DocumentTableStructure(
    IReadOnlyList<string> Tokens,
    IReadOnlyList<DocumentTableCellBox> Cells,
    int ImageWidth,
    int ImageHeight)
{
    /// <summary>裁剪起点在页面位图像素中的坐标（左上原点）。</summary>
    public required int CropX { get; init; }

    /// <summary>裁剪起点在页面位图像素中的坐标（左上原点）。</summary>
    public required int CropY { get; init; }
}

/// <summary>单元格包围盒：表格裁剪图像素坐标（左上原点、y 向下）。</summary>
public sealed record DocumentTableCellBox(double Left, double Top, double Right, double Bottom);

/// <summary>版面/表格执行档位：版面分析器的唯一配置来源，同时进入缓存键与索引摘要。</summary>
public sealed record DocumentLayoutProfile(
    double ScoreThreshold = 0.5,
    int Concurrency = 1,
    int MaxTablesPerPage = 12)
{
    /// <summary>稳定序列化串；实时计算以避免 record <c>with</c> 克隆沿用旧摘要。</summary>
    public string DigestKey =>
        $"{ScoreThreshold.ToString("F2", CultureInfo.InvariantCulture)}|{Concurrency}|{MaxTablesPerPage}";
}
