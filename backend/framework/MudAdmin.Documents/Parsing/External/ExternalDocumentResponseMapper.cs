using System.Text.Json;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction;

namespace MudAdmin.Documents.Parsing.External;

/// <summary>外部解析器档位标识（决定响应 JSON 的根节点与字段白名单）。</summary>
internal enum ExternalParserKind
{
    MinerU,
    Docling,
}

/// <summary>
/// 外部解析器响应映射：把 MinerU / Docling 的 JSON 归一为本地 <see cref="DocumentTextResult"/>。
/// <para>
/// 只认固定字段白名单（text/markdown/md/content 与 blocks/items/pages 数组），未识别结构一律判失败，
/// 由调用方回落本地引擎——不宽松反序列化、不猜字段语义。分段文本原样保留并顺序拼接为全文，
/// 保证切块阶段的坐标回填仍能命中。
/// </para>
/// </summary>
internal static class ExternalDocumentResponseMapper
{
    private const int MaxSections = 10_000;

    internal static DocumentTextResult Map(string json, ExternalParserKind kind, int maxChars)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
        }
        catch (JsonException)
        {
            return DocumentTextResult.Fail("外部解析器响应不是有效的 JSON");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return DocumentTextResult.Fail("外部解析器响应结构无法识别");
            }
            if (TryGetError(root, kind, out var error))
            {
                return DocumentTextResult.Fail(error);
            }

            var scope = Descend(root, kind == ExternalParserKind.MinerU ? "data" : "document") ?? root;
            var sections = ReadSections(scope, kind);
            string text;
            if (sections.Count > 0 && sections.Any(section => section.Html is not null || !string.IsNullOrEmpty(section.Text)))
            {
                text = string.Join("\n", sections.Select(section => section.Text));
            }
            else
            {
                // 结构化块缺失时退化为整篇文本单段；仍无文本字段则判失败（不伪造内容）
                var whole = FindText(scope) ?? FindText(root);
                if (string.IsNullOrWhiteSpace(whole))
                {
                    return DocumentTextResult.Fail("外部解析器响应中没有可识别的文本字段");
                }
                sections = [new DocumentSection(whole)];
                text = whole;
            }

            return BuildResult(text, sections, maxChars);
        }
    }

    /// <summary>按上限截断；超限退化为单个整体片段，与本地抽取的截断口径一致。</summary>
    private static DocumentTextResult BuildResult(string text, List<DocumentSection> sections, int maxChars)
    {
        var normalized = sections
            .Select(section => section with { Text = DocumentResultBuilder.Normalize(section.Text).Trim() })
            .ToList();
        var full = DocumentResultBuilder.Normalize(text);
        if (maxChars > 0 && full.Length > maxChars)
        {
            var truncated = full[..maxChars];
            return DocumentTextResult.Ok(truncated, [new DocumentSection(truncated)], truncated: true);
        }
        return DocumentTextResult.Ok(full, normalized);
    }

    private static List<DocumentSection> ReadSections(JsonElement scope, ExternalParserKind kind)
    {
        var blocks = FindArray(scope, "blocks") ?? FindArray(scope, "items");
        var pages = blocks is null && kind == ExternalParserKind.Docling ? FindArray(scope, "pages") : null;
        var source = blocks ?? pages;
        if (source is null)
        {
            return [];
        }

        var sections = new List<DocumentSection>();
        var pageIndex = 0;
        foreach (var item in source.Value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }
            pageIndex++;
            var section = pages is null
                ? MapBlock(item)
                : MapPage(item, pageIndex);
            if (section is not null)
            {
                sections.Add(section);
            }
            if (sections.Count >= MaxSections)
            {
                break;
            }
        }
        return sections;
    }

    /// <summary>MinerU 风格内容块：type/text/page/heading 白名单。</summary>
    private static DocumentSection? MapBlock(JsonElement item)
    {
        var type = GetString(item, "type", "block_type", "label") ?? string.Empty;
        var html = GetString(item, "html");
        var text = GetString(item, "text", "body", "md", "markdown", "content") ?? string.Empty;
        if (string.IsNullOrEmpty(text) && html is null)
        {
            return null;
        }
        var kind = MapKind(type);
        var region = kind == DocumentSectionKind.Figure
            ? "external-image"
            : kind == DocumentSectionKind.Table
                ? "external-table"
                : null;
        return new DocumentSection(NormalizeSpace(text),
            GetString(item, "heading", "title"),
            HeadingLevel: null,
            Page: GetInt(item, "page", "page_idx", "page_number", "pageIndex"),
            Html: html,
            Kind: kind,
            RegionLabel: region);
    }

    /// <summary>Docling 风格逐页条目：整页文本成段并标注页码。</summary>
    private static DocumentSection? MapPage(JsonElement item, int pageIndex)
    {
        var text = GetString(item, "text", "md", "markdown", "body") ?? string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }
        return new DocumentSection(NormalizeSpace(text), Page: GetInt(item, "page", "page_idx", "page_number") ?? pageIndex);
    }

    private static DocumentSectionKind MapKind(string type)
    {
        if (Contains(type, "image", "figure", "picture"))
        {
            return DocumentSectionKind.Figure;
        }
        if (Contains(type, "table"))
        {
            return DocumentSectionKind.Table;
        }
        if (Contains(type, "title", "heading"))
        {
            return DocumentSectionKind.Title;
        }
        if (Contains(type, "formula", "equation"))
        {
            return DocumentSectionKind.Formula;
        }
        if (Contains(type, "caption"))
        {
            return DocumentSectionKind.FigureCaption;
        }
        return DocumentSectionKind.Body;
    }

    private static bool TryGetError(JsonElement root, ExternalParserKind kind, out string error)
    {
        error = string.Empty;
        if (kind == ExternalParserKind.MinerU && root.TryGetProperty("code", out var code)
            && code.ValueKind is JsonValueKind.Number or JsonValueKind.String)
        {
            var codeText = code.ValueKind == JsonValueKind.String ? code.GetString() : code.GetRawText();
            if (!string.Equals(codeText, "0", StringComparison.Ordinal))
            {
                error = $"外部解析器返回业务错误（code={codeText}）";
                return true;
            }
        }
        var detail = GetString(root, "detail", "error", "message");
        if (!string.IsNullOrWhiteSpace(detail))
        {
            error = $"外部解析器返回错误：{detail}";
            return true;
        }
        return false;
    }

    private static JsonElement? Descend(JsonElement element, string property)
        => element.TryGetProperty(property, out var child) && child.ValueKind == JsonValueKind.Object ? child : null;

    private static JsonElement? FindArray(JsonElement element, string property)
        => element.TryGetProperty(property, out var child) && child.ValueKind == JsonValueKind.Array ? child : null;

    /// <summary>整篇文本字段查找：只取顶层固定属性名，避免把标题/路径等碎片误当正文。</summary>
    private static string? FindText(JsonElement element)
    {
        foreach (var name in (string[])["text", "markdown", "md", "content"])
        {
            if (element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
            {
                var text = value.GetString();
                if (!string.IsNullOrWhiteSpace(text))
                {
                    return text;
                }
            }
        }
        return null;
    }

    private static string? GetString(JsonElement element, params string[] names)
    {
        foreach (var name in names)
        {
            if (element.TryGetProperty(name, out var value))
            {
                if (value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString()))
                {
                    return value.GetString();
                }
                if (value.ValueKind == JsonValueKind.Number)
                {
                    return value.GetRawText();
                }
            }
        }
        return null;
    }

    private static int? GetInt(JsonElement element, params string[] names)
    {
        foreach (var name in names)
        {
            if (element.TryGetProperty(name, out var value)
                && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var parsed))
            {
                return parsed;
            }
        }
        return null;
    }

    private static bool Contains(string value, params string[] keywords)
        => keywords.Any(keyword => value.Contains(keyword, StringComparison.OrdinalIgnoreCase));

    /// <summary>压缩块内连续空白行，避免引用链出现大量空段。</summary>
    private static string NormalizeSpace(string text)
    {
        var normalized = DocumentResultBuilder.Normalize(text);
        while (normalized.Contains("\n\n\n", StringComparison.Ordinal))
        {
            normalized = normalized.Replace("\n\n\n", "\n\n", StringComparison.Ordinal);
        }
        return normalized.Trim();
    }
}
