using System.Globalization;

namespace MudAdmin.Api.Contracts.Documents;

/// <summary>
/// 结构化片段语义：由版面区域类型映射而来，<see cref="DocumentSectionKind.Body"/> 为保守回退。
/// 只服务知识分块与诊断/日志，不进入对外 API 契约。
/// </summary>
public enum DocumentSectionKind
{
    /// <summary>正文（含未知标签的保守回退）。</summary>
    Body = 0,

    /// <summary>标题：<see cref="DocumentSection.Heading"/> 与层级由区域类型与文案推断。</summary>
    Title = 1,

    /// <summary>表格：带 <see cref="DocumentSection.Html"/>（结构可用时）或降级为区域文本。</summary>
    Table = 2,

    /// <summary>图形区域内的文字（无条件保留，不依赖图注配对）。</summary>
    Figure = 3,

    /// <summary>图注（未与图合并时独立成段）。</summary>
    FigureCaption = 4,

    /// <summary>表注（未与表合并时独立成段）。</summary>
    TableCaption = 5,

    /// <summary>公式区域：保留原文，不承诺 LaTeX。</summary>
    Formula = 6,

    /// <summary>竖排文字区域。</summary>
    VerticalText = 7,

    /// <summary>印章：独立成段并去重。</summary>
    Seal = 8,

    /// <summary>脚注。</summary>
    Footnote = 9,

    /// <summary>参考文献。</summary>
    Reference = 10,
}

/// <summary>
/// 文档结构化片段：一个版面区域或一页内容。<see cref="Text"/> 恒为原文精确子串，保证可回链定位。
/// <see cref="Html"/> 仅表格还原产出，不参与坐标契约；坐标为 pt、左上角原点、y 向下，缺失时为 null。
/// 空正文的图形/表格/印章区域仍须产出，此时 <see cref="Text"/> 为空、<see cref="RegionLabel"/> 非空。
/// </summary>
public sealed record DocumentSection(
    string Text,
    string? Heading = null,
    int? HeadingLevel = null,
    int? Page = null,
    string? Html = null,
    double? Top = null,
    double? Left = null,
    DocumentSectionKind Kind = DocumentSectionKind.Body,
    /// <summary>
    /// OCR 行按字符数加权的平均置信度（0..1）；纯文字层页为 <c>null</c>。
    /// 低置信只用于诊断，不影响文本内容。
    /// </summary>
    double? Confidence = null,
    /// <summary>版面区域原始标签（如 <c>image</c>/<c>table</c>/<c>seal</c>）；空正文区域靠它存活到索引侧。</summary>
    string? RegionLabel = null,
    /// <summary>区域语义描述；未产出时为 null。</summary>
    string? SemanticDescription = null);

/// <summary>
/// 抽取诊断：只进日志与索引注记；回答做了多少结构、表格/图形/印章数量、方向校正与降级原因。
/// <see cref="OcrProfileDigest"/> 变化必须让缓存键与索引摘要失效。
/// </summary>
public sealed record DocumentExtractionDiagnostics(
    int PipelineVersion,
    string OcrModel,
    string OcrProfileDigest,
    int StructurePages,
    int TableCount,
    int FigureCount,
    int SealCount,
    int OrientationPages,
    int UnwarpPages,
    double? OcrAverageConfidence,
    int LowConfidenceLines,
    IReadOnlyList<int> LowConfidencePages,
    IReadOnlyList<DocumentPageDiagnostic> PageIssues,
    IReadOnlyList<string> DegradedReasons,
    int DescribedRegionCount = 0,
    int SkippedRegionCount = 0);

/// <summary>
/// 单页异常诊断：只登记异常页。<see cref="TextSource"/> 取 TextLayer/Ocr/EmbeddedImage/None；<see cref="Reason"/> 无异常时 null。
/// </summary>
public sealed record DocumentPageDiagnostic(
    int Page, string TextSource, int ElapsedMs, double? Confidence, string? Reason);

/// <summary>
/// 文本抽取结果：成功时 <see cref="Text"/> 为纯文本（可能已截断）；失败时 <see cref="Error"/> 为面向用户的中文原因。
/// <see cref="Sections"/> 为结构化片段（不可结构化时含单个整体片段）；只要有一页产出文本即成功。
/// 无文字层且本地识别均未产出文本的页码进 <see cref="UnreadablePages"/>。
/// </summary>
public sealed record DocumentTextResult(string Text, bool Truncated, string? Error)
{
    /// <summary>结构化片段（恒非 null；不可结构化时含单个整体片段）。</summary>
    public IReadOnlyList<DocumentSection> Sections { get; init; } = [];

