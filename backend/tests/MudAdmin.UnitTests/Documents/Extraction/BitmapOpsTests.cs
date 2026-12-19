using MudAdmin.Documents.Extraction.Layout;

using SkiaSharp;

namespace MudAdmin.UnitTests.Documents.Extraction;

/// <summary>
/// 位图解码像素守卫直测：超限图片必须直接放弃、杜绝全图分配；
/// 头读取不因超大尺寸失败。
/// </summary>
public sealed class BitmapOpsTests
{
    [Fact]
    public void 解码超上限图片应直接放弃且不分配原尺寸()
    {
        // 800×800 = 64 万像素，远超阈值 10 万：安全侧必须返回 null，而不是解码出 64 万点位图
        var png = EncodePng(800, 800);

        using var decoded = BitmapOps.Decode(png, maxPixels: 100_000);

        Assert.Null(decoded);
    }

    [Fact]
    public void 未超上限图片应保持原尺寸解码()
    {
        var png = EncodePng(200, 100);

        using var decoded = BitmapOps.Decode(png, maxPixels: 100_000);

        Assert.NotNull(decoded);
        Assert.Equal((200, 100), (decoded!.Width, decoded.Height));
    }

    [Fact]
    public void 空数据与损坏数据应返回null()
    {
        Assert.Null(BitmapOps.Decode([]));
        Assert.Null(BitmapOps.Decode([1, 2, 3]));
    }

    [Fact]
    public void 只读头部应拿到像素尺寸且坏数据返回零()
    {
        var png = EncodePng(320, 180);

        Assert.Equal((320, 180), BitmapOps.ReadSize(png));
        Assert.Equal((0, 0), BitmapOps.ReadSize([1, 2, 3]));
    }

    private static byte[] EncodePng(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 90);
        return data.ToArray();
    }
}
