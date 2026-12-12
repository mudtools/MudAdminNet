using System.Globalization;

namespace MudAdmin.Api.Contracts.Documents;

/// <summary>
/// 结构化片段语义（docs/需求说明-06-AI知识库.md 文档OCR能力缺陷修复与能力完善方案 §6.1）：
/// 由版面区域类型映射而来，<see cref="DocumentSectionKind.Body"/> 是保守回退。
/// <para>
/// 消费者只在两处使用它：知识分块（<c>Title</c> 只入标题栈、不成块）与诊断/日志；
/// 不进入任何对外 API 契约。
/// </para>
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
/// 文档结构化片段（结构化解析产物）：一个版面区域、或一页内容。
/// <para>
/// <see cref="Text"/> 是**原文的精确子串**（含标题行本身），保证可回链定位；
/// <see cref="Heading"/>/<see cref="HeadingLevel"/>/<see cref="Page"/> 为结构元数据。
/// 缺省（无标题/无分页）时为 null。结构化分块（Hierarchical）据此按标题树成块。
/// </para>
/// <para>
/// <see cref="Html"/> 为可选的结构化 HTML 形态（当前仅表格还原产出，
/// 如 <c>&lt;table&gt;&lt;caption&gt;…&lt;/caption&gt;&lt;tr&gt;&lt;td colspan rowspan&gt;…</c>）；
/// 不参与坐标契约（仅 <see cref="Text"/> 参与）。
/// </para>
/// <para>
/// <see cref="Top"/>/<see cref="Left"/> 为片段起始字符的页内坐标（pt，左上角原点、y 向下，
/// 坐标系见 <see cref="DocumentPageImage.PageWidth"/>）；无法给出位置时为 null。
/// </para>
/// <para>
/// <see cref="Kind"/> 为区域语义，只服务分块与诊断（docs/需求说明-06-AI知识库.md §5.9）。
/// </para>
/// <para>
/// <b>空正文的区域片段</b>（docs/需求说明-06-AI知识库.md §4.1）：图形/表格/印章区域即使没有可识别文字也必须产出，
/// 否则索引侧永远拿不到该区域。此时 <see cref="Text"/> 为空、<see cref="RegionLabel"/> 非空，
/// 索引侧据此构造“语义占位块”（无描述时也不得把整段文字静默丢弃）。
/// </para>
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
    /// OCR 行按字符数加权的平均置信度（0..1）；纯文字层页为 <c>null</c>（docs/需求说明-06-AI知识库.md §4.4）。
    /// 低置信只用于诊断，不影响文本内容。
    /// </summary>
    double? Confidence = null,
    /// <summary>版面区域原始标签（如 <c>image</c>/<c>table</c>/<c>seal</c>）；空正文区域靠它存活到索引侧。</summary>
    string? RegionLabel = null,
    /// <summary>区域语义描述（视觉模型产出，迭代 F 启用）；未产出时为 null。</summary>
    string? SemanticDescription = null);

