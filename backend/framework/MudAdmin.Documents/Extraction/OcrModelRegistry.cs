using Microsoft.Extensions.Logging;

using Sdcb.SimdPaddleOCR;
using Sdcb.SimdPaddleOCR.ModelProvider;
using Sdcb.SimdPaddleOCR.Models.ChineseV6Medium;
using Sdcb.SimdPaddleOCR.Models.ChineseV6Small;
using Sdcb.SimdPaddleOCR.Models.ChineseV6Tiny;
using Sdcb.SimdPaddleOCR.Models.SealDetection;

using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Documents.Extraction;

/// <summary>
/// OCR 模型注册表：进程级单例持有整页引擎与印章检测器，懒加载、失败记原因、幂等释放。
/// <para>把「模型生命周期」从推理编排中剥离，档位到组件选项的映射只此一处。</para>
/// </summary>
internal sealed partial class OcrModelRegistry : IDisposable
{
    private readonly ILogger _logger;
    private readonly OcrExecutionProfile _profile;
    private readonly Lazy<EngineLoad> _load;
    private readonly Lazy<SealLoad> _seal;

    public OcrModelRegistry(OcrExecutionProfile profile, ILogger logger)
    {
        _logger = logger;
        _profile = profile;
        _load = new Lazy<EngineLoad>(() => LoadEngine(profile, logger),
            LazyThreadSafetyMode.ExecutionAndPublication);
        // 印章检测只服务盖章文档：懒加载 + 线程安全（Lazy 本身保证只加载一次），失败原因随加载结果返回
        _seal = new Lazy<SealLoad>(() => LoadSeal(logger),
            LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>整页引擎不可用时调用方整体降级（不伪造识别结果）。</summary>
    public bool IsAvailable => _load.Value.Engine is not null;

    /// <summary>引擎不可用原因（模型加载失败时非空）。</summary>
    public string? UnavailableReason => _load.Value.Reason;

    /// <summary>生效档位，供抽取器写诊断与日志。</summary>
    public OcrExecutionProfile Profile => _profile;

    /// <summary>整页识别引擎；未加载成功时为 null。</summary>
    public PaddleOcrAll? Engine => _load.Value.Engine;

    /// <summary>印章检测器；未加载成功时为 null。</summary>
    public PaddleOcrSealDetector? SealDetector => _seal.Value.Detector;

    /// <summary>懒加载入口：失败返回原因并只记录一次告警。</summary>
    private static EngineLoad LoadEngine(OcrExecutionProfile profile, ILogger logger)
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

    private static SealLoad LoadSeal(ILogger logger)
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

    /// <summary>
    /// 档位 → 组件选项的唯一映射点。
    /// <para>
    /// <c>RecBatchLines</c> 为 0 时<b>不赋值</b>：显式 0 会被组件拒绝，且只有未设置才对 GPU 后端启用自动 16 行批处理。
    /// 该属性是 init-only，无法构造后再补写，因此条件只能落在初始化器上。
    /// </para>
    /// </summary>
    internal static PaddleOcrOptions BuildOptions(OcrExecutionProfile profile)
    {
        var backend = MapBackend(profile.Backend);
        var detector = BuildDetector(profile, backend);
        var classifier = new PaddleOcrClassifierOptions { Backend = backend };
        var recognizer = new PaddleOcrRecognizerOptions { Backend = backend };
        return profile.RecBatchLines > 0
            ? new PaddleOcrOptions
            {
                LineWorkerCount = profile.LineWorkerCount,
                DetIntraOpThreads = profile.DetIntraOpThreads,
                PreprocessWorkerCount = profile.PreprocessWorkerCount,
                SpaceGapRatio = (float)profile.SpaceGapRatio,
                Detector = detector,
                Classifier = classifier,
                Recognizer = recognizer,
                RecBatchLines = profile.RecBatchLines,
            }
            : new PaddleOcrOptions
            {
                LineWorkerCount = profile.LineWorkerCount,
                DetIntraOpThreads = profile.DetIntraOpThreads,
                PreprocessWorkerCount = profile.PreprocessWorkerCount,
                SpaceGapRatio = (float)profile.SpaceGapRatio,
                Detector = detector,
                Classifier = classifier,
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
    }
}
