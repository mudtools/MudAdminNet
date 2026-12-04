using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;

using NPOI.SS.UserModel;
using NPOI.XSSF.UserModel;
using NPOI.XWPF.UserModel;

using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace MudAdmin.Documents.Extraction;

/// <summary>
/// 文档文本抽取（对话附件 ADR-08 + 知识结构化索引）：txt/md/csv/json/log/docx/xlsx/pdf。
/// <para>
/// 全部走内存流，不落临时文件；超长按 <see cref="AiOptions.Attachment"/> 字符上限截断并标记
/// <see cref="DocumentTextResult.Truncated"/>；扫描件 PDF 明确提示改传截图。
/// 同时产出 <see cref="DocumentTextResult.Sections"/> 结构化片段（md 按标题、docx 按标题样式、
/// pdf 按页、其余整体），供知识库标题感知分块；<see cref="DocumentTextResult.Text"/> 语义保持不变。
/// </para>
/// </summary>
public sealed class DocumentTextExtractor(IOptions<AiOptions> options) : IDocumentTextExtractor
{
    private static readonly HashSet<string> PlainTextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".markdown", ".csv", ".json", ".log", ".xml", ".yaml", ".yml",
    };

    private static readonly Regex MarkdownHeading = new(@"^(#{1,6})\s+", RegexOptions.Compiled);

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".webp", ".gif", ".tif", ".tiff",
    };

    private static readonly string[] SupportedExtensionList =
        [.. PlainTextExtensions, ".docx", ".xlsx", ".pdf", .. ImageExtensions];

    /// <inheritdoc />
    public IReadOnlyCollection<string> SupportedExtensions => SupportedExtensionList;

    public Task<DocumentTextResult> ExtractAsync(ReadOnlyMemory<byte> content, string fileName,
        CancellationToken ct = default)
        => ExtractAsync(content, fileName,
            new DocumentExtractionLimits(options.Value.Attachment.MaxFileChars, options.Value.Attachment.MaxPdfPages), ct);

    public async Task<DocumentTextResult> ExtractAsync(ReadOnlyMemory<byte> content, string fileName,
        DocumentExtractionLimits limits, CancellationToken ct = default)
    {
        if (limits.MaxChars <= 0 || limits.MaxPdfPages <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(limits), "文档抽取上限必须大于零");
        }
        var extension = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();

        try
        {
            if (extension is ".md" or ".markdown")
            {
                return FromMarkdown(DecodeText(content.Span), limits);
            }
            if (PlainTextExtensions.Contains(extension))
            {
                return BuildFromSections([new DocumentSection(DecodeText(content.Span))], limits);
            }
            if (ImageExtensions.Contains(extension))
            {
                return FromImage(content.ToArray(), limits);
            }

            return extension switch
            {
                ".docx" => FromWord(content.ToArray(), limits),
                ".xlsx" => FromExcel(content.ToArray(), limits),
                ".pdf" => await FromPdfAsync(content, limits, ct),
                _ => DocumentTextResult.Fail(
                    $"暂不支持的文件类型：{extension}。支持 txt/md/csv/json/log/docx/xlsx/pdf 及常见图片（OCR）"),
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 第三方解析异常收口为可读文案（加密/损坏/不支持版本），不把原始堆栈透给用户
            return DocumentTextResult.Fail($"文件解析失败：{ex.Message}");
        }
    }

    /// <summary>无 BOM 时按 UTF-8 解码（非法字节替换为 �，避免脏数据整篇失败）</summary>
    private static string DecodeText(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return Encoding.Unicode.GetString(bytes[2..]);
        }
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return Encoding.BigEndianUnicode.GetString(bytes[2..]);
        }
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return Encoding.UTF8.GetString(bytes[3..]);
        }
        return Encoding.UTF8.GetString(bytes);
    }

    private static string Normalize(string text) => text.Replace("\r\n", "\n");

    /// <summary>把结构化片段拼成全文并校验上限；截断时退化为单个整体片段以守住字符上限。</summary>
    private static DocumentTextResult BuildFromSections(IReadOnlyList<DocumentSection> sections,
        DocumentExtractionLimits limits)
    {
        var normalized = sections
            .Select(section => section with { Text = Normalize(section.Text).Trim() })
            .Where(section => !string.IsNullOrWhiteSpace(section.Text))
            .ToList();
        if (normalized.Count == 0)
        {
            return DocumentTextResult.Fail("文件未包含可提取的文本");
        }

        var full = string.Join("\n", normalized.Select(section => section.Text));
        if (full.Length == 0)
        {
            return DocumentTextResult.Fail("文件未包含可提取的文本");
        }

        if (full.Length > limits.MaxChars)
        {
            var truncatedText = full[..limits.MaxChars];
            return DocumentTextResult.Ok(truncatedText, [new DocumentSection(truncatedText)], truncated: true);
        }
        return DocumentTextResult.Ok(full, normalized);
    }

    private static DocumentTextResult FromMarkdown(string text, DocumentExtractionLimits limits)
    {
        var normalized = Normalize(text).Trim();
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
            if (match.Success)
            {
                Flush();
                level = match.Groups[1].Value.Length;
                heading = line.TrimStart('#').Trim();
                buffer.Add(line);
            }
            else
            {
                buffer.Add(line);
            }
        }
        Flush();

        return sections.Count == 0
            ? BuildFromSections([new DocumentSection(normalized)], limits)
            : BuildFromSections(sections, limits);
    }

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

        foreach (var paragraph in document.Paragraphs)
        {
            var text = paragraph.Text ?? string.Empty;
            var paragraphLevel = TryHeadingLevel(paragraph);
            if (paragraphLevel is not null && !string.IsNullOrWhiteSpace(text))
            {
                Flush();
                level = paragraphLevel;
                heading = text.Trim();
                buffer.Add(text);
            }
            else
            {
                buffer.Add(text);
            }
        }
        foreach (var table in document.Tables)
        {
            foreach (var row in table.Rows)
            {
                buffer.Add(string.Join('\t', row.GetTableCells().Select(cell => cell.GetText())));
            }
        }
        Flush();

        return sections.Count == 0
            ? DocumentTextResult.Fail("文件未包含可提取的文本")
            : BuildFromSections(sections, limits);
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

    private static DocumentTextResult FromExcel(byte[] bytes, DocumentExtractionLimits limits)
    {
        using var workbook = new XSSFWorkbook(new MemoryStream(bytes));
        var evaluator = workbook.GetCreationHelper().CreateFormulaEvaluator();
        var formatter = new DataFormatter();
        var builder = new StringBuilder();

        for (var sheetIndex = 0; sheetIndex < workbook.NumberOfSheets; sheetIndex++)
        {
            var sheet = workbook.GetSheetAt(sheetIndex);
            builder.AppendLine(CultureInfo.InvariantCulture, $"[{sheet.SheetName}]");
            foreach (var row in sheet)
            {
                var cells = row.Select(cell => formatter.FormatCellValue(cell, evaluator)).ToList();
                if (cells.All(string.IsNullOrWhiteSpace))
                {
                    continue;
                }
                builder.AppendLine(string.Join('\t', cells));
                // 提前止损：超过单文件上限后无需继续遍历（BuildFromSections 会再精确截断）
                if (builder.Length > limits.MaxChars * 2)
                {
                    return BuildFromSections([new DocumentSection(builder.ToString())], limits);
                }
            }
        }
        return BuildFromSections([new DocumentSection(builder.ToString())], limits);
    }

    private static async Task<DocumentTextResult> FromPdfAsync(ReadOnlyMemory<byte> content,
        DocumentExtractionLimits limits, CancellationToken ct)
    {
        await Task.Yield();
        using var document = PdfDocument.Open(content.ToArray());
        var sections = new List<DocumentSection>();
        var truncated = false;

        foreach (var page in document.GetPages())
        {
            ct.ThrowIfCancellationRequested();
            if (sections.Count + 1 > limits.MaxPdfPages)
            {
                truncated = true;
                break;
            }

            sections.Add(new DocumentSection(page.Text ?? string.Empty, Page: page.Number));
            if (sections.Sum(section => section.Text.Length) > limits.MaxChars)
            {
                truncated = true;
                break;
            }
        }

        if (sections.All(section => string.IsNullOrWhiteSpace(section.Text)))
        {
            // 扫描件无文本层：尝试抽取每页内嵌图片并 OCR（SimdPaddleOCR），失败再明确提示。
            var ocrText = TryOcrScannedPdf(content.ToArray(), limits, ct);
            if (!string.IsNullOrWhiteSpace(ocrText))
            {
                return BuildFromSections([new DocumentSection(ocrText)], limits);
            }
            return DocumentTextResult.Fail(
                "该 PDF 未包含可提取的文本（可能是扫描件），请上传截图或可复制文本的 PDF", scanned: true);
        }

        var result = BuildFromSections(sections, limits);
        return truncated && result.Success ? result with { Truncated = true } : result;
    }

    /// <summary>图片文件 OCR：解码后交由 SimdPaddleOCR 识别；识别为空/失败则视为无文本。</summary>
    private static DocumentTextResult FromImage(byte[] bytes, DocumentExtractionLimits limits)
    {
        var text = PaddleOcrEngine.Instance.RecognizeImageBytes(bytes);
        if (string.IsNullOrWhiteSpace(text))
        {
            return DocumentTextResult.Fail("图片未识别出文本，请上传清晰、可辨识文字的图片");
        }
        return BuildFromSections([new DocumentSection(text.Trim())], limits);
    }

    /// <summary>扫描件 PDF：逐页抽取内嵌位图并 OCR，拼接文本；无可用图片则返回 null。</summary>
    private static string? TryOcrScannedPdf(byte[] content, DocumentExtractionLimits limits, CancellationToken ct)
    {
        var builder = new StringBuilder();
        var pages = 0;
        try
        {
            using var document = PdfDocument.Open(content);
            foreach (var page in document.GetPages())
            {
                ct.ThrowIfCancellationRequested();
                if (++pages > limits.MaxPdfPages)
                {
                    break;
                }
                foreach (var image in page.GetImages())
                {
                    if (!image.TryGetPng(out var png) || png is null || png.Length == 0)
                    {
                        continue;
                    }
                    var text = PaddleOcrEngine.Instance.RecognizeImageBytes(png.ToArray());
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        builder.AppendLine(text.Trim());
                    }
                }
                if (builder.Length > limits.MaxChars)
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // PDF 解析或 OCR 失败：降级为“无法提取”，不阻断抽取主流程。
            return null;
        }
        return builder.Length == 0 ? null : builder.ToString();
    }
}