    /// <summary>无文字层且本地识别（位图 OCR / 整页渲染 OCR）均未产出文本的页码（升序）。</summary>
    public IReadOnlyList<int> UnreadablePages { get; init; } = [];

    /// <summary>本次抽取中由 OCR 产出文本的页码（升序）；空表示未使用 OCR 或 OCR 无产出。</summary>
    public IReadOnlyList<int> OcrPages { get; init; } = [];

    /// <summary>本次抽取是否真正执行了 OCR 并产出文本（由 <see cref="OcrPages"/> 推导，只保留单一事实源）。</summary>
    public bool OcrApplied => OcrPages.Count > 0;

    /// <summary>抽取失败时的 OCR 失败分类；成功或与 OCR 无关的失败为 <see cref="DocumentOcrFailureKind.None"/>。</summary>
    public DocumentOcrFailureKind OcrFailureKind { get; init; }

    /// <summary>本次抽取是否至少有一页真正应用了版面结构（模型缺失/未接线时为 false）。</summary>
    public bool LayoutApplied { get; init; }

    /// <summary>抽取诊断；未产出时不填。</summary>
    public DocumentExtractionDiagnostics? Diagnostics { get; init; }

    /// <summary>面向用户的附加提示（如“第 3、5 页未能识别文字”）；无提示时为 null。</summary>
    public string? Note { get; init; }

    /// <summary>是否抽取成功</summary>
    public bool Success => Error is null;

    public static DocumentTextResult Ok(string text, bool truncated = false)
        => new(text, truncated, null) { Sections = [new DocumentSection(text)] };

    public static DocumentTextResult Ok(string text, IReadOnlyList<DocumentSection> sections, bool truncated = false)
        => new(text, truncated, null) { Sections = sections };

    public static DocumentTextResult Fail(string error)
        => new(string.Empty, false, error);
}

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

/// <summary>
/// 表格结构快照：在契约层与 Documents 适配器之间传递，不引用 Sdcb 类型。
/// <see cref="Tokens"/> 含 html/body/table 包裹与 colspan/rowspan；<see cref="Cells"/> 与 td 一一对应。
/// </summary>
public sealed record DocumentTableStructure(
    IReadOnlyList<string> Tokens,
    IReadOnlyList<DocumentTableCellBox> Cells,
    int ImageWidth,
    int ImageHeight)
{
    /// <summary>裁剪起点在页面位图像素中的坐标（左上原点）。</summary>
    public required int CropX { get; init; }

    /// <summary>裁剪起点在页面位图像素中的坐标（左上原点）。</summary>
    public required int CropY { get; init; }
}

/// <summary>单元格包围盒：表格裁剪图像素坐标（左上原点、y 向下）。</summary>
public sealed record DocumentTableCellBox(double Left, double Top, double Right, double Bottom);

/// <summary>
/// 文档文本抽取端口：按后缀选择实现，只依赖契约。<see cref="DocumentExtractionLimits.MaxBytes"/> 大于 0 时在同步解析前拒绝超限文件。
/// </summary>
public interface IDocumentTextExtractor
{
    /// <summary>支持的扩展名（含点号、小写）；上传预校验与解析器共用同一集合。</summary>
    IReadOnlyCollection<string> SupportedExtensions { get; }

    /// <summary>解析文件内容为纯文本；不支持的类型/解析失败返回失败结果而不抛异常</summary>
    Task<DocumentTextResult> ExtractAsync(ReadOnlyMemory<byte> content, string fileName, CancellationToken ct = default);

    Task<DocumentTextResult> ExtractAsync(ReadOnlyMemory<byte> content, string fileName,
        DocumentExtractionLimits limits, CancellationToken ct = default);
}

/// <summary>OCR 失败分类：让消费方按原因给出可操作文案，而不是混成一句。</summary>
public enum DocumentOcrFailureKind
{
    /// <summary>非 OCR 原因（成功、格式不支持、与识别无关的解析失败）。</summary>
    None = 0,

