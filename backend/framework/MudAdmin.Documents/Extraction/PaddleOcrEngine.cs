using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Layout;
using MudAdmin.SharedKernel.Options;

using SkiaSharp;

using Sdcb.SimdPaddleOCR;
using Sdcb.SimdPaddleOCR.ModelProvider;
using Sdcb.SimdPaddleOCR.Models.ChineseV6Medium;
using Sdcb.SimdPaddleOCR.Models.ChineseV6Small;
using Sdcb.SimdPaddleOCR.Models.ChineseV6Tiny;
using Sdcb.SimdPaddleOCR.Models.SealDetection;

namespace MudAdmin.Documents.Extraction;

/// <summary>
/// 文档 OCR（SimdPaddleOCR 纯托管推理 + 内置中文模型），实现 <see cref="IDocumentOcrEngine"/>。
/// <para>
/// <b>行框而不是字符框</b>（docs/需求说明-06-AI知识库.md §5.3）：识别行本身就是区域归属、表格填充与首坐标的粒度；
/// 旧链路为拿字符坐标打开 <c>ReturnCtcAlignment</c>，多付一遍 CTC 对齐且精度收益有限。
/// </para>
/// <para>
/// <b>印章不混入正文</b>：印章只经 <see cref="RecognizeSealAsync"/> 产出独立片段，
/// 绝不再追加到整页文本末尾（旧实现的 <c>AppendSealText</c> 会让印章文字跑到页尾、且与正文重复）。
/// </para>
/// <para>
/// <b>执行档位可配</b>（docs/需求说明-06-AI知识库.md §4.2）：<c>Ai:Rag:Ocr:*</c> + 扁平键 <c>OcrModelSize</c>
/// 由 <see cref="DocumentExtractionLimitsFactory.BuildOcrProfile"/> 单点映射进
/// <see cref="OcrExecutionProfile"/>；进程启动后固定，改配置需重启执行端。
/// </para>
/// <para>
/// <b>并发安全</b>：组件的 <see cref="PaddleOcrAll"/> 声明“共享编译模型 + 每次调用池化会话”，
/// 支持并发 <c>Run</c>；本引擎用 <c>SemaphoreSlim(Concurrency)</c> 限流而不全局串行。
/// 推理是同步 P/Invoke，取消/超时只能在排队与推理前后生效。
/// </para>
/// <para>
/// <b>像素守卫</b>（FR-OCR-3）：先用 <see cref="SKCodec"/> 读图片头尺寸，超过
/// <see cref="OcrImageSize.MaxPixels"/> 时按比例缩小解码，杜绝解压炸弹。
/// </para>
/// </summary>
public sealed partial class PaddleOcrEngine : IDocumentOcrEngine, IDisposable
{
    private readonly ILogger<PaddleOcrEngine> _logger;
    private readonly OcrExecutionProfile _profile;
    private readonly Lazy<EngineLoad> _load;
    private readonly Lazy<SealLoad> _seal;
    private readonly SemaphoreSlim _gate;

