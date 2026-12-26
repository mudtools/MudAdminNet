using System.Net;
using System.Text;
using System.Text.RegularExpressions;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction;

namespace MudAdmin.Documents.Extraction.Formats;

/// <summary>
/// HTML（.html/.htm）抽取：正文提取复用并升级 <see cref="HtmlTagStripPatterns"/>，
/// 优先取 <c>&lt;article&gt;</c>/<c>&lt;main&gt;</c> 主体，title/h1~h6 形成标题层级，
/// 块级标签换行、HTML 实体解码后按块切段。
/// </summary>
internal sealed partial class HtmlFormatExtractor : IDocumentFormatExtractor
{
    public IReadOnlyCollection<string> Extensions { get; } = [".html", ".htm"];

    public Task<DocumentTextResult> ExtractAsync(ReadOnlyMemory<byte> content, string fileName,
        DocumentExtractionLimits limits, CancellationToken ct)
    {
        var html = DocumentResultBuilder.Normalize(DocumentResultBuilder.DecodeText(content.Span));
        var title = ReadTitle(html);
        var sections = BuildSections(SelectScopes(HtmlTagStripPatterns.Comment().Replace(html, string.Empty)), title);
        return Task.FromResult(DocumentResultBuilder.BuildFromSections(sections, limits));
    }

    /// <summary>优先 article/main 主体；都没有时退回整篇文档。</summary>
    private static List<string> SelectScopes(string html)
    {
        var scopes = new List<string>();
        foreach (Match match in HtmlTagStripPatterns.ArticleOrMain().Matches(html))
        {
            if (!string.IsNullOrWhiteSpace(match.Groups[2].Value))
            {
                scopes.Add(match.Groups[2].Value);
            }
        }

        return scopes.Count > 0 ? scopes : [html];
    }

    private static string? ReadTitle(string html)
    {
        var match = HtmlTagStripPatterns.Title().Match(html);
        return match.Success ? Decode(match.Groups[1].Value).Trim() : null;
    }

    private static List<DocumentSection> BuildSections(IReadOnlyList<string> scopes, string? title)
    {
        var sections = new List<DocumentSection>();
        string? heading = null;
        int? level = null;
        if (HeadingGuards.IsPlausibleHeading(title))
        {
            heading = title!.Trim();
        }

        foreach (var scope in scopes)
        {
            AppendScope(sections, scope, ref heading, ref level);
        }

        // <title> 作为独立首段进入正文：既满足「输出 title」，又让站点名/文档名可被索引召回。
        // 与正文已有同文片段时不再重复插入；无 title 且正文为空时退回首个标题占位，避免空结果。
        var documentTitle = HeadingGuards.IsPlausibleHeading(title) ? title!.Trim() : null;
        if (documentTitle is not null)
        {
            if (sections.Count == 0
                || !sections.Any(section => string.Equals(section.Text, documentTitle, StringComparison.Ordinal)))
            {
                sections.Insert(0, new DocumentSection(documentTitle, documentTitle, 1));
            }
        }
        else if (sections.Count == 0 && heading is not null)
        {
            sections.Add(new DocumentSection(heading, heading, level));
        }

        return sections;
    }

    private static void AppendScope(List<DocumentSection> sections, string scope, ref string? heading,
        ref int? level)
    {
        var buffer = new StringBuilder();
        var pendingLevel = 0;
        var position = 0;
        while (position < scope.Length)
        {
            var match = HtmlTagStripPatterns.AnyTag().Match(scope, position);
            if (!match.Success)
            {
                buffer.Append(Decode(scope[position..]));
                break;
            }

            buffer.Append(Decode(scope[position..match.Index]));
            var tag = match.Value;
            if (IsHeadingOpen(tag, out var opened))
            {
                Flush(sections, buffer, heading, level);
                pendingLevel = opened;
            }
            else if (pendingLevel > 0 && IsHeadingClose(tag, out var closed) && closed == pendingLevel)
            {
                var text = buffer.ToString().Trim();
                buffer.Clear();
                if (HeadingGuards.IsPlausibleHeading(text))
                {
                    heading = text;
                    level = pendingLevel;
                    buffer.Append(text);
                }

                pendingLevel = 0;
            }
            else if (tag.StartsWith("<img", StringComparison.OrdinalIgnoreCase))
            {
                var alt = AttributeValue(tag, "alt");
                if (!string.IsNullOrWhiteSpace(alt))
                {
                    buffer.Append(' ').Append(alt);
                }
            }
            else if (BlockBoundary().IsMatch(tag))
            {
                buffer.Append('\n');
            }
            else if (BlockEnd().IsMatch(tag))
            {
                Flush(sections, buffer, heading, level);
            }

            position = match.Index + match.Length;
        }

        Flush(sections, buffer, heading, level);
    }

    private static void Flush(List<DocumentSection> sections, StringBuilder buffer, string? heading, int? level)
    {
        var text = DocumentResultBuilder.Normalize(buffer.ToString()).Trim();
        buffer.Clear();
        if (text.Length > 0)
        {
            sections.Add(new DocumentSection(text, heading, level));
        }
    }

    private static bool IsHeadingOpen(string tag, out int level)
    {
        level = 0;
        if (tag.Length < 4 || !tag.StartsWith("<h", StringComparison.OrdinalIgnoreCase) || !char.IsDigit(tag[2]))
        {
            return false;
        }

        level = tag[2] - '0';
        return level is >= 1 and <= 6
            && (tag.Length == 3 || tag[3] is '>' or ' ' or '\t' or '\n' or '\r' or '/');
    }

    private static bool IsHeadingClose(string tag, out int level)
    {
        level = 0;
        if (tag.Length < 5 || !tag.StartsWith("</h", StringComparison.OrdinalIgnoreCase) || !char.IsDigit(tag[3]))
        {
            return false;
        }

        level = tag[3] - '0';
        return level is >= 1 and <= 6;
    }

    private static string? AttributeValue(string tag, string name)
    {
        foreach (Match match in HtmlTagStripPatterns.Attribute().Matches(tag))
        {
            if (!match.Groups[1].Value.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var value = match.Groups[3].Success ? match.Groups[3].Value : match.Groups[4].Value;
            return Decode(value);
        }

        return null;
    }

    private static string Decode(string? text)
        => string.IsNullOrEmpty(text) ? string.Empty : WebUtility.HtmlDecode(text);

    [GeneratedRegex(
        @"(?i)^<(p|div|li|tr|table|ul|ol|blockquote|pre|section|article|main|h[1-6]|br|td|th|dt|dd|header|footer|nav|aside)\b[^>]*/?>$",
        RegexOptions.Compiled)]
    private static partial Regex BlockBoundary();

    [GeneratedRegex(
        @"(?i)^</(p|div|li|tr|table|ul|ol|blockquote|pre|section|article|main|h[1-6]|td|th|dt|dd)>$",
        RegexOptions.Compiled)]
    private static partial Regex BlockEnd();
}