/// <summary>
/// 抽取诊断（docs/需求说明-06-AI知识库.md §5.10）：只进日志与索引注记，不新增数据库列。
/// <para>字段回答“几页做了结构、几张表、方向校正了几页、模型是什么、为什么降级”。</para>
/// </summary>
/// <param name="PipelineVersion">抽取流水线版本（见 <see cref="DocumentExtractionPipeline.Version"/>）。</param>
/// <param name="OcrModel">本次生效的 OCR 模型规格。</param>
/// <param name="StructurePages">真正拿到版面结构的页数。</param>
/// <param name="TableCount">产出表格结构的数量。</param>
/// <param name="FigureCount">图形区域数量。</param>
/// <param name="SealCount">印章区域数量。</param>
/// <param name="OrientationPages">做过方向校正的页数。</param>
/// <param name="UnwarpPages">做过展平的页数。</param>
/// <param name="OcrProfileDigest">本次生效的 <see cref="OcrExecutionProfile.DigestKey"/>；换档必须让缓存/索引摘要失效。</param>
/// <param name="OcrAverageConfidence">全篇 OCR 行按字符数加权平均置信度；无 OCR 产出时为 null。</param>
/// <param name="LowConfidenceLines">低于 <see cref="OcrExecutionProfile.LowConfidenceThreshold"/> 的行数。</param>
/// <param name="LowConfidencePages">页均置信度低于阈值的页码（升序，最多 50 个）。</param>
/// <param name="PageIssues">仅异常页明细（最多 100 条）。</param>
/// <param name="DegradedReasons">降级原因（模型缺失/推理失败/预算跳过等，已去重）。</param>
/// <param name="DescribedRegionCount">产出了语义描述的区域数（docs/需求说明-06-AI知识库.md §4.1）。</param>
/// <param name="SkippedRegionCount">因无文字且无描述而被跳过的区域数；恒等于 0 时说明空区域已全部存活。</param>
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
/// 单页异常诊断（docs/需求说明-06-AI知识库.md §4.4）：只登记“有异常的页”，不存全量页明细。
/// </summary>
/// <param name="Page">页码（从 1 起）。</param>
/// <param name="TextSource">文本来源：<c>TextLayer</c> / <c>Ocr</c> / <c>EmbeddedImage</c> / <c>None</c>。</param>
/// <param name="ElapsedMs">该页处理耗时（毫秒）。</param>
/// <param name="Confidence">该页 OCR 平均置信度；无 OCR 产出时为 null。</param>
/// <param name="Reason">降级/异常原因；无异常时为 null。</param>
public sealed record DocumentPageDiagnostic(
    int Page, string TextSource, int ElapsedMs, double? Confidence, string? Reason);

/// <summary>
/// 文本抽取结果（docs/需求说明-05-AI.md、docs/需求说明-06-AI知识库.md §5.10）：
/// 成功时 <see cref="Text"/> 为纯文本（可能已截断，<see cref="Truncated"/> 标记）；
/// 失败时 <see cref="Error"/> 为面向用户的中文原因，调用方直接透出。
/// <para>
/// <see cref="Sections"/> 为结构化解析结果（md 按标题、pdf 按版面区域、docx 按标题样式）；
/// 无法结构化时为单个整体片段。知识索引可用其做标题感知分块；对话附件仍只用 <see cref="Text"/>。
/// </para>
/// <para>
/// <b>不做整篇否决</b>：只要有一页产出文本即成功；无文字层且本地识别均未产出文本的页码进
/// <see cref="UnreadablePages"/>，由消费方决定是补充视觉识别还是提示用户。
/// </para>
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

    /// <summary>抽取诊断（docs/需求说明-06-AI知识库.md §5.10）；未产出时不填。</summary>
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
/// 文档抽取上限与预算（docs/需求说明-06-AI知识库.md §6.6）：
/// <see cref="MaxChars"/> 为字符硬上限；<see cref="MaxPdfPages"/> 为解析页数上限；
/// <see cref="MaxOcrPages"/> 与 <see cref="OcrBudgetSeconds"/> 约束“需要识别的页”的页数、时长预算
/// （版面/表结构/印章推理与 OCR 共用同一时间窗；预算耗尽后剩余页直接进入不可读，不抛超时异常）；
/// 其余为抽取语义开关，必须进入索引 digest 与抽取缓存键。
/// </summary>
/// <param name="MaxChars">抽取字符上限</param>
/// <param name="MaxPdfPages">PDF/PPT 最多解析页数</param>
/// <param name="MaxBytes">单文件字节上限；0 表示不限制（由调用方另行校验）</param>
/// <param name="MaxTableRows">表格行数上限</param>
/// <param name="MaxOcrPages">单文件识别页数上限（扫描页/转曲页合计）；0 表示不做识别</param>
/// <param name="OcrBudgetSeconds">识别时长预算（秒，含版面/表结构/印章推理）；0 表示不做识别</param>
/// <param name="RenderDpi">整页渲染分辨率（DPI）；整页位图覆盖 ≥80% 时按原生分辨率抬高（上限 300）</param>
/// <param name="OcrModelSize">OCR 模型规格</param>
/// <param name="LayoutAnalysisEnabled">是否做版面结构分析（关闭后仍有方向校正与 OCR）</param>
/// <param name="OrientationCorrectionEnabled">是否对需要识别的页做方向校正</param>
/// <param name="UnwarpEnabled">是否对需要识别的页做文档展平（UVDoc）</param>
/// <param name="SealRecognitionEnabled">是否做印章识别（关闭后印章区域按正文处理）</param>
/// <param name="RegionDescriptionEnabled">是否对图形/表格/印章区域调用视觉模型生成语义描述（BUG-01；部署决策项，默认关）</param>
/// <param name="RegionDescribeModel">区域描述模型键；null/空 = 取全局默认支持视觉的聊天模型</param>
/// <param name="RegionDescribeMaxCount">单文件最多描述的区域数，超出部分跳过并记降级原因</param>
/// <param name="RegionDescribeBudgetSeconds">单文件区域描述时长预算（秒），超出后跳过剩余区域</param>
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
    /// 实际生效的 OCR 执行档位（docs/需求说明-06-AI知识库.md §4.2）：由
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
/// <para>默认 <see cref="Cpu"/>；GPU 需部署压测后显式开启（docs/需求说明-06-AI知识库.md §4.2）。</para>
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
/// OCR 执行档位（docs/需求说明-06-AI知识库.md §4.2）：进程启动后固定的生效值载体。
/// <para>
/// 映射到 <c>PaddleOcrOptions</c> 的唯一出口是 <c>PaddleOcrEngine.LoadEngine</c>；
/// <b>任一字段变化都必须让缓存键与索引摘要失效</b>（见 <see cref="DigestKey"/>）。
/// </para>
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
    /// 稳定序列化串（含 ModelSize 与全部旋钮）：供缓存键与索引摘要使用；任何字段变化即变。
    /// <para>
    /// 必须每次访问实时计算：record <c>with</c> 克隆只复制自动属性字段，
    /// 若缓存成 get-only 属性，“改了并发但摘要没变”会在档位派生场景下静默发生。
    /// </para>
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

