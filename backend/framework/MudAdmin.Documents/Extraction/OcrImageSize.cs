namespace MudAdmin.Documents.Extraction;

/// <summary>
/// OCR 前像素规模守卫（FR-OCR-3）：解码前先读图片头尺寸，超过安全上限按比例缩小解码，
/// 防止“解压炸弹”（极小文件解码出数百 MP 位图）拖垮进程。
/// <para>纯计算，无 Skia 依赖，便于单测直接覆盖边界。</para>
/// </summary>
internal static class OcrImageSize
{
    /// <summary>单张图片允许解码的最大像素数（约 160MB Bgra32；A4 600DPI 约 34.8MP）。</summary>
    public const long MaxPixels = 40_000_000;

    /// <summary>尺寸是否在上限内；<paramref name="maxPixels"/> 非正时一律不放行。</summary>
    public static bool IsWithinLimit(int width, int height, long maxPixels = MaxPixels)
        => width > 0 && height > 0 && maxPixels > 0 && (long)width * height <= maxPixels;

    /// <summary>
    /// 计算缩放后的解码尺寸：超限时按面积等比缩小（宽高各取整，至少 1px），未超限原样返回。
    /// 非法尺寸或非法上限返回 (0, 0)，由调用方按“无法解码”处理。
    /// </summary>
    public static (int Width, int Height) Fit(int width, int height, long maxPixels = MaxPixels)
    {
        if (width <= 0 || height <= 0 || maxPixels <= 0)
        {
            return (0, 0);
        }
        if ((long)width * height <= maxPixels)
        {
            return (width, height);
        }
        var scale = Math.Sqrt((double)maxPixels / ((long)width * height));
        return (Math.Max(1, (int)Math.Floor(width * scale)), Math.Max(1, (int)Math.Floor(height * scale)));
    }
}
