using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Layout;
using MudAdmin.Documents.Extraction.Tables;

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
public sealed class DocumentTextExtractor(IOptions<AiOptions> options, IDocumentPageRenderer pageRenderer,
    IPdfLayoutAnalyzer layoutAnalyzer, IDocumentOcrEngine ocrEngine)
    : IDocumentTextExtractor
{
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
        => ExtractAsync(content, fileName, DefaultExtractionLimits.FromAttachment(options.Value.Attachment), ct);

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
        // 引擎不可用时整体不尝试 OCR：不排队渲染、不消费预算、不发“已尝试识别”的错误文案（FR-OCR-4/B3）。
        var engineAvailable = ocrEngine.IsAvailable;
        var prepared = new List<PreparedPage>();
        var sections = new List<DocumentSection>();
        var pendingRender = new List<int>();
        var ocrPages = new List<int>();
        var garbledCleared = new List<int>();
        var garbledKept = new List<int>();
        var truncated = false;
        var layout = new PdfLayoutAnalysisResult(false);

        using (var document = PdfDocument.Open(bytes, PdfParsingOptions.Options))
        {
            foreach (var page in document.GetPages())
            {
                ct.ThrowIfCancellationRequested();
                if (prepared.Count + 1 > limits.MaxPdfPages)
                {
                    truncated = true;
                    break;
                }

                var text = page.Text ?? string.Empty;
                var fromTextLayer = !string.IsNullOrWhiteSpace(text);
                // 乱码检测：命中即清空文字层进入重识别；本地 OCR 不可用时保留原文并注记，避免整页丢内容。
                if (fromTextLayer && IsGarbledPage(page, text))
                {
                    if (engineAvailable && PdfGarbledTextDetector.CanOcrRepresent(text))
                    {
                        text = string.Empty;
                        fromTextLayer = false;
                        garbledCleared.Add(page.Number);
                    }
                    else
                    {
                        garbledKept.Add(page.Number);
                    }
                }
                if (string.IsNullOrWhiteSpace(text))
                {
                    // 二级：内嵌位图（扫描页常把整页存成一张 JBIG2/CCITT/JPEG 位图）
                    var ocrText = engineAvailable
                        ? await TryOcrEmbeddedImagesAsync(page, budget, ct).ConfigureAwait(false)
                        : null;
                    if (!string.IsNullOrWhiteSpace(ocrText))
                    {
                        text = ocrText;
                        fromTextLayer = false;
                        ocrPages.Add(page.Number);
                    }
                    else if (engineAvailable)
                    {
                        // 三级候选：文字转曲页既无文字层也无可解位图，留待整页渲染
                        pendingRender.Add(page.Number);
                    }
                }

                prepared.Add(new PreparedPage(page.Number, page, text, fromTextLayer));
                if (prepared.Sum(item => item.Text.Length) > limits.MaxChars)
                {
                    truncated = true;
                    break;
                }
            }

            // 只对有文字层、将参与重排的页做版面分析：纯扫描页不再白付一遍整页渲染（FR-OCR-5/B6）。
            var layoutTargets = prepared
                .Where(item => item.FromTextLayer && !string.IsNullOrWhiteSpace(item.Text))
                .Select(item => item.Number)
                .ToArray();
            layout = layoutTargets.Length == 0
                ? new PdfLayoutAnalysisResult(false, "无文字层页，跳过版面分析")
                : layoutAnalyzer.Analyze(content, limits.MaxPdfPages, layoutTargets, ct);
            var regionsByPage = layout.Pages?.ToDictionary(page => page.Page) ?? [];
            var tableGrids = layout.Tables?.ToLookup(grid => grid.Page);

            foreach (var item in prepared)
            {
                ct.ThrowIfCancellationRequested();
                var text = item.Text;
                var blocks = new List<DocumentSection>();
                string? heading = null;
                int? headingLevel = null;
                double? top = null;
                double? left = null;
                // OCR 文本没有版面坐标，直接跳过重排；仅对文字层页应用阅读顺序、表格还原与版面标题
                if (item.FromTextLayer
                    && regionsByPage.TryGetValue(item.Number, out var layoutPage)
                    && ReorderByLayout(item.Page, layoutPage.Regions, tableGrids) is { } ordered)
                {
                    text = ordered.Text;
                    heading = ordered.Heading;
                    headingLevel = ordered.HeadingLevel;
                    top = ordered.Top;
                    left = ordered.Left;
                    blocks.AddRange(ordered.Blocks);
                }

                sections.Add(new DocumentSection(text, heading, headingLevel, item.Number, Top: top, Left: left));
                foreach (var block in blocks)
                {
                    sections.Add(block with { Page = item.Number });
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
                // 二级已为同一页计过预算：三级继续尝试但不重复计数（B9）；
                // 时长预算已尽则不再继续，避免为明知不会识别的页付渲染成本。
                if (budget.HasConsumed(pageNumber) && !budget.IsTimeExhausted)
                {
                    renderTargets.Add(pageNumber);
                    continue;
                }
                if (!budget.TryConsume(pageNumber))
                {
                    break;
                }
                renderTargets.Add(pageNumber);
            }
            budgetSkipped = pendingRender.Count - renderTargets.Count;
            ocrPages.AddRange(await FillByRenderedPagesAsync(bytes, renderTargets, sections, budget, limits, ct)
                .ConfigureAwait(false));
        }

        var unreadable = sections
            .Where(section => string.IsNullOrWhiteSpace(section.Text))
            .Select(section => section.Page ?? 0)
            .Where(page => page > 0)
            .ToList();
        var distinctOcrPages = ocrPages.Distinct().Order().ToList();

        // 跨页元素合并（PRD-20 §4.3.3）：跨页表格按表头相似度续接、跨页段落按断词/标点续接；
        // 必须在 OCR 回填之后进行，保证扫描页与文字层页都能参与。
        if (sections.Count > 1)
        {
            sections = [.. CrossPageSectionMerger.Merge(sections)];
        }

        if (sections.All(section => string.IsNullOrWhiteSpace(section.Text)))
        {
            // 全篇无可读文本：按真实失败原因给可操作文案，不谎称“已尝试识别”（FR-OCR-4）。
            var failureKind = !engineAvailable
                ? DocumentOcrFailureKind.EngineUnavailable
                : budgetSkipped > 0 && distinctOcrPages.Count == 0
                    ? DocumentOcrFailureKind.BudgetExhausted
                    : DocumentOcrFailureKind.NoTextFound;
            return DocumentTextResult.Fail(BuildNoTextError(failureKind)) with
            {
                UnreadablePages = unreadable,
                OcrFailureKind = failureKind
            };
        }

        var readable = sections.Where(section => !string.IsNullOrWhiteSpace(section.Text)).ToList();
        var result = BuildFromSections(readable, limits);
        return result with
        {
            Truncated = truncated || result.Truncated,
            OcrPages = distinctOcrPages,
            LayoutApplied = layout.Applied,
            UnreadablePages = unreadable,
            Note = BuildNote(unreadable, budgetSkipped, garbledCleared, garbledKept)
        };
    }

    /// <summary>单页抽取中间态：保留 <see cref="Page"/> 供版面重排在文档关闭前完成。</summary>
    private sealed record PreparedPage(int Number, Page Page, string Text, bool FromTextLayer);

    /// <summary>全篇无文本时的可操作文案：按引擎可用性/预算/确实无字分流。</summary>
    private static string BuildNoTextError(DocumentOcrFailureKind failureKind) => failureKind switch
    {
        DocumentOcrFailureKind.EngineUnavailable =>
            "该 PDF 未包含可提取的文本（可能是扫描件或文字已转曲），且本地 OCR 组件不可用（模型未加载）。"
            + "可改用支持视觉的模型重试，或把页面截图后以图片方式上传",
        DocumentOcrFailureKind.BudgetExhausted =>
            "该 PDF 未包含可提取的文本（可能是扫描件或文字已转曲），OCR 识别预算已用尽，仍有页面未处理。"
            + "可调大 OCR 页数/时长预算后重试，或把页面截图后以图片方式上传",
        _ => "该 PDF 未包含可提取的文本（可能是扫描件或文字已转曲）：已尝试内嵌图像识别与整页识别。"
             + "可改用支持视觉的模型重试，或把页面截图后以图片方式上传"
    };

    /// <summary>
    /// 版面重排结果：本页正文、附加片段块（表格 HTML、图注合并段）、版面标题与主片段起始页内坐标。
    /// </summary>
    private sealed record OrderedPage(string Text, List<DocumentSection> Blocks, string? Heading,
        int? HeadingLevel, double? Top, double? Left);

    /// <summary>
    /// FR-A1/A2：按版面区域重排本页文字（XY-cut 阅读顺序），并把 table 区域还原为 Markdown/HTML
    /// （表格文字从正文摘除，避免与纯文本行重复）；figure 与其图注按距离+编号配对成块。
    /// 返回 null 表示放弃重排（无单词坐标或重排为空），调用方保留 <c>page.Text</c>。
    /// <para>abandon（页眉/页脚）与未配对的 figure 区域不参与正文；caption 按配对结果进块或保留正文。</para>
    /// </summary>
    private static OrderedPage? ReorderByLayout(Page page, IReadOnlyList<PdfLayoutRegion> regions,
        ILookup<int, PdfTableGrid>? tables)
    {
        var words = PdfTextLines.ExtractWords(page);
        if (words.Count == 0 || regions.Count == 0)
        {
            return null;
        }

        var blocks = new List<DocumentSection>();
        var consumed = new bool[regions.Count];

        var markdowns = new List<string>();
        var tableAreas = new List<PdfTableGrid>();
        foreach (var grid in (tables?[page.Number] ?? []).OrderBy(grid => grid.Top))
        {
            var markdown = TableMarkdownWriter.Write(grid, words);
            if (markdown is null)
            {
                continue;
            }
            var caption = ResolveTableCaption(grid, consumed, regions, words);
            var html = TableHtmlWriter.Write(grid, words, caption);
            var first = FirstWordInBox(words, grid.Left, grid.Top, grid.Right, grid.Bottom);
            blocks.Add(new DocumentSection(markdown, Page: page.Number, Html: html,
                Top: first?.Top, Left: first?.Left));
            markdowns.Add(markdown);
            tableAreas.Add(grid);
        }

        // 表格区域文字只进 Markdown；其余单词先按区域归属再聚行：跨栏文字不会因同一基线被拼成一行
        var bodyWords = words.Where(word => !tableAreas.Any(grid =>
            InBox(word.CenterX, word.CenterY, grid.Left, grid.Top, grid.Right, grid.Bottom))).ToList();

        var dropped = regions.Select(region => region.Label is "abandon" or "figure").ToArray();
        var buckets = new List<PdfTextWord>[regions.Count];
        foreach (var word in bodyWords)
        {
            var best = NearestRegion(regions, word);
            // 所有区域先建桶：图注合并需要 figure 桶里的图片文字；未配对的 figure/abandon
            // 由下方 kept（!dropped && !consumed）统一挡在正文之外，块也不会重复。
            if (best >= 0)
            {
                (buckets[best] ??= []).Add(word);
            }
        }

        // 图注合并：figure/figure_caption 配对，配对成功者整体移出正文进块
        var figures = regions.Select((region, index) => (region, index))
            .Where(item => item.region.Label == "figure").ToList();
        var captions = regions.Select((region, index) => (region, index))
            .Where(item => item.region.Label == "figure_caption" && !consumed[item.index]).ToList();
        foreach (var (captionRegion, captionIndex) in captions)
        {
            var captionText = JoinBucket(buckets[captionIndex]);
            var figure = MatchFigure(captionRegion, captionText, figures, consumed);
            if (figure is null)
            {
                continue;
            }
            consumed[captionIndex] = true;
            dropped[figure.Value.Index] = true;
            var imageText = JoinBucket(buckets[figure.Value.Index]);
            var captionLabel = FirstLine(captionText);
            var pair = new List<DocumentSection>();
            var adjacent = AreAdjacent(regions, figure.Value.Index, captionIndex);
            var figureFirst = FirstWord(buckets[figure.Value.Index]);
            var captionFirst = FirstWord(buckets[captionIndex]);
            if (adjacent && imageText.Length > 0 && captionText.Length > 0)
            {
                pair.Add(new DocumentSection(imageText + "\n" + captionText, Heading: captionLabel,
                    Page: page.Number, Top: figureFirst?.Top, Left: figureFirst?.Left));
            }
            else
            {
                if (imageText.Length > 0)
                {
                    pair.Add(new DocumentSection(imageText, Page: page.Number,
                        Top: figureFirst?.Top, Left: figureFirst?.Left));
                }
                if (captionText.Length > 0)
                {
                    pair.Add(new DocumentSection(captionText, Heading: captionLabel, Page: page.Number,
                        Top: captionFirst?.Top, Left: captionFirst?.Left));
                }
            }
            blocks.AddRange(pair);
        }

        if (bodyWords.Count == 0)
        {
            return blocks.Count == 0 && markdowns.Count == 0
                ? null
                : new OrderedPage(string.Empty, blocks, null, null, null, null);
        }

        var kept = Enumerable.Range(0, regions.Count)
            .Where(index => !dropped[index] && !consumed[index]).ToList();
        var order = PdfReadingOrder.Order([.. kept.Select(index => regions[index])]);
        var builder = new StringBuilder();
        foreach (var orderIndex in order)
        {
            if (buckets[kept[orderIndex]] is not { } bucket)
            {
                continue;
            }
            foreach (var line in PdfTextLines.GroupLines(bucket))
            {
                builder.Append(line.Text).Append('\n');
            }
        }
        var text = builder.ToString().TrimEnd('\n');
        var heading = ExtractHeading(regions, buckets, kept, order);
        var headingLevel = heading is null ? (int?)null : HeadingGuards.TryInferLevel(heading) ?? 1;
        var firstWord = FirstWordInOrder(buckets, kept, order);
        return text.Length == 0 && blocks.Count == 0
            ? null
            : new OrderedPage(text, blocks, heading, headingLevel,
                firstWord?.Top, firstWord?.Left);
    }

    /// <summary>表注解析：取距网格最近、尚未被消费的 <c>table_caption</c> 区域首行；命中后标记消费。</summary>
    private static string? ResolveTableCaption(PdfTableGrid grid,
        bool[] consumed, IReadOnlyList<PdfLayoutRegion> regions, IReadOnlyList<PdfTextWord> words)
    {
        var captions = regions.Select((region, index) => (region, index))
            .Where(item => item.region.Label == "table_caption" && !consumed[item.index]).ToList();
        var match = NearestRegionByCenter(captions.Select(item => item.region).ToList(),
            grid.Left + (grid.Right - grid.Left) / 2, grid.Top + (grid.Bottom - grid.Top) / 2);
        if (match < 0)
        {
            return null;
        }
        var (captionRegion, captionIndex) = captions[match];
        // 表注文字按区域裁剪，避免把邻近的正文行误当 caption
        var inside = words.Where(word => InBox(word.CenterX, word.CenterY,
            captionRegion.Left, captionRegion.Top, captionRegion.Right, captionRegion.Bottom)).ToList();
        var text = JoinBucket(inside);
        if (text.Length == 0)
        {
            return null;
        }
        consumed[captionIndex] = true;
        return FirstLine(text);
    }

    /// <summary>
    /// 把图注配对到图片：优先取位于图注上方、距离最近且尚未被消费的 <c>figure</c> 区域
    /// （同页多图时避免错配；被合并的图注与图片整体移出正文）。
    /// </summary>
    private static (PdfLayoutRegion Region, int Index)? MatchFigure(PdfLayoutRegion caption,
        string? captionText, List<(PdfLayoutRegion Region, int Index)> figures, bool[] consumed)
    {
        if (figures.Count == 0)
        {
            return null;
        }
        var candidates = figures.Where(item => !consumed[item.Index]).ToList();
        if (candidates.Count == 0)
        {
            return null;
        }

        var number = CaptionNumber(captionText);
        (PdfLayoutRegion Region, int Index)? fallback = null;
        var fallbackDistance = double.MaxValue;
        var aboveBest = -1;
        var aboveDistance = double.MaxValue;
        for (var index = 0; index < candidates.Count; index++)
        {
            var candidate = candidates[index];
            var distance = RegionDistance(caption, candidate.Region);
            if (distance < fallbackDistance)
            {
                fallbackDistance = distance;
                fallback = candidate;
            }
            // 图片通常在图注上方；只允许“图在图注上方/水平对齐”的候选参与编号配对
            if (candidate.Region.Bottom <= caption.Top + CaptionTolerance
                && distance < aboveDistance)
            {
                aboveDistance = distance;
                aboveBest = index;
            }
        }

        if (number is null || aboveBest < 0)
        {
            return fallback;
        }
        // 编号无法从 figure 区域文字侧取得（版面框不含文本），只能作为存在性校验；
        // 多个图注同时出现时以“上方最近”为准，降低错配概率。
        return candidates[aboveBest];
    }

    /// <summary>图注中的编号（“图 3”/“Figure 12”）；无编号返回 null。</summary>
    private static int? CaptionNumber(string? captionText)
    {
        if (string.IsNullOrWhiteSpace(captionText))
        {
            return null;
        }
        var match = Regex.Match(captionText, @"^(?:图|表|Figure|Table)\s*(\d+)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return match.Success && int.TryParse(match.Groups[1].Value, out var number) ? number : null;
    }

    /// <summary>两区域中心点曼哈顿距离。</summary>
    private static double RegionDistance(PdfLayoutRegion first, PdfLayoutRegion second)
        => Math.Abs((first.Left + first.Right) / 2 - (second.Left + second.Right) / 2)
           + Math.Abs((first.Top + first.Bottom) / 2 - (second.Top + second.Bottom) / 2);

    /// <summary>区域内文字聚行后拼接（行间换行）；空返回空串。</summary>
    private static string JoinBucket(IReadOnlyList<PdfTextWord>? bucket)
        => bucket is null ? string.Empty : string.Join('\n', PdfTextLines.GroupLines(bucket).Select(line => line.Text));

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

    /// <summary>桶内首词（先上后左）。</summary>
    private static PdfTextWord? FirstWord(IReadOnlyList<PdfTextWord>? bucket)
        => bucket is null ? null : bucket.OrderBy(word => word.Top).ThenBy(word => word.Left).FirstOrDefault();

    /// <summary>落在矩形框内的首词；无则 null。</summary>
    private static PdfTextWord? FirstWordInBox(IReadOnlyList<PdfTextWord> words,
        double left, double top, double right, double bottom)
        => words.Where(word => InBox(word.CenterX, word.CenterY, left, top, right, bottom))
            .OrderBy(word => word.Top).ThenBy(word => word.Left).FirstOrDefault();

    /// <summary>按本次阅读顺序取首个有文字区域的起始词。</summary>
    private static PdfTextWord? FirstWordInOrder(List<PdfTextWord>?[] buckets, List<int> kept, IReadOnlyList<int> order)
    {
        foreach (var orderIndex in order)
        {
            var first = FirstWord(buckets[kept[orderIndex]]);
            if (first is not null)
            {
                return first;
            }
        }
        return null;
    }

    /// <summary>
    /// 图注与图片是否相邻：全区域 XY-cut 阅读顺序中两者下标相邻即视为相邻
    /// （中间不夹带其它版面区域时才能合并成单 section）。
    /// </summary>
    private static bool AreAdjacent(IReadOnlyList<PdfLayoutRegion> regions, int first, int second)
    {
        var order = PdfReadingOrder.Order([.. regions]);
        var position = new int[regions.Count];
        for (var index = 0; index < order.Count; index++)
        {
            position[order[index]] = index;
        }
        return Math.Abs(position[first] - position[second]) == 1;
    }

    /// <summary>
    /// 消费 YOLO 版面已识别但过去被丢弃的 <c>title</c> 区域：按阅读顺序取首个通过护栏的标题行，
    /// 作为该页结构化片段（<see cref="DocumentSection.Heading"/>）；正文文本仍是原文精确子串。
    /// </summary>
    private static string? ExtractHeading(IReadOnlyList<PdfLayoutRegion> regions,
        List<PdfTextWord>?[] buckets, List<int> kept, IReadOnlyList<int> order)
    {
        foreach (var orderIndex in order)
        {
            var index = kept[orderIndex];
            if (regions[index].Label != "title" || buckets[index] is not { } bucket)
            {
                continue;
            }
            foreach (var line in PdfTextLines.GroupLines(bucket))
            {
                var candidate = line.Text.Trim();
                if (HeadingGuards.IsPlausibleHeading(candidate))
                {
                    return candidate;
                }
            }
        }
        return null;
    }

    /// <summary>单词归属：与框重叠最大者优先，无重叠时取中心距离最近者。</summary>
    private static int NearestRegion(IReadOnlyList<PdfLayoutRegion> regions, PdfTextWord word)
    {
        var best = -1;
        var bestOverlap = 0.0;
        var bestDistance = double.MaxValue;
        for (var index = 0; index < regions.Count; index++)
        {
            var region = regions[index];
            var overlap = Overlap(word.Left, word.Top, word.Right, word.Bottom,
                region.Left, region.Top, region.Right, region.Bottom);
            var distance = Math.Abs(word.CenterX - (region.Left + region.Right) / 2)
                + Math.Abs(word.CenterY - (region.Top + region.Bottom) / 2);
            if (overlap > bestOverlap || (overlap == bestOverlap && distance < bestDistance))
            {
                best = index;
                bestOverlap = overlap;
                bestDistance = distance;
            }
        }
        return best;
    }

    /// <summary>中心点归属：取中心距离最近者（用于区域到区域的配对，无重叠语义）。</summary>
    private static int NearestRegionByCenter(List<PdfLayoutRegion> regions, double centerX, double centerY)
    {
        var best = -1;
        var bestDistance = double.MaxValue;
        for (var index = 0; index < regions.Count; index++)
        {
            var region = regions[index];
            var distance = Math.Abs(centerX - (region.Left + region.Right) / 2)
                + Math.Abs(centerY - (region.Top + region.Bottom) / 2);
            if (distance < bestDistance)
            {
                best = index;
                bestDistance = distance;
            }
        }
        return best;
    }

    private static bool InBox(double x, double y, double left, double top, double right, double bottom)
        => x >= left && x <= right && y >= top && y <= bottom;

    private static double Overlap(double left, double top, double right, double bottom,
        double otherLeft, double otherTop, double otherRight, double otherBottom)
        => Math.Max(0, Math.Min(right, otherRight) - Math.Max(left, otherLeft))
           * Math.Max(0, Math.Min(bottom, otherBottom) - Math.Max(top, otherTop));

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

    /// <summary>读取各页点尺寸（pt）；失败返回空表，调用方按无坐标处理。</summary>
    private static Dictionary<int, (double Width, double Height)> ReadPageSizes(byte[] bytes)
    {
        var sizes = new Dictionary<int, (double Width, double Height)>();
        try
        {
            using var document = PdfDocument.Open(bytes);
            for (var pageNumber = 1; pageNumber <= document.NumberOfPages; pageNumber++)
            {
                var page = document.GetPage(pageNumber);
                sizes[pageNumber] = (page.Width, page.Height);
            }
        }
        catch
        {
            // 加密/损坏文档：无法换算页内坐标时保持空值
        }
        return sizes;
    }

    /// <summary>
    /// 三级：把待渲染页栅格化后交 OCR，识别结果按页回填；返回产出文本的页码。
    /// 单页渲染/识别失败只影响该页（留在 <paramref name="sections"/> 里保持空文本即视为不可读）。
    /// </summary>
    private async Task<IReadOnlyList<int>> FillByRenderedPagesAsync(byte[] bytes, List<int> pageNumbers,
        List<DocumentSection> sections, OcrBudget budget, DocumentExtractionLimits limits, CancellationToken ct)
    {
        if (pageNumbers.Count == 0 || !ocrEngine.IsAvailable)
        {
            return [];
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
            return [];
        }

        var recognized = new List<int>();
        var pageSizes = ReadPageSizes(bytes);
        foreach (var image in images)
        {
            ct.ThrowIfCancellationRequested();
            if (budget.IsTimeExhausted)
            {
                break;
            }
            OcrRecognitionResult outcome;
            try
            {
                outcome = await ocrEngine.RecognizeAsync(image.Bytes, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                continue;
            }
            if (string.IsNullOrWhiteSpace(outcome.Text))
            {
                continue;
            }
            var index = sections.FindIndex(section => section.Page == image.Page);
            if (index < 0)
            {
                continue;
            }
            var trimmed = outcome.Text.Trim();
            // 页内坐标（PRD-20 §4.3.5）：归一化字符框 × 页面宽高；缺框/缺页面尺寸时留空，不阻塞索引。
            var firstBox = OcrCharBoxMatcher.FirstCharBox(trimmed, outcome.Boxes);
            var pageSize = pageSizes.TryGetValue(image.Page, out var size) ? size : (Width: 0d, Height: 0d);
            sections[index] = sections[index] with
            {
                Text = trimmed,
                Top = firstBox is null || pageSize.Height <= 0 ? null : firstBox.Top * pageSize.Height,
                Left = firstBox is null || pageSize.Width <= 0 ? null : firstBox.Left * pageSize.Width
            };
            recognized.Add(image.Page);
        }
        return recognized;
    }

    /// <summary>
    /// 二级：单页内嵌位图 OCR。页内所有可解码位图拼成一段文本；无可解码位图或识别为空返回 null。
    /// 每页最多占用一次页数预算（一张扫描页常常就是一整张位图）。
    /// </summary>
    private async Task<string?> TryOcrEmbeddedImagesAsync(Page page, OcrBudget budget, CancellationToken ct)
    {
        if (budget.IsExhausted)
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
                    if (!budget.TryConsume(page.Number))
                    {
                        break;
                    }
                    consumed = true;
                }
                var outcome = await ocrEngine.RecognizeAsync(png.ToArray(), ct).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(outcome.Text))
                {
                    builder.AppendLine(outcome.Text.Trim());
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

    /// <summary>
    /// 附加提示：不可读页 + 因预算未处理页数 + 乱码页处理结果；均无时返回 null。
    /// <para>版面降级原因只进日志（<see cref="IPdfLayoutAnalyzer"/>），不进本文案：模型缺失时输出须与现状逐位一致。</para>
    /// </summary>
    private static string? BuildNote(List<int> unreadablePages, int budgetSkipped,
        List<int> garbledCleared, List<int> garbledKept)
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
        var recovered = garbledCleared.Where(page => !unreadablePages.Contains(page)).ToList();
        if (recovered.Count > 0)
        {
            parts.Add($"第 {Join(recovered)} 页检测到字体编码异常，已改用图像识别");
        }
        if (garbledKept.Count > 0)
        {
            parts.Add($"第 {Join(garbledKept)} 页检测到字体编码异常，但本地 OCR 不可用或无法表达该文字，已保留原文字层");
        }
        return parts.Count == 0 ? null : string.Join("；", parts);
    }

    /// <summary>图片文件 OCR：解码后交由本地引擎识别；失败按真实原因给可操作文案（FR-OCR-4）。</summary>
    private async Task<DocumentTextResult> FromImageAsync(byte[] bytes, DocumentExtractionLimits limits,
        CancellationToken ct)
    {
        var outcome = await ocrEngine.RecognizeAsync(bytes, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(outcome.Text))
        {
            return DocumentTextResult.Fail(BuildImageError(outcome.FailureKind)) with
            {
                OcrFailureKind = outcome.FailureKind
            };
        }
        var result = BuildFromSections([new DocumentSection(outcome.Text.Trim())], limits);
        return result.Success ? result with { OcrPages = [1] } : result;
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

    /// <summary>
    /// OCR 预算（页数 + 时长）：能否再尝试由这两条共同决定；
    /// 页数按<b>去重页</b>计（同一页内嵌位图失败后转整页渲染不重复计数，FR-OCR-9/B9）。
    /// 耗尽后剩余页直接进入不可读并在 <see cref="DocumentTextResult.Note"/> 注记，<b>不抛超时异常</b>。
    /// </summary>
    private sealed class OcrBudget
    {
        private readonly int _maxPages;
        private readonly TimeSpan _deadline;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly HashSet<int> _consumedPages = [];

        public OcrBudget(int maxPages, int budgetSeconds)
        {
            _maxPages = Math.Max(0, maxPages);
            _deadline = TimeSpan.FromSeconds(Math.Max(0, budgetSeconds));
        }

        /// <summary>预算是否已耗尽（页数用尽或超时）。</summary>
        public bool IsExhausted => _consumedPages.Count >= _maxPages || IsTimeExhausted;

        /// <summary>时长预算是否已耗尽。</summary>
        public bool IsTimeExhausted => _clock.Elapsed >= _deadline;

        /// <summary>该页是否已计入页数预算。</summary>
        public bool HasConsumed(int page) => _consumedPages.Contains(page);

        /// <summary>为指定页占用预算；已耗尽或该页已计过时返回 false 且不占用。</summary>
        public bool TryConsume(int page)
        {
            if (IsExhausted || !_consumedPages.Add(page))
            {
                return false;
            }
            return true;
        }
    }
}
