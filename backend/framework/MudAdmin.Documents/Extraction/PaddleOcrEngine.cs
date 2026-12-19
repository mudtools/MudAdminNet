using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Layout;
using MudAdmin.SharedKernel.Options;

using SkiaSharp;

using Sdcb.SimdPaddleOCR;

namespace MudAdmin.Documents.Extraction;

/// <summary>
/// 文档 OCR（SimdPaddleOCR 纯托管推理 + 内置中文模型），实现 <see cref="IDocumentOcrEngine"/>。
/// 识别行即区域归属/表格填充/首坐标粒度（行框而非字符框），不再做 CTC 对齐；印章只经 <see cref="RecognizeSealAsync"/> 产出独立片段，不混入整页文本。
/// 执行档位 <c>Ai:Rag:Ocr:*</c> + 扁平键 <c>OcrModelSize</c> 由 <see cref="DocumentExtractionLimitsFactory.BuildOcrProfile"/> 映射进
/// <see cref="OcrExecutionProfile"/>，进程启动后固定（改配置需重启执行端）；模型生命周期见 <see cref="OcrModelRegistry"/>。
/// 并发用 <c>SemaphoreSlim(Concurrency)</c> 限流而非全局串行；推理是同步 P/Invoke，取消/超时只在排队与推理前后生效。
/// 像素守卫（FR-OCR-3）：先用 <see cref="SKCodec"/> 读图片头尺寸，超过 <see cref="OcrImageSize.MaxPixels"/> 按比例缩小解码，杜绝解压炸弹。
/// </summary>
public sealed partial class PaddleOcrEngine : IDocumentOcrEngine, IDisposable
{
    private readonly ILogger<PaddleOcrEngine> _logger;
    private readonly OcrExecutionProfile _profile;
    private readonly OcrModelRegistry _models;
    private readonly SemaphoreSlim _gate;

    public PaddleOcrEngine(IOptions<AiOptions> options, ILogger<PaddleOcrEngine> logger)
    {
        _logger = logger;
        _profile = DocumentExtractionLimitsFactory.BuildOcrProfile(options.Value.Rag);
        _models = new OcrModelRegistry(_profile, logger);
        _gate = new SemaphoreSlim(Math.Clamp(_profile.Concurrency, 1, 16),
            Math.Clamp(_profile.Concurrency, 1, 16));
    }

    /// <inheritdoc />
    public bool IsAvailable => _models.IsAvailable;

    /// <inheritdoc />
    public string? UnavailableReason => _models.UnavailableReason;

    /// <summary>生效档位（供抽取器写诊断与日志，避免两处各读一次配置）。</summary>
    public OcrExecutionProfile Profile => _profile;

    /// <inheritdoc />
    public Task<OcrRecognitionResult> RecognizeAsync(ReadOnlyMemory<byte> imageBytes,
        CancellationToken ct = default)
        => RecognizeCoreAsync(imageBytes, seal: false, ct);

    /// <inheritdoc />
    public Task<OcrRecognitionResult> RecognizeSealAsync(ReadOnlyMemory<byte> imageBytes,
        CancellationToken ct = default)
        => RecognizeCoreAsync(imageBytes, seal: true, ct);

    private async Task<OcrRecognitionResult> RecognizeCoreAsync(ReadOnlyMemory<byte> imageBytes, bool seal,
        CancellationToken ct)
    {
        if (_models.Engine is not { } engine)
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

            using var bitmap = BitmapOps.Decode(codec, width, height);
            if (bitmap is null)
            {
                Log.DecodeFailed(_logger, null);
                return new OcrRecognitionResult(null, DocumentOcrFailureKind.Corrupted);
            }

            return seal
                ? await RecognizeSealCoreAsync(engine, bitmap, ct).ConfigureAwait(false)
                : await RecognizeTextCoreAsync(engine, bitmap, ct).ConfigureAwait(false);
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

    /// <summary>整页文本识别：返回文本 + 归一化行框（左上原点、y 向下）。</summary>
    private async Task<OcrRecognitionResult> RecognizeTextCoreAsync(PaddleOcrAll all, SKBitmap decoded,
        CancellationToken ct)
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
                var result = all.Run(target.GetPixelSpan(), target.Width, target.Height,
                    sourceStride: target.RowBytes, format: ImagePixelFormat.Bgra32);
                ct.ThrowIfCancellationRequested();
                var lines = ExtractLines(result, target.Width, target.Height);
                return string.IsNullOrWhiteSpace(result.Text)
                    ? new OcrRecognitionResult(null, DocumentOcrFailureKind.NoTextFound)
                    : new OcrRecognitionResult(result.Text, DocumentOcrFailureKind.None, lines);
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
    /// 印章识别（调用方须持有 <see cref="_gate"/>）：只返回印章文字，不触碰整页文本；
    /// 模型不可用/识别失败时返回空结果，绝不影响主识别。
    /// </summary>
    private async Task<OcrRecognitionResult> RecognizeSealCoreAsync(PaddleOcrAll all, SKBitmap decoded,
        CancellationToken ct)
    {
        if (_models.SealDetector is not { } detector)
        {
            return new OcrRecognitionResult(null, DocumentOcrFailureKind.EngineUnavailable);
        }
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ct.ThrowIfCancellationRequested();
            using var opaque = BitmapOps.ToOpaqueBgra(decoded);
            var lines = new PaddleOcrSealRecognizer(detector, all.Recognizer)
                .Run(opaque.GetPixelSpan(), opaque.Width, opaque.Height,
                    opaque.RowBytes, ImagePixelFormat.Bgra32);
            var values = new List<string>(lines.Length);
            foreach (var line in lines)
            {
                var value = line.Text?.Trim();
                if (!string.IsNullOrEmpty(value) && !values.Contains(value))
                {
                    values.Add(value);
                }
            }
            return values.Count == 0
                ? new OcrRecognitionResult(null, DocumentOcrFailureKind.NoTextFound)
                : new OcrRecognitionResult(string.Join('\n', values), DocumentOcrFailureKind.None);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            Log.SealRecognitionFailed(_logger, exception);
            return new OcrRecognitionResult(null, DocumentOcrFailureKind.NoTextFound);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>把识别行归一化为 <see cref="OcrTextLine"/>（跳过空行）；置信度取组件 <c>RecognitionScore</c>。</summary>
    private static List<OcrTextLine> ExtractLines(PaddleOcrResult result, int width, int height)
    {
        var lines = new List<OcrTextLine>(result.Lines.Length);
        if (width <= 0 || height <= 0)
        {
            return lines;
        }
        foreach (var line in result.Lines)
        {
            // 行框直接取库内的四边形包围盒；不再要求 CTC 字符对齐
            var box = PaddleOcrTableText.From(line);
            var text = box.Text?.Trim();
            if (string.IsNullOrEmpty(text))
            {
                continue;
            }
            lines.Add(new OcrTextLine(text,
                Math.Clamp(box.X1 / width, 0, 1), Math.Clamp(box.Y1 / height, 0, 1),
                Math.Clamp(box.X2 / width, 0, 1), Math.Clamp(box.Y2 / height, 0, 1),
                Math.Clamp(line.RecognitionScore, 0, 1)));
        }
        return lines;
    }

    public void Dispose()
    {
        _models.Dispose();
        _gate.Dispose();
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "OCR 图像印章识别失败，已跳过印章识别")]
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