/// <summary>
/// 版面/表格执行档位（docs/需求说明-06-AI知识库.md §4.2）：版面分析器的唯一配置来源，
/// 同时进入抽取缓存键与索引摘要。
/// </summary>
public sealed record DocumentLayoutProfile(
    double ScoreThreshold = 0.5,
    int Concurrency = 1,
    int MaxTablesPerPage = 12)
{
    /// <summary>
    /// 稳定序列化串；任一字段变化即变。实时计算以避免 record <c>with</c> 克隆沿用旧摘要。
    /// </summary>
    public string DigestKey =>
        $"{ScoreThreshold.ToString("F2", CultureInfo.InvariantCulture)}|{Concurrency}|{MaxTablesPerPage}";
}

/// <summary>
/// 表格结构快照（中性契约，docs/需求说明-06-AI知识库.md §4.5）：在 <c>Api.Contracts</c> 与 Documents 适配器之间传递，
/// <b>不引用 Sdcb 类型</b>；由官方 <c>PaddleOcrTableRecognition.Merge</c> 消费前在此重建组件结构。
/// </summary>
/// <param name="Tokens">结构 token（含 &lt;html&gt;&lt;body&gt;&lt;table&gt; 包裹与 colspan/rowspan）。</param>
/// <param name="Cells">单元格框（与 token 中的 td 一一对应），裁剪图像素坐标。</param>
/// <param name="ImageWidth">裁剪图像宽。</param>
/// <param name="ImageHeight">裁剪图像高。</param>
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
/// 文档文本抽取端口（对话附件与知识索引用）：按文件名后缀选择实现，只依赖契约。
/// 实现见 <c>MudAdmin.Documents.Extraction.DocumentTextExtractor</c>。
/// <para>
/// <see cref="DocumentExtractionLimits.MaxBytes"/> 为 0 表示不限制（附件/索引侧由加载器自行校验体积）；
/// 传入大于 0 时在<b>进入同步解析之前</b>直接拒绝超限文件，避免 NPOI/PdfPig 白跑一趟。
/// </para>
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

