namespace MudAdmin.Api.Contracts.Documents;

/// <summary>
/// 文档结构化片段（结构化解析产物）：一个标题下的正文、或一页内容。
/// <para>
/// <see cref="Text"/> 是**原文的精确子串**（含标题行本身），保证可回链定位；
/// <see cref="Heading"/>/<see cref="HeadingLevel"/>/<see cref="Page"/> 为结构元数据。
/// 缺省（无标题/无分页）时为 null。结构化分块（Hierarchical）据此按标题树成块。
/// </para>
/// <para>
/// <see cref="Html"/> 为可选的结构化 HTML 形态（当前仅 PDF 表格还原产出，
/// 如 <c>&lt;table&gt;&lt;caption&gt;…&lt;/caption&gt;&lt;tr&gt;&lt;td colspan rowspan&gt;…</c>）；
/// 不参与坐标契约（仅 <see cref="Text"/> 参与）。
/// </para>
/// <para>
/// <see cref="Top"/>/<see cref="Left"/> 为片段起始字符的页内坐标（pt，左上角原点、y 向下）；
/// 版面重排/OCR 无法给出位置时为 null，为原文页内高亮铺路（docs/PRD/PRD-20 §4.3.5）。
/// </para>
/// </summary>
public sealed record DocumentSection(
    string Text,
    string? Heading = null,
    int? HeadingLevel = null,
    int? Page = null,
    string? Html = null,
    double? Top = null,
    double? Left = null);

/// <summary>
/// 文本抽取结果（docs/需求说明-05-AI.md、docs/PRD/PRD-13-扫描件与转曲PDF识别能力完善-v1.0.md §4.4）：
/// 成功时 <see cref="Text"/> 为纯文本（可能已截断，<see cref="Truncated"/> 标记）；
/// 失败时 <see cref="Error"/> 为面向用户的中文原因，调用方直接透出。
/// <para>
/// <see cref="Sections"/> 为结构化解析结果（md 按标题、pdf 按页、docx 按标题样式）；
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

    /// <summary>无文字层且本地识别（内嵌位图 OCR / 整页渲染 OCR）均未产出文本的页码（升序）。</summary>
    public IReadOnlyList<int> UnreadablePages { get; init; } = [];

    /// <summary>本次抽取中由 OCR 产出文本的页码（升序）；空表示未使用 OCR 或 OCR 无产出。</summary>
    public IReadOnlyList<int> OcrPages { get; init; } = [];

    /// <summary>本次抽取是否真正执行了 OCR 并产出文本（由 <see cref="OcrPages"/> 推导，只保留单一事实源）。</summary>
    public bool OcrApplied => OcrPages.Count > 0;

    /// <summary>抽取失败时的 OCR 失败分类；成功或与 OCR 无关的失败为 <see cref="DocumentOcrFailureKind.None"/>。</summary>
    public DocumentOcrFailureKind OcrFailureKind { get; init; }

    /// <summary>本次抽取是否真正应用了 PDF 版面阅读顺序重排；false 表示按原文绘制顺序（模型资产缺失或未接线）。</summary>
    public bool LayoutApplied { get; init; }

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
/// 文档抽取上限与预算（docs/PRD/PRD-13-扫描件与转曲PDF识别能力完善-v1.0.md §4.5）：
/// <see cref="MaxChars"/> 为字符硬上限；<see cref="MaxPdfPages"/> 为解析页数上限；
/// <see cref="MaxOcrPages"/> 与 <see cref="OcrBudgetSeconds"/> 约束 OCR 的页数与时长预算
/// （预算耗尽后剩余页直接进入不可读，不抛超时异常）；<see cref="RenderDpi"/> 为整页渲染分辨率。
/// </summary>
/// <param name="MaxChars">抽取字符上限</param>
/// <param name="MaxPdfPages">PDF/PPT 最多解析页数</param>
/// <param name="MaxBytes">单文件字节上限；0 表示不限制（由调用方另行校验）</param>
/// <param name="MaxTableRows">表格行数上限</param>
/// <param name="MaxOcrPages">单文件 OCR 尝试页数上限（内嵌位图 + 整页渲染合计）；0 表示不做 OCR</param>
/// <param name="OcrBudgetSeconds">单文件 OCR 时长预算（秒）；0 表示不做 OCR</param>
/// <param name="RenderDpi">整页渲染分辨率（DPI）</param>
public sealed record DocumentExtractionLimits(int MaxChars, int MaxPdfPages, int MaxBytes = 0,
    int MaxTableRows = 20_000, int MaxOcrPages = 30, int OcrBudgetSeconds = 20, int RenderDpi = 150);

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
/// OCR 失败分类（docs/PRD/PRD-17-OCR识别缺陷修复与质量完善-v1.0.md FR-OCR-4）：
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
}

/// <summary>
/// OCR 文本行/字符框（归一化到图片宽高，左上角原点、y 向下）。
/// <para>由 matchCharsToBoxes 把识别行框按字符切分得到，供抽取器把识别文本对齐回页面坐标。</para>
/// </summary>
public sealed record OcrTextBox(string Text, double Left, double Top, double Right, double Bottom);

/// <summary>单张图片的识别结果；<see cref="Text"/> 非空即成功，否则由 <see cref="FailureKind"/> 说明原因。</summary>
public sealed record OcrRecognitionResult(string? Text, DocumentOcrFailureKind FailureKind = DocumentOcrFailureKind.None,
    IReadOnlyList<OcrTextBox>? Boxes = null);

/// <summary>
/// 本地 OCR 引擎端口（实现见 <c>MudAdmin.Documents.Extraction.PaddleOcrEngine</c>）：
/// 抽取链路只依赖本契约，测试可用假引擎驱动四级识别阶梯。
/// <para>解码与推理失败一律以 <see cref="OcrRecognitionResult.FailureKind"/> 返回，不抛业务异常；仅取消向上抛。</para>
/// </summary>
public interface IDocumentOcrEngine
{
    /// <summary>引擎是否可用；false 时调用方不得尝试 OCR，也不得消费预算。</summary>
    bool IsAvailable { get; }

    /// <summary>不可用原因（已加载成功时为 null），供日志与诊断。</summary>
    string? UnavailableReason { get; }

    /// <summary>识别图片字节中的文字。</summary>
    Task<OcrRecognitionResult> RecognizeAsync(ReadOnlyMemory<byte> imageBytes, CancellationToken ct = default);
}
