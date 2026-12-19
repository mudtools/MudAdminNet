using SkiaSharp;

using MudAdmin.Documents.Extraction;

namespace MudAdmin.Documents.Extraction.Layout;

/// <summary>
/// 位图公共操作（docs/需求说明-06-AI知识库.md/C1）：解码、转为不透明 BGRA、顺时针旋转、编码。
/// <para>
/// 收敛原因：渲染器、版面分析器、归一化器都需要“解码 PNG → 不透明 BGRA → 推理”，
/// 各自复制一份会出现四份相似代码，其中任何一份忘了清底色就会表现成“透明页面识别不出字”。
/// </para>
/// </summary>
internal static class BitmapOps
{
    /// <summary>
    /// 解码图片：先读头做像素守卫，超限时直接放弃（不分配全图，避免解压炸弹）；失败返回 null（调用方按该页不可读处理）。
    /// <para>当前 SkiaSharp 编码链不支持缩放解码（<c>GetPixels</c> 对非原尺寸返回 InvalidScale），
    /// “全图分配后再缩放”会重现炸弹风险，因此这里只放行上限内图片。</para>
    /// </summary>
    public static SKBitmap? Decode(ReadOnlySpan<byte> bytes, long maxPixels = OcrImageSize.MaxPixels)
    {
        if (bytes.IsEmpty)
        {
            return null;
        }
        using var data = SKData.CreateCopy(bytes.ToArray());
        using var codec = SKCodec.Create(data);
        if (codec is null || !OcrImageSize.IsWithinLimit(codec.Info.Width, codec.Info.Height, maxPixels))
        {
            return null;
        }
        var bitmap = SKBitmap.Decode(data);
        return bitmap is { Width: > 0, Height: > 0 } ? bitmap : null;
    }

    /// <summary>
    /// 按目标尺寸解码；失败时若原图在上限内则退回全图解码 + Canvas 缩放，超限直接放弃（不分配全图）。
    /// </summary>
    public static SKBitmap? Decode(SKCodec codec, int width, int height, long maxPixels = OcrImageSize.MaxPixels)
    {
        var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        var bitmap = new SKBitmap(info);
        var result = codec.GetPixels(info, bitmap.GetPixels());
        if (result is SKCodecResult.Success or SKCodecResult.IncompleteInput)
        {
            return bitmap;
        }
        bitmap.Dispose();
        // 个别编码器不支持按目标尺寸解码：仅在已确认像素规模安全时退回全图解码 + Canvas 缩放。
        if (!OcrImageSize.IsWithinLimit(codec.Info.Width, codec.Info.Height, maxPixels))
        {
            return null;
        }
        using var full = SKBitmap.Decode(codec);
        if (full is null)
        {
            return null;
        }
        var scaled = new SKBitmap(info);
        using (var image = SKImage.FromBitmap(full))
        using (var canvas = new SKCanvas(scaled))
        {
            canvas.DrawImage(image, new SKRect(0, 0, full.Width, full.Height),
                new SKRect(0, 0, width, height),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        }
        return scaled;
    }

    /// <summary>统一转成不透明 BGRA8888（白底）：透明/预乘 alpha 会污染推理像素。</summary>
    public static SKBitmap ToOpaqueBgra(SKBitmap source)
    {
        if (source.ColorType == SKColorType.Bgra8888 && source.AlphaType == SKAlphaType.Opaque)
        {
            return source.Copy();
        }
        var target = new SKBitmap(new SKImageInfo(source.Width, source.Height,
            SKColorType.Bgra8888, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(target);
        canvas.Clear(SKColors.White);
        using var image = SKImage.FromBitmap(source);
        canvas.DrawImage(image, 0, 0);
        return target;
    }

    /// <summary>顺时针旋转（0/90/180/270）；0° 返回原图副本，90°/270° 交换宽高。</summary>
    public static SKBitmap RotateClockwise(SKBitmap source, int degrees)
    {
        var normalized = ((degrees % 360) + 360) % 360;
        if (normalized == 0)
        {
            return source.Copy();
        }
        var swap = normalized is 90 or 270;
        var width = swap ? source.Height : source.Width;
        var height = swap ? source.Width : source.Height;
        var target = new SKBitmap(new SKImageInfo(width, height,
            source.ColorType, source.AlphaType));
        using (var canvas = new SKCanvas(target))
        {
            canvas.Clear(SKColors.White);
            canvas.Translate(width / 2f, height / 2f);
            canvas.RotateDegrees(normalized);
            canvas.Translate(-source.Width / 2f, -source.Height / 2f);
            canvas.DrawBitmap(source, 0, 0);
        }
        return target;
    }

    /// <summary>编码为 PNG。</summary>
    public static byte[] EncodePng(SKBitmap bitmap)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>只读图片头拿像素尺寸（不解码全图）；失败返回 (0,0)。</summary>
    public static (int Width, int Height) ReadSize(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            return (0, 0);
        }
        using var data = SKData.CreateCopy(bytes.ToArray());
        using var codec = SKCodec.Create(data);
        return codec is null ? (0, 0) : (codec.Info.Width, codec.Info.Height);
    }

    /// <summary>
    /// 按像素矩形裁剪（左上原点、y 向下）；矩形会被收敛到图幅内。
    /// <para>区域语义描述（docs/需求说明-06-AI知识库.md）把版面区域框换算成像素后调用本方法，
    /// 得到交给视觉模型的区域裁剪图；越界/负值一律钳制而不是抛异常，避免模型侧拿到半张图却无诊断。</para>
    /// </summary>
    public static SKBitmap? Crop(SKBitmap source, SKRectI rect)
    {
        var x = Math.Max(0, Math.Min(rect.Left, source.Width - 1));
        var y = Math.Max(0, Math.Min(rect.Top, source.Height - 1));
        var right = Math.Max(x + 1, Math.Min(rect.Right, source.Width));
        var bottom = Math.Max(y + 1, Math.Min(rect.Bottom, source.Height));
        var width = right - x;
        var height = bottom - y;
        if (width <= 0 || height <= 0)
        {
            return null;
        }

        var target = new SKBitmap(new SKImageInfo(width, height,
            source.ColorType, source.AlphaType));
        using var canvas = new SKCanvas(target);
        canvas.Clear(SKColors.White);
        canvas.DrawBitmap(source, new SKRect(x, y, right, bottom), new SKRect(0, 0, width, height));
        return target;
    }
}