/// <summary>
/// OCR 失败分类（docs/需求说明-06-AI知识库.md FR-OCR-4）：
/// 让每个消费方按原因给出可操作文案，而不是把“引擎不可用/预算耗尽/确实没字”混成一句。
/// </summary>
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
/// OCR 文本行框（归一化到图片宽高，左上角原点、y 向下）。
/// <para>
/// 行框是区域归属、表格单元格填充、section 首坐标与阅读顺序的唯一坐标来源；
/// 不再传递字符框：CTC 字符对齐的额外开销与其精度收益不成正比（docs/需求说明-06-AI知识库.md §5.3）。
/// </para>
/// </summary>
public sealed record OcrTextLine(string Text, double Left, double Top, double Right, double Bottom, double Score);

/// <summary>单张图片的识别结果；<see cref="Text"/> 非空即成功，否则由 <see cref="FailureKind"/> 说明原因。</summary>
public sealed record OcrRecognitionResult(string? Text, DocumentOcrFailureKind FailureKind = DocumentOcrFailureKind.None,
    IReadOnlyList<OcrTextLine>? Lines = null);

/// <summary>
/// 本地 OCR 引擎端口（实现见 <c>MudAdmin.Documents.Extraction.PaddleOcrEngine</c>）：
/// 抽取链路只依赖本契约，测试可用假引擎驱动识别阶梯。
/// <para>解码与推理失败一律以 <see cref="OcrRecognitionResult.FailureKind"/> 返回，不抛业务异常；仅取消向上抛。</para>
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
    /// <see cref="RecognizeAsync"/> 的文本末尾（docs/需求说明-06-AI知识库.md §5.6）。
    /// </summary>
    Task<OcrRecognitionResult> RecognizeSealAsync(ReadOnlyMemory<byte> imageBytes, CancellationToken ct = default);
}

/// <summary>
/// OCR 模型规格（<c>Ai:Rag:OcrModelSize</c>）：解码同一份识别字典的不同容量档位。
/// 默认 <see cref="Small"/>（成本与质量折中）；密集小字/印章密集的部署可升到 <see cref="Medium"/>。
/// </summary>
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
/// OCR 模型规格解析的唯一入口（docs/需求说明-06-AI知识库.md §7.1）：
/// 附件路径与索引路径都必须经它把配置字符串转成枚举，避免两处默认值漂移。
/// 非法值不在此吞掉（回退默认会让“配置写错”变成静默降级），由
/// <c>ConfigConsistencyValidator</c> 在启动期拒绝；此处只做大小写无关匹配，无法识别即抛。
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

/// <summary>
/// 抽取流水线版本（docs/需求说明-06-AI知识库.md §6.6）：模型接线、阅读顺序、分段粒度等**抽取语义**变化时递增。
/// <para>版本进入索引 digest 与抽取缓存键；不递增会让“升级抽取语义后重建索引”静默复用旧分段。</para>
/// </summary>
public static class DocumentExtractionPipeline
{
    /// <summary>第 2 版：统一页面结构流水线（区域级 section、版面覆盖所有页、行框 OCR）。</summary>
    public const int Version2 = 2;

    /// <summary>
    /// 第 3 版：并发页面流水线 + 分级预算 + 置信度诊断 + 官方表格 Merge，
    /// 并保证图形/表格/印章区域<b>必产出</b>（无文字时保留 RegionLabel）与区域语义描述通道
    /// （docs/需求说明-06-AI知识库.md §4.1、§6）。
    /// <para>旧版本会静默丢弃纯图形区域，导致整页插图在索引中不存在——这是内容缺失而非性能问题。</para>
    /// </summary>
    public const int Version = 3;
}
