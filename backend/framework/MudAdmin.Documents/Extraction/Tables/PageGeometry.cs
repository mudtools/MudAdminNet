namespace MudAdmin.Documents.Extraction.Tables;

/// <summary>
/// 页面几何：页面 pt 尺寸 + 该页渲染位图的像素尺寸。
/// 表格官方合并要求 OCR 行坐标归一到裁剪位图像素，调用方不再传四个裸数值。
/// </summary>
internal sealed record PageGeometry(double PageWidthPt, double PageHeightPt, int PixelWidth, int PixelHeight);
