using System.Text.RegularExpressions;

using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Documents.Extraction.Formats;

/// <summary>
/// 纯文本类文档（txt/md/csv/json/log/xml/yaml 等）：按 BOM/UTF-8 解码，Markdown 额外按标题切段。
/// </summary>
internal sealed partial class PlainTextFormatExtractor : IDocumentFormatExtractor
{
    private static readonly HashSet<string> PlainTextExtensions =
    [
        with(StringComparer.OrdinalIgnoreCase), ".txt", ".md", ".markdown", ".csv", ".json", ".log", ".xml", ".yaml", ".yml",
    ];

    private static readonly Regex MarkdownHeading = GetMarkdownHeading();

    public IReadOnlyCollection<string> Extensions { get; } = PlainTextExtensions;

    public Task<DocumentTextResult> ExtractAsync(ReadOnlyMemory<byte> content, string fileName,
        DocumentExtractionLimits limits, CancellationToken ct)
    {
        var extension = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();
        var text = DocumentResultBuilder.DecodeText(content.Span);
        var result = extension is ".md" or ".markdown"
            ? FromMarkdown(text, limits)
            : DocumentResultBuilder.BuildFromSections([new DocumentSection(text)], limits);
        return Task.FromResult(result);
    }

    private static DocumentTextResult FromMarkdown(string text, DocumentExtractionLimits limits)
    {
        var normalized = DocumentResultBuilder.Normalize(text).Trim();
        if (normalized.Length == 0)
        {
            return DocumentTextResult.Fail("文件未包含可提取的文本");
        }

        var sections = new List<DocumentSection>();
        var buffer = new List<string>();
        string? heading = null;
        int? level = null;

        void Flush()
        {
            if (buffer.Count == 0)
            {
                return;
            }
            var body = string.Join("\n", buffer).Trim();
            if (!string.IsNullOrWhiteSpace(body))
            {
                sections.Add(new DocumentSection(body, heading, level, null));
            }
            buffer.Clear();
        }

        foreach (var line in normalized.Split('\n'))
        {
            var match = MarkdownHeading.Match(line);
            var candidate = match.Success ? line.TrimStart('#').Trim() : null;
            if (match.Success && HeadingGuards.IsPlausibleHeading(candidate))
            {
                Flush();
                level = match.Groups[1].Value.Length;
                heading = candidate;
                buffer.Add(line);
            }
            else
            {
                buffer.Add(line);
            }
        }
        Flush();

        return sections.Count == 0
            ? DocumentResultBuilder.BuildFromSections([new DocumentSection(normalized)], limits)
            : DocumentResultBuilder.BuildFromSections(sections, limits);
    }

    [GeneratedRegex(@"^(#{1,6})\s+", RegexOptions.Compiled)]
    private static partial Regex GetMarkdownHeading();
}
