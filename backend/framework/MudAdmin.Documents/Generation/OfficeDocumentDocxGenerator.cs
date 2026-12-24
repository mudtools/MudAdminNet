using System.Text;
using System.Text.RegularExpressions;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.SharedKernel.Exceptions;

using NPOI.XWPF.UserModel;

namespace MudAdmin.Documents.Generation;

/// <summary>
/// docx 生成（受控生成流程专用，docs/需求说明-05-AI.md M3）：
/// NPOI <see cref="XWPFDocument"/> 写标题、段落、无序/有序列表、表格、代码块与粗斜体（Markdown 子集）。
/// <para>
/// 只写文本，不解析宏/公式，不读取用户环境字体；统一声明东亚字体，避免容器缺字体导致版面漂移。
/// xlsx 不走本端口：复用既有 <c>IExcelExporter.ExportSheetsAsync</c>，避免第二套导出实现（F5）。
/// </para>
/// </summary>
public sealed partial class OfficeDocumentDocxGenerator : IDocumentDocxGenerator
{
    /// <summary>正文字体（东亚字体统一声明，不依赖系统字体渲染）</summary>
    private const string BodyFont = "微软雅黑";

    /// <summary>代码块等宽字体</summary>
    private const string MonoFont = "Consolas";

    private const int MaxMarkdownChars = 200_000;
    private const int MaxTitleChars = 100;

    private static readonly Regex HeadingPattern = GetHeadingPattern();
    private static readonly Regex OrderedItemPattern = GetOrderedItemPattern();
    private static readonly Regex InlinePattern = GetInlinePattern();

    /// <inheritdoc />
    public DocumentGenerateResult Generate(DocumentDocxRequest request)
    {
        var title = (request.Title ?? string.Empty).Trim();
        if (title.Length == 0)
        {
            throw new ServiceException("文档标题不能为空");
        }
        if (title.Length > MaxTitleChars)
        {
            throw new ServiceException($"文档标题不能超过 {MaxTitleChars} 个字符");
        }
        var markdown = request.Markdown ?? string.Empty;
        if (markdown.Length > MaxMarkdownChars)
        {
            throw new ServiceException($"生成内容不能超过 {MaxMarkdownChars} 个字符");
        }

        using var document = new XWPFDocument();
        WriteTitle(document, title);
        WriteMarkdown(document, markdown);

        using var buffer = new MemoryStream();
        document.Write(buffer);
        return new DocumentGenerateResult(buffer.ToArray(), SanitizeFileName(title) + ".docx",
            "application/vnd.openxmlformats-officedocument.wordprocessingml.document");
    }

    private static void WriteTitle(XWPFDocument document, string title)
    {
        var paragraph = document.CreateParagraph();
        paragraph.Alignment = ParagraphAlignment.CENTER;
        var run = paragraph.CreateRun();
        run.SetText(title);
        run.IsBold = true;
        run.FontSize = 18;
        run.FontFamily = BodyFont;
        paragraph.SpacingAfter = 240;
    }

    private static void WriteMarkdown(XWPFDocument document, string markdown)
    {
        var lines = markdown.Replace("\r\n", "\n").Split('\n');
        var inCodeBlock = false;
        var tableLines = new List<string>();

        foreach (var rawLine in lines)
        {
            var line = rawLine.TrimEnd();
            var trimmed = line.TrimStart();

            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                FlushTable(document, tableLines);
                inCodeBlock = !inCodeBlock;
                continue;
            }

            if (inCodeBlock)
            {
                WriteCodeLine(document, line);
                continue;
            }

            if (trimmed.StartsWith('|'))
            {
                tableLines.Add(trimmed);
                continue;
            }
            FlushTable(document, tableLines);

            if (trimmed.Length == 0)
            {
                continue;
            }

            var heading = HeadingPattern.Match(trimmed);
            if (heading.Success)
            {
                WriteHeading(document, heading.Groups[2].Value, heading.Groups[1].Value.Length);
                continue;
            }

            if (trimmed.StartsWith("- ", StringComparison.Ordinal)
                || trimmed.StartsWith("* ", StringComparison.Ordinal))
            {
                WriteListItem(document, "• " + trimmed[2..], indent: 360);
                continue;
            }

            var ordered = OrderedItemPattern.Match(trimmed);
            if (ordered.Success)
            {
                WriteListItem(document, $"{ordered.Groups[1].Value}. {ordered.Groups[2].Value}", indent: 360);
                continue;
            }

            WriteParagraph(document, trimmed);
        }

