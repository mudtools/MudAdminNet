namespace MudAdmin.Api.Contracts.Documents;

/// <summary>
/// 文本抽取结果（docs/ai-assistant-remediation-plan.md ADR-08）：
/// 成功时 <see cref="Text"/> 为纯文本（可能已截断，<see cref="Truncated"/> 标记）；
/// 失败时 <see cref="Error"/> 为面向用户的中文原因，调用方直接透出。
/// </summary>
public sealed record DocumentTextResult(string Text, bool Truncated, bool IsScanned, string? Error)
{
    /// <summary>是否抽取成功</summary>
    public bool Success => Error is null;

    public static DocumentTextResult Ok(string text, bool truncated = false)
        => new(text, truncated, false, null);

    public static DocumentTextResult Fail(string error, bool scanned = false)
        => new(string.Empty, false, scanned, error);
}

/// <summary>
/// 文档文本抽取端口（对话附件与知识索引用）：按文件名后缀选择实现，只依赖契约。
/// 实现见 <c>MudAdmin.Documents.Extraction.DocumentTextExtractor</c>。
/// </summary>
public sealed record DocumentExtractionLimits(int MaxChars, int MaxPdfPages);

public interface IDocumentTextExtractor
{
    /// <summary>支持的扩展名（含点号、小写）；上传预校验与解析器共用同一集合。</summary>
    IReadOnlyCollection<string> SupportedExtensions { get; }

    /// <summary>解析文件内容为纯文本；不支持的类型/解析失败返回失败结果而不抛异常</summary>
    Task<DocumentTextResult> ExtractAsync(ReadOnlyMemory<byte> content, string fileName, CancellationToken ct = default);

    Task<DocumentTextResult> ExtractAsync(ReadOnlyMemory<byte> content, string fileName,
        DocumentExtractionLimits limits, CancellationToken ct = default);
}
