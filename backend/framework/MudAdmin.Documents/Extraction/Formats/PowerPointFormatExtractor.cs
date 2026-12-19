using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;

using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Documents.Extraction.Formats;

/// <summary>
/// pptx 读取（零依赖 Zip+XML）：按 <c>ppt/slides/slideN.xml</c> 顺序取 <c>a:t</c> 文本、以 <c>a:p</c> 为段落，
/// 每页一个结构化片段，页数复用 <see cref="DocumentExtractionLimits.MaxPdfPages"/>。
/// </summary>
internal sealed class PowerPointFormatExtractor : IDocumentFormatExtractor
{
    private static readonly XNamespace DrawingNamespace = "http://schemas.openxmlformats.org/drawingml/2006/main";

    public IReadOnlyCollection<string> Extensions { get; } = [".pptx"];

    public Task<DocumentTextResult> ExtractAsync(ReadOnlyMemory<byte> content, string fileName,
        DocumentExtractionLimits limits, CancellationToken ct)
        => Task.FromResult(FromPptx(content.ToArray(), limits));

    private static DocumentTextResult FromPptx(byte[] bytes, DocumentExtractionLimits limits)
    {
        using var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        var slides = archive.Entries
            .Select(entry => entry.FullName)
            .Select(name => (Name: name, Order: SlideOrder(name)))
            .Where(item => item.Order > 0)
            .OrderBy(item => item.Order)
            .ToList();
        if (slides.Count == 0)
        {
            return DocumentTextResult.Fail("文件未包含可提取的文本");
        }

        var sections = new List<DocumentSection>();
        // 页数按幻灯片计（空页也占额度）；字符用累计量判截断，避免每页重算 O(n²)
        var pageLimit = Math.Max(1, limits.MaxPdfPages);
        var pageCountTruncated = slides.Count > pageLimit;
        var charTruncated = false;
        var totalChars = 0;
        foreach (var (name, order) in slides.Take(pageLimit))
        {
            var entry = archive.GetEntry(name);
            if (entry is null)
            {
                continue;
            }
            using var stream = entry.Open();
            var document = XDocument.Load(stream);
            var body = string.Join('\n', document.Descendants(DrawingNamespace + "p")
                .Select(paragraph => string.Concat(
                    paragraph.Descendants(DrawingNamespace + "t").Select(text => text.Value)).Trim())
                .Where(text => text.Length > 0));
            if (body.Length == 0)
            {
                continue;
            }
            sections.Add(new DocumentSection(body, Heading: $"第 {order} 页", HeadingLevel: 1, Page: order));
            totalChars += body.Length;
            if (totalChars > limits.MaxChars)
            {
                charTruncated = true;
                break;
            }
        }

        var result = sections.Count == 0
            ? DocumentTextResult.Fail("文件未包含可提取的文本")
            : DocumentResultBuilder.BuildFromSections(sections, limits);
        if (!pageCountTruncated && !charTruncated)
        {
            return result;
        }
        return result.Success ? result with { Truncated = true, Note = BuildTruncationNote(pageLimit, pageCountTruncated, charTruncated) } : result;
    }

    /// <summary>截断提示与 PDF 口径一致：先页数、后字符，两者同时成立用分号连接。</summary>
    private static string BuildTruncationNote(int pageLimit, bool pageCountTruncated, bool charTruncated)
    {
        var parts = new List<string>(2);
        if (pageCountTruncated)
        {
            parts.Add($"文档页数超出上限，仅解析前 {pageLimit} 页");
        }
        if (charTruncated)
        {
            parts.Add("已超出字符上限，仅保留前段内容");
        }
        return string.Join('；', parts);
    }

    /// <summary>解析 <c>ppt/slides/slide{N}.xml</c> 的页序；非幻灯片条目返回 0。</summary>
    private static int SlideOrder(string entryName)
    {
        const string prefix = "ppt/slides/slide";
        if (!entryName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            || !entryName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }
        var digits = entryName[prefix.Length..^4];
        return int.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index) ? index : 0;
    }
}
