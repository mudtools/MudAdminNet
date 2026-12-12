using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction;
using MudAdmin.SharedKernel.Options;

using SkiaSharp;

namespace MudAdmin.UnitTests.Documents.Extraction;

/// <summary>
/// 本地 OCR 引擎（PRD-17 FR-OCR-1/FR-OCR-3）：像素守卫边界 + 合成图片真实推理冒烟。
/// 模型来自 NuGet 包内置资产，不需要仓库 onnx/ 目录，也不依赖外部图片。
/// </summary>
public sealed class PaddleOcrEngineTests
{
    [Theory]
    [InlineData(0, 100, false)]
    [InlineData(100, 0, false)]
    [InlineData(-1, 10, false)]
    [InlineData(8000, 5000, true)]   // 恰好等于 40MP 上限
    [InlineData(8001, 5000, false)]
    public void 像素守卫应只放行安全尺寸(int width, int height, bool withinLimit)
        => Assert.Equal(withinLimit, OcrImageSize.IsWithinLimit(width, height));

    [Fact]
    public void 未超限尺寸原样返回()
        => Assert.Equal((1200, 800), OcrImageSize.Fit(1200, 800));

    [Fact]
    public void 超限尺寸等比缩小到上限内且至少保留一像素()
    {
        var (width, height) = OcrImageSize.Fit(10000, 10000);

        Assert.True(OcrImageSize.IsWithinLimit(width, height));
        Assert.InRange(width, 6324, 6325);
        Assert.InRange(height, 6324, 6325);
        Assert.Equal((0, 0), OcrImageSize.Fit(0, 100));
    }

    [Fact]
    public async Task 合成图片应识别出数字()
    {
        using var engine = new PaddleOcrEngine(Options.Create(new AiOptions()),
            NullLogger<PaddleOcrEngine>.Instance);
        Assert.True(engine.IsAvailable, engine.UnavailableReason);

        var outcome = await engine.RecognizeAsync(DrawDigits("2026"), CancellationToken.None);

        Assert.True(string.IsNullOrEmpty(outcome.Text) is false, "OCR 未识别出任何文本");
        Assert.Contains("2026", outcome.Text!.Replace(" ", string.Empty));
        // 行框：一次识别给出整页文本 + 行框，字符框链路（ReturnCtcAlignment）已删除
        Assert.NotEmpty(outcome.Lines ?? []);
        Assert.All(outcome.Lines!, line =>
        {
            Assert.False(string.IsNullOrWhiteSpace(line.Text));
            Assert.InRange(line.Left, 0, 1);
            Assert.InRange(line.Top, 0, 1);
            Assert.True(line.Right > line.Left);
            Assert.True(line.Bottom > line.Top);
        });
    }

    private static byte[] DrawDigits(string text)
    {
        using var bitmap = new SKBitmap(1200, 400, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);
            using var typeface = SKTypeface.FromFamilyName("Arial", SKFontStyle.Bold)
                ?? SKTypeface.Default;
            using var font = new SKFont(typeface, 200);
            using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
            canvas.DrawText(text, 120, 270, font, paint);
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
