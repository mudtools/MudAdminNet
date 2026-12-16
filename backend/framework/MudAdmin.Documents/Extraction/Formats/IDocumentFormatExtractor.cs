using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Documents.Extraction.Formats;

/// <summary>
/// 单种文档格式的抽取策略：按扩展名分派，每个实现只负责自己声明的扩展名。
/// </summary>
internal interface IDocumentFormatExtractor
{
    /// <summary>本策略处理的扩展名（含前导点，大小写不敏感）</summary>
    IReadOnlyCollection<string> Extensions { get; }

    /// <summary>从原始字节抽取文本与结构化片段</summary>
    Task<DocumentTextResult> ExtractAsync(ReadOnlyMemory<byte> content, string fileName,
        DocumentExtractionLimits limits, CancellationToken ct);
}
