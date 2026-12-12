using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using System.Threading.Channels;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Layout;
using MudAdmin.Documents.Extraction.Tables;

using NPOI.SS.UserModel;
using SkiaSharp;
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
/// <b>PDF 四级识别阶梯</b>（docs/需求说明-06-AI知识库.md §4.1）：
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
/// 解析过程响应取消令牌，避免超时后仍占用线程（docs/需求说明-05-AI.md M0-1/M0-2）。
/// </para>
/// <para>
/// 区域语义描述（迭代 F / BUG-01）经 <see cref="IServiceScopeFactory"/> 建子作用域解析：
/// 本器为单例，而描述器与配额预扣是 Scoped（与 AiModelRegistry/McpClientToolSource 同口径）。
/// </para>
/// </summary>
public sealed partial class DocumentTextExtractor(IOptions<AiOptions> options, IDocumentPageRenderer pageRenderer,
    IDocumentPageNormalizer normalizer, IDocumentLayoutAnalyzer layoutAnalyzer, IDocumentOcrEngine ocrEngine,
    ILogger<DocumentTextExtractor>? logger = null, IServiceScopeFactory? scopeFactory = null,
    TimeProvider? timeProvider = null)
    : IDocumentTextExtractor
{
    /// <summary>页内展平预留（秒）：全尺寸 UVDoc 推理成本高，剩余预算不足时跳过展平但不影响方向校正。</summary>
    private static readonly TimeSpan UnwarpReserve = TimeSpan.FromSeconds(5);

    /// <summary>版面阶段预留（秒）：低于该值时不再启动版面/表格推理，保住正文 OCR 预算。</summary>
    private static readonly TimeSpan LayoutReserve = TimeSpan.FromSeconds(3);

    /// <summary>印章阶段预留（秒）：低于该值时印章区域按正文保留（内容不丢）。</summary>
    private static readonly TimeSpan SealReserve = TimeSpan.FromSeconds(2);

    /// <summary>单张表格结构预留（秒）：逐表判断，不足则该表降级为区域文本。</summary>
    private static readonly TimeSpan TableReserve = TimeSpan.FromSeconds(1.5);

    private static readonly IReadOnlyDictionary<int, string> EmptySeals = new Dictionary<int, string>();

    private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;

    /// <summary>日志器统一归一（构造参数可选，缺省用空日志器，避免各处判空）。</summary>
    private readonly ILogger<DocumentTextExtractor> _logger = logger ?? NullLogger<DocumentTextExtractor>.Instance;

    private static readonly HashSet<string> PlainTextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".markdown", ".csv", ".json", ".log", ".xml", ".yaml", ".yml",
    };

    private static readonly Regex MarkdownHeading = new(@"^(#{1,6})\s+", RegexOptions.Compiled);

    /// <summary>图注配对时允许“图片底边”高出“图注顶边”的垂直容差（pt）：图注通常在图下方一行内。</summary>
    private const double CaptionTolerance = 24;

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
            DocumentExtractionLimitsFactory.ForAttachment(options.Value.Attachment, options.Value.Rag), ct);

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
            .ToList();

        // 空正文的区域片段（图形/表格/印章）必须存活到索引侧，否则该区域在知识库中彻底不存在（BUG-01）；
        // 因此只判“是否完全没有文字”，不再把空片段过滤掉。
        if (normalized.All(section => string.IsNullOrWhiteSpace(section.Text)))
        {
            return DocumentTextResult.Fail("文件未包含可提取的文本");
        }

        var full = string.Join("\n", normalized.Select(section => section.Text));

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
            if (paragraphLevel is not null && !string.IsNullOrWhiteSpace(text)
                && HeadingGuards.IsPlausibleHeading(text))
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
        var sections = new List<DocumentSection>();
        var rowCount = 0;
        var truncated = false;
        var totalChars = 0;

        for (var sheetIndex = 0; sheetIndex < workbook.NumberOfSheets; sheetIndex++)
        {
            var sheet = workbook.GetSheetAt(sheetIndex);
            sections.Add(new DocumentSection($"[{sheet.SheetName}]"));
            var rows = new List<ExcelRow>();
            foreach (var row in sheet)
            {
                // 表格行数硬上限：超限即止损，不继续遍历整本工作簿
                if (++rowCount > limits.MaxTableRows)
                {
                    truncated = true;
                    break;
                }
                // 按列号补齐空列：合并表头常在中间留空单元格，直接 ToList 会丢失列对齐。
                var cells = new List<string>();
                foreach (var cell in row)
                {
                    while (cells.Count < cell.ColumnIndex)
                    {
                        cells.Add(string.Empty);
                    }
                    var value = formatter.FormatCellValue(cell, evaluator);
                    if (cell.ColumnIndex < cells.Count)
                    {
                        cells[cell.ColumnIndex] = value;
                    }
                    else
                    {
                        cells.Add(value);
                    }
                }
                rows.Add(new ExcelRow(row.RowNum, cells));
            }

            var merged = new List<ExcelMergedRange>(sheet.NumMergedRegions);
            for (var index = 0; index < sheet.NumMergedRegions; index++)
            {
                var region = sheet.GetMergedRegion(index);
                merged.Add(new ExcelMergedRange(region.FirstRow, region.LastRow,
                    region.FirstColumn, region.LastColumn));
            }
            AppendExcelSheet(sections, rows, merged, limits, ref totalChars, ref truncated);
            if (truncated)
            {
                break;
            }
        }

        var result = BuildFromSections(sections, limits);
        return truncated && result.Success ? result with { Truncated = true } : result;
    }

    /// <summary>
    /// Excel 单表处理：命中合并表头时按「表头层级行 + 列名\t值」逐数据行成段，
    /// 让 Recursive 表格感知切片后每片自带列名；普通/无表头工作簿保持逐行输出。
    /// </summary>
    private static void AppendExcelSheet(List<DocumentSection> sections, List<ExcelRow> rows,
        IReadOnlyList<ExcelMergedRange> merged, DocumentExtractionLimits limits,
        ref int totalChars, ref bool truncated)
    {
        var nonEmpty = rows.Where(row => row.Cells.Any(cell => !string.IsNullOrWhiteSpace(cell))).ToList();
        if (nonEmpty.Count == 0)
        {
            return;
        }

        var headerRows = HasComplexHeader(merged) ? DetectHeaderRows(rows) : 1;
        // 没有数据行（例如单行台账）时层级表头无收益，保持逐行原文，避免把同一行当表头吞掉。
        if (headerRows >= nonEmpty.Count || (headerRows <= 1 && !RowLooksLikeHeader(nonEmpty[0].Cells)))
        {
            foreach (var row in nonEmpty)
            {
                var line = string.Join('\t', row.Cells).TrimEnd();
                if (line.Length == 0)
                {
                    continue;
                }
                sections.Add(new DocumentSection(line));
                totalChars += line.Length + 1;
                if (totalChars > limits.MaxChars * 2)
                {
                    truncated = true;
                    return;
                }
            }
            return;
        }

        var maxColumns = rows.Take(headerRows).Select(row => row.Cells.Count).DefaultIfEmpty(0).Max();
        foreach (var row in rows.Skip(headerRows))
        {
            maxColumns = Math.Max(maxColumns, row.Cells.Count);
        }
        if (maxColumns == 0)
        {
            return;
        }

        var headers = BuildHierarchicalHeaders(rows, headerRows, merged, maxColumns);
        var dataAdded = false;
        foreach (var row in rows.Skip(headerRows))
        {
            if (row.Cells.All(string.IsNullOrWhiteSpace))
            {
                continue;
            }
            var values = new string[maxColumns];
            for (var column = 0; column < maxColumns; column++)
            {
                values[column] = column < row.Cells.Count ? row.Cells[column] : string.Empty;
            }
            var text = string.Join('\t', headers) + "\n" + string.Join('\t', values).TrimEnd();
            sections.Add(new DocumentSection(text));
            dataAdded = true;
            totalChars += text.Length + 1;
            if (totalChars > limits.MaxChars * 2)
            {
                truncated = true;
                return;
            }
        }

        if (!dataAdded)
        {
            // 只有表头没有数据行时也保留表头，避免空表整表丢失。
            sections.Add(new DocumentSection(string.Join('\t', headers)));
        }
    }

    /// <summary>前两行存在合并单元格即视为复杂表头（`_has_complex_header_structure`）。</summary>
    private static bool HasComplexHeader(IReadOnlyList<ExcelMergedRange> merged)
        => merged.Any(range => range.FirstRow <= 1);

    /// <summary>自第 2 行起最多连续探测 5 行表头（`_detect_header_rows`）。</summary>
    private static int DetectHeaderRows(IReadOnlyList<ExcelRow> rows)
    {
        if (rows.Count < 2)
        {
            return 1;
        }
        var headerRows = 1;
        var maxCheck = Math.Min(5, rows.Count);
        for (var index = 1; index < maxCheck; index++)
        {
            if (RowLooksLikeHeader(rows[index].Cells))
            {
                headerRows = index + 1;
            }
            else
            {
                break;
            }
        }
        return headerRows;
    }

    /// <summary>表头行启发式：非空单元格中"像表头"的数量不少于"像数据"的数量。</summary>
    private static bool RowLooksLikeHeader(IReadOnlyList<string> cells)
    {
        var headerLike = 0;
        var dataLike = 0;
        var nonEmpty = 0;
        foreach (var cell in cells)
        {
            if (string.IsNullOrWhiteSpace(cell))
            {
                continue;
            }
            nonEmpty++;
            var value = cell.Trim();
            if (LooksLikeHeader(value))
            {
                headerLike++;
            }
            else if (LooksLikeData(value))
            {
                dataLike++;
            }
        }
        // 只要出现数据型单元格就停止探测，避免把全中文数据行误吞为表头。
        return nonEmpty > 0 && headerLike > 0 && dataLike == 0;
    }

    private static bool LooksLikeHeader(string value)
    {
        if (value.Length == 0)
        {
            return false;
        }
        if (value.Any(character => character > 127))
        {
            return true;
        }
        if (value.Count(char.IsLetter) >= 2)
        {
            return true;
        }
        return value.Any(character => "()：:（）_-".Contains(character, StringComparison.Ordinal));
    }

    private static bool LooksLikeData(string value)
    {
        if (value.Length == 1 && "YNMX/-".Contains(value, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        var compact = value.Replace(".", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace(",", string.Empty, StringComparison.Ordinal);
        if (compact.Length > 0 && compact.All(char.IsDigit))
        {
            return true;
        }
        return value.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && value.Length <= 10;
    }

    /// <summary>逐列跨表头行取值，用 "-" 连接（如 <c>地区-省</c>）；无效片段被过滤。</summary>
    private static List<string> BuildHierarchicalHeaders(IReadOnlyList<ExcelRow> rows, int headerRows,
        IReadOnlyList<ExcelMergedRange> merged, int maxColumns)
    {
        var headers = new List<string>(maxColumns);
        for (var column = 0; column < maxColumns; column++)
        {
            var parts = new List<string>();
            for (var rowIndex = 0; rowIndex < headerRows && rowIndex < rows.Count; rowIndex++)
            {
                var value = GetMergedValue(rows, merged, rows[rowIndex], column)
                            ?? GetCellValue(rows[rowIndex], column);
                var trimmed = value?.Trim();
                if (string.IsNullOrEmpty(trimmed)
                    || !IsValidHeaderPart(trimmed)
                    || parts.Contains(trimmed, StringComparer.Ordinal))
                {
                    continue;
                }
                parts.Add(trimmed);
            }
            headers.Add(parts.Count > 0 ? string.Join('-', parts) : $"Column_{column + 1}");
        }
        return headers;
    }

    private static string? GetMergedValue(IReadOnlyList<ExcelRow> rows,
        IReadOnlyList<ExcelMergedRange> merged, ExcelRow row, int column)
    {
        foreach (var range in merged)
        {
            if (row.RowIndex < range.FirstRow || row.RowIndex > range.LastRow
                || column < range.FirstColumn || column > range.LastColumn)
            {
                continue;
            }
            var anchor = rows.FirstOrDefault(item => item.RowIndex == range.FirstRow);
            return anchor is null ? null : GetCellValue(anchor, range.FirstColumn);
        }
        return null;
    }

    private static string? GetCellValue(ExcelRow row, int column)
        => column >= 0 && column < row.Cells.Count ? row.Cells[column] : null;

    private static bool IsValidHeaderPart(string value)
    {
        if (value.Length == 1 && "YNMX".Contains(value, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        var compact = value.Replace(".", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace(",", string.Empty, StringComparison.Ordinal);
        if (compact.Length > 0 && compact.All(char.IsDigit))
        {
            return false;
        }
        return value is not ("/" or "-" or "+" or "*" or "=");
    }

    private sealed record ExcelRow(int RowIndex, List<string> Cells);

    private readonly record struct ExcelMergedRange(int FirstRow, int LastRow, int FirstColumn, int LastColumn);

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
    /// PDF 统一页面结构流水线（docs/需求说明-06-AI知识库.md §4.1）：
    /// <list type="number">
    /// <item>页面清单与文本层判定（PdfPig 一次打开，同时供取单词）；</item>
    /// <item>逐页渲染（渲染端口唯一入口，流式）；</item>
    /// <item>OCR 页归一化（方向/展平）；</item>
    /// <item>版面分析（所有页，结构开关关闭时跳过）；</item>
    /// <item>文本源选择（文字层单词 或 OCR 行框）；</item>
    /// <item>区域归属与阅读顺序；</item>
    /// <item>组合（标题/正文/表格/图形/图注/公式/印章/页码）；</item>
    /// <item>跨页合并（按 Kind 收窄）。</item>
    /// </list>
    /// <para>
    /// <b>坐标只在归一化空间内做排序与归属</b>：旋转页的区域/行框都在“正向光栅”空间里比较，
    /// 只有输出到 <see cref="DocumentSection.Top"/>/<see cref="DocumentSection.Left"/> 时才逆映射回
    /// 原始显示坐标。若先逆映射再排序，横向页的 Top 会变成视觉上的 Left，阅读顺序立即错乱。
    /// </para>
    /// <para>
    /// 预算：OCR 页（无文字层/转曲/乱码页）的归一化、版面、表结构、印章、识别共享同一时间窗
    /// （<see cref="DocumentExtractionLimits.OcrBudgetSeconds"/>），每页开始前复查；文字层页的版面成本
    /// 与改造前一致，不占识别预算（否则 300 页数字文档会被版面挤掉正文）。
    /// </para>
    /// </summary>
    private async Task<DocumentTextResult> FromPdfAsync(ReadOnlyMemory<byte> content,
        DocumentExtractionLimits limits, CancellationToken ct)
    {
        await Task.Yield();
        var runStart = _clock.GetTimestamp();
        var bytes = content.ToArray();
        var budget = new ExtractBudget(limits.MaxOcrPages, limits.OcrBudgetSeconds, _clock);
        var engineAvailable = ocrEngine.IsAvailable;
        var run = new PageRun();
        var sections = new List<DocumentSection>();
        var truncated = false;
        var budgetSkipped = 0;
        var producedChars = 0;

        using var textDocument = PdfDocument.Open(bytes, PdfParsingOptions.Options);
        var pageCount = Math.Min(textDocument.NumberOfPages, Math.Max(1, limits.MaxPdfPages));
        if (textDocument.NumberOfPages > limits.MaxPdfPages)
        {
            truncated = true;
        }
        var pageNumbers = Enumerable.Range(1, pageCount).ToList();

        // 页面流水线（docs/需求说明-06-AI知识库.md §4.1 D2）：渲染端流式产出，N 个 worker 并发处理，
        // 消费端按页号顺序归并——Sections 顺序、MaxChars 截断点与串行完全一致。
        var workerCount = Math.Max(1, Math.Min(Math.Clamp(limits.Ocr.Concurrency, 1, 16), pageCount));
        // 字符截断信号：达到 MaxChars 后停止继续渲染后续页（并发流水线下的“立即止损”）
        using var overflowCts = new CancellationTokenSource();
        var channel = Channel.CreateBounded<DocumentPageImage>(new BoundedChannelOptions(workerCount * 2)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = false,
            SingleWriter = true,
        });
        var outcomes = new PageOutcome?[pageCount];
        var renderedPages = new HashSet<int>();

        var producer = Task.Run(async () =>
        {
            try
            {
                await foreach (var image in pageRenderer
                               .RenderPagesAsync(bytes, pageNumbers, limits.RenderDpi, ct)
                               .ConfigureAwait(false))
                {
                    await channel.Writer.WriteAsync(image, overflowCts.Token).ConfigureAwait(false);
                    lock (renderedPages)
                    {
                        renderedPages.Add(image.Page);
                    }
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // 字符截断：正常停止渲染（非错误，不记日志）
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                // 渲染异常不阻断已在途的页；记录首个异常供全篇无产出时归类
                Log.RenderFailed(_logger, exception);
            }
            finally
            {
                channel.Writer.Complete();
            }
        }, ct);

        var workers = Enumerable.Range(0, workerCount)
            .Select(_ => Task.Run(async () =>
            {
                // PdfPig 文档实例非线程安全：每个 worker 独立打开同一份只读字节，避免共享解析状态
                using var workerDocument = PdfDocument.Open(bytes, PdfParsingOptions.Options);
                try
                {
                    await foreach (var image in channel.Reader.ReadAllAsync(ct).ConfigureAwait(false))
                    {
                        PageOutcome outcome;
                        try
                        {
                            outcome = await ProcessPdfPageAsync(workerDocument.GetPage(image.Page), image, limits,
                                budget, engineAvailable, ct).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch (Exception exception)
                        {
                            // 单页异常降级为“该页无产出”，其余页继续（不做整篇否决）
                            Log.PageProcessingFailed(_logger, image.Page, exception);
                            outcome = PageOutcome.Failed(image.Page);
                        }
                        outcomes[image.Page - 1] = outcome;
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
            }, ct))
            .ToArray();

        await producer.ConfigureAwait(false);
        await Task.WhenAll(workers).ConfigureAwait(false);

        HashSet<int> rendered;
        lock (renderedPages)
        {
            rendered = [.. renderedPages];
        }

        // 渲染失败/被跳过的页：主线程顺序补齐（渲染失败的页通常极少，保持与串行一致的顺序语义）
        foreach (var pageNumber in pageNumbers.Where(page => !rendered.Contains(page)).OrderBy(page => page))
        {
            ct.ThrowIfCancellationRequested();
            var outcome = await ProcessUnrenderedPageAsync(textDocument.GetPage(pageNumber), limits, budget,
                    engineAvailable, ct)
                .ConfigureAwait(false);
            outcomes[pageNumber - 1] = outcome;
        }

        // 按页号有序归并（单线程，杜绝共享可变状态）
        foreach (var outcome in outcomes)
        {
            if (outcome is null)
            {
                continue;
            }
            if (truncated)
            {
                // 已达字符上限：后续页不再计入（与串行 break 语义一致）
                break;
            }
            run.Merge(outcome);
            budgetSkipped += outcome.BudgetSkipped;
            sections.AddRange(outcome.Sections);
            producedChars += CharsOf(outcome.Sections);
            if (producedChars > limits.MaxChars)
            {
                truncated = true;
                overflowCts.Cancel();
            }
        }

        // 不可读页 = 该页没有产出任何非空片段：引擎不可用、预算耗尽、
        // 渲染/识别失败、没有文字层也没有可解内嵌位图，都归入此列，
        // 由消费方决定是否补一次视觉模型转录（不能只统计“产出了空片段”的页，
        // 否则预算跳过的页会静默消失，扫描件看起来像“只有 1 页不可读”）。
        var readablePages = sections
            .Where(section => !string.IsNullOrWhiteSpace(section.Text))
            .Select(section => section.Page ?? 0)
            .Where(page => page > 0)
            .ToHashSet();
        var unreadable = pageNumbers
            .Where(page => !readablePages.Contains(page))
            .ToList();
        var distinctOcrPages = run.OcrPages.Order().ToList();

        // 跨页元素合并：只让 Body 参与段落续接、Table 参与表头续接（docs/需求说明-06-AI知识库.md §5.9）
        if (sections.Count > 1)
        {
            sections = [.. CrossPageSectionMerger.Merge(sections)];
        }

        if (_logger.IsEnabled(LogLevel.Information))
        {
            var ocrModelSize = limits.OcrModelSize.ToString();
            var elapsedMs = ElapsedMs(runStart);
            Log.ExtractionCompleted(_logger, ocrModelSize, limits.Ocr.Concurrency,
                limits.Ocr.DigestKey, pageCount, distinctOcrPages.Count, run.StructurePages,
                run.OcrAverageConfidence, elapsedMs);
        }

        if (sections.All(section => string.IsNullOrWhiteSpace(section.Text)))
        {
            // 全篇无可读文本：按真实失败原因给可操作文案，不谎称“已尝试识别”（FR-OCR-4）。
            var failureKind = ResolveNoTextFailureKind(engineAvailable, budgetSkipped, distinctOcrPages, run);
            return DocumentTextResult.Fail(BuildNoTextError(failureKind)) with
            {
                UnreadablePages = unreadable,
                OcrFailureKind = failureKind,
                Diagnostics = run.ToDiagnostics(limits),
            };
        }

        var result = BuildFromSections(sections, limits);
        return result with
        {
            Truncated = truncated || result.Truncated,
            OcrPages = distinctOcrPages,
            LayoutApplied = run.StructurePages > 0,
            UnreadablePages = unreadable,
            Note = BuildNote(unreadable, budgetSkipped, run),
            Diagnostics = run.ToDiagnostics(limits),
        };
    }

    /// <summary>
    /// 处理一张已渲染的 PDF 页：文本层判定 → 归一化（仅 OCR 页）→ 整页 OCR → 版面 → 印章 → 表格结构。
    /// <para>
    /// <b>执行顺序</b>固定为：方向校正 → 展平 → 整页 OCR → 版面 → 印章 → 表格结构（docs/需求说明-06-AI知识库.md §4.3）；
    /// <b>降级优先级</b>（先砍谁）固定为：印章 → 表格结构 → 版面 → 整页 OCR，每阶段前检查剩余预算与预留。
    /// </para>
    /// <para>
    /// <b>页级超时</b>：<c>CancellationTokenSource.CancelAfter</c> 只能阻断阶段之间——组件推理是同步 P/Invoke，
    /// 正在执行的推理无法被抢占；超时语义是“止损”而非“中断”。
    /// </para>
    /// <para><b>乱码兜底</b>：原文先备份，OCR 成功才覆盖；OCR 失败/被跳过时保留原文并注记，绝不“先删后补”。</para>
    /// </summary>
    private async Task<PageOutcome> ProcessPdfPageAsync(Page page, DocumentPageImage image,
        DocumentExtractionLimits limits, ExtractBudget budget, bool engineAvailable, CancellationToken ct)
    {
        var pageNumber = image.Page;
        var tally = new PageTally();
        var start = _clock.GetTimestamp();
        var originalText = page.Text ?? string.Empty;
        var hasTextLayer = !string.IsNullOrWhiteSpace(originalText);
        var garbled = hasTextLayer && IsGarbledPage(page, originalText);

        // 乱码页：本地 OCR 能表达就清空文字层走识别；不能表达则保留原文（内容优先，绝不因识别失败丢内容）
        if (garbled)
        {
            if (engineAvailable && PdfGarbledTextDetector.CanOcrRepresent(originalText))
            {
                tally.Reason("garbled-cleared");
            }
            else
            {
                tally.GarbledKept.Add(pageNumber);
                tally.Reason("garbled-kept-original");
                tally.TextSource = "TextLayer";
                return new PageOutcome(pageNumber, "TextLayer",
                    [new DocumentSection(originalText.Trim(), Page: pageNumber)],
                    0, ElapsedMs(start), null, false, false, tally);
            }
        }

        // 文字层页：零 OCR、零归一化，只做版面结构（与改造前成本一致）
        if (!garbled && hasTextLayer)
        {
            var spans = PdfTextLines.ExtractWords(page);
            var layout = await layoutAnalyzer.AnalyzeAsync(image, ct).ConfigureAwait(false);
            if (layout is null)
            {
                tally.Reason(layoutAnalyzer.UnavailableReason ?? "layout-unavailable");
            }
            else
            {
                tally.StructurePages = 1;
                if (layout.Note is { Length: > 0 } note)
                {
                    tally.Reason(note);
                }
            }
            var descriptions = await DescribeRegionsAsync(layout, spans, image, limits, tally, ct)
                .ConfigureAwait(false);
            var pageSections = Assemble(originalText, spans, layout, null, pageNumber, image,
                limits, EmptySeals, tally, descriptions);
            tally.TextSource = "TextLayer";
            return new PageOutcome(pageNumber, "TextLayer", pageSections, 0, ElapsedMs(start),
                ConsolidateReason(tally), false, false, tally);
        }

        // OCR 页：先占页数预算；页数或时间任一耗尽则该页不再尝试
        if (!engineAvailable)
        {
            tally.Reason("ocr-unavailable");
            return new PageOutcome(pageNumber, "None", [], 0, ElapsedMs(start), ConsolidateReason(tally),
                false, false, tally);
        }
        if (budget.IsExhausted || !budget.TryConsume(pageNumber))
        {
            return await SkipForBudgetAsync(originalText, garbled, pageNumber, start, budget, tally, ct)
                .ConfigureAwait(false);
        }

        using var pageCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (limits.Ocr.PageTimeoutSeconds > 0)
        {
            pageCts.CancelAfter(TimeSpan.FromSeconds(limits.Ocr.PageTimeoutSeconds));
        }
        var pageCt = pageCts.Token;

        try
        {
            // 1+2 方向校正 / 展平：展平是全尺寸推理，仅在剩余预算高于预留时执行（ docs/需求说明-06-AI知识库.md §4.3）
            var allowUnwarp = limits.UnwarpEnabled && budget.Remaining > UnwarpReserve;
            if (limits.UnwarpEnabled && !allowUnwarp)
            {
                tally.Reason("unwarp-skipped-budget");
            }
            var normalized = await normalizer.NormalizeAsync(image,
                    NormalizationOf(limits, allowUnwarp), pageCt)
                .ConfigureAwait(false);
            tally.OrientationPages = normalized.OrientationDegrees != 0 ? 1 : 0;
            tally.UnwarpPages = normalized.Unwarped ? 1 : 0;
            foreach (var note in (normalized.Note ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                tally.Reason(note);
            }

            // 3 整页 OCR（必须）：执行顺序在版面之前，文字先拿到、结构再补
            if (budget.Level == BudgetLevel.Exhausted)
            {
                return await SkipForBudgetAsync(originalText, garbled, pageNumber, start, budget, tally, ct)
                    .ConfigureAwait(false);
            }

            var ocr = await ocrEngine.RecognizeAsync(normalized.Page.Bytes, pageCt).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(ocr.Text))
            {
                tally.Reason(ocr.FailureKind == DocumentOcrFailureKind.NoTextFound ? "ocr-no-text" : "ocr-failed");
                return new PageOutcome(pageNumber, "None", [], 0, ElapsedMs(start), ConsolidateReason(tally),
                    false, ocr.FailureKind == DocumentOcrFailureKind.Corrupted, tally);
            }
            tally.OcrPages.Add(pageNumber);
            tally.AddConfidence(ocr.Lines, limits.Ocr.LowConfidenceThreshold);

            // 4 版面：剩余预算不足时整页按纯文本输出（正文已到手，结构是增强）
            DocumentLayoutPage? ocrLayout = null;
            if (!limits.LayoutAnalysisEnabled)
            {
                tally.Reason("layout-disabled");
            }
            else if (budget.Remaining <= LayoutReserve)
            {
                tally.Reason("layout-skipped-budget");
            }
            else
            {
                ocrLayout = await layoutAnalyzer.AnalyzeAsync(normalized.Page, pageCt).ConfigureAwait(false);
                if (ocrLayout is null)
                {
                    tally.Reason(layoutAnalyzer.UnavailableReason ?? "layout-unavailable");
                }
                else
                {
                    tally.StructurePages = 1;
                    if (ocrLayout.Note is { Length: > 0 } note)
                    {
                        tally.Reason(note);
                    }
                }
            }

            // 5 印章：剩余预算不足时印章区域按正文保留（不丢文字）
            IReadOnlyDictionary<int, string> sealTexts;
            if (!limits.SealRecognitionEnabled)
            {
                sealTexts = EmptySeals;
            }
            else if (budget.Remaining <= SealReserve)
            {
                tally.Reason("seal-skipped-budget");
                sealTexts = EmptySeals;
            }
            else
            {
                sealTexts = ocrLayout is not null
                    ? await RecognizeSealsAsync(ocrLayout, normalized.Page, pageCt).ConfigureAwait(false)
                    : EmptySeals;
            }

            // 6 表格结构：逐表预留，超限/超预算的表交回区域文本路径（内容不丢）
            ocrLayout = ApplyTableBudget(ocrLayout, budget, tally);

            var ocrSpans = MapOcrLines(ocr.Lines, normalized);
            var ocrDescriptions = await DescribeRegionsAsync(ocrLayout, ocrSpans, normalized.Page, limits, tally, pageCt)
                .ConfigureAwait(false);
            var ocrSections = Assemble(ocr.Text.Trim(), ocrSpans, ocrLayout, normalized, pageNumber,
                normalized.Page, limits, sealTexts, tally, ocrDescriptions);
            await AppendWholePageSealAsync(ocrSections, ocr.Text, ocrLayout, sealTexts, normalized.Page, pageNumber,
                tally, pageCt).ConfigureAwait(false);
            tally.TextSource = "Ocr";
            return new PageOutcome(pageNumber, "Ocr", ocrSections, 0, ElapsedMs(start),
                ConsolidateReason(tally), false, false, tally);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // 页级超时（协作式）：该页按“识别超时”降级，其余页不受影响
            tally.Reason("ocr-page-timeout");
            return await TimeoutFallbackAsync(originalText, garbled, pageNumber, start, tally, ct)
                .ConfigureAwait(false);
        }
    }

    /// <summary>渲染失败的页：有文字层直接用文字层；否则退回内嵌位图 OCR（无结构，纯文本）。</summary>
    private async Task<PageOutcome> ProcessUnrenderedPageAsync(Page page, DocumentExtractionLimits limits,
        ExtractBudget budget, bool engineAvailable, CancellationToken ct)
    {
        var pageNumber = page.Number;
        var tally = new PageTally();
        var start = _clock.GetTimestamp();
        var text = page.Text ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(text) && !IsGarbledPage(page, text))
        {
            tally.Reason("render-failed");
            tally.TextSource = "TextLayer";
            return new PageOutcome(pageNumber, "TextLayer", [new DocumentSection(text.Trim(), Page: pageNumber)],
                0, ElapsedMs(start), ConsolidateReason(tally), false, false, tally);
        }
        if (!engineAvailable)
        {
            tally.Reason("ocr-unavailable");
            return new PageOutcome(pageNumber, "None", [], 0, ElapsedMs(start), ConsolidateReason(tally),
                false, false, tally);
        }
        if (budget.IsExhausted || !budget.TryConsume(pageNumber))
        {
            tally.BudgetSkipped = 1;
            tally.Reason("budget-exhausted");
            return new PageOutcome(pageNumber, "None", [], 1, ElapsedMs(start), ConsolidateReason(tally),
                false, false, tally);
        }

        var ocrText = await TryOcrEmbeddedImagesAsync(page, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(ocrText))
        {
            tally.Reason("ocr-no-text");
            return new PageOutcome(pageNumber, "None", [], 0, ElapsedMs(start), ConsolidateReason(tally),
                false, false, tally);
        }
        tally.OcrPages.Add(pageNumber);
        tally.TextSource = "EmbeddedImage";
        tally.Reason("structure-unavailable");
        return new PageOutcome(pageNumber, "EmbeddedImage", [new DocumentSection(ocrText.Trim(), Page: pageNumber)],
            0, ElapsedMs(start), ConsolidateReason(tally), false, false, tally);
    }

    /// <summary>预算耗尽时的降级：乱码页保留原文（内容不丢），其余页进入不可读。</summary>
    private async Task<PageOutcome> SkipForBudgetAsync(string originalText, bool garbled, int pageNumber,
        long start, ExtractBudget budget, PageTally tally, CancellationToken ct)
    {
        tally.BudgetSkipped = 1;
        tally.Reason("budget-exhausted");
        if (garbled && originalText.Length > 0)
        {
            tally.GarbledKept.Add(pageNumber);
            tally.Reason("garbled-kept-original");
            tally.TextSource = "TextLayer";
            return new PageOutcome(pageNumber, "TextLayer",
                [new DocumentSection(originalText.Trim(), Page: pageNumber)], 1, ElapsedMs(start),
                ConsolidateReason(tally), false, false, tally);
        }
        return new PageOutcome(pageNumber, "None", [], 1, ElapsedMs(start), ConsolidateReason(tally),
            false, false, tally);
    }

    /// <summary>页级超时后的降级：乱码页保留原文，其余页进入不可读。</summary>
    private Task<PageOutcome> TimeoutFallbackAsync(string originalText, bool garbled, int pageNumber, long start,
        PageTally tally, CancellationToken ct)
    {
        if (garbled && originalText.Length > 0)
        {
            tally.GarbledKept.Add(pageNumber);
            tally.Reason("garbled-kept-original");
            tally.TextSource = "TextLayer";
            return Task.FromResult(new PageOutcome(pageNumber, "TextLayer",
                [new DocumentSection(originalText.Trim(), Page: pageNumber)], 0, ElapsedMs(start),
                ConsolidateReason(tally), true, false, tally));
        }
        return Task.FromResult(new PageOutcome(pageNumber, "None", [], 0, ElapsedMs(start),
            ConsolidateReason(tally), true, false, tally));
    }

    /// <summary>把页内降级原因压成单个诊断串（去重、分号分隔）。</summary>
    private static string? ConsolidateReason(PageTally tally)
        => tally.Reasons.Count == 0 ? null : string.Join(';', tally.Reasons);

    private int ElapsedMs(long start) => checked((int)_clock.GetElapsedTime(start).TotalMilliseconds);

    /// <summary>单页片段字符数合计（截断判据用，含换行拼接的近似口径）。</summary>
    private static int CharsOf(IReadOnlyList<DocumentSection> sections)
        => sections.Sum(section => section.Text.Length);

    /// <summary>
    /// 单页装配结果（不可变，docs/需求说明-06-AI知识库.md §4.1 规则 6）：worker 只写自己的槽位，消费端单线程合并。
    /// </summary>
    private sealed record PageOutcome(int Page, string TextSource, IReadOnlyList<DocumentSection> Sections,
        int BudgetSkipped, int ElapsedMs, string? Reason, bool Timeout, bool Corrupted, PageTally Tally)
    {
        public static PageOutcome Failed(int page)
            => new(page, "None", [], 0, 0, "page-failed", false, false, new PageTally());
    }

    /// <summary>
    /// 区域语义描述（docs/需求说明-06-AI知识库.md §4.1，修复 BUG-01）：把图形/表格/印章区域的裁剪图交给视觉模型，
    /// 拿到"这张图是什么"的语义文本，供索引侧建语义占位块。
    /// <para>
    /// 只服务<b>没有可识别文字</b>的区域（先空后有，预算耗尽时保空），因为纯图区域没有描述就等于在索引里不存在；
    /// 端口缺失 / 开关关闭 / 无页面几何一律返回空字典，抽取主链路不受影响。
    /// </para>
    /// <para>预算两条：单文件区域数上限与时长；超出任一条即停止并记降级原因，不抛异常。</para>
    /// </summary>
    private async Task<Dictionary<DocumentLayoutRegion, string>> DescribeRegionsAsync(
        DocumentLayoutPage? layout, IReadOnlyList<TextSpan> spans, DocumentPageImage image,
        DocumentExtractionLimits limits, PageTally tally, CancellationToken ct)
    {
        var descriptions = new Dictionary<DocumentLayoutRegion, string>();
        if (scopeFactory is null || !limits.RegionDescriptionEnabled
            || layout is null || limits.RegionDescribeMaxCount <= 0 || !image.HasGeometry)
        {
            return descriptions;
        }

        using var scope = scopeFactory.CreateScope();
        var describer = scope.ServiceProvider.GetService<IDocumentRegionDescriber>();
        if (describer is null)
        {
            return descriptions;
        }

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (limits.RegionDescribeBudgetSeconds > 0)
        {
            budget.CancelAfter(TimeSpan.FromSeconds(limits.RegionDescribeBudgetSeconds));
        }

        var scaleX = image.PageWidth > 0 ? image.PixelWidth / image.PageWidth : 0d;
        var scaleY = image.PageHeight > 0 ? image.PixelHeight / image.PageHeight : 0d;
        if (scaleX <= 0 || scaleY <= 0)
        {
            tally.Reason("region-describe-no-geometry");
            return descriptions;
        }

        using var bitmap = BitmapOps.Decode(image.Bytes);
        if (bitmap is null)
        {
            tally.Reason("region-describe-decode-failed");
            return descriptions;
        }

        // 先描述没有文字的区域：这是 BUG-01 的核心场景；有文字的区域随后用剩余预算补。
        var candidates = layout.Regions
            .Where(region => region.Kind is DocumentRegionKind.Figure or DocumentRegionKind.Table
                or DocumentRegionKind.Seal)
            .OrderBy(region => JoinRegion(spans, region).Length > 0 ? 1 : 0)
            .ToList();

        foreach (var region in candidates)
        {
            if (descriptions.Count >= Math.Max(1, limits.RegionDescribeMaxCount))
            {
                tally.Reason("region-describe-count-limit");
                break;
            }

            var crop = BitmapOps.Crop(bitmap, new SKRectI(
                (int)Math.Floor(region.Left * scaleX), (int)Math.Floor(region.Top * scaleY),
                (int)Math.Ceiling(region.Right * scaleX), (int)Math.Ceiling(region.Bottom * scaleY)));
            if (crop is null)
            {
                continue;
            }

            using (crop)
            {
                string? description;
                try
                {
                        description = await describer
                            .DescribeAsync(BitmapOps.EncodePng(crop), limits.RegionDescribeModel,
                                region.RawLabel, budget.Token)
                            .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    tally.Reason("region-describe-timeout");
                    break;
                }
                catch (Exception ex)
                {
                    tally.Reason("region-describe-failed");
                    Log.RegionDescribeFailed(_logger, region.RawLabel ?? region.Kind.ToString(), ex);

                    continue;
                }

                if (string.IsNullOrWhiteSpace(description))
                {
                    continue;
                }

                descriptions[region] = description.Trim();
                tally.DescribedRegionCount++;
            }
        }

        return descriptions;
    }

    /// <summary>
    /// 区域级装配（docs/需求说明-06-AI知识库.md §5.9）：有版面时按区域成段并带 <see cref="DocumentSection.Kind"/>；
    /// 无版面时退化为整页单段（保留改造前语义，避免“模型缺失=内容消失”）。
    /// </summary>
    private static List<DocumentSection> Assemble(string pageText, IReadOnlyList<TextSpan> spans,
        DocumentLayoutPage? layout, DocumentNormalizedPage? normalized, int pageNumber, DocumentPageImage pageImage,
        DocumentExtractionLimits limits, IReadOnlyDictionary<int, string> sealTexts, PageTally tally,
        Dictionary<DocumentLayoutRegion, string>? regionDescriptions = null)
    {
        string? DescriptionOf(DocumentLayoutRegion? region)
            => region is not null && regionDescriptions is not null
               && regionDescriptions.TryGetValue(region, out var text)
                ? text
                : null;

        if (layout is null || layout.Regions.Count == 0)
        {
            // 无结构：整页文本单段，坐标取首个片段（若有）
            var first = spans.Count == 0 ? null : spans.OrderBy(span => span.Top).ThenBy(span => span.Left).First();
            (double? Top, double? Left)? point = first is null ? null : ToOutput(first, normalized);
            return pageText.Length == 0
                ? []
                : [WithConfidence(new DocumentSection(pageText, Page: pageNumber, Top: point?.Top, Left: point?.Left),
                    spans)];
        }

        var sections = new List<DocumentSection>();
        var regions = layout.Regions;
        var consumed = new bool[regions.Count];
        var tableSections = new Dictionary<int, DocumentSection>();

        // ① 表格：官方 Merge（结构可用）→ 无线表聚类回退 → 区域文本（内容不丢）
        var tableBounds = new List<DocumentLayoutTable>();
        foreach (var table in layout.Tables ?? [])
        {
            var regionIndex = FindTableRegion(regions, table);
            if (regionIndex >= 0)
            {
                consumed[regionIndex] = true;
            }
            tableBounds.Add(table);

            var tableText = string.Empty;
            string? tableHtml = null;
            var produced = false;
            if (table.Structure is not null && table.RowCount > 1 && table.ColumnCount > 1
                && TableOfficialRenderer.TryRender(table, spans, pageImage.PageWidth, pageImage.PageHeight,
                    pageImage.PixelWidth, pageImage.PixelHeight, out var html, out var text))
            {
                tableText = text;
                tableHtml = html;
                produced = true;
            }
            else if (table.Kind == DocumentTableKind.Wireless)
            {
                var grid = TableWirelessText.Build(table, spans);
                if (grid is not null)
                {
                    tableText = grid;
                    produced = true;
                }
            }

            if (!produced)
            {
                tally.Reason("table-degraded");
                var regionText = regionIndex >= 0 ? JoinRegion(spans, regions[regionIndex]) : string.Empty;
                if (regionText.Length > 0)
                {
                    var degraded = WithConfidence(new DocumentSection(regionText, Page: pageNumber,
                        Top: regions[regionIndex].Top, Left: regions[regionIndex].Left,
                        Kind: DocumentSectionKind.Table,
                        RegionLabel: regions[regionIndex].RawLabel,
                        SemanticDescription: DescriptionOf(regions[regionIndex])),
                        regionIndex >= 0 ? SpansInRegion(spans, regions[regionIndex]) : null);
                    if (regionIndex >= 0)
                    {
                        tableSections[regionIndex] = degraded;
                    }
                    else
                    {
                        sections.Add(degraded);
                    }
                }
                continue;
            }

            var anchor = FirstSpanIn(spans, table.Left, table.Top, table.Right, table.Bottom);
            var section = WithConfidence(
                new DocumentSection(tableText, Page: pageNumber, Html: tableHtml,
                    Top: anchor?.Top ?? table.Top, Left: anchor?.Left ?? table.Left,
                    Kind: DocumentSectionKind.Table,
                    RegionLabel: regionIndex >= 0 ? regions[regionIndex].RawLabel : null,
                    SemanticDescription: regionIndex >= 0 ? DescriptionOf(regions[regionIndex]) : null),
                regionIndex >= 0 ? SpansInRegion(spans, regions[regionIndex]) : null);
            if (regionIndex >= 0)
            {
                tableSections[regionIndex] = section;
            }
            else
            {
                sections.Add(section);
            }
            tally.TableCount++;
        }

        // 表格与印章区域内文字不进正文（已被结构化片段吸收）
        var bodySpans = spans
            .Where(span => !tableBounds.Any(table => InBox(span.CenterX, span.CenterY,
                table.Left, table.Top, table.Right, table.Bottom)))
            .ToList();

        // ② 印章：识别结果由调用方预先算好（异步），此处只做去重与定位
        var sealSections = new Dictionary<int, DocumentSection>();
        foreach (var (index, sealText) in sealTexts)
        {
            if (index < 0 || index >= regions.Count || string.IsNullOrWhiteSpace(sealText))
            {
                continue;
            }
            var region = regions[index];
            // 印章文字已出现在整页 OCR 行里：以印章识别结果为准，不重复进正文
            bodySpans.RemoveAll(span => InBox(span.CenterX, span.CenterY,
                region.Left, region.Top, region.Right, region.Bottom));
            sealSections[index] = new DocumentSection(sealText, Page: pageNumber,
                Top: region.Top, Left: region.Left, Kind: DocumentSectionKind.Seal,
                RegionLabel: region.RawLabel, SemanticDescription: DescriptionOf(region));
            tally.SealCount++;
            consumed[index] = true;
        }

        // ③ 图注吸附：图片在图注上方且阅读序相邻 → 合并为一段；否则各自成段
        var figureMerges = new Dictionary<int, DocumentSection>();
        var order = RegionOrderer.Order(regions);
        var position = new int[regions.Count];
        for (var i = 0; i < order.Count; i++)
        {
            position[order[i]] = i;
        }
        for (var index = 0; index < regions.Count; index++)
        {
            if (regions[index].Kind != DocumentRegionKind.FigureCaption || consumed[index])
            {
                continue;
            }
            var figureIndex = MatchFigure(regions, index, position);
            if (figureIndex < 0)
            {
                continue;
            }
            var figureInside = SpansInRegion(bodySpans, regions[figureIndex]);
            var captionInside = SpansInRegion(bodySpans, regions[index]);
            var figureText = string.Join('\n', PdfTextLines.GroupLines(figureInside).Select(line => line.Text));
            var captionText = string.Join('\n', PdfTextLines.GroupLines(captionInside).Select(line => line.Text));
            if (figureText.Length == 0 && captionText.Length == 0)
            {
                continue;
            }
            var text = figureText.Length == 0 ? captionText
                : captionText.Length == 0 ? figureText
                : figureText + "\n" + captionText;
            var heading = captionText.Length == 0 ? null : FirstLine(captionText);
            figureMerges[figureIndex] = WithConfidence(new DocumentSection(text, heading, Page: pageNumber,
                    Top: regions[figureIndex].Top, Left: regions[figureIndex].Left,
                    Kind: DocumentSectionKind.Figure),
                MergeSpans(figureInside, captionInside));
            consumed[index] = true;
            consumed[figureIndex] = true;
            bodySpans.RemoveAll(span => InBox(span.CenterX, span.CenterY,
                regions[index].Left, regions[index].Top, regions[index].Right, regions[index].Bottom));
            bodySpans.RemoveAll(span => InBox(span.CenterX, span.CenterY,
                regions[figureIndex].Left, regions[figureIndex].Top,
                regions[figureIndex].Right, regions[figureIndex].Bottom));
        }

        // ④ 主脊顺序输出
        foreach (var index in order)
        {
            var region = regions[index];
            if (tableSections.TryGetValue(index, out var tableSection))
            {
                sections.Add(WithOutputPoint(tableSection, region, normalized));
                continue;
            }
            if (sealSections.TryGetValue(index, out var sealSection))
            {
                sections.Add(WithOutputPoint(sealSection, region, normalized));
                continue;
            }
            if (figureMerges.TryGetValue(index, out var merged))
            {
                sections.Add(WithOutputPoint(merged, region, normalized));
                continue;
            }
            if (consumed[index])
            {
                continue;
            }

            var inside = SpansInRegion(bodySpans, region);
            var text = string.Join('\n', PdfTextLines.GroupLines(inside).Select(line => line.Text));
            switch (region.Kind)
            {
                case DocumentRegionKind.HeaderFooter:
                    continue;
                case DocumentRegionKind.PageNumber:
                    // 页码需过形状守卫：表格里的短数字被误标时不能丢正文（R8/P2）
                    if (text.Length == 0
                        || PageNumberGuard.IsPageNumber(text, pageImage.PageHeight, region.Top, region.Bottom))
                    {
                        continue;
                    }
                    sections.Add(WithOutputPoint(WithConfidence(new DocumentSection(text, Page: pageNumber), inside),
                        region, normalized));
                    continue;
                case DocumentRegionKind.Table:
                    // 无结构网格的表格区域：按区域文本输出，语义仍是表格。
                    // 无文字时也必产出（带 RegionLabel），避免整页表格静默消失（BUG-01）。
                    if (text.Length > 0)
                    {
                        tally.Reason("table-structure-unavailable");
                    }
                    sections.Add(WithOutputPoint(WithConfidence(new DocumentSection(text, Page: pageNumber,
                        Kind: DocumentSectionKind.Table, RegionLabel: region.RawLabel,
                        SemanticDescription: DescriptionOf(region)), inside), region, normalized));
                    continue;
                case DocumentRegionKind.Figure:
                    // 图形内文字无条件保留（不依赖图注配对，R3）；无文字同样必产出（BUG-01）
                    tally.FigureCount++;
                    sections.Add(WithOutputPoint(WithConfidence(new DocumentSection(text, Page: pageNumber,
                        Kind: DocumentSectionKind.Figure, RegionLabel: region.RawLabel,
                        SemanticDescription: DescriptionOf(region)), inside), region, normalized));
                    continue;
                case DocumentRegionKind.Seal:
                    // 印章识别失败/关闭：按正文保留（不丢文字）；无文字时以区域标签占位（BUG-01）
                    sections.Add(WithOutputPoint(WithConfidence(new DocumentSection(text, Page: pageNumber,
                        Kind: DocumentSectionKind.Seal, RegionLabel: region.RawLabel,
                        SemanticDescription: DescriptionOf(region)), inside), region, normalized));
                    continue;
                case DocumentRegionKind.Title:
                    if (text.Length == 0)
                    {
                        continue;
                    }
                    var heading = FirstLine(text);
                    var level = HeadingGuards.TryInferLevel(heading)
                                ?? DocumentLayoutAnalyzer.TitleLevel(region.RawLabel);
                    sections.Add(WithOutputPoint(WithConfidence(new DocumentSection(text, heading, level, pageNumber,
                        Kind: DocumentSectionKind.Title), inside), region, normalized));
                    continue;
                default:
                    if (text.Length == 0)
                    {
                        continue;
                    }
                    sections.Add(WithOutputPoint(WithConfidence(new DocumentSection(text, Page: pageNumber,
                        Kind: ToSectionKind(region.Kind)), inside), region, normalized));
                    continue;
            }
        }

        // ⑤ 未归属任何区域的片段：追加到页尾，绝不丢弃（版面漏检的正文比错序更严重）
        var orphanSpans = bodySpans
            .Where(span => !regions.Any(region => InBox(span.CenterX, span.CenterY,
                region.Left, region.Top, region.Right, region.Bottom)))
            .ToList();
        if (orphanSpans.Count > 0)
        {
            var orphanText = string.Join('\n', PdfTextLines.GroupLines(orphanSpans).Select(line => line.Text));
            if (orphanText.Length > 0)
            {
                var point = ToOutput(orphanSpans[0], normalized);
                sections.Add(WithConfidence(new DocumentSection(orphanText, Page: pageNumber,
                    Top: point.Top, Left: point.Left), orphanSpans));
            }
        }

        // BUG-01 质量指标：空正文的图形/表格/印章区域若连语义描述也没有，就是真的“索引里不存在”了。
        // 该计数只进诊断（DescribedRegionCount/SkippedRegionCount），用于解释“为什么图搜不到”。
        foreach (var section in sections)
        {
            if (section.Kind is DocumentSectionKind.Figure or DocumentSectionKind.Table
                or DocumentSectionKind.Seal
                && section.Text.Length == 0 && string.IsNullOrEmpty(section.SemanticDescription))
            {
                tally.SkippedRegionCount++;
            }
        }

        return sections;
    }

    /// <summary>区域内片段（区域归属/置信度统计共用，避免多次过滤同一批数据）。</summary>
    private static List<TextSpan> SpansInRegion(IReadOnlyList<TextSpan> spans, DocumentLayoutRegion region)
        => spans
            .Where(span => InBox(span.CenterX, span.CenterY,
                region.Left, region.Top, region.Right, region.Bottom))
            .ToList();

    /// <summary>两批片段合并（图注吸附时用于合并置信度加权样本）。</summary>
    private static List<TextSpan> MergeSpans(List<TextSpan> first, List<TextSpan> second)
    {
        if (first.Count == 0)
        {
            return [.. second];
        }
        if (second.Count == 0)
        {
            return [.. first];
        }
        var merged = new List<TextSpan>(first.Count + second.Count);
        merged.AddRange(first);
        merged.AddRange(second);
        return merged;
    }

    /// <summary>
    /// 给片段写入按字符数加权的平均置信度（docs/需求说明-06-AI知识库.md §4.4）：只统计带分数的 OCR 行，
    /// 纯文字层片段（无分数）保持 <c>null</c>，绝不因低置信删行。
    /// </summary>
    private static DocumentSection WithConfidence(DocumentSection section, IReadOnlyList<TextSpan>? spans)
    {
        if (spans is null || spans.Count == 0)
        {
            return section;
        }
        double sum = 0;
        var chars = 0;
        foreach (var span in spans)
        {
            if (span.Score is not { } score)
            {
                continue;
            }
            var weight = Math.Max(1, span.Text.Length);
            sum += score * weight;
            chars += weight;
        }
        return chars == 0 ? section : section with { Confidence = sum / chars };
    }

    /// <summary>
    /// 逐表预留（docs/需求说明-06-AI知识库.md §4.3 阶段 6）：剩余预算不足的表不再做结构还原，
    /// 交回区域文本路径（内容不丢），并记录一次 <c>table-budget</c> 降级原因。
    /// </summary>
    private static DocumentLayoutPage? ApplyTableBudget(DocumentLayoutPage? layout, ExtractBudget budget,
        PageTally tally)
    {
        if (layout?.Tables is not { Count: > 0 } tables)
        {
            return layout;
        }
        var kept = new List<DocumentLayoutTable>(tables.Count);
        foreach (var table in tables)
        {
            if (budget.Remaining <= TableReserve)
            {
                tally.Reason("table-budget");
                continue;
            }
            kept.Add(table);
        }
        return kept.Count == tables.Count ? layout : layout with { Tables = kept };
    }

    /// <summary>区域 → 片段语义（显式 switch：新增区域类别时编译期提醒补映射）。</summary>
    private static DocumentSectionKind ToSectionKind(DocumentRegionKind kind) => kind switch
    {
        DocumentRegionKind.Title => DocumentSectionKind.Title,
        DocumentRegionKind.Table => DocumentSectionKind.Table,
        DocumentRegionKind.Figure => DocumentSectionKind.Figure,
        DocumentRegionKind.FigureCaption => DocumentSectionKind.FigureCaption,
        DocumentRegionKind.TableCaption => DocumentSectionKind.TableCaption,
        DocumentRegionKind.Formula => DocumentSectionKind.Formula,
        DocumentRegionKind.VerticalText => DocumentSectionKind.VerticalText,
        DocumentRegionKind.Seal => DocumentSectionKind.Seal,
        DocumentRegionKind.Footnote => DocumentSectionKind.Footnote,
        DocumentRegionKind.Reference => DocumentSectionKind.Reference,
        _ => DocumentSectionKind.Body,
    };

    /// <summary>把归一化空间坐标换算成输出坐标（0° 时原样）。</summary>
    private static (double? Top, double? Left) ToOutput(TextSpan span, DocumentNormalizedPage? normalized)
    {
        if (normalized is null || normalized.OrientationDegrees == 0)
        {
            return (span.Top, span.Left);
        }
        var point = normalized.ToSource(span.Left, span.Top);
        return (point.Y, point.X);
    }

    /// <summary>片段输出前统一坐标：区域左上角优先（比“首个片段”更稳定，印章/表格无文字时也有位置）。</summary>
    private static DocumentSection WithOutputPoint(DocumentSection section, DocumentLayoutRegion region,
        DocumentNormalizedPage? normalized)
    {
        if (normalized is null || normalized.OrientationDegrees == 0)
        {
            return section with
            {
                Top = section.Top ?? region.Top,
                Left = section.Left ?? region.Left,
            };
        }
        var bounds = normalized.ToSourceBounds(region.Left, region.Top, region.Right, region.Bottom);
        return section with { Top = bounds.Top, Left = bounds.Left };
    }

    /// <summary>OCR 行框（归一化）→ 归一化空间的页面 pt 片段（排序/归属都在该空间内完成）。</summary>
    private static List<TextSpan> MapOcrLines(IReadOnlyList<OcrTextLine>? lines, DocumentNormalizedPage normalized)
    {
        if (lines is null || lines.Count == 0)
        {
            return [];
        }
        var spans = new List<TextSpan>(lines.Count);
        foreach (var line in lines)
        {
            var span = TextSpan.FromOcrLine(line, normalized.Page.PageWidth, normalized.Page.PageHeight);
            if (span.Text.Length > 0 && span.Width > 0 && span.Height > 0)
            {
                spans.Add(span);
            }
        }
        return spans;
    }

    /// <summary>表格网格 → 对应版面区域下标（取包围盒重叠最大者）。</summary>
    private static int FindTableRegion(IReadOnlyList<DocumentLayoutRegion> regions, DocumentLayoutTable table)
    {
        var best = -1;
        var bestOverlap = 0d;
        for (var index = 0; index < regions.Count; index++)
        {
            var region = regions[index];
            if (region.Kind != DocumentRegionKind.Table)
            {
                continue;
            }
            var overlap = Overlap(region.Left, region.Top, region.Right, region.Bottom,
                table.Left, table.Top, table.Right, table.Bottom);
            if (overlap > bestOverlap)
            {
                bestOverlap = overlap;
                best = index;
            }
        }
        return best;
    }

    /// <summary>图注配对：阅读序相邻且图在注上方的最近 <c>Figure</c>；无候选返回 -1。</summary>
    private static int MatchFigure(IReadOnlyList<DocumentLayoutRegion> regions, int captionIndex, int[] position)
    {
        var caption = regions[captionIndex];
        var best = -1;
        var bestDistance = double.MaxValue;
        for (var index = 0; index < regions.Count; index++)
        {
            if (regions[index].Kind != DocumentRegionKind.Figure)
            {
                continue;
            }
            // 图片通常在图注上方；只允许“图在图注上方/水平对齐”的候选参与配对
            if (regions[index].Bottom > caption.Top + CaptionTolerance)
            {
                continue;
            }
            var distance = Math.Abs(regions[index].CenterX - caption.CenterX)
                           + Math.Abs(regions[index].CenterY - caption.CenterY);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = index;
            }
        }
        if (best < 0)
        {
            return -1;
        }
        return Math.Abs(position[best] - position[captionIndex]) == 1 ? best : -1;
    }

    /// <summary>区域内文字聚行后拼接（行间换行）；空返回空串。</summary>
    private static string JoinRegion(IReadOnlyList<TextSpan> spans, DocumentLayoutRegion region)
    {
        var inside = spans
            .Where(span => InBox(span.CenterX, span.CenterY,
                region.Left, region.Top, region.Right, region.Bottom))
            .ToList();
        return inside.Count == 0
            ? string.Empty
            : string.Join('\n', PdfTextLines.GroupLines(inside).Select(line => line.Text));
    }

    /// <summary>
    /// 印章识别（docs/需求说明-06-AI知识库.md §5.6/R14）：只对版面上的 <c>Seal</c> 区域逐一识别；
    /// 版面不可用时才由调用方另走整页检测兜底。失败只跳过印章，不影响正文。
    /// </summary>
    private async Task<IReadOnlyDictionary<int, string>> RecognizeSealsAsync(DocumentLayoutPage layout,
        DocumentPageImage pageImage, CancellationToken ct)
    {
        var regions = layout.Regions;
        var results = new Dictionary<int, string>();
        for (var index = 0; index < regions.Count; index++)
        {
            if (regions[index].Kind != DocumentRegionKind.Seal)
            {
                continue;
            }
            ct.ThrowIfCancellationRequested();
            var text = await RecognizeSealInRegionAsync(pageImage, regions[index], ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(text))
            {
                results[index] = text;
            }
        }
        return results;
    }

    /// <summary>印章区域识别：从页面光栅裁出印章框再识别；失败返回 null（由调用方降级为正文）。</summary>
    private async Task<string?> RecognizeSealInRegionAsync(DocumentPageImage pageImage,
        DocumentLayoutRegion region, CancellationToken ct)
    {
        if (!pageImage.HasGeometry)
        {
            return null;
        }
        using var bitmap = BitmapOps.Decode(pageImage.Bytes);
        if (bitmap is null)
        {
            return null;
        }
        var scaleX = bitmap.Width / pageImage.PageWidth;
        var scaleY = bitmap.Height / pageImage.PageHeight;
        var left = Math.Clamp((int)Math.Floor(region.Left * scaleX), 0, bitmap.Width - 1);
        var top = Math.Clamp((int)Math.Floor(region.Top * scaleY), 0, bitmap.Height - 1);
        var right = Math.Clamp((int)Math.Ceiling(region.Right * scaleX), left + 1, bitmap.Width);
        var bottom = Math.Clamp((int)Math.Ceiling(region.Bottom * scaleY), top + 1, bitmap.Height);
        if (right - left < 8 || bottom - top < 8)
        {
            return null;
        }
        using var crop = new SKBitmap(new SKImageInfo(right - left, bottom - top,
            SKColorType.Bgra8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(crop))
        {
            canvas.Clear(SKColors.White);
            using var image = SKImage.FromBitmap(bitmap);
            canvas.DrawImage(image, new SKRect(left, top, right, bottom),
                new SKRect(0, 0, crop.Width, crop.Height),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        }
        var png = BitmapOps.EncodePng(crop);
        var result = await ocrEngine.RecognizeSealAsync(png, ct).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(result.Text) ? null : result.Text.Trim();
    }

    /// <summary>
    /// 整页印章兜底（docs/需求说明-06-AI知识库.md §5.6 R14）：该页<b>拿不到版面结构</b>时才对整页跑一次印章检测。
    /// <para>
    /// 结构可用时不做——版面已经给出 <c>Seal</c> 区域，再整页检测一遍是纯成本。
    /// 文字层页也不做：那条路径没有识别预算，300 页数字文档会因此白跑 300 次检测推理
    /// （印章几乎只出现在扫描/盖章文档，而它们本来就走 OCR 路径）。
    /// </para>
    /// <para>
    /// 去重：印章文字若已被同页正文完整包含，则不产出 <c>Seal</c> 片段，避免 <c>Text</c> 重复。
    /// </para>
    /// </summary>
    private async Task AppendWholePageSealAsync(List<DocumentSection> sections, string pageText,
        DocumentLayoutPage? layout, IReadOnlyDictionary<int, string> regionSeals, DocumentPageImage page,
        int pageNumber, PageTally tally, CancellationToken ct)
    {
        if (layout is not null || regionSeals.Count > 0)
        {
            return;
        }
        if (!ocrEngine.IsAvailable || !page.HasGeometry)
        {
            return;
        }
        ct.ThrowIfCancellationRequested();
        var outcome = await ocrEngine.RecognizeSealAsync(page.Bytes, ct).ConfigureAwait(false);
        var sealText = outcome.Text?.Trim();
        if (string.IsNullOrEmpty(sealText))
        {
            return;
        }
        if (ContainsAll(pageText, sealText))
        {
            // 整页识别已经把印章文字写进正文：以正文为准，不再重复产出
            return;
        }
        sections.Add(new DocumentSection(sealText, Page: pageNumber, Kind: DocumentSectionKind.Seal));
        tally.SealCount++;
        tally.Reason("seal-whole-page");
    }

    /// <summary>页面正文是否已完整包含给定印章文字（忽略空白，逐行判断）。</summary>
    private static bool ContainsAll(string pageText, string sealText)
    {
        if (pageText.Length == 0)
        {
            return false;
        }
        var body = Collapse(pageText);
        foreach (var line in sealText.Split('\n'))
        {
            var value = Collapse(line);
            if (value.Length > 0 && !body.Contains(value, StringComparison.Ordinal))
            {
                return false;
            }
        }
        return true;
    }

    private static string Collapse(string text)
        => string.Concat(text.Where(character => !char.IsWhiteSpace(character)));

    /// <summary>首个落在框内的片段（表格锚点用）。</summary>
    private static TextSpan? FirstSpanIn(IReadOnlyList<TextSpan> spans,
        double left, double top, double right, double bottom)
        => spans.Where(span => InBox(span.CenterX, span.CenterY, left, top, right, bottom))
            .OrderBy(span => span.Top).ThenBy(span => span.Left).FirstOrDefault();

    private static double Overlap(double left, double top, double right, double bottom,
        double otherLeft, double otherTop, double otherRight, double otherBottom)
        => Math.Max(0, Math.Min(right, otherRight) - Math.Max(left, otherLeft))
           * Math.Max(0, Math.Min(bottom, otherBottom) - Math.Max(top, otherTop));

    private static bool InBox(double x, double y, double left, double top, double right, double bottom)
        => x >= left && x <= right && y >= top && y <= bottom;

    /// <summary>首行非空文本；无则返回空串。</summary>
    private static string FirstLine(string text)
    {
        foreach (var line in text.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.Length > 0)
            {
                return trimmed;
            }
        }
        return string.Empty;
    }

    private static DocumentNormalizationOptions NormalizationOf(DocumentExtractionLimits limits, bool allowUnwarp)
        => new(limits.OrientationCorrectionEnabled, allowUnwarp);

    /// <summary>
    /// 二级兜底：单页内嵌位图 OCR（渲染失败时才走）。页内所有可解码位图拼成一段文本；
    /// 无可解码位图或识别为空返回 null。每页最多占用一次页数预算。
    /// </summary>
    private async Task<string?> TryOcrEmbeddedImagesAsync(Page page, CancellationToken ct)
    {
        var builder = new StringBuilder();
        try
        {
            foreach (var image in page.GetImages())
            {
                if (!image.TryGetPng(out var png) || png is null || png.Length == 0)
                {
                    continue;
                }
                var outcome = await ocrEngine.RecognizeAsync(png.ToArray(), ct).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(outcome.Text))
                {
                    builder.AppendLine(outcome.Text.Trim());
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // 单页 OCR 失败不影响其余页（该页进入不可读）
        }
        return builder.Length == 0 ? null : builder.ToString();
    }

    /// <summary>页级乱码判定：单字符乱码（含 <c>(cid:N)</c>）或子集字体编码损坏。</summary>
    private static bool IsGarbledPage(Page page, string text)
    {
        if (PdfGarbledTextDetector.IsGarbledText(text))
        {
            return true;
        }
        var glyphs = page.Letters
            .Select(letter => new PdfTextGlyph(letter.Value, letter.FontName))
            .ToArray();
        return PdfGarbledTextDetector.IsGarbledByFontEncoding(glyphs);
    }

    /// <summary>
    /// 附加提示：不可读页 + 因预算未处理页数 + 乱码页处理结果；均无时返回 null。
    /// <para>版面降级原因只进诊断与日志，不进用户文案（模型缺失不该让用户看到“版面不可用”）。</para>
    /// </summary>
    private static string? BuildNote(List<int> unreadablePages, int budgetSkipped, PageRun run)
    {
        const int maxListed = 10;
        string Join(List<int> pages) => pages.Count <= maxListed
            ? string.Join('、', pages)
            : string.Join('、', pages.Take(maxListed)) + " 等";

        var parts = new List<string>(4);
        if (unreadablePages.Count > 0)
        {
            var listed = Join(unreadablePages);
            parts.Add(budgetSkipped > 0
                ? $"第 {listed} 页未能识别文字（其中 {budgetSkipped} 页超出识别预算未处理），内容可能不完整"
                : $"第 {listed} 页未能识别文字，内容可能不完整");
        }
        // 清空文字层后 OCR 仍未产出文本的页已落在“未能识别文字”里，不再重复声称“已改用图像识别”。
        var recovered = run.GarbledCleared.Where(page => !unreadablePages.Contains(page)).ToList();
        if (recovered.Count > 0)
        {
            parts.Add($"第 {Join(recovered)} 页检测到字体编码异常，已改用图像识别");
        }
        if (run.GarbledKept.Count > 0)
        {
            parts.Add($"第 {Join(run.GarbledKept)} 页检测到字体编码异常，但本地 OCR 不可用或无法表达该文字，已保留原文字层");
        }
        return parts.Count == 0 ? null : string.Join("；", parts);
    }

    /// <summary>
    /// 全篇无文本时的失败分类（docs/需求说明-06-AI知识库.md §4.4）：优先级
    /// 引擎不可用 → 预算耗尽 → 页级超时 → 损坏页 → 确实无字，保证用户文案对应真实原因。
    /// </summary>
    private static DocumentOcrFailureKind ResolveNoTextFailureKind(bool engineAvailable, int budgetSkipped,
        List<int> ocrPages, PageRun run)
    {
        if (!engineAvailable && ocrPages.Count == 0)
        {
            return DocumentOcrFailureKind.EngineUnavailable;
        }
        if (budgetSkipped > 0 && ocrPages.Count == 0)
        {
            return DocumentOcrFailureKind.BudgetExhausted;
        }
        if (run.TimeoutPages > 0)
        {
            return DocumentOcrFailureKind.PageTimeout;
        }
        if (run.CorruptedPages > 0)
        {
            return DocumentOcrFailureKind.Corrupted;
        }
        return DocumentOcrFailureKind.NoTextFound;
    }

    /// <summary>全篇无文本时的可操作文案：按引擎可用性/预算/确实无字分流。</summary>
    private static string BuildNoTextError(DocumentOcrFailureKind failureKind) => failureKind switch
    {
        DocumentOcrFailureKind.EngineUnavailable =>
            "该 PDF 未包含可提取的文本（可能是扫描件或文字已转曲），且本地 OCR 组件不可用（模型未加载）。"
            + "可改用支持视觉的模型重试，或把页面截图后以图片方式上传",
        DocumentOcrFailureKind.BudgetExhausted =>
            "该 PDF 未包含可提取的文本（可能是扫描件或文字已转曲），OCR 识别预算已用尽，仍有页面未处理。"
            + "可调大 OCR 页数/时长预算后重试，或把页面截图后以图片方式上传",
        DocumentOcrFailureKind.PageTimeout =>
            "该 PDF 部分页面识别超时（单页耗时超过设定上限），已按超时页降级处理。"
            + "可调高单页超时阈值或改用支持视觉的模型重试",
        DocumentOcrFailureKind.Corrupted =>
            "该 PDF 存在无法解码的页面（可能已损坏），请重新导出后再上传",
        _ => "该 PDF 未包含可提取的文本（可能是扫描件或文字已转曲）：已尝试整页识别。"
             + "可改用支持视觉的模型重试，或把页面截图后以图片方式上传"
    };

    /// <summary>图片文件：解码为单页光栅后走与 PDF 完全相同的归一化 → 版面 → 表格 → OCR 流程。</summary>
    private async Task<DocumentTextResult> FromImageAsync(byte[] bytes, DocumentExtractionLimits limits,
        CancellationToken ct)
    {
        var (width, height) = BitmapOps.ReadSize(bytes);
        if (width <= 0 || height <= 0)
        {
            return DocumentTextResult.Fail(BuildImageError(DocumentOcrFailureKind.Corrupted)) with
            {
                OcrFailureKind = DocumentOcrFailureKind.Corrupted
            };
        }
        if (!ocrEngine.IsAvailable)
        {
            return DocumentTextResult.Fail(BuildImageError(DocumentOcrFailureKind.EngineUnavailable)) with
            {
                OcrFailureKind = DocumentOcrFailureKind.EngineUnavailable
            };
        }

        var tally = new PageTally();
        // 图片输入的“pt”等价于像素：不做物理尺寸假设（docs/需求说明-06-AI知识库.md §4.2）
        var image = new DocumentPageImage(1, "image/png", bytes, width, height, width, height);
        var normalized = await normalizer.NormalizeAsync(image, NormalizationOf(limits, allowUnwarp: true), ct)
            .ConfigureAwait(false);
        tally.OrientationPages = normalized.OrientationDegrees != 0 ? 1 : 0;
        tally.UnwarpPages = normalized.Unwarped ? 1 : 0;
        foreach (var note in (normalized.Note ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            tally.Reason(note);
        }
        var layout = await layoutAnalyzer.AnalyzeAsync(normalized.Page, ct).ConfigureAwait(false);
        if (layout is null)
        {
            tally.Reason(layoutAnalyzer.UnavailableReason ?? "layout-unavailable");
        }
        else
        {
            tally.StructurePages = 1;
            if (layout.Note is { Length: > 0 } note)
            {
                tally.Reason(note);
            }
        }

        var ocr = await ocrEngine.RecognizeAsync(normalized.Page.Bytes, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(ocr.Text))
        {
            return DocumentTextResult.Fail(BuildImageError(ocr.FailureKind)) with
            {
                OcrFailureKind = ocr.FailureKind
            };
        }
        tally.OcrPages.Add(1);
        tally.AddConfidence(ocr.Lines, limits.Ocr.LowConfidenceThreshold);

        var spans = MapOcrLines(ocr.Lines, normalized);
        var sealTexts = limits.SealRecognitionEnabled && layout is not null
            ? await RecognizeSealsAsync(layout, normalized.Page, ct).ConfigureAwait(false)
            : EmptySeals;
        var imageDescriptions = await DescribeRegionsAsync(layout, spans, normalized.Page, limits, tally, ct)
            .ConfigureAwait(false);
        var sections = Assemble(ocr.Text.Trim(), spans, layout, normalized, 1, normalized.Page, limits,
            sealTexts, tally, imageDescriptions);
        await AppendWholePageSealAsync(sections, ocr.Text, layout, sealTexts, normalized.Page, 1, tally, ct)
            .ConfigureAwait(false);
        tally.TextSource = "Ocr";

        var run = new PageRun();
        run.Merge(new PageOutcome(1, tally.TextSource, sections, 0, 0, ConsolidateReason(tally), false, false,
            tally));
        var result = BuildFromSections(sections, limits);
        return result.Success
            ? result with
            {
                OcrPages = [1],
                LayoutApplied = run.StructurePages > 0,
                Diagnostics = run.ToDiagnostics(limits),
            }
            : result;
    }

    private static string BuildImageError(DocumentOcrFailureKind failureKind) => failureKind switch
    {
        DocumentOcrFailureKind.EngineUnavailable =>
            "图片文字识别组件不可用（OCR 模型未加载），暂时无法读取图片内容，请联系管理员",
        DocumentOcrFailureKind.Corrupted =>
            "图片无法解码（可能已损坏或格式不受支持），请重新导出后上传",
        DocumentOcrFailureKind.Unsupported =>
            "图片格式暂不受支持，请转换为 PNG/JPEG 后重试",
        _ => "图片未识别出文本，请上传清晰、可辨识文字的图片"
    };

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "区域语义描述失败（区域 {RegionLabel}），已保留区域原文与标签，不影响索引")]
        public static partial void RegionDescribeFailed(ILogger logger, string regionLabel, Exception exception);
    }

    /// <summary>
    /// 单页运行计数（docs/需求说明-06-AI知识库.md §4.1）：worker 线程独占、无锁写入；
    /// 消费端 <see cref="PageRun"/> 单线程归并，彻底消除跨页共享可变状态。
    /// </summary>
    private sealed class PageTally
    {
        private readonly List<string> _reasons = [];
        private readonly HashSet<string> _reasonSet = new(StringComparer.Ordinal);

        /// <summary>该页文字来源（None / TextLayer / Ocr / EmbeddedImage）。</summary>
        public string TextSource { get; set; } = "None";

        public HashSet<int> OcrPages { get; } = [];

        public List<int> GarbledCleared { get; } = [];

        public List<int> GarbledKept { get; } = [];

        public int StructurePages { get; set; }

        public int TableCount { get; set; }

        public int FigureCount { get; set; }

        public int SealCount { get; set; }

        public int OrientationPages { get; set; }

        public int UnwarpPages { get; set; }

        public int BudgetSkipped { get; set; }

        /// <summary>OCR 行置信度按字符数加权和（跨页累加用）。</summary>
        public double ConfidenceSum { get; set; }

        /// <summary>参与置信度统计的字符数。</summary>
        public int ConfidenceChars { get; set; }

        /// <summary>低于阈值的识别行数（只报数，不删行）。</summary>
        public int LowConfidenceLines { get; set; }

        /// <summary>已产出语义描述的区域数（BUG-01 诊断）。</summary>
        public int DescribedRegionCount { get; set; }

        /// <summary>无文字且未获描述而未能成段的区域数（BUG-01 诊断）。</summary>
        public int SkippedRegionCount { get; set; }

        public List<string> Reasons => _reasons;

        /// <summary>登记降级原因（去重，避免 200 页同一原因刷满诊断）。</summary>
        public void Reason(string reason)
        {
            if (reason.Length > 0 && _reasonSet.Add(reason))
            {
                _reasons.Add(reason);
            }
        }

        /// <summary>累计 OCR 行置信度（按字符加权）并统计低置信行。</summary>
        public void AddConfidence(IReadOnlyList<OcrTextLine>? lines, double lowConfidenceThreshold)
        {
            if (lines is null || lines.Count == 0)
            {
                return;
            }
            foreach (var line in lines)
            {
                var weight = Math.Max(1, line.Text.Length);
                ConfidenceSum += line.Score * weight;
                ConfidenceChars += weight;
                if (line.Score < lowConfidenceThreshold)
                {
                    LowConfidenceLines++;
                }
            }
        }
    }

    /// <summary>预算水位（用于阶段前判断“继续 / 耗尽”）。</summary>
    private enum BudgetLevel
    {
        Available,
        Exhausted,
    }

    /// <summary>
    /// 全篇运行状态：单线程归并各页 <see cref="PageOutcome"/>，产出诊断与日志，
    /// 不参与任何业务判断。并发安全性由“只在消费端单线程写入”保证。
    /// </summary>
    private sealed class PageRun
    {
        /// <summary>低置信页清单上限（docs/需求说明-06-AI知识库.md §4.4）：只做提示，不做全量清单。</summary>
        private const int MaxLowConfidencePages = 50;

        /// <summary>异常页明细上限，避免大文档刷爆诊断 JSON。</summary>
        private const int MaxPageIssues = 100;

        private readonly List<string> _degraded = [];
        private readonly HashSet<string> _degradedSet = new(StringComparer.Ordinal);
        private readonly List<PageIssue> _pageIssues = [];
        private double _confidenceSum;
        private int _confidenceChars;
        private int _lowConfidenceLines;

        public HashSet<int> OcrPages { get; } = [];

        public List<int> GarbledCleared { get; } = [];

        public List<int> GarbledKept { get; } = [];

        public int StructurePages { get; private set; }

        public int TableCount { get; private set; }

        public int FigureCount { get; private set; }

        public int SealCount { get; private set; }

        public int OrientationPages { get; private set; }

        public int UnwarpPages { get; private set; }

        /// <summary>已产出语义描述的区域数（只进诊断/日志，不落库）。</summary>
        public int DescribedRegionCount { get; private set; }

        /// <summary>无文字且未获描述而未能成段的区域数（BUG-01 质量指标，正常应为 0）。</summary>
        public int SkippedRegionCount { get; private set; }

        public int TimeoutPages { get; private set; }

        public int CorruptedPages { get; private set; }

        /// <summary>全篇 OCR 平均置信度（按字符数加权，无 OCR 行时为 null）。</summary>
        public double? OcrAverageConfidence => _confidenceChars > 0 ? _confidenceSum / _confidenceChars : null;

        public int LowConfidenceLines => _lowConfidenceLines;

        /// <summary>归并一页结果（仅消费端调用）。</summary>
        public void Merge(PageOutcome outcome)
        {
            var tally = outcome.Tally;
            OcrPages.UnionWith(tally.OcrPages);
            GarbledCleared.AddRange(tally.GarbledCleared);
            GarbledKept.AddRange(tally.GarbledKept);
            StructurePages += tally.StructurePages;
            TableCount += tally.TableCount;
            FigureCount += tally.FigureCount;
            SealCount += tally.SealCount;
            OrientationPages += tally.OrientationPages;
            UnwarpPages += tally.UnwarpPages;
            DescribedRegionCount += tally.DescribedRegionCount;
            SkippedRegionCount += tally.SkippedRegionCount;
            if (outcome.Timeout)
            {
                TimeoutPages++;
            }
            if (outcome.Corrupted)
            {
                CorruptedPages++;
            }

            _confidenceSum += tally.ConfidenceSum;
            _confidenceChars += tally.ConfidenceChars;
            _lowConfidenceLines += tally.LowConfidenceLines;

            foreach (var reason in tally.Reasons)
            {
                if (_degradedSet.Add(reason))
                {
                    _degraded.Add(reason);
                }
            }

            var pageConfidence = tally.ConfidenceChars > 0
                ? tally.ConfidenceSum / tally.ConfidenceChars
                : (double?)null;
            _pageIssues.Add(new PageIssue(outcome.Page, outcome.TextSource, outcome.ElapsedMs,
                pageConfidence, outcome.Reason, tally.LowConfidenceLines > 0));
        }

        /// <summary>低置信页集合（按页号升序去重，最多 50 个——只用于治理提示，不做全量清单）。</summary>
        public IReadOnlyList<int> LowConfidencePages => _pageIssues
            .Where(issue => issue.LowConfidence)
            .Select(issue => issue.Page)
            .Distinct()
            .Order()
            .Take(MaxLowConfidencePages)
            .ToList();

        /// <summary>异常页明细（仅降级/低置信页，按页号升序，最多 100 条）。</summary>
        public IReadOnlyList<DocumentPageDiagnostic> PageIssues => _pageIssues
            .Where(issue => issue.Reason is not null || issue.LowConfidence)
            .OrderBy(issue => issue.Page)
            .Take(MaxPageIssues)
            .Select(issue => new DocumentPageDiagnostic(issue.Page, issue.TextSource, issue.ElapsedMs,
                issue.Confidence, issue.Reason))
            .ToList();

        public DocumentExtractionDiagnostics ToDiagnostics(DocumentExtractionLimits limits)
            => new(DocumentExtractionPipeline.Version, limits.OcrModelSize.ToString(), limits.Ocr.DigestKey,
                StructurePages, TableCount, FigureCount, SealCount, OrientationPages, UnwarpPages,
                OcrAverageConfidence, LowConfidenceLines, LowConfidencePages, PageIssues, [.. _degraded],
                DescribedRegionCount, SkippedRegionCount);

        private sealed record PageIssue(int Page, string TextSource, int ElapsedMs, double? Confidence,
            string? Reason, bool LowConfidence);
    }

    /// <summary>
    /// 识别预算（页数 + 时长）：并发 worker 通过同一实例争用，全部读写加锁。
    /// <para>
    /// 页数按<b>去重页</b>计；时长窗覆盖归一化、版面、表结构、印章与 OCR 全部推理
    /// （docs/需求说明-06-AI知识库.md R13）。耗尽后剩余页直接进入不可读并在注记中说明，<b>不抛超时异常</b>。
    /// </para>
    /// </summary>
    private sealed class ExtractBudget
    {
        private readonly object _gate = new();
        private readonly int _maxPages;
        private readonly TimeSpan _deadline;
        private readonly TimeProvider _clock;
        private readonly long _start;
        private readonly HashSet<int> _consumedPages = [];

        public ExtractBudget(int maxPages, double budgetSeconds, TimeProvider clock)
        {
            _maxPages = Math.Max(0, maxPages);
            _deadline = TimeSpan.FromSeconds(Math.Max(0, budgetSeconds));
            _clock = clock;
            _start = clock.GetTimestamp();
        }

        /// <summary>预算是否已耗尽（页数用尽或超时）。</summary>
        public bool IsExhausted
        {
            get
            {
                lock (_gate)
                {
                    return _consumedPages.Count >= _maxPages || IsTimeExhausted;
                }
            }
        }

        /// <summary>
        /// 当前<b>时间</b>水位（阶段前快速判断用）：与页数无关——页入口已由
        /// <see cref="IsExhausted"/> 统一拦截，阶段内只看剩余时长。
        /// </summary>
        public BudgetLevel Level
        {
            get
            {
                lock (_gate)
                {
                    return IsTimeExhausted ? BudgetLevel.Exhausted : BudgetLevel.Available;
                }
            }
        }

        /// <summary>剩余时长（不为负）。</summary>
        public TimeSpan Remaining
        {
            get
            {
                lock (_gate)
                {
                    var left = _deadline - _clock.GetElapsedTime(_start);
                    return left < TimeSpan.Zero ? TimeSpan.Zero : left;
                }
            }
        }

        /// <summary>该页是否已计入页数预算。</summary>
        public bool HasConsumed(int page)
        {
            lock (_gate)
            {
                return _consumedPages.Contains(page);
            }
        }

        /// <summary>为指定页占用预算；已耗尽或该页已计过时返回 false 且不占用。</summary>
        public bool TryConsume(int page)
        {
            lock (_gate)
            {
                if (IsExhausted || !_consumedPages.Add(page))
                {
                    return false;
                }
                return true;
            }
        }

        private bool IsTimeExhausted => _clock.GetElapsedTime(_start) >= _deadline;
    }

    /// <summary>抽取链路结构化日志（[LoggerMessage] 源生成，禁止手写 LogXxx）。</summary>
    private static partial class Log
    {
        [LoggerMessage(EventId = 1001, Level = LogLevel.Warning,
            Message = "PDF 页面渲染失败，该页将走文字层/内嵌位图兜底")]
        public static partial void RenderFailed(ILogger logger, Exception exception);

        [LoggerMessage(EventId = 1002, Level = LogLevel.Warning,
            Message = "PDF 第 {Page} 页处理失败，该页降级为无产出")]
        public static partial void PageProcessingFailed(ILogger logger, int page, Exception exception);

        [LoggerMessage(EventId = 1003, Level = LogLevel.Information,
            Message = "文档抽取完成：模型={OcrModelSize} 并发={Concurrency} 档位摘要={DigestKey} "
                      + "总页数={PageCount} OCR 页数={OcrPages} 结构页={StructurePages} "
                      + "平均置信度={AverageConfidence} 耗时={ElapsedMs}ms")]
        public static partial void ExtractionCompleted(ILogger logger, string ocrModelSize, int concurrency,
            string digestKey, int pageCount, int ocrPages, int structurePages, double? averageConfidence,
            int elapsedMs);

        [LoggerMessage(EventId = 1004, Level = LogLevel.Error,
            Message = "文档抽取失败")]
        public static partial void ExtractionFailed(ILogger logger, Exception exception);
    }
}