    public PaddleOcrEngine(IOptions<AiOptions> options, ILogger<PaddleOcrEngine> logger)
    {
        _logger = logger;
        _profile = DocumentExtractionLimitsFactory.BuildOcrProfile(options.Value.Rag);
        _gate = new SemaphoreSlim(Math.Clamp(_profile.Concurrency, 1, 16),
            Math.Clamp(_profile.Concurrency, 1, 16));
        _load = new Lazy<EngineLoad>(() => LoadEngine(_profile, _logger),
            LazyThreadSafetyMode.ExecutionAndPublication);
        // 印章检测只服务盖章文档：懒加载 + 线程安全（Lazy 本身保证只加载一次），失败原因随加载结果返回
        _seal = new Lazy<SealLoad>(() => LoadSeal(_logger),
            LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <inheritdoc />
    public bool IsAvailable => _load.Value.Engine is not null;

    /// <inheritdoc />
    public string? UnavailableReason => _load.Value.Reason;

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
        var sealLoad = _seal.Value;
        if (sealLoad.Detector is null)
        {
            return new OcrRecognitionResult(null, DocumentOcrFailureKind.EngineUnavailable);
        }
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ct.ThrowIfCancellationRequested();
            using var opaque = BitmapOps.ToOpaqueBgra(decoded);
            var lines = new PaddleOcrSealRecognizer(sealLoad.Detector, all.Recognizer)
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

    /// <summary>懒加载入口：失败返回原因并只记录一次告警，调用方整体降级（不伪造识别结果）。</summary>
    private static EngineLoad LoadEngine(OcrExecutionProfile profile, ILogger<PaddleOcrEngine> logger)
    {
        try
        {
            PaddleOcrModelSet set = profile.ModelSize switch
            {
                DocumentOcrModelSize.Tiny => BuildSet(
                    ChineseV6TinyModels.Default.Detection,
                    ChineseV6TinyModels.Default.Classification,
                    ChineseV6TinyModels.Default.Recognition,
                    ChineseV6TinyModels.Default.Dictionary),
                DocumentOcrModelSize.Medium => BuildSet(
                    ChineseV6MediumModels.Default.Detection,
                    ChineseV6MediumModels.Default.Classification,
                    ChineseV6MediumModels.Default.Recognition,
                    ChineseV6MediumModels.Default.Dictionary),
                _ => BuildSet(
                    ChineseV6SmallModels.Default.Detection,
                    ChineseV6SmallModels.Default.Classification,
                    ChineseV6SmallModels.Default.Recognition,
                    ChineseV6SmallModels.Default.Dictionary),
            };
            var engine = new PaddleOcrAll(set, BuildOptions(profile));
            if (logger.IsEnabled(LogLevel.Information))
            {
                var modelSize = profile.ModelSize.ToString();
                var backend = profile.Backend.ToString();
                var concurrency = Math.Clamp(profile.Concurrency, 1, 16);
                Log.EngineLoaded(logger, modelSize, backend, concurrency, profile.DigestKey);
            }
            return new EngineLoad(engine, null, profile);
        }
        catch (Exception exception)
        {
            Log.EngineLoadFailed(logger, exception);
            return new EngineLoad(null, $"OCR 模型加载失败：{exception.Message}", profile);
        }
    }

    /// <summary>
    /// 档位 → 组件选项的唯一映射点（docs/需求说明-06-AI知识库.md §4.2）。
    /// <para>
    /// <c>RecBatchLines</c> 为 0 时<b>不赋值</b>：组件构造会拒绝显式 0，且不设置才走 GPU 自动 16 行批处理。
    /// </para>
    /// </summary>
    private static PaddleOcrOptions BuildOptions(OcrExecutionProfile profile)
    {
        var backend = MapBackend(profile.Backend);
        var recognizer = new PaddleOcrRecognizerOptions { Backend = backend };
        // RecBatchLines 属于 PaddleOcrOptions（而非识别器选项）；显式 0 会被构造拒绝，
        // 因此仅在档位值 > 0 时赋值，否则保持“未显式设置”（GPU 自动 16 行批处理）。
        return profile.RecBatchLines > 0
            ? new PaddleOcrOptions
            {
                LineWorkerCount = profile.LineWorkerCount,
                DetIntraOpThreads = profile.DetIntraOpThreads,
                PreprocessWorkerCount = profile.PreprocessWorkerCount,
                SpaceGapRatio = (float)profile.SpaceGapRatio,
                RecBatchLines = profile.RecBatchLines,
                Detector = BuildDetector(profile, backend),
                Classifier = new PaddleOcrClassifierOptions { Backend = backend },
                Recognizer = recognizer,
            }
            : new PaddleOcrOptions
            {
                LineWorkerCount = profile.LineWorkerCount,
                DetIntraOpThreads = profile.DetIntraOpThreads,
                PreprocessWorkerCount = profile.PreprocessWorkerCount,
                SpaceGapRatio = (float)profile.SpaceGapRatio,
                Detector = BuildDetector(profile, backend),
                Classifier = new PaddleOcrClassifierOptions { Backend = backend },
                Recognizer = recognizer,
            };
    }

    private static PaddleOcrDetectorOptions BuildDetector(OcrExecutionProfile profile, OcrBackend backend)
        => new()
        {
            Backend = backend,
            LimitSideLength = profile.DetLimitSideLength,
            BoxThreshold = (float)profile.DetBoxThreshold,
            UnclipRatio = (float)profile.DetUnclipRatio,
            MaxCandidates = profile.DetMaxCandidates,
        };

    private static OcrBackend MapBackend(OcrBackendKind backend) => backend switch
    {
        OcrBackendKind.Vulkan => OcrBackend.Vulkan,
        OcrBackendKind.Metal => OcrBackend.Metal,
        OcrBackendKind.Auto => OcrBackend.Auto,
        _ => OcrBackend.Cpu,
    };

    private static SealLoad LoadSeal(ILogger<PaddleOcrEngine> logger)
    {
        try
        {
            using var stream = SealDetectionModel.OpenRead();
            return new SealLoad(new PaddleOcrSealDetector(stream), null);
        }
        catch (Exception exception)
        {
            Log.SealLoadFailed(logger, exception);
            return new SealLoad(null, $"印章检测模型加载失败：{exception.Message}");
        }
    }

    private static PaddleOcrModelSet BuildSet(IPaddleOcrModelProvider detector, IPaddleOcrModelProvider? classifier,
        IPaddleOcrModelProvider recognizer, IPaddleOcrModelProvider dictionary)
    {
        ReadOnlyMemory<byte>? classification = classifier is null ? null : ReadAll(classifier);
        return PaddleOcrModelSet.Load(ReadAll(detector), classification, ReadAll(recognizer), ReadAll(dictionary));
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
        if (_seal.IsValueCreated)
        {
            _seal.Value.Detector?.Dispose();
        }
        _gate.Dispose();
    }

    private sealed record EngineLoad(PaddleOcrAll? Engine, string? Reason, OcrExecutionProfile Profile);

    private sealed record SealLoad(PaddleOcrSealDetector? Detector, string? Reason);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information,
            Message = "OCR 引擎已加载：模型={ModelSize} 后端={Backend} 并发={Concurrency} 档位摘要={DigestKey}")]
        public static partial void EngineLoaded(ILogger logger, string modelSize, string backend,
            int concurrency, string digestKey);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "OCR 引擎加载失败，图片与扫描件将整体降级（不执行识别）")]
        public static partial void EngineLoadFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "印章检测模型加载失败，后续 OCR 仅做文本识别")]
        public static partial void SealLoadFailed(ILogger logger, Exception exception);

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
