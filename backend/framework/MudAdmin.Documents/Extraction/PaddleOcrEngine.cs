using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Documents;

using SkiaSharp;

using Sdcb.SimdPaddleOCR;
using Sdcb.SimdPaddleOCR.ModelProvider;
using Sdcb.SimdPaddleOCR.Models.ChineseV6Small;
using Sdcb.SimdPaddleOCR.Models.SealDetection;

namespace MudAdmin.Documents.Extraction;

/// <summary>
/// 文档 OCR（SimdPaddleOCR 纯托管推理 + 内置中文模型），实现 <see cref="IDocumentOcrEngine"/>。
/// <para>
/// 懒加载：仅在首次遇到图片 / 扫描件 PDF 时构建 <see cref="PaddleOcrAll"/>，避免拖慢宿主启动；
/// 加载失败记录一次原因并整体降级（<see cref="IsAvailable"/> = false），不再静默失败（FR-OCR-1）。
/// </para>
/// <para>
/// <b>印章识别</b>：主识别之后用 PP-OCRv4 印章检测模型补读印章弧形文字，只追加主文本中不存在的行；
/// 印章模型单独懒加载，加载/识别失败只跳过印章，不影响文本识别。
/// </para>
/// <para>
/// <b>像素守卫</b>（FR-OCR-3）：先用 <see cref="SKCodec"/> 读图片头尺寸，超过
/// <see cref="OcrImageSize.MaxPixels"/> 时按比例缩小解码，杜绝解压炸弹。
/// </para>
/// <para>
/// <b>可取消</b>：推理非线程安全，用 <see cref="SemaphoreSlim"/> 串行化；等待信号量与推理前后均检查
/// 取消令牌。推理本身是同步 P/Invoke 调用，无法中途抢占，因此“取消”边界为“排队期 + 推理前后”。
/// </para>
/// </summary>
public sealed partial class PaddleOcrEngine : IDocumentOcrEngine, IDisposable
{
    private readonly ILogger<PaddleOcrEngine> _logger;
    private readonly Lazy<EngineLoad> _load;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private PaddleOcrSealDetector? _seal;
    private bool _sealUnavailable;

