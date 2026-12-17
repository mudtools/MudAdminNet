using System.Diagnostics.CodeAnalysis;

namespace MudAdmin.Documents.Extraction.Formats;

/// <summary>
/// 扩展名 → 格式抽取器注册表：构造时展开全部声明并校验重复/空集合，请求期只做字典命中。
/// </summary>
internal sealed class DocumentFormatExtractorRegistry
{
    private readonly Dictionary<string, IDocumentFormatExtractor> _extractors = new(StringComparer.OrdinalIgnoreCase);

    public DocumentFormatExtractorRegistry(IEnumerable<IDocumentFormatExtractor> extractors)
    {
        ArgumentNullException.ThrowIfNull(extractors);
        var ordered = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var extractor in extractors)
        {
            ArgumentNullException.ThrowIfNull(extractor);
            foreach (var extension in extractor.Extensions)
            {
                if (string.IsNullOrWhiteSpace(extension))
                {
                    throw new InvalidOperationException($"格式抽取器 {extractor.GetType().Name} 声明了空扩展名");
                }
                var normalized = extension.ToLowerInvariant();
                if (!seen.Add(normalized))
                {
                    throw new InvalidOperationException($"文档格式抽取器重复声明扩展名：{normalized}");
                }
                _extractors[normalized] = extractor;
                ordered.Add(normalized);
            }
        }
        if (ordered.Count == 0)
        {
            throw new InvalidOperationException("未注册任何文档格式抽取器");
        }
        SupportedExtensions = ordered;
    }

    /// <summary>全部受支持扩展名（按注册顺序去重，小写）</summary>
    public IReadOnlyCollection<string> SupportedExtensions { get; }

    /// <summary>按扩展名（忽略大小写）命中抽取器</summary>
    public bool TryGet(string extension, [NotNullWhen(true)] out IDocumentFormatExtractor? extractor)
        => _extractors.TryGetValue(extension, out extractor);
}
