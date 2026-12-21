using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Layout;

namespace MudAdmin.Documents.Extraction.Formats;

/// <summary>
/// EPUB（.epub）：ZIP 容器 → container.xml → OPF → 按 spine 顺序解析 XHTML 章节，
/// h1~h3 维护标题栈切段，图片产出图形片段供多模态引用；超大条目跳过并注记。
/// </summary>
internal sealed partial class EpubFormatExtractor : IDocumentFormatExtractor
{
    private const string ContainerPath = "meta-inf/container.xml";
    private const int MaxEntries = 2000;
    private const long MaxEntryBytes = 20 * 1024 * 1024;
    private const int MaxChapterChars = 1_000_000;

    public IReadOnlyCollection<string> Extensions { get; } = [".epub"];

    public Task<DocumentTextResult> ExtractAsync(ReadOnlyMemory<byte> content, string fileName,
        DocumentExtractionLimits limits, CancellationToken ct)
        => Task.FromResult(FromEpub(content.ToArray(), limits));

    private static DocumentTextResult FromEpub(byte[] bytes, DocumentExtractionLimits limits)
    {
        try
        {
            using var archive = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
            if (archive.Entries.Count > MaxEntries)
            {
                return DocumentTextResult.Fail($"EPUB 条目数超出上限（{MaxEntries}），请重新导出后再上传");
            }
            var lookup = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in archive.Entries)
            {
                lookup["/" + entry.FullName.TrimStart('/')] = entry;
            }
            if (!TryGetEntry(lookup, ContainerPath, out var containerEntry))
            {
                return DocumentTextResult.Fail("不是有效的 EPUB：缺少 META-INF/container.xml 容器声明");
            }

            var opfPath = ReadOpfPath(containerEntry);
            if (opfPath is null || !TryGetEntry(lookup, opfPath, out var opfEntry))
            {
                return DocumentTextResult.Fail("不是有效的 EPUB：根文件（OPF）缺失或无法读取");
            }

            var (manifest, spine) = ReadOpf(opfEntry);
            if (spine.Count == 0)
            {
                return DocumentTextResult.Fail("EPUB 没有可解析的正文章节");
            }

            var sections = new List<DocumentSection>();
            var skippedOversize = 0;
            var missingChapters = 0;
            foreach (var chapterRef in spine)
            {
                var href = manifest.GetValueOrDefault(chapterRef, chapterRef);
                if (!TryGetEntry(lookup, NormalizePath(opfPath, href!), out var chapterEntry))
                {
                    missingChapters++;
                    continue;
                }
                if (chapterEntry.Length > MaxEntryBytes)
                {
                    skippedOversize++;
                    continue;
                }
                var chapterText = ReadEntryText(chapterEntry);
                if (chapterText.Length > MaxChapterChars)
                {
                    chapterText = chapterText[..MaxChapterChars];
                }
                AppendChapterSections(sections, chapterText);
            }

            if (sections.Count == 0)
            {
                return DocumentTextResult.Fail("EPUB 章节未能解析出可提取的文本");
            }

            var result = DocumentResultBuilder.BuildFromSections(sections, limits);
            if (skippedOversize > 0 || missingChapters > 0)
            {
                var parts = new List<string>(2);
                if (skippedOversize > 0)
                {
                    parts.Add($"{skippedOversize} 个章节超出单章节体积上限已跳过");
                }
                if (missingChapters > 0)
                {
                    parts.Add($"{missingChapters} 个章节在包内缺失");
                }
                result = result with { Note = string.Join("；", parts) };
            }
            return result;
        }
        catch (InvalidDataException)
        {
            return DocumentTextResult.Fail("EPUB 已损坏或不是有效的 ZIP 容器，请重新导出后再上传");
        }
    }

    private static bool TryGetEntry(Dictionary<string, ZipArchiveEntry> lookup, string path,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ZipArchiveEntry? entry)
    {
        var normalized = "/" + path.TrimStart('/').TrimStart('/');
        return lookup.TryGetValue(normalized, out entry);
    }

    /// <summary>把章节 href 相对 OPF 所在目录归一化为包内路径（手动拼斜杠，跨平台一致）。</summary>
    private static string NormalizePath(string opfPath, string href)
    {
        var decoded = WebUtility.UrlDecode(href);
        var slash = opfPath.LastIndexOf('/');
        var directory = slash > 0 ? opfPath[..slash] : string.Empty;
        return string.IsNullOrEmpty(directory) ? decoded : $"{directory}/{decoded}";
    }

    private static string? ReadOpfPath(ZipArchiveEntry containerEntry)
    {
        var xml = ReadEntryXml(containerEntry);
        var rootfile = xml?.Descendants().FirstOrDefault(element =>
            element.Name.LocalName.Equals("rootfile", StringComparison.OrdinalIgnoreCase));
        var path = rootfile?.Attribute("full-path")?.Value;
        return string.IsNullOrWhiteSpace(path) ? null : path;
    }

    private static (Dictionary<string, string> Manifest, List<string> Spine) ReadOpf(ZipArchiveEntry opfEntry)
    {
        var manifest = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var spine = new List<string>();
        var xml = ReadEntryXml(opfEntry);
        if (xml is null)
        {
            return (manifest, spine);
        }
        foreach (var item in xml.Descendants().Where(element =>
                     element.Name.LocalName.Equals("item", StringComparison.OrdinalIgnoreCase)))
        {
            var id = item.Attribute("id")?.Value;
            var href = item.Attribute("href")?.Value;
            if (!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(href))
            {
                manifest[id] = href;
            }
        }
        foreach (var itemref in xml.Descendants().Where(element =>
                     element.Name.LocalName.Equals("itemref", StringComparison.OrdinalIgnoreCase)))
        {
            var idref = itemref.Attribute("idref")?.Value;
            if (!string.IsNullOrWhiteSpace(idref))
            {
                spine.Add(idref);
            }
        }
        return (manifest, spine);
    }

    private static XDocument? ReadEntryXml(ZipArchiveEntry entry)
    {
        try
        {
            using var stream = entry.Open();
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return XDocument.Parse(reader.ReadToEnd());
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or IOException or InvalidDataException)
        {
            return null;
        }
    }

    private static string ReadEntryText(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    /// <summary>逐标签扫描 XHTML：h1~h3 作为段标题，块级元素换行，图片产出图形片段。</summary>
    private static void AppendChapterSections(List<DocumentSection> sections, string html)
    {
        string? heading = null;
        var level = 0;
        var buffer = new StringBuilder();
        var pendingHeadingLevel = 0;
        var position = 0;
        while (position < html.Length)
        {
            var match = TagRegex().Match(html, position);
            if (!match.Success)
            {
                buffer.Append(DecodeHtml(html[position..]));
                break;
            }
            buffer.Append(DecodeHtml(html[position..match.Index]));
            var tag = match.Value;
            if (IsHeadingOpen(tag, out var openedLevel))
            {
                FlushChapter(sections, buffer, heading, level);
                pendingHeadingLevel = openedLevel;
            }
            else if (IsHeadingClose(tag, out var closedLevel))
            {
                var text = buffer.ToString().Trim();
                buffer.Clear();
                if (pendingHeadingLevel == closedLevel && HeadingGuards.IsPlausibleHeading(text))
                {
                    heading = text;
                    level = closedLevel;
                    buffer.Append(text);
                }
                pendingHeadingLevel = 0;
            }
            else if (tag.StartsWith("<img", StringComparison.OrdinalIgnoreCase))
            {
                FlushChapter(sections, buffer, heading, level);
                var alt = AttributeValue(tag, "alt");
                var src = AttributeValue(tag, "src");
                sections.Add(new DocumentSection(alt ?? string.Empty, heading, level is 0 ? null : level,
                    Kind: DocumentSectionKind.Figure, RegionLabel: "epub-image",
                    SemanticDescription: string.IsNullOrEmpty(src) ? null : $"图片资源：{src}"));
            }
            else if (BlockBoundaryRegex().IsMatch(tag))
            {
                buffer.Append('\n');
            }
            else if (BlockEndRegex().IsMatch(tag))
            {
                FlushChapter(sections, buffer, heading, level);
            }
            position = match.Index + match.Length;
        }
        FlushChapter(sections, buffer, heading, level);
    }

    private static void FlushChapter(List<DocumentSection> sections, StringBuilder buffer, string? heading, int level)
    {
        var text = DocumentResultBuilder.Normalize(buffer.ToString()).Trim();
        buffer.Clear();
        if (text.Length == 0)
        {
            return;
        }
        sections.Add(new DocumentSection(text, heading, level is 0 ? null : level));
    }

    private static bool IsHeadingOpen(string tag, out int level)
    {
        level = 0;
        if (tag.Length < 4 || !tag.StartsWith("<h", StringComparison.OrdinalIgnoreCase)
            || !char.IsDigit(tag[2]))
        {
            return false;
        }
        level = tag[2] - '0';
        return level is >= 1 and <= 3 && (tag.Length == 3 || tag[3] is '>' or ' ' or '\t' or '\n' or '/');
    }

    private static bool IsHeadingClose(string tag, out int level)
    {
        level = 0;
        if (tag.Length < 5 || !tag.StartsWith("</h", StringComparison.OrdinalIgnoreCase)
            || !char.IsDigit(tag[3]))
        {
            return false;
        }
        level = tag[3] - '0';
        return level is >= 1 and <= 3;
    }

    private static string? AttributeValue(string tag, string name)
    {
        foreach (Match match in AttributeRegex().Matches(tag))
        {
            if (!match.Groups[1].Value.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            var value = match.Groups[3].Success ? match.Groups[3].Value : match.Groups[4].Value;
            return DecodeHtml(value);
        }
        return null;
    }

    private static string DecodeHtml(string text)
    {
        if (string.IsNullOrEmpty(text) || (!text.Contains('&', StringComparison.Ordinal) && !text.Contains('<')))
        {
            return text;
        }
        return WebUtility.HtmlDecode(text);
    }

    [GeneratedRegex(@"(?s)<[^>]+>")]
    private static partial Regex TagRegex();

    [GeneratedRegex(@"(?i)^<(p|div|li|tr|table|ul|ol|blockquote|pre|section|article|br|dd|dt)\b[^>]*/?>$")]
    private static partial Regex BlockBoundaryRegex();

    [GeneratedRegex(@"^</")]
    private static partial Regex BlockEndRegex();

    [GeneratedRegex(@"(\w+)\s*=\s*(""([^""]*)""|'([^']*)')")]
    private static partial Regex AttributeRegex();
}
