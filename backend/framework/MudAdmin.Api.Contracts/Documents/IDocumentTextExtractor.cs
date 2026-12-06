namespace MudAdmin.Api.Contracts.Documents;

/// <summary>
/// 文档结构化片段（结构化解析产物）：一个标题下的正文、或一页内容。
/// <para>
/// <see cref="Text"/> 是**原文的精确子串**（含标题行本身），保证可回链定位；
/// <see cref="Heading"/>/<see cref="HeadingLevel"/>/<see cref="Page"/> 为结构元数据。
/// 缺省（无标题/无分页）时为 null。结构化分块（Hierarchical）据此按标题树成块。
/// </para>
/// </summary>
public sealed record DocumentSection(
    string Text,
    string? Heading = null,
    int? HeadingLevel = null,
    int? Page = null);

/// <summary>
/// 文本抽取结果（docs/需求说明-05-AI.md）：
/// 成功时 <see cref="Text"/> 为纯文本（可能已截断，<see cref="Truncated"/> 标记）；
/// 失败时 <see cref="Error"/> 为面向用户的中文原因，调用方直接透出。
/// <para>
/// <see cref="Sections"/> 为结构化解析结果（md 按标题、pdf 按页、docx 按标题样式）；
/// 无法结构化时为单个整体片段。知识索引可用其做标题感知分块；对话附件仍只用 <see cref="Text"/>。
/// </para>
/// </summary>
public sealed record DocumentTextResult(string Text, bool Truncated, bool IsScanned, string? Error)
{
    /// <summary>结构化片段（恒非 null；不可结构化时含单个整体片段）。</summary>
    public IReadOnlyList<DocumentSection> Sections { get; init; } = [];

    /// <summary>
    /// 本次抽取是否真正执行了 OCR 并产出文本。
    /// 与 <see cref="IsScanned"/>（判定为扫描件/图片型）语义正交：判定为扫描件但 OCR 失败时两者分别为 true/false。
    /// </summary>
    public bool OcrApplied { get; init; }

    /// <summary>面向用户的附加提示（如“部分页面未能识别”）；无提示时为 null。</summary>
    public string? Note { get; init; }

    /// <summary>是否抽取成功</summary>
    public bool Success => Error is null;

    public static DocumentTextResult Ok(string text, bool truncated = false)
        => new(text, truncated, false, null) { Sections = [new DocumentSection(text)] };

    public static DocumentTextResult Ok(string text, IReadOnlyList<DocumentSection> sections, bool truncated = false)
        => new(text, truncated, false, null) { Sections = sections };

    public static DocumentTextResult Fail(string error, bool scanned = false)
        => new(string.Empty, false, scanned, error);
}

/// <summary>
/// 文档文本抽取端口（对话附件与知识索引用）：按文件名后缀选择实现，只依赖契约。
/// 实现见 <c>MudAdmin.Documents.Extraction.DocumentTextExtractor</c>。
/// <para>
/// <see cref="MaxBytes"/> 为 0 表示不限制（附件/索引侧由加载器自行校验体积）；
/// 传入大于 0 时在<b>进入同步解析之前</b>直接拒绝超限文件，避免 NPOI/PdfPig 白跑一趟。
/// </para>
/// </summary>
public sealed record DocumentExtractionLimits(int MaxChars, int MaxPdfPages, int MaxBytes = 0,
    int MaxTableRows = 20_000);

public interface IDocumentTextExtractor
{
    /// <summary>支持的扩展名（含点号、小写）；上传预校验与解析器共用同一集合。</summary>
    IReadOnlyCollection<string> SupportedExtensions { get; }

    /// <summary>解析文件内容为纯文本；不支持的类型/解析失败返回失败结果而不抛异常</summary>
    Task<DocumentTextResult> ExtractAsync(ReadOnlyMemory<byte> content, string fileName, CancellationToken ct = default);

    Task<DocumentTextResult> ExtractAsync(ReadOnlyMemory<byte> content, string fileName,
        DocumentExtractionLimits limits, CancellationToken ct = default);
}
