using System.Diagnostics;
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
/// <see cref="DocumentTextResult.Truncated"/>。图片直接 OCR。
/// </para>
/// <para>
/// <b>PDF 四级识别阶梯</b>（docs/PRD/PRD-13-扫描件与转曲PDF识别能力完善-v1.0.md §4.1）：
/// ① 文字层（零成本，保住原文精确子串）→ ② 内嵌位图 OCR（JBIG2/CCITT/JPEG 扫描页）→
/// ③ 整页渲染 + OCR（文字转曲、位图不可解码）→ ④ 仍无结果的页计入
/// <see cref="DocumentTextResult.UnreadablePages"/>，由消费方决定是否补一次视觉模型转录。
/// OCR 受页数与时长预算约束，预算耗尽即止损并注记，<b>不抛超时异常、不做整篇否决</b>。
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
public sealed class DocumentTextExtractor(IOptions<AiOptions> options, IDocumentPageRenderer pageRenderer)
    : IDocumentTextExtractor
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
            new DocumentExtractionLimits(options.Value.Attachment.MaxFileChars,
                options.Value.Attachment.MaxPdfPages,
                MaxOcrPages: options.Value.Attachment.PdfOcrMaxPages,
                OcrBudgetSeconds: options.Value.Attachment.PdfOcrBudgetSeconds,
                RenderDpi: options.Value.Attachment.PdfRenderDpi), ct);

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
    /// PDF 抽取四级阶梯：文字层 → 内嵌位图 OCR → 整页渲染 + OCR → 不可读页。
    /// <para>
    /// 第一遍只做文字层与内嵌位图，收集“仍无文本”的页；遍历结束后统一对这批页做整页渲染 + OCR，
    /// 避免为可读页付渲染成本。页序与 <see cref="DocumentSection.Page"/> 始终按 PDF 页号升序，
    /// 全文字符串仍是片段拼接结果（“原文子串”关系不变）。
    /// </para>
    /// </summary>
    private async Task<DocumentTextResult> FromPdfAsync(ReadOnlyMemory<byte> content,
        DocumentExtractionLimits limits, CancellationToken ct)
    {
        await Task.Yield();
        var bytes = content.ToArray();
        var budget = new OcrBudget(limits.MaxOcrPages, limits.OcrBudgetSeconds);
        var sections = new List<DocumentSection>();
        var pendingRender = new List<int>();
        var truncated = false;
        var ocrApplied = false;

        using (var document = PdfDocument.Open(bytes, PdfParsingOptions.Options))
        {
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
                    // 二级：内嵌位图（扫描页常把整页存成一张 JBIG2/CCITT/JPEG 位图）
                    var ocrText = await TryOcrEmbeddedImagesAsync(page, budget, ct).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(ocrText))
                    {
                        text = ocrText;
                        ocrApplied = true;
                    }
                    else
                    {
                        // 三级候选：文字转曲页既无文字层也无可解位图，留待整页渲染
                        pendingRender.Add(page.Number);
                    }
                }

                sections.Add(new DocumentSection(text, Page: page.Number));
                if (sections.Sum(section => section.Text.Length) > limits.MaxChars)
                {
                    truncated = true;
                    break;
                }
            }
        }

        var budgetSkipped = 0;
        if (pendingRender.Count > 0)
        {
            // 三级：整页渲染 + OCR，只为前两级无结果的页付成本
            var renderTargets = new List<int>(pendingRender.Count);
            foreach (var pageNumber in pendingRender)
            {
                if (!budget.TryConsume())
                {
                    break;
                }
                renderTargets.Add(pageNumber);
            }
            budgetSkipped = pendingRender.Count - renderTargets.Count;
            ocrApplied |= await FillByRenderedPagesAsync(bytes, renderTargets, sections, budget, limits, ct)
                .ConfigureAwait(false);
        }

        var unreadable = sections
            .Where(section => string.IsNullOrWhiteSpace(section.Text))
            .Select(section => section.Page ?? 0)
            .Where(page => page > 0)
            .ToList();

        if (sections.All(section => string.IsNullOrWhiteSpace(section.Text)))
        {
            // 全篇无可读文本：给可操作文案，而不是含糊的“解析失败”
            return DocumentTextResult.Fail(
                    "该 PDF 未包含可提取的文本（可能是扫描件或文字已转曲）：已尝试内嵌图像识别与整页识别。"
                    + "可改用支持视觉的模型重试，或把页面截图后以图片方式上传")
                with
                { UnreadablePages = unreadable };
        }

        var readable = sections.Where(section => !string.IsNullOrWhiteSpace(section.Text)).ToList();
        var result = BuildFromSections(readable, limits);
        return result with
        {
            Truncated = truncated || result.Truncated,
            OcrApplied = ocrApplied,
            UnreadablePages = unreadable,
            Note = BuildNote(unreadable, budgetSkipped)
        };
    }

    /// <summary>
    /// 三级：把待渲染页栅格化后交 OCR，识别结果按页回填；返回是否产出了文本。
    /// 单页渲染/识别失败只影响该页（留在 <paramref name="sections"/> 里保持空文本即视为不可读）。
    /// </summary>
    private async Task<bool> FillByRenderedPagesAsync(byte[] bytes, IReadOnlyList<int> pageNumbers,
        List<DocumentSection> sections, OcrBudget budget, DocumentExtractionLimits limits, CancellationToken ct)
    {
        if (pageNumbers.Count == 0 || !PaddleOcrEngine.Instance.IsAvailable)
        {
            return false;
        }
        IReadOnlyList<DocumentPageImage> images;
        try
        {
            images = await pageRenderer.RenderAsync(bytes, pageNumbers, limits.RenderDpi, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return false;
        }

        var applied = false;
        foreach (var image in images)
        {
            ct.ThrowIfCancellationRequested();
            if (budget.IsExhausted)
            {
                break;
            }
            string? text;
            try
            {
                text = await PaddleOcrEngine.Instance.RecognizeImageBytesAsync(image.Bytes, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                continue;
            }
            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }
            var index = sections.FindIndex(section => section.Page == image.Page);
            if (index < 0)
            {
                continue;
            }
            sections[index] = sections[index] with { Text = text.Trim() };
            applied = true;
        }
        return applied;
    }

    /// <summary>
    /// 二级：单页内嵌位图 OCR。页内所有可解码位图拼成一段文本；无可解码位图或识别为空返回 null。
    /// 每页最多占用一次页数预算（一张扫描页常常就是一整张位图）。
    /// </summary>
    private static async Task<string?> TryOcrEmbeddedImagesAsync(Page page, OcrBudget budget, CancellationToken ct)
    {
        if (budget.IsExhausted || !PaddleOcrEngine.Instance.IsAvailable)
        {
            return null;
        }
        var builder = new StringBuilder();
        var consumed = false;
        try
        {
            foreach (var image in page.GetImages())
            {
                if (!image.TryGetPng(out var png) || png is null || png.Length == 0)
                {
                    continue;
                }
                if (!consumed)
                {
                    if (!budget.TryConsume())
                    {
                        break;
                    }
                    consumed = true;
                }
                var text = await PaddleOcrEngine.Instance.RecognizeImageBytesAsync(png.ToArray(), ct)
                    .ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(text))
                {
                    builder.AppendLine(text.Trim());
                }
                if (budget.IsExhausted)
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
            // 单页 OCR 失败不影响其余页（该页进入渲染兜底/不可读）
        }
        return builder.Length == 0 ? null : builder.ToString();
    }

    /// <summary>不可读页提示：页码列表 + 因预算未处理页数；无不可读页返回 null。</summary>
    private static string? BuildNote(IReadOnlyList<int> unreadablePages, int budgetSkipped)
    {
        if (unreadablePages.Count == 0)
        {
            return null;
        }
        const int maxListed = 10;
        var listed = unreadablePages.Count <= maxListed
            ? string.Join('、', unreadablePages)
            : string.Join('、', unreadablePages.Take(maxListed)) + " 等";
        return budgetSkipped > 0
            ? $"第 {listed} 页未能识别文字（其中 {budgetSkipped} 页超出识别预算未处理），内容可能不完整"
            : $"第 {listed} 页未能识别文字，内容可能不完整";
    }

    /// <summary>图片文件 OCR：解码后交由 SimdPaddleOCR 识别；识别为空/失败则视为无文本。</summary>
    private static async Task<DocumentTextResult> FromImageAsync(byte[] bytes, DocumentExtractionLimits limits,
        CancellationToken ct)
    {
        var text = await PaddleOcrEngine.Instance.RecognizeImageBytesAsync(bytes, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(text))
        {
            return DocumentTextResult.Fail("图片未识别出文本，请上传清晰、可辨识文字的图片");
        }
        var result = BuildFromSections([new DocumentSection(text.Trim())], limits);
        return result.Success ? result with { OcrApplied = true } : result;
    }

    /// <summary>
    /// OCR 预算（页数 + 时长）：能否再尝试由这两条共同决定；
    /// 耗尽后剩余页直接进入不可读并在 <see cref="DocumentTextResult.Note"/> 注记，<b>不抛超时异常</b>。
    /// </summary>
    private sealed class OcrBudget
    {
        private readonly int _maxPages;
        private readonly TimeSpan _deadline;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private int _usedPages;

        public OcrBudget(int maxPages, int budgetSeconds)
        {
            _maxPages = Math.Max(0, maxPages);
            _deadline = TimeSpan.FromSeconds(Math.Max(0, budgetSeconds));
        }

        /// <summary>预算是否已耗尽（页数用尽或超时）。</summary>
        public bool IsExhausted => _usedPages >= _maxPages || _clock.Elapsed >= _deadline;

        /// <summary>占用一页预算；已耗尽时返回 false 且不占用。</summary>
        public bool TryConsume()
        {
            if (IsExhausted)
            {
                return false;
            }
            _usedPages++;
            return true;
        }
    }
}
