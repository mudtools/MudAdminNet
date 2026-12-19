using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction;
using MudAdmin.Documents.Extraction.Layout;
using MudAdmin.SharedKernel.Options;

using SkiaSharp;

using Sdcb.SimdPaddleOCR;

using System.Reflection;

namespace MudAdmin.UnitTests.Documents.Extraction;

/// <summary>
/// 本地 OCR 引擎：像素守卫边界 + 合成图片真实推理冒烟。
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

    [Theory]
    [InlineData(200, 200, 100_000, true)]
    [InlineData(400, 400, 100_000, false)]
    public void 可选像素上限应生效(int width, int height, long maxPixels, bool withinLimit)
        => Assert.Equal(withinLimit, OcrImageSize.IsWithinLimit(width, height, maxPixels));

    [Fact]
    public void 非正上限一律不放行并按无法缩放处理()
    {
        Assert.False(OcrImageSize.IsWithinLimit(10, 10, 0));
        Assert.Equal((0, 0), OcrImageSize.Fit(10, 10, 0));
    }

    [Fact]
    public void 可选上限下超限尺寸应缩小到该上限内()
    {
        var (width, height) = OcrImageSize.Fit(1000, 1000, 1000);

        Assert.True(OcrImageSize.IsWithinLimit(width, height, 1000));
        Assert.Equal((31, 31), (width, height));
    }

    [Theory]
    [InlineData(0, 1, false)]   // 未显式设置：保持组件默认，GPU 后端才有自动 16 行批处理
    [InlineData(1, 1, true)]
    [InlineData(16, 16, true)]
    public void 批次行数档位应只在显式大于零时写入(int recBatchLines, int expected, bool explicitSet)
    {
        var options = OcrModelRegistry.BuildOptions(new OcrExecutionProfile(RecBatchLines: recBatchLines));

        Assert.Equal(expected, options.RecBatchLines);
        Assert.Equal(explicitSet, HasExplicitRecBatchLines(options));
    }

    [Fact]
    public void 档位公共字段与后端应完整映射()
    {
        var profile = new OcrExecutionProfile(
            ModelSize: DocumentOcrModelSize.Medium,
            Backend: OcrBackendKind.Vulkan,
            LineWorkerCount: 3,
            DetIntraOpThreads: 2,
            PreprocessWorkerCount: 4,
            DetLimitSideLength: 720,
            DetBoxThreshold: 0.3,
            DetUnclipRatio: 1.5,
            DetMaxCandidates: 1200,
            SpaceGapRatio: 0.25);

        var options = OcrModelRegistry.BuildOptions(profile);

        Assert.Equal(3, options.LineWorkerCount);
        Assert.Equal(2, options.DetIntraOpThreads);
        Assert.Equal(4, options.PreprocessWorkerCount);
        Assert.Equal(0.25f, options.SpaceGapRatio);
        Assert.Equal(OcrBackend.Vulkan, options.Detector.Backend);
        Assert.Equal(720, options.Detector.LimitSideLength);
        Assert.Equal(0.3f, options.Detector.BoxThreshold);
        Assert.Equal(1.5f, options.Detector.UnclipRatio);
        Assert.Equal(1200, options.Detector.MaxCandidates);
        Assert.Equal(OcrBackend.Vulkan, options.Classifier.Backend);
        Assert.Equal(OcrBackend.Vulkan, options.Recognizer.Backend);
    }

    [Fact]
    public void 按目标尺寸解码应收紧到指定宽高()
    {
        using var bitmap = new SKBitmap(600, 300, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        using var codec = SKCodec.Create(SKData.CreateCopy(data.ToArray()));

        using var decoded = BitmapOps.Decode(codec, 120, 60);

        Assert.NotNull(decoded);
        Assert.Equal(120, decoded!.Width);
        Assert.Equal(60, decoded.Height);
    }

    /// <summary>读取组件私有“显式设置”标记：只有它为假才是未赋值语义。</summary>
    private static bool HasExplicitRecBatchLines(PaddleOcrOptions options)
        => (bool)typeof(PaddleOcrOptions)
            .GetField("_recBatchLinesSet", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(options)!;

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
