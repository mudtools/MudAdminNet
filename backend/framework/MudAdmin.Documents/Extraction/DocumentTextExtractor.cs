using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Documents.Extraction;

/// <summary>
/// 文档文本抽取门面（对话附件 + 知识结构化索引 + AI 文档读取）：txt/md/csv/json/log/docx/xlsx/pptx/pdf/图片。
/// 全部走内存流不落临时文件；超长按 <see cref="DocumentExtractionLimits.MaxChars"/> 截断并标记
/// <see cref="DocumentTextResult.Truncated"/>，图片直接 OCR。
/// PDF 四级识别阶梯与各格式算法由格式抽取器实现承担，本类只负责默认限值计算与委派。
/// </summary>
public sealed class DocumentTextExtractor : IDocumentTextExtractor
{
    private readonly DocumentExtractionDispatcher _dispatcher;
    private readonly IOptions<AiOptions> _options;

    internal DocumentTextExtractor(DocumentExtractionDispatcher dispatcher, IOptions<AiOptions> options)
    {
        _dispatcher = dispatcher;
        _options = options;
    }

    /// <inheritdoc />
    public IReadOnlyCollection<string> SupportedExtensions => _dispatcher.SupportedExtensions;

    public Task<DocumentTextResult> ExtractAsync(ReadOnlyMemory<byte> content, string fileName,
        CancellationToken ct = default)
        => ExtractAsync(content, fileName,
            DocumentExtractionLimitsFactory.ForAttachment(_options.Value.Attachment, _options.Value.Rag), ct);

    public Task<DocumentTextResult> ExtractAsync(ReadOnlyMemory<byte> content, string fileName,
        DocumentExtractionLimits limits, CancellationToken ct = default)
        => _dispatcher.ExtractAsync(content, fileName, limits, ct);
}
