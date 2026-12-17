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
