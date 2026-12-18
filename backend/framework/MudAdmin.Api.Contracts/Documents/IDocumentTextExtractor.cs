namespace MudAdmin.Api.Contracts.Documents;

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
