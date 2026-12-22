using System.Globalization;

namespace MudAdmin.Api.Contracts.Documents;

/// <summary>
/// 文档抽取上限与预算：<see cref="MaxChars"/> 字符硬上限、<see cref="MaxPdfPages"/> 解析页数上限；
/// <see cref="MaxOcrPages"/>/<see cref="OcrBudgetSeconds"/> 约束识别页数与时长，耗尽后剩余页直接不可读而非超时。
/// 全部开关必须进入索引 digest 与抽取缓存键。
/// </summary>
public sealed record DocumentExtractionLimits(int MaxChars, int MaxPdfPages, int MaxBytes = 0,
    int MaxTableRows = 20_000, int MaxOcrPages = 30, int OcrBudgetSeconds = 20, int RenderDpi = 150,
    DocumentOcrModelSize OcrModelSize = DocumentOcrModelSize.Small,
    bool LayoutAnalysisEnabled = true,
    bool OrientationCorrectionEnabled = true,
    bool UnwarpEnabled = false,
    bool SealRecognitionEnabled = true,
    bool RegionDescriptionEnabled = false,
    /// <summary>多模态引用总开关：开启后图形区域裁剪图进媒体引用，并驱动视觉描述产出。</summary>
    bool MediaRefsEnabled = false,
    string? RegionDescribeModel = null,
    int RegionDescribeMaxCount = 20,
    int RegionDescribeBudgetSeconds = 30)
{
    /// <summary>
    /// 实际生效的 OCR 执行档位：由
    /// <see cref="DocumentExtractionLimitsFactory"/> 唯一写入，必须进入缓存键与索引摘要。
    /// </summary>
    public OcrExecutionProfile Ocr { get; init; } = new();

    /// <summary>
    /// 实际生效的版面/表格执行档位（分数阈值、并发、单页表格上限）；同样进入缓存键与索引摘要。
    /// </summary>
    public DocumentLayoutProfile Layout { get; init; } = new();
}

/// <summary>
/// OCR 推理后端（<c>Ai:Rag:Ocr:Backend</c>）：映射到 Sdcb 组件的 <c>OcrBackend</c>。
/// <para>默认 <see cref="Cpu"/>；GPU 需部署压测后显式开启。</para>
/// </summary>
public enum OcrBackendKind
{
    /// <summary>始终使用 CPU 解释器。</summary>
    Cpu = 0,

    /// <summary>macOS/arm64 优先 Metal，其余平台优先 Vulkan；无可用设备时回退 CPU。</summary>
    Auto = 1,

    /// <summary>Vulkan 图执行，无可用设备时回退 CPU。</summary>
    Vulkan = 2,

    /// <summary>Metal 图执行（仅 macOS）；非 mac 平台由配置校验告警。</summary>
    Metal = 3,
}

/// <summary>
/// OCR 执行档位：进程启动后固定的生效值载体。字段变化必须让缓存键与索引摘要失效。
/// </summary>
public sealed record OcrExecutionProfile(
    DocumentOcrModelSize ModelSize = DocumentOcrModelSize.Small,
    OcrBackendKind Backend = OcrBackendKind.Cpu,
    int Concurrency = 2,
    int LineWorkerCount = 0,
    int DetIntraOpThreads = 0,
    int PreprocessWorkerCount = 0,
    int DetLimitSideLength = 960,
    double DetBoxThreshold = 0.45,
    double DetUnclipRatio = 1.6,
    int DetMaxCandidates = 3000,
    int RecBatchLines = 0,
    double SpaceGapRatio = 0,
    int PageTimeoutSeconds = 60,
    double LowConfidenceThreshold = 0.6)
{
    /// <summary>
    /// 稳定序列化串，供缓存键与索引摘要使用；必须实时计算，record <c>with</c> 克隆不复制缓存值。
    /// </summary>
    public string DigestKey => BuildDigest(ModelSize, Backend, Concurrency, LineWorkerCount,
        DetIntraOpThreads, PreprocessWorkerCount, DetLimitSideLength, DetBoxThreshold, DetUnclipRatio,
        DetMaxCandidates, RecBatchLines, SpaceGapRatio, PageTimeoutSeconds, LowConfidenceThreshold);

    private static string BuildDigest(DocumentOcrModelSize modelSize, OcrBackendKind backend, int concurrency,
        int lineWorkerCount, int detIntraOpThreads, int preprocessWorkerCount, int detLimitSideLength,
        double detBoxThreshold, double detUnclipRatio, int detMaxCandidates, int recBatchLines,
        double spaceGapRatio, int pageTimeoutSeconds, double lowConfidenceThreshold)
        => string.Create(CultureInfo.InvariantCulture,
            $"{modelSize}|{backend}|{concurrency}|{lineWorkerCount}|{detIntraOpThreads}|{preprocessWorkerCount}"
            + $"|{detLimitSideLength}|{detBoxThreshold}|{detUnclipRatio}|{detMaxCandidates}|{recBatchLines}"
            + $"|{spaceGapRatio}|{pageTimeoutSeconds}|{lowConfidenceThreshold}");
}

/// <summary>版面/表格执行档位：版面分析器的唯一配置来源，同时进入缓存键与索引摘要。</summary>
public sealed record DocumentLayoutProfile(
    double ScoreThreshold = 0.5,
    int Concurrency = 1,
    int MaxTablesPerPage = 12)
{
    /// <summary>稳定序列化串；实时计算以避免 record <c>with</c> 克隆沿用旧摘要。</summary>
    public string DigestKey =>
        $"{ScoreThreshold.ToString("F2", CultureInfo.InvariantCulture)}|{Concurrency}|{MaxTablesPerPage}";
}

/// <summary>OCR 模型规格：解码同一份识别字典的不同容量档位，默认 Small。</summary>
public enum DocumentOcrModelSize
{
    /// <summary>最小档：内存与延迟最低，密集小字与印章识别质量略差。</summary>
    Tiny = 0,

    /// <summary>默认档。</summary>
    Small = 1,

    /// <summary>增强档：密集小字/印章更稳，内存与延迟更高。</summary>
    Medium = 2,
}
