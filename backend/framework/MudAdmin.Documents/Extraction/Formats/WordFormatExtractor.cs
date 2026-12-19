using System.Globalization;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Layout;

using NPOI.XWPF.UserModel;

namespace MudAdmin.Documents.Extraction.Formats;

/// <summary>Word（.docx）：按段落样式识别标题层级切段，表格逐行拼接为文本。</summary>
internal sealed class WordFormatExtractor : IDocumentFormatExtractor
{
    public IReadOnlyCollection<string> Extensions { get; } = [".docx"];

    public Task<DocumentTextResult> ExtractAsync(ReadOnlyMemory<byte> content, string fileName,
        DocumentExtractionLimits limits, CancellationToken ct)
        => Task.FromResult(FromWord(content.ToArray(), limits));

    private static DocumentTextResult FromWord(byte[] bytes, DocumentExtractionLimits limits)
    {
        using var document = new XWPFDocument(new MemoryStream(bytes));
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

        foreach (var element in document.BodyElements)
        {
            switch (element)
            {
                case XWPFParagraph paragraph:
                    AppendParagraph(paragraph, buffer, ref heading, ref level, Flush);
                    break;
                case XWPFTable table:
                    // 表格前后各 Flush 一次：段落与表格独立成段，且严格保持文档原位顺序
                    Flush();
                    foreach (var row in table.Rows)
                    {
                        buffer.Add(string.Join('\t', row.GetTableCells().Select(cell => cell.GetText())));
                    }
                    Flush();
                    break;
            }
        }
        Flush();

        return sections.Count == 0
            ? DocumentTextResult.Fail("文件未包含可提取的文本")
            : DocumentResultBuilder.BuildFromSections(sections, limits);
    }

    /// <summary>按既有样式规则把段落文本并入缓冲；命中标题时先切段并更新当前标题上下文。</summary>
    private static void AppendParagraph(XWPFParagraph paragraph, List<string> buffer, ref string? heading,
        ref int? level, Action flush)
    {
        var text = paragraph.Text ?? string.Empty;
        var paragraphLevel = TryHeadingLevel(paragraph);
        if (paragraphLevel is not null && !string.IsNullOrWhiteSpace(text)
            && HeadingGuards.IsPlausibleHeading(text))
        {
            flush();
            level = paragraphLevel;
            heading = text.Trim();
            buffer.Add(text);
        }
        else
        {
            buffer.Add(text);
        }
    }

    /// <summary>按段落样式判定标题层级（Heading1/标题 1 等）；非标题返回 null。</summary>
    private static int? TryHeadingLevel(XWPFParagraph paragraph)
    {
        string? style = null;
        try
        {
            style = paragraph.Style ?? paragraph.StyleID;
        }
        catch
        {
            return null;
        }
        if (string.IsNullOrWhiteSpace(style))
        {
            return null;
        }

        var digits = new string(style.Where(char.IsDigit).ToArray());
        if (!int.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            parsed = 1;
        }
        if (style.Contains("Heading", StringComparison.OrdinalIgnoreCase)
            || style.Contains("Titre", StringComparison.OrdinalIgnoreCase)
            || style.Contains("标题", StringComparison.Ordinal))
        {
            return Math.Clamp(parsed, 1, 6);
        }
        return null;
    }
}