    /// <summary>本地 OCR 引擎不可用（模型资产缺失/加载失败），<b>不应消费任何预算</b>。</summary>
    EngineUnavailable = 1,

    /// <summary>OCR 页数或时长预算耗尽，仍有页面未处理。</summary>
    BudgetExhausted = 2,

    /// <summary>OCR 已执行但没有产出文本（图片质量/扫描内容不含文字）。</summary>
    NoTextFound = 3,

    /// <summary>图片格式暂不支持（旧版 TIFF 等解码器缺失）。</summary>
    Unsupported = 4,

    /// <summary>图片/位图无法解码（损坏、加密或像素规模超出安全上限）。</summary>
    Corrupted = 5,

    /// <summary>单页处理超过 <see cref="OcrExecutionProfile.PageTimeoutSeconds"/> 未完成（协作式超时，阶段间生效）。</summary>
    PageTimeout = 6,
}

/// <summary>
/// OCR 文本行框：归一化到图片宽高、左上角原点。区域归属、单元格填充与阅读顺序的唯一坐标来源。
/// </summary>
public sealed record OcrTextLine(string Text, double Left, double Top, double Right, double Bottom, double Score);

/// <summary>单张图片的识别结果；<see cref="Text"/> 非空即成功，否则由 <see cref="FailureKind"/> 说明原因。</summary>
public sealed record OcrRecognitionResult(string? Text, DocumentOcrFailureKind FailureKind = DocumentOcrFailureKind.None,
    IReadOnlyList<OcrTextLine>? Lines = null);

/// <summary>
/// 本地 OCR 引擎端口：解码与推理失败一律以 <see cref="OcrRecognitionResult.FailureKind"/> 返回，仅取消向上抛。
/// </summary>
public interface IDocumentOcrEngine
{
    /// <summary>引擎是否可用；false 时调用方不得尝试 OCR，也不得消费预算。</summary>
    bool IsAvailable { get; }

    /// <summary>不可用原因（已加载成功时为 null），供日志与诊断。</summary>
    string? UnavailableReason { get; }

    /// <summary>识别图片字节中的文字（整页文本 + 行框）。</summary>
    Task<OcrRecognitionResult> RecognizeAsync(ReadOnlyMemory<byte> imageBytes, CancellationToken ct = default);

    /// <summary>
    /// 识别印章图片中的文字（弧形排布）：结果只经此方法产出，<b>绝不追加到</b>
    /// <see cref="RecognizeAsync"/> 的文本末尾。
    /// </summary>
    Task<OcrRecognitionResult> RecognizeSealAsync(ReadOnlyMemory<byte> imageBytes, CancellationToken ct = default);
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

/// <summary>
/// OCR 模型规格解析入口：附件与索引路径共用，非法值不吞掉（由 ConfigConsistencyValidator 在启动期拒绝），无法识别即抛。
/// </summary>
public static class DocumentOcrModelSizeParser
{
    /// <summary>默认规格：Small（成本与质量折中）。</summary>
    public const string Default = "Small";

    /// <summary>严格解析；<paramref name="value"/> 为空时取默认。</summary>
    /// <exception cref="ArgumentOutOfRangeException">取值不在 Tiny/Small/Medium 内。</exception>
    public static DocumentOcrModelSize Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return DocumentOcrModelSize.Small;
        }
        return Enum.TryParse<DocumentOcrModelSize>(value.Trim(), ignoreCase: true, out var size)
               && Enum.IsDefined(size)
            ? size
            : throw new ArgumentOutOfRangeException(nameof(value), value,
                "OcrModelSize 只能是 Tiny / Small / Medium");
    }

    /// <summary>宽松判定（配置校验用）：能否解析为合法规格。</summary>
    public static bool IsValid(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }
        return Enum.TryParse<DocumentOcrModelSize>(value.Trim(), ignoreCase: true, out var size)
               && Enum.IsDefined(size);
    }
}

/// <summary>抽取流水线版本：抽取语义变化时递增，并进入索引 digest 与缓存键。</summary>
public static class DocumentExtractionPipeline
{
    /// <summary>第 2 版：统一页面结构流水线（区域级 section、版面覆盖所有页、行框 OCR）。</summary>
    public const int Version2 = 2;

    /// <summary>第 3 版：并发页面流水线 + 分级预算 + 置信度诊断；图形/表格/印章区域必产出。</summary>
    public const int Version = 3;
}