    public PaddleOcrEngine(ILogger<PaddleOcrEngine> logger)
    {
        _logger = logger;
        _load = new Lazy<EngineLoad>(LoadEngine, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <inheritdoc />
    public bool IsAvailable => _load.Value.Engine is not null;

    /// <inheritdoc />
    public string? UnavailableReason => _load.Value.Reason;

    /// <inheritdoc />
    public async Task<OcrRecognitionResult> RecognizeAsync(ReadOnlyMemory<byte> imageBytes,
        CancellationToken ct = default)
    {
        if (_load.Value.Engine is not { } engine)
        {
            return new OcrRecognitionResult(null, DocumentOcrFailureKind.EngineUnavailable);
        }
        if (imageBytes.IsEmpty)
        {
            return new OcrRecognitionResult(null, DocumentOcrFailureKind.Corrupted);
        }

        try
        {
            ct.ThrowIfCancellationRequested();
            using var data = SKData.CreateCopy(imageBytes.ToArray());
            using var codec = SKCodec.Create(data);
            if (codec is null)
            {
                Log.DecodeFailed(_logger, null);
                return new OcrRecognitionResult(null, DocumentOcrFailureKind.Corrupted);
            }

            var (width, height) = OcrImageSize.Fit(codec.Info.Width, codec.Info.Height);
            if (width <= 0 || height <= 0)
            {
                return new OcrRecognitionResult(null, DocumentOcrFailureKind.Corrupted);
            }
            if (!OcrImageSize.IsWithinLimit(codec.Info.Width, codec.Info.Height))
            {
                Log.ImageDownscaled(_logger, codec.Info.Width, codec.Info.Height, width, height);
            }

            using var bitmap = Decode(codec, width, height);
            if (bitmap is null)
            {
                Log.DecodeFailed(_logger, null);
                return new OcrRecognitionResult(null, DocumentOcrFailureKind.Corrupted);
            }

            var (text, boxes) = await RecognizeBitmapAsync(engine, bitmap, ct).ConfigureAwait(false);
            return string.IsNullOrWhiteSpace(text)
                ? new OcrRecognitionResult(null, DocumentOcrFailureKind.NoTextFound)
                : new OcrRecognitionResult(text, DocumentOcrFailureKind.None, boxes);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            Log.DecodeFailed(_logger, exception);
            return new OcrRecognitionResult(null, DocumentOcrFailureKind.Corrupted);
        }
    }

    /// <summary>按目标尺寸解码（codec 支持缩小解码时直接产出小图，避免先解码全图再缩放）。</summary>
    private static SKBitmap? Decode(SKCodec codec, int width, int height)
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
        if (!OcrImageSize.IsWithinLimit(codec.Info.Width, codec.Info.Height))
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

    /// <summary>
    /// 识别位图并返回整页文本 + 归一化字符框（左上原点、y 向下）：
    /// CTC 对齐估算的逐字符四边形取外接矩形，再除以识别位图宽高，便于映射回页面坐标。
    /// </summary>
    private async Task<(string? Text, List<OcrTextBox> Boxes)> RecognizeBitmapAsync(
        PaddleOcrAll all, SKBitmap decoded, CancellationToken ct)
    {
        SKBitmap? converted = null;
        var target = decoded;
        if (decoded.ColorType != SKColorType.Bgra8888)
        {
            converted = new SKBitmap(decoded.Width, decoded.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using (var canvas = new SKCanvas(converted))
            {
                canvas.DrawBitmap(decoded, 0, 0);
            }
            target = converted;
        }
        try
        {
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                ct.ThrowIfCancellationRequested();
                var pixels = target.GetPixelSpan();
                var result = all.Run(pixels, target.Width, target.Height,
                    sourceStride: target.RowBytes, format: ImagePixelFormat.Bgra32,
                    options: new PaddleOcrRunOptions { ReturnCtcAlignment = true });
                ct.ThrowIfCancellationRequested();
                var text = AppendSealText(all, target, result.Text);
                return (text, ExtractBoxes(result, target.Width, target.Height));
            }
            finally
            {
                _gate.Release();
            }
        }
        finally
        {
            converted?.Dispose();
        }
    }

    /// <summary>
    /// 印章文字补读（调用方须持有 <see cref="_gate"/>）：只追加主文本中没有的印章行；
    /// 模型不可用/识别失败时原样返回主文本，绝不影响文本识别结果。
    /// </summary>
    private string? AppendSealText(PaddleOcrAll all, SKBitmap bitmap, string? text)
    {
        if (_sealUnavailable)
        {
            return text;
        }
        if (_seal is null)
        {
            try
            {
                using var stream = SealDetectionModel.OpenRead();
                _seal = new PaddleOcrSealDetector(stream);
            }
            catch (Exception exception)
            {
                _sealUnavailable = true;
                Log.SealLoadFailed(_logger, exception);
                return text;
            }
        }

        try
        {
            var lines = new PaddleOcrSealRecognizer(_seal, all.Recognizer)
                .Run(bitmap.GetPixelSpan(), bitmap.Width, bitmap.Height,
                    bitmap.RowBytes, ImagePixelFormat.Bgra32);
            var sealLines = new List<string>();
            foreach (var line in lines)
            {
                var value = line.Text?.Trim();
                if (string.IsNullOrEmpty(value)
                    || (text is not null && text.Contains(value, StringComparison.Ordinal))
                    || sealLines.Contains(value))
                {
                    continue;
                }
                sealLines.Add(value);
            }
            if (sealLines.Count == 0)
            {
                return text;
            }
            var sealText = string.Join('\n', sealLines);
            return string.IsNullOrWhiteSpace(text) ? sealText : text + "\n" + sealText;
        }
        catch (Exception exception)
        {
            Log.SealRecognitionFailed(_logger, exception);
            return text;
        }
    }

    /// <summary>把识别行的 CTC 字符框归一化为 <see cref="OcrTextBox"/>（跳过空框）。</summary>
    private static List<OcrTextBox> ExtractBoxes(PaddleOcrResult result, int width, int height)
    {
        var boxes = new List<OcrTextBox>();
        if (width <= 0 || height <= 0)
        {
            return boxes;
        }
        foreach (var line in result.Lines)
        {
            foreach (var ch in line.EstimateCharacterBoxes())
            {
                if (string.IsNullOrWhiteSpace(ch.Text))
                {
                    continue;
                }
                var left = Math.Min(Math.Min(ch.X1, ch.X2), Math.Min(ch.X3, ch.X4));
                var top = Math.Min(Math.Min(ch.Y1, ch.Y2), Math.Min(ch.Y3, ch.Y4));
                var right = Math.Max(Math.Max(ch.X1, ch.X2), Math.Max(ch.X3, ch.X4));
                var bottom = Math.Max(Math.Max(ch.Y1, ch.Y2), Math.Max(ch.Y3, ch.Y4));
                boxes.Add(new OcrTextBox(ch.Text,
                    Math.Clamp(left / width, 0, 1), Math.Clamp(top / height, 0, 1),
                    Math.Clamp(right / width, 0, 1), Math.Clamp(bottom / height, 0, 1)));
            }
        }
        return boxes;
    }

    /// <summary>懒加载入口：失败返回原因并只记录一次告警，调用方整体降级（不伪造识别结果）。</summary>
    private EngineLoad LoadEngine()
    {
        try
        {
            var bundle = ChineseV6SmallModels.Default;
            var detector = ReadAll(bundle.Detection);
            var recognizer = ReadAll(bundle.Recognition);
            var dictionary = ReadAll(bundle.Dictionary);
            ReadOnlyMemory<byte>? classifier = bundle.Classification is null ? null : ReadAll(bundle.Classification);
            var modelSet = PaddleOcrModelSet.Load(detector, classifier, recognizer, dictionary);
            return new EngineLoad(new PaddleOcrAll(modelSet, new PaddleOcrOptions()), null);
        }
        catch (Exception exception)
        {
            Log.EngineLoadFailed(_logger, exception);
            return new EngineLoad(null, $"OCR 模型加载失败：{exception.Message}");
        }
    }

    private static byte[] ReadAll(IPaddleOcrModelProvider provider)
    {
        using var stream = provider.OpenRead();
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    public void Dispose()
    {
        if (_load.IsValueCreated)
        {
            _load.Value.Engine?.Dispose();
        }
        _seal?.Dispose();
        _gate.Dispose();
    }

    private sealed record EngineLoad(PaddleOcrAll? Engine, string? Reason);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "OCR 引擎加载失败，图片与扫描件将整体降级（不执行识别）")]
        public static partial void EngineLoadFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "印章检测模型加载失败，后续 OCR 仅做文本识别")]
        public static partial void SealLoadFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Debug, Message = "OCR 图像印章识别失败，已跳过印章文字补读")]
        public static partial void SealRecognitionFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Debug,
            Message = "OCR 图片解码失败（损坏或格式不受支持），该图片按无文本处理")]
        public static partial void DecodeFailed(ILogger logger, Exception? exception);

        [LoggerMessage(Level = LogLevel.Debug,
            Message = "OCR 图片像素超限（{Width}×{Height}），已缩小至 {TargetWidth}×{TargetHeight} 解码")]
        public static partial void ImageDownscaled(ILogger logger, int width, int height, int targetWidth,
            int targetHeight);
    }
}
