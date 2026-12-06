using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;

using NPOI.SS.UserModel;
using NPOI.XSSF.UserModel;
using NPOI.XWPF.UserModel;

using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace MudAdmin.Documents.Extraction;

/// <summary>
/// 文档文本抽取（对话附件 + 知识结构化索引 + AI 文档读取）：txt/md/csv/json/log/docx/xlsx/pptx/pdf/图片。
/// <para>
/// 全部走内存流，不落临时文件；超长按 <see cref="DocumentExtractionLimits.MaxChars"/> 截断并标记
/// <see cref="DocumentTextResult.Truncated"/>。图片直接 OCR；PDF 逐页判定，无文本层的页会抽取内嵌位图 OCR
/// （混合型扫描件不漏页），并标记 <see cref="DocumentTextResult.OcrApplied"/>。
/// </para>
/// <para>
/// 同时产出 <see cref="DocumentTextResult.Sections"/> 结构化片段（md 按标题、docx 按标题样式、
/// pdf/pptx 按页、其余整体），供知识库标题感知分块；<see cref="DocumentTextResult.Text"/> 语义保持不变。
/// </para>
/// <para>
/// 重型同步解析（NPOI/PdfPig）在进入前先做字节硬校验，超限直接返回可读错误；
/// 解析过程响应取消令牌，避免超时后仍占用线程（docs/PRD/PRD-AI文档工具能力完善-v1.0.md M0-1/M0-2）。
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

    private static readonly HashSet<string> LegacyOfficeExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".doc", ".xls", ".ppt",
    };

    private static readonly HashSet<string> UnreadableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".zip", ".rar", ".7z", ".mp3", ".mp4", ".webm", ".wav",
    };

    private static readonly XNamespace DrawingNamespace = "http://schemas.openxmlformats.org/drawingml/2006/main";

    private static readonly string[] SupportedExtensionList =
        [.. PlainTextExtensions, ".docx", ".xlsx", ".pptx", ".pdf", .. ImageExtensions];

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

        // 前置硬校验：超限文件不进入 NPOI/PdfPig 同步解析（避免白跑一趟并长时间占线程）
        if (limits.MaxBytes > 0 && content.Length > limits.MaxBytes)
        {
            return DocumentTextResult.Fail(
                $"文档超过 AI 读取上限（{Math.Max(1, limits.MaxBytes / (1024 * 1024))}MB），建议导入知识库后问答");
        }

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
                return await FromImageAsync(content.ToArray(), limits, ct).ConfigureAwait(false);
            }
            if (LegacyOfficeExtensions.Contains(extension))
            {
                return DocumentTextResult.Fail($"暂不支持 {extension} 旧格式，请另存为 {extension}x 后重试");
            }
            if (UnreadableExtensions.Contains(extension))
            {
                return DocumentTextResult.Fail("该文件类型不属于可读文档（压缩包/音视频），请上传文本类文档");
            }

            return extension switch
            {
                ".docx" => FromWord(content.ToArray(), limits),
                ".xlsx" => FromExcel(content.ToArray(), limits),
                ".pptx" => FromPptx(content.ToArray(), limits),
                ".pdf" => await FromPdfAsync(content, limits, ct).ConfigureAwait(false),
                _ => DocumentTextResult.Fail(
                    $"暂不支持的文件类型：{extension}。支持 txt/md/csv/json/log/docx/xlsx/pptx/pdf 及常见图片（OCR）"),
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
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
        var rowCount = 0;
        var truncated = false;

        for (var sheetIndex = 0; sheetIndex < workbook.NumberOfSheets; sheetIndex++)
        {
            var sheet = workbook.GetSheetAt(sheetIndex);
            builder.AppendLine(CultureInfo.InvariantCulture, $"[{sheet.SheetName}]");
            foreach (var row in sheet)
            {
                // 表格行数硬上限：超限即止损，不继续遍历整本工作簿
                if (++rowCount > limits.MaxTableRows)
                {
                    truncated = true;
                    break;
                }
                var cells = row.Select(cell => formatter.FormatCellValue(cell, evaluator)).ToList();
                if (cells.All(string.IsNullOrWhiteSpace))
                {
                    continue;
                }
                builder.AppendLine(string.Join('\t', cells));
                // 提前止损：超过单文件上限后无需继续遍历（BuildFromSections 会再精确截断）
                if (builder.Length > limits.MaxChars * 2)
                {
                    truncated = true;
                    break;
                }
            }
            if (truncated)
            {
                break;
            }
        }
        var result = BuildFromSections([new DocumentSection(builder.ToString())], limits);
        return truncated && result.Success ? result with { Truncated = true } : result;
    }

    /// <summary>
    /// pptx 读取（零依赖 Zip+XML）：按 <c>ppt/slides/slideN.xml</c> 顺序取 <c>a:t</c> 文本，
    /// 以 <c>a:p</c> 为段落；每页一个结构化片段，页数复用 <see cref="DocumentExtractionLimits.MaxPdfPages"/>。
    /// </summary>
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
        var truncated = false;
        foreach (var (name, order) in slides)
        {
            if (sections.Count + 1 > limits.MaxPdfPages)
            {
                truncated = true;
                break;
            }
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
            if (sections.Sum(section => section.Text.Length) > limits.MaxChars)
            {
                truncated = true;
                break;
            }
        }

        var result = sections.Count == 0
            ? DocumentTextResult.Fail("文件未包含可提取的文本")
            : BuildFromSections(sections, limits);
        return truncated && result.Success ? result with { Truncated = true } : result;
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

    /// <summary>
    /// PDF 抽取：逐页取文本层；单页无文本时抽取该页内嵌位图 OCR（混合型扫描件不漏页）。
    /// OCR 失败只影响该页，最终在 <see cref="DocumentTextResult.Note"/> 说明“部分页面未能识别”。
    /// </summary>
    private static async Task<DocumentTextResult> FromPdfAsync(ReadOnlyMemory<byte> content,
        DocumentExtractionLimits limits, CancellationToken ct)
    {
        await Task.Yield();
        using var document = PdfDocument.Open(content.ToArray());
        var sections = new List<DocumentSection>();
        var truncated = false;
        var ocrApplied = false;
        var ocrFailed = false;

        foreach (var page in document.GetPages())
        {
            ct.ThrowIfCancellationRequested();
            if (sections.Count + 1 > limits.MaxPdfPages)
            {
                truncated = true;
                break;
            }

            var text = page.Text ?? string.Empty;
            if (string.IsNullOrWhiteSpace(text))
            {
                var (ocrText, failed) = await TryOcrPageAsync(page, ct).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(ocrText))
                {
                    text = ocrText;
                    ocrApplied = true;
                }
                else if (failed)
                {
                    ocrFailed = true;
                }
            }

            sections.Add(new DocumentSection(text, Page: page.Number));
            if (sections.Sum(section => section.Text.Length) > limits.MaxChars)
            {
                truncated = true;
                break;
            }
        }

        if (sections.All(section => string.IsNullOrWhiteSpace(section.Text)))
        {
            // 全篇无文本层且 OCR 未产出：明确告诉用户这是扫描件，而不是“解析失败”
            return DocumentTextResult.Fail(
                "该 PDF 未包含可提取的文本（可能是扫描件），请上传截图或可复制文本的 PDF", scanned: true);
        }

        var result = BuildFromSections(sections, limits);
        if (!result.Success)
        {
            return result;
        }
        return result with
        {
            Truncated = truncated || result.Truncated,
            OcrApplied = ocrApplied,
            Note = ocrFailed ? "部分页面未能识别文字，内容可能不完整" : null
        };
    }

    /// <summary>单页内嵌位图 OCR：返回识别文本；<c>Failed</c> 表示尝试过 OCR 但未产出文本。</summary>
    private static async Task<(string? Text, bool Failed)> TryOcrPageAsync(Page page, CancellationToken ct)
    {
        var builder = new StringBuilder();
        var attempted = false;
        try
        {
            foreach (var image in page.GetImages())
            {
                if (!image.TryGetPng(out var png) || png is null || png.Length == 0)
                {
                    continue;
                }
                attempted = true;
                var text = await PaddleOcrEngine.Instance.RecognizeImageBytesAsync(png.ToArray(), ct)
                    .ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(text))
                {
                    builder.AppendLine(text.Trim());
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // 单页 OCR 失败不影响其余页
            return (null, true);
        }
        return (builder.Length == 0 ? null : builder.ToString(), attempted);
    }

    /// <summary>图片文件 OCR：解码后交由 SimdPaddleOCR 识别；识别为空/失败则视为无文本。</summary>
    private static async Task<DocumentTextResult> FromImageAsync(byte[] bytes, DocumentExtractionLimits limits,
        CancellationToken ct)
    {
        var text = await PaddleOcrEngine.Instance.RecognizeImageBytesAsync(bytes, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(text))
        {
            return DocumentTextResult.Fail("图片未识别出文本，请上传清晰、可辨识文字的图片", scanned: true);
        }
        var result = BuildFromSections([new DocumentSection(text.Trim())], limits);
        return result.Success ? result with { OcrApplied = true } : result;
    }
}
