using Sdcb.SimdPaddleOCR;
using Sdcb.SimdPaddleOCR.Models.DocLayoutV4;

using SkiaSharp;

namespace MudAdmin.Documents.Extraction.Layout;

/// <summary>
/// 单页表格结构识别的输入快照：像素、位图、原始模型区域、pt/px 比例、形变信息与诊断便签。
/// <para>用 <c>ref struct</c> 承载 <see cref="Pixels"/> 这类栈上跨度，避免复制位图像素。</para>
/// </summary>
internal readonly ref struct TableDetectionContext
{
    public TableDetectionContext(ReadOnlySpan<byte> pixels, SKBitmap bitmap,
        PaddleOcrLayoutRegion[] rawRegions, double ptPerPixel,
        PaddleOcrPageDeformation? deformation, List<string> notes)
    {
        Pixels = pixels;
        Bitmap = bitmap;
        RawRegions = rawRegions;
        PtPerPixel = ptPerPixel;
        Deformation = deformation;
        Notes = notes;
    }

    public ReadOnlySpan<byte> Pixels { get; }

    public SKBitmap Bitmap { get; }

    public PaddleOcrLayoutRegion[] RawRegions { get; }

    public double PtPerPixel { get; }

    public PaddleOcrPageDeformation? Deformation { get; }

    public List<string> Notes { get; }
}