        FlushTable(document, tableLines);
    }

    private static void WriteHeading(XWPFDocument document, string text, int level)
    {
        var paragraph = document.CreateParagraph();
        paragraph.SpacingBefore = 160;
        paragraph.SpacingAfter = 80;
        var run = paragraph.CreateRun();
        run.SetText(text);
        run.IsBold = true;
        run.FontSize = Math.Max(12, 18 - level * 2);
        run.FontFamily = BodyFont;
    }

    private static void WriteParagraph(XWPFDocument document, string text)
    {
        var paragraph = document.CreateParagraph();
        paragraph.SpacingAfter = 80;
        AddInlineRuns(paragraph, text, BodyFont, fontSize: 11);
    }

    private static void WriteListItem(XWPFDocument document, string text, int indent)
    {
        var paragraph = document.CreateParagraph();
        paragraph.IndentationLeft = indent;
        paragraph.SpacingAfter = 40;
        AddInlineRuns(paragraph, text, BodyFont, fontSize: 11);
    }

    private static void WriteCodeLine(XWPFDocument document, string text)
    {
        var paragraph = document.CreateParagraph();
        paragraph.SpacingAfter = 0;
        var run = paragraph.CreateRun();
        run.SetText(text.Length == 0 ? " " : text);
        run.FontSize = 10;
        run.FontFamily = MonoFont;
    }

    /// <summary>按行缓冲 Markdown 表格（第一行为表头，分隔行跳过），写为 docx 表格。</summary>
    private static void FlushTable(XWPFDocument document, List<string> tableLines)
    {
        if (tableLines.Count == 0)
        {
            return;
        }
        var rows = tableLines
            .Select(SplitTableRow)
            .Where(cells => cells.Count > 0 && !cells.All(IsTableSeparator))
            .ToList();
        tableLines.Clear();
        if (rows.Count == 0)
        {
            return;
        }

        var columns = rows.Max(row => row.Count);
        var table = document.CreateTable(rows.Count, columns);
        for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
        {
            var cells = rows[rowIndex];
            for (var columnIndex = 0; columnIndex < columns; columnIndex++)
            {
                var cell = table.GetRow(rowIndex).GetCell(columnIndex);
                if (cell is null)
                {
                    continue;
                }
                var paragraph = cell.Paragraphs.Count > 0 ? cell.Paragraphs[0] : cell.AddParagraph();
                var run = paragraph.CreateRun();
                run.SetText(columnIndex < cells.Count ? cells[columnIndex] : string.Empty);
                run.FontSize = 10;
                run.FontFamily = BodyFont;
                run.IsBold = rowIndex == 0;
            }
        }

        var spacing = document.CreateParagraph();
        spacing.SpacingAfter = 80;
    }

    private static List<string> SplitTableRow(string line)
        => line.Trim().Trim('|').Split('|').Select(cell => cell.Trim()).ToList();

    private static bool IsTableSeparator(string cell)
        => cell.Length > 0 && cell.All(character => character is '-' or ':' or ' ');

    /// <summary>按行内 Markdown 子集（**粗体** / *斜体*）切分并写入 run。</summary>
    private static void AddInlineRuns(XWPFParagraph paragraph, string text, string fontFamily, int fontSize)
    {
        var cursor = 0;
        foreach (Match match in InlinePattern.Matches(text))
        {
            if (match.Index > cursor)
            {
                AppendRun(paragraph, text[cursor..match.Index], fontFamily, fontSize, bold: false, italic: false);
            }
            var token = match.Value;
            var bold = token.StartsWith("**", StringComparison.Ordinal);
            var content = bold ? token[2..^2] : token[1..^1];
            AppendRun(paragraph, content, fontFamily, fontSize, bold, italic: !bold);
            cursor = match.Index + match.Length;
        }
        if (cursor < text.Length)
        {
            AppendRun(paragraph, text[cursor..], fontFamily, fontSize, bold: false, italic: false);
        }
    }

    private static void AppendRun(XWPFParagraph paragraph, string text, string fontFamily, int fontSize,
        bool bold, bool italic)
    {
        var run = paragraph.CreateRun();
        run.SetText(text);
        run.FontSize = fontSize;
        run.IsBold = bold;
        run.IsItalic = italic;
        run.FontFamily = fontFamily;
    }

    private static string SanitizeFileName(string title)
    {
        var builder = new StringBuilder(title.Length);
        foreach (var character in title)
        {
            builder.Append(Path.GetInvalidFileNameChars().Contains(character) ? '_' : character);
        }
        var name = builder.ToString().Trim();
        return name.Length == 0 ? "AI生成文档" : name;
    }

    [GeneratedRegex(@"^(#{1,6})\s+(.*)$", RegexOptions.Compiled)]
    private static partial Regex GetHeadingPattern();
    [GeneratedRegex(@"^(\d+)\.\s+(.*)$", RegexOptions.Compiled)]
    private static partial Regex GetOrderedItemPattern();
    [GeneratedRegex(@"(\*\*.+?\*\*|\*.+?\*)", RegexOptions.Compiled)]
    private static partial Regex GetInlinePattern();
}
