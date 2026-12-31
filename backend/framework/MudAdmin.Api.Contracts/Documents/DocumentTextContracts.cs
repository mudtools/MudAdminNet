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
    string? SemanticDescription = null,
    /// <summary>区域裁剪图（PNG）：仅图形区域且抽取期已渲染时携带，供索引侧生成缩略图媒体引用。</summary>
    DocumentSectionMedia? Media = null,
    /// <summary>
    /// 媒体引用的原图对象主键覆盖；为 null 时取文档源对象。
    /// 图片型附件自身即原图，需指向附件对象而非主文档，避免缩略图引用回错源。
    /// </summary>
    long? MediaSourceOssId = null,
    /// <summary>
    /// 栏归属：0=通栏/未分栏（或无版面结构），1..n 为从左到右栏号；由装配阶段从版面区域复制。
    /// 页内去重只在同栏之间判定，跨栏相同文本一律保留。
    /// </summary>
    int ColumnIndex = 0);

/// <summary>
/// 单页几何（显示 pt 尺寸，左上角原点）；与 <c>IDocumentPageRenderer</c> 的渲染页宽高同口径。
/// </summary>
public sealed record DocumentPageGeometry(int Page, double Width, double Height);

/// <summary>
/// 用于人工校对导出的单行文本与显示 pt 框；<see cref="Score"/> 为字符识别置信度，文字层或视觉转录行为 null。
/// </summary>
public sealed record DocumentLineBox(
    string Text, double? Left, double? Top, double? Right, double? Bottom, double? Score);

/// <summary>
/// 一个基线片段的行明细；<see cref="GroupIndex"/> 与 <see cref="DocumentTextResult.Sections"/> 下标一一对应。
/// </summary>
public sealed record DocumentSectionLineGroup(
    int GroupIndex, int? Page, IReadOnlyList<DocumentLineBox> Lines);

/// <summary>
/// 校对基线原始材料（仅本地 PDF 抽取产出）：页几何 + 片段行组，供知识库 OCR 人工校对重建文本使用。
/// 坐标已是显示 pt（旋转页经归一化逆映射回源显示坐标系），可直接按页宽高做百分比定位。
/// </summary>
public sealed record DocumentLineSnapshot(
    int PageCount,
    IReadOnlyList<DocumentPageGeometry> Pages,
    IReadOnlyList<DocumentSectionLineGroup> SectionGroups);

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
    int SkippedRegionCount = 0,
    /// <summary>版面护栏清洗剔除的区域数（页眉页脚/页码/目录行）。</summary>
    int LayoutFilteredSpanCount = 0,
    /// <summary>版面护栏清洗剔除的字符数。</summary>
    int LayoutFilteredCharCount = 0,
    /// <summary>因正文保留率不足而整页回滚清洗的页码。</summary>
    IReadOnlyList<int>? LayoutFilterRollbackPages = null,
    /// <summary>判定为整页目录而原样保留的页码。</summary>
    IReadOnlyList<int>? TocRetainedPages = null,
    /// <summary>非页眉页脚正文保留率保守估算；无版面结构时为 null。</summary>
    double? BodyTextRetentionRatio = null);

/// <summary>
/// 单页异常诊断：只登记异常页。<see cref="TextSource"/> 取 TextLayer/Ocr/Mixed/EmbeddedImage/None；<see cref="Reason"/> 无异常时 null。
/// </summary>
public sealed record DocumentPageDiagnostic(
    int Page, string TextSource, int ElapsedMs, double? Confidence, string? Reason);

/// <summary>
/// 邮件/Epub 内嵌附件的原始引用：仅携带字节与元数据，落 OSS、指纹与是否参与索引由索引准备阶段决定。
/// </summary>
public sealed record DocumentAttachment(string FileName, long Size, string? ContentType, byte[] Content);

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

    /// <summary>邮件/Epub 内嵌附件（未超限部分）；非邮件类文档为空。</summary>
    public IReadOnlyList<DocumentAttachment> Attachments { get; init; } = [];

    /// <summary>
    /// 页级行明细快照（仅本地 PDF 抽取填充，供知识库 OCR 人工校对基线使用）；其余格式或字符截断场景为 null。
    /// </summary>
    public DocumentLineSnapshot? LineSnapshot { get; init; }

    /// <summary>是否抽取成功</summary>
    public bool Success => Error is null;

    public static DocumentTextResult Ok(string text, bool truncated = false)
        => new(text, truncated, null) { Sections = [new DocumentSection(text)] };

    public static DocumentTextResult Ok(string text, IReadOnlyList<DocumentSection> sections, bool truncated = false)
        => new(text, truncated, null) { Sections = sections };

    public static DocumentTextResult Fail(string error)
        => new(string.Empty, false, error);
}

/// <summary>抽取流水线版本：抽取语义变化时递增，并进入索引 digest 与缓存键。</summary>
public static class DocumentExtractionPipeline
{
    /// <summary>第 2 版：统一页面结构流水线（区域级 section、版面覆盖所有页、行框 OCR）。</summary>
    public const int Version2 = 2;

    /// <summary>第 3 版：并发页面流水线 + 分级预算 + 置信度诊断；图形/表格/印章区域必产出。</summary>
    public const int Version3 = 3;

    /// <summary>
    /// 第 4 版：截断口径统一（页数/字符分别提示）、跨页表格连续合并修正、
    /// 超大图超限直接放弃该页、乱码页 OCR 空产出保留原文、Word 段落与表格按文档顺序产出。
    /// </summary>
    public const int Version4 = 4;

    /// <summary>当前抽取流水线版本。</summary>
    public const int Version = 4;
}
