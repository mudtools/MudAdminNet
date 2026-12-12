using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

using Microsoft.Extensions.Options;

using MigraDoc.DocumentObjectModel;
using MigraDocDocument = MigraDoc.DocumentObjectModel.Document;
using MigraDocParagraphAlignment = MigraDoc.DocumentObjectModel.ParagraphAlignment;
using NpoiParagraphAlignment = NPOI.XWPF.UserModel.ParagraphAlignment;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;

using NPOI.XWPF.UserModel;

using MudAdmin.Api.Contracts.Documents.Print;
using MudAdmin.Documents.Pdf;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Documents.Print;

/// <summary>
/// 打印模板渲染实现（Word/HTML → PDF，或 Word 填充后原样导出 DOCX）：
/// <list type="bullet">
/// <item>WORD：用 NPOI 打开 .docx，段落/表格/页眉页脚中按 <c>${占位符}</c> 填充（跨 run 也能替换），
/// 填充后按"段落 + 表格"轻量转换为 PDF（保留字号/粗体/对齐/表格边框），不做像素级版式还原；</item>
/// <item>HTML：受控子集（h1~h6 / p / br / li / table），只做文本与表格排版，不执行脚本、不加载外链资源。</item>
/// </list>
/// 模板与单据数据均由调用方给出，本类不访问存储。
/// </summary>
public sealed partial class PrintDocumentRenderer(
    IOptions<PdfOptions> pdfOptions,
    TimeProvider timeProvider) : IDocumentRenderer
{
    /// <summary>DOCX ZIP 条目数上限</summary>
    private const int MaxWordZipEntries = 1024;

    /// <summary>DOCX 单个 ZIP 条目解压后字节上限</summary>
    private const long MaxWordZipEntryBytes = 32L * 1024 * 1024;

    /// <summary>DOCX 全部 ZIP 条目解压后总字节上限</summary>
    private const long MaxWordZipTotalBytes = 64L * 1024 * 1024;

    /// <summary>HTML 原文长度上限</summary>
    private const int MaxHtmlCharacters = 2 * 1024 * 1024;

    private readonly PdfOptions _limits = pdfOptions.Value;

    public Task<DocumentRenderResult> RenderAsync(DocumentRenderRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Template is null || request.Template.Length == 0)
        {
            throw new ServiceException("打印模板内容为空，请重新上传模板");
        }
        if (request.FieldMapping is null || request.Data is null)
        {
            throw new ServiceException("打印字段映射和单据数据不能为空");
        }
        var engine = request.Engine?.Trim().ToUpperInvariant();
        if (engine is not (PrintTemplateEngine.Word or PrintTemplateEngine.Html))
        {
            throw new ServiceException($"不支持的打印引擎[{request.Engine}]，仅允许 WORD/HTML");
        }
        var outputFormat = request.OutputFormat?.Trim().ToUpperInvariant() ?? DocumentOutputFormat.Pdf;
        if (outputFormat is not (DocumentOutputFormat.Pdf or DocumentOutputFormat.Docx))
        {
            throw new ServiceException("不支持的输出格式");
        }
        if (outputFormat == DocumentOutputFormat.Docx && engine != PrintTemplateEngine.Word)
        {
            throw new ServiceException("仅 Word 模板支持导出 DOCX");
        }
        request = request with { Engine = engine, OutputFormat = outputFormat };

        var maxTemplateBytes = PrintTemplateLimits.ForEngine(engine);
        if (request.Template.Length > maxTemplateBytes)
        {
            throw new ServiceException($"打印模板超过 {maxTemplateBytes / 1024 / 1024}MB，无法渲染");
        }
        if (request.FieldMapping.Count > PrintTemplateLimits.MaxFieldMappings)
        {
            throw new ServiceException("字段映射条目过多（上限 500），请精简后重试");
        }

        ct.ThrowIfCancellationRequested();
        var values = ResolveValues(request.FieldMapping, request.Data);
        var fileName = BuildFileName(request.Title);

        return Task.FromResult(engine switch
        {
            PrintTemplateEngine.Word => RenderWord(request, values, fileName),
            PrintTemplateEngine.Html => RenderHtml(request, values, fileName),
            _ => throw new ServiceException($"不支持的打印引擎[{request.Engine}]，仅允许 WORD/HTML")
        });
    }

    // ---------------- 数据解析 ----------------

    /// <summary>按字段映射从单据数据取值；路径缺失渲染为空串，值统一转展示文本</summary>
    private static Dictionary<string, string> ResolveValues(IReadOnlyDictionary<string, string> mapping,
        IReadOnlyDictionary<string, object?> data)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (placeholder, path) in mapping)
        {
            if (string.IsNullOrWhiteSpace(placeholder) || placeholder.Length > PrintTemplatePath.MaxLength)
            {
                throw new ServiceException("字段映射包含非法占位符");
            }
            if (!PrintTemplatePath.IsValid(path))
            {
                throw new ServiceException($"字段映射[{placeholder}]的数据路径非法");
            }
            var key = placeholder.Trim();
            values[key] = TryReadPath(data, path, out var value) ? ToText(value) : string.Empty;
        }
        return values;
    }

    /// <summary>点分路径取值（数组下标用 [n]）；语义与执行期入参映射一致</summary>
    private static bool TryReadPath(IReadOnlyDictionary<string, object?> data, string? path, out object? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        object? current = data;
        foreach (var rawSegment in path.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            var segment = rawSegment.Trim();
            var bracket = segment.IndexOf('[', StringComparison.Ordinal);
            var name = bracket >= 0 ? segment[..bracket] : segment;
            if (name.Length > 0)
            {
                if (!TryReadProperty(current, name, out current))
                {
                    return false;
                }
            }
            while (bracket >= 0 && bracket < segment.Length)
            {
                var close = segment.IndexOf(']', bracket);
                if (close < 0 || !int.TryParse(segment[(bracket + 1)..close], out var index))
                {
                    return false;
                }
                if (!TryReadIndex(current, index, out current))
                {
                    return false;
                }
                bracket = segment.IndexOf('[', close);
            }
        }

        value = current;
        return true;
    }

    private static bool TryReadProperty(object? node, string name, out object? value)
    {
        value = null;
        switch (node)
        {
            case null:
                return false;
            case IReadOnlyDictionary<string, object?> map:
                return map.TryGetValue(name, out value);
            case IDictionary<string, object?> dict:
                return dict.TryGetValue(name, out value);
            case System.Text.Json.JsonElement element when element.ValueKind == System.Text.Json.JsonValueKind.Object:
                if (element.TryGetProperty(name, out var property))
                {
                    value = property;
                    return true;
                }
                return false;
            default:
                return false;
        }
    }

    private static bool TryReadIndex(object? node, int index, out object? value)
    {
        value = null;
        switch (node)
        {
            case System.Text.Json.JsonElement element when element.ValueKind == System.Text.Json.JsonValueKind.Array:
                if (index >= 0 && index < element.GetArrayLength())
                {
                    value = element[index];
                    return true;
                }
                return false;
            case System.Collections.IList list:
                if (index >= 0 && index < list.Count)
                {
                    value = list[index];
                    return true;
                }
                return false;
            case System.Collections.IEnumerable items when node is not string:
                var i = 0;
                foreach (var item in items)
                {
                    if (i++ == index)
                    {
                        value = item;
                        return true;
                    }
                }
                return false;
            default:
                return false;
        }
    }

    private static string ToText(object? value) => value switch
    {
        null => string.Empty,
        string text => text,
        System.Text.Json.JsonElement element => element.ValueKind switch
        {
            System.Text.Json.JsonValueKind.String => element.GetString() ?? string.Empty,
            System.Text.Json.JsonValueKind.Null or System.Text.Json.JsonValueKind.Undefined => string.Empty,
            System.Text.Json.JsonValueKind.True => "是",
            System.Text.Json.JsonValueKind.False => "否",
            _ => element.ToString()
        },
        bool flag => flag ? "是" : "否",
        DateTime time => time.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture),
        IFormattable formattable => formattable.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty
    };

    // ---------------- Word ----------------

    private DocumentRenderResult RenderWord(DocumentRenderRequest request,
        IReadOnlyDictionary<string, string> values, string fileName)
    {
        byte[] filled;
        try
        {
            filled = FillWordTemplate(request.Template, values);
        }
        catch (Exception ex) when (ex is not ServiceException and not OperationCanceledException)
        {
            throw new ServiceException($"Word 模板解析失败：{ex.Message}");
        }

        if (string.Equals(request.OutputFormat, DocumentOutputFormat.Docx, StringComparison.OrdinalIgnoreCase))
        {
            return new DocumentRenderResult(filled, WordContentType, fileName + ".docx");
        }

        var pdf = WordToPdf(filled);
        return new DocumentRenderResult(pdf, PdfContentType, fileName + ".pdf");
    }

    private const string WordContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
    private const string PdfContentType = "application/pdf";

    /// <summary>占位符替换：按 run 拼接后回填，保留尽量多的原格式（替换文本落在 token 起始 run）</summary>
    private static byte[] FillWordTemplate(byte[] template, IReadOnlyDictionary<string, string> values)
    {
        using var input = new MemoryStream(template, writable: false);
        EnsureWordZipBudget(input);
        input.Position = 0;
        using var document = new XWPFDocument(input);

        foreach (var paragraph in document.Paragraphs)
        {
            ReplaceInParagraph(paragraph, values);
        }
        foreach (var table in document.Tables)
        {
            ReplaceInTable(table, values);
        }
        foreach (var header in document.HeaderList)
        {
            ReplaceInHeaderFooter(header, values);
        }
        foreach (var footer in document.FooterList)
        {
            ReplaceInHeaderFooter(footer, values);
        }

        using var output = new MemoryStream();
        document.Write(output);
        return output.ToArray();
    }

    /// <summary>在 NPOI 打开压缩包前检查解压预算，避免高压缩比文档耗尽内存与 CPU</summary>
    private static void EnsureWordZipBudget(Stream stream)
    {
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        long total = 0;
        var count = 0;
        foreach (var entry in archive.Entries)
        {
            if (++count > MaxWordZipEntries)
            {
                throw new ServiceException($"Word 模板压缩包条目过多（上限 {MaxWordZipEntries}）");
            }
            if (entry.Length > MaxWordZipEntryBytes)
            {
                throw new ServiceException($"Word 模板条目[{entry.FullName}]解压后超过 32MB 限制");
            }
            total += entry.Length;
            if (total > MaxWordZipTotalBytes)
            {
                throw new ServiceException("Word 模板全部条目解压后超过 64MB 限制");
            }
        }
    }

    private static void ReplaceInHeaderFooter(XWPFHeaderFooter header, IReadOnlyDictionary<string, string> values)
    {
        foreach (var paragraph in header.Paragraphs)
        {
            ReplaceInParagraph(paragraph, values);
        }
        foreach (var table in header.Tables)
        {
            ReplaceInTable(table, values);
        }
    }

    private static void ReplaceInTable(XWPFTable table, IReadOnlyDictionary<string, string> values)
    {
        foreach (var row in table.Rows)
        {
            foreach (var cell in row.GetTableCells())
            {
                foreach (var paragraph in cell.Paragraphs)
                {
                    ReplaceInParagraph(paragraph, values);
                }
                foreach (var nested in cell.Tables)
                {
                    ReplaceInTable(nested, values);
                }
            }
        }
    }

    private static void ReplaceInParagraph(XWPFParagraph paragraph, IReadOnlyDictionary<string, string> values)
    {
        var runs = paragraph.Runs.Where(run => run.Text is not null).ToList();
        if (runs.Count == 0)
        {
            return;
        }

        var texts = runs.Select(run => run.Text).ToList();
        var combined = string.Concat(texts);
        if (!combined.Contains("${", StringComparison.Ordinal))
        {
            return;
        }

        var matches = PlaceholderPattern().Matches(combined);
        if (matches.Count == 0)
        {
            return;
        }

        var starts = new int[runs.Count];
        var offset = 0;
        for (var i = 0; i < runs.Count; i++)
        {
            starts[i] = offset;
            offset += texts[i].Length;
        }

        foreach (Match match in matches.Cast<Match>().Reverse())
        {
            if (!values.TryGetValue(match.Groups[1].Value, out var replacement))
            {
                continue;
            }

            var start = match.Index;
            var end = match.Index + match.Length;
            var startRun = FindRun(starts, texts, start);
            var endRun = FindRun(starts, texts, end - 1);
            if (startRun < 0 || endRun < 0)
            {
                continue;
            }

            var prefix = texts[startRun][..(start - starts[startRun])];
            var suffix = texts[endRun][(end - starts[endRun])..];
            for (var i = startRun; i <= endRun; i++)
            {
                texts[i] = string.Empty;
            }
            texts[startRun] = prefix + replacement + (startRun == endRun ? suffix : string.Empty);
            if (endRun != startRun)
            {
                texts[endRun] = suffix;
            }
        }

        for (var i = 0; i < runs.Count; i++)
        {
            if (!string.Equals(runs[i].Text, texts[i], StringComparison.Ordinal))
            {
                runs[i].SetText(texts[i]);
            }
        }
    }

    private static int FindRun(int[] starts, List<string> texts, int position)
    {
        for (var i = 0; i < starts.Length; i++)
        {
            if (position >= starts[i] && position < starts[i] + texts[i].Length)
            {
                return i;
            }
        }
        return -1;
    }

    [GeneratedRegex(@"\$\{([A-Za-z0-9_.\[\]]{1,128})\}", RegexOptions.Compiled)]
    private static partial Regex PlaceholderPattern();

    /// <summary>Word → PDF 轻量转换：按 body 顺序输出段落与表格（字号/粗体/对齐/表格边框）</summary>
    private byte[] WordToPdf(byte[] docx)
    {
        using var input = new MemoryStream(docx, writable: false);
        using var document = new XWPFDocument(input);

        PdfFontRegistration.EnsureInitialized(_limits);
        var output = new MigraDocDocument();
        var normal = output.Styles["Normal"]!;
        normal.Font.Name = PdfFontResolver.FamilyName;
        normal.Font.Size = Unit.FromPoint(10.5);

        var section = output.AddSection();
        section.PageSetup.PageFormat = PageFormat.A4;
        section.PageSetup.TopMargin = Unit.FromCentimeter(2);
        section.PageSetup.BottomMargin = Unit.FromCentimeter(2);
        section.PageSetup.LeftMargin = Unit.FromCentimeter(2);
        section.PageSetup.RightMargin = Unit.FromCentimeter(2);

        foreach (var element in document.BodyElements)
        {
            switch (element)
            {
                case XWPFParagraph paragraph:
                    AppendWordParagraph(section, paragraph);
                    break;
                case XWPFTable table:
                    AppendWordTable(section, table);
                    break;
            }
        }

        return RenderPdf(output);
    }

    private void AppendWordParagraph(Section section, XWPFParagraph source)
    {
        var text = source.Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            section.AddParagraph().Format.SpaceAfter = Unit.FromMillimeter(2);
            return;
        }

        var paragraph = section.AddParagraph(text);
        var alignment = source.Alignment switch
        {
            NpoiParagraphAlignment.CENTER => MigraDocParagraphAlignment.Center,
            NpoiParagraphAlignment.RIGHT => MigraDocParagraphAlignment.Right,
            NpoiParagraphAlignment.BOTH => MigraDocParagraphAlignment.Justify,
            _ => MigraDocParagraphAlignment.Left
        };
        paragraph.Format.Alignment = alignment;
        paragraph.Format.SpaceAfter = Unit.FromMillimeter(2);

        var firstRun = source.Runs.FirstOrDefault(run => !string.IsNullOrEmpty(run.Text));
        if (firstRun is not null && firstRun.FontSize > 0)
        {
            paragraph.Format.Font.Size = Unit.FromPoint(firstRun.FontSize);
        }
        if (IsHeading(source, out var headingLevel))
        {
            paragraph.Format.Font.Size = Unit.FromPoint(Math.Max(14, 22 - (headingLevel * 2)));
            paragraph.Format.Font.Bold = _limits.HasBoldFont;
            paragraph.Format.SpaceBefore = Unit.FromMillimeter(3);
            paragraph.Format.SpaceAfter = Unit.FromMillimeter(3);
            return;
        }

        if (firstRun?.IsBold == true)
        {
            paragraph.Format.Font.Bold = _limits.HasBoldFont;
        }
    }

    private static bool IsHeading(XWPFParagraph paragraph, out int level)
    {
        level = 1;
        var style = paragraph.Style;
        if (string.IsNullOrEmpty(style))
        {
            return false;
        }
        if (style.StartsWith("Heading", StringComparison.OrdinalIgnoreCase)
            || style.StartsWith("标题", StringComparison.Ordinal))
        {
            var digits = new string(style.Where(char.IsDigit).ToArray());
            if (int.TryParse(digits, out var parsed) && parsed is >= 1 and <= 6)
            {
                level = parsed;
            }
            return true;
        }
        return false;
    }

    private static void AppendWordTable(Section section, XWPFTable source)
    {
        var rows = source.Rows;
        if (rows.Count == 0)
        {
            return;
        }

        var columnCount = rows.Max(row => row.GetTableCells().Count);
        if (columnCount == 0)
        {
            return;
        }

        var table = section.AddTable();
        table.Borders.Width = 0.5;
        table.Borders.Color = Colors.Gray;
        for (var i = 0; i < columnCount; i++)
        {
            table.AddColumn(Unit.FromCentimeter(17.0 / columnCount));
        }

        foreach (var sourceRow in rows)
        {
            var cells = sourceRow.GetTableCells();
            var row = table.AddRow();
            for (var i = 0; i < columnCount; i++)
            {
                var cell = row.Cells[i];
                var text = i < cells.Count ? cells[i].GetText() : string.Empty;
                var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length == 0)
                {
                    cell.AddParagraph(string.Empty);
                    continue;
                }
                foreach (var line in lines)
                {
                    cell.AddParagraph(line.TrimEnd('\r'));
                }
            }
        }
    }

    private static byte[] RenderPdf(MigraDocDocument document)
    {
        // PDFsharp 6 的 PdfDocumentRenderer 不实现 IDisposable；只释放产出的 PdfDocument
        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.RenderDocument();
        if (!string.IsNullOrWhiteSpace(document.Info.Title))
        {
            renderer.PdfDocument.Info.Title = document.Info.Title;
        }

        using var buffer = new MemoryStream();
        using var pdf = renderer.PdfDocument;
        pdf.Save(buffer, false);
        return buffer.ToArray();
    }

    // ---------------- HTML ----------------

    private DocumentRenderResult RenderHtml(DocumentRenderRequest request,
        IReadOnlyDictionary<string, string> values, string fileName)
    {
        var html = Encoding.UTF8.GetString(request.Template);
        if (html.Contains('\u0000', StringComparison.Ordinal))
        {
            throw new ServiceException("HTML 模板不是合法的 UTF-8 文本");
        }
        if (html.Length > MaxHtmlCharacters)
        {
            throw new ServiceException("HTML 模板过长，无法渲染");
        }

        var blocks = HtmlPrintParser.Parse(html, values);
        if (blocks.Count == 0)
        {
            throw new ServiceException("HTML 模板没有可渲染的内容");
        }

        PdfFontRegistration.EnsureInitialized(_limits);
        var output = new MigraDocDocument();
        var normal = output.Styles["Normal"]!;
        normal.Font.Name = PdfFontResolver.FamilyName;
        normal.Font.Size = Unit.FromPoint(11);

        var section = output.AddSection();
        section.PageSetup.PageFormat = PageFormat.A4;
        section.PageSetup.TopMargin = Unit.FromCentimeter(2);
        section.PageSetup.BottomMargin = Unit.FromCentimeter(2);
        section.PageSetup.LeftMargin = Unit.FromCentimeter(2);
        section.PageSetup.RightMargin = Unit.FromCentimeter(2);

        foreach (var block in blocks)
        {
            switch (block)
            {
                case HtmlParagraphBlock paragraph:
                    AppendHtmlParagraph(section, paragraph);
                    break;
                case HtmlTableBlock table:
                    AppendHtmlTable(section, table);
                    break;
            }
        }

        return new DocumentRenderResult(RenderPdf(output), PdfContentType, fileName + ".pdf");
    }

    private void AppendHtmlParagraph(Section section, HtmlParagraphBlock block)
    {
        if (string.IsNullOrWhiteSpace(block.Text))
        {
            section.AddParagraph().Format.SpaceAfter = Unit.FromMillimeter(2);
            return;
        }

        var paragraph = section.AddParagraph(block.Text);
        paragraph.Format.SpaceAfter = Unit.FromMillimeter(2);
        if (block.Level is >= 1 and <= 6)
        {
            paragraph.Format.Font.Size = Unit.FromPoint(Math.Max(14, 22 - (block.Level * 2)));
            paragraph.Format.Font.Bold = _limits.HasBoldFont;
            paragraph.Format.SpaceBefore = Unit.FromMillimeter(3);
        }
        else if (block.Bold)
        {
            paragraph.Format.Font.Bold = _limits.HasBoldFont;
        }
        if (block.Center)
        {
            paragraph.Format.Alignment = MigraDocParagraphAlignment.Center;
        }
    }

    private static void AppendHtmlTable(Section section, HtmlTableBlock source)
    {
        if (source.Rows.Count == 0)
        {
            return;
        }

        var columnCount = source.Rows.Max(row => row.Count);
        if (columnCount == 0)
        {
            return;
        }

        var table = section.AddTable();
        table.Borders.Width = 0.5;
        table.Borders.Color = Colors.Gray;
        for (var i = 0; i < columnCount; i++)
        {
            table.AddColumn(Unit.FromCentimeter(17.0 / columnCount));
        }

        foreach (var sourceRow in source.Rows)
        {
            var row = table.AddRow();
            for (var i = 0; i < columnCount; i++)
            {
                var cell = row.Cells[i];
                var text = i < sourceRow.Count ? sourceRow[i] : string.Empty;
                var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length == 0)
                {
                    cell.AddParagraph(string.Empty);
                }
                else
                {
                    foreach (var line in lines)
                    {
                        cell.AddParagraph(line);
                    }
                }
            }
        }
    }

    private string BuildFileName(string? title)
    {
        var baseName = string.IsNullOrWhiteSpace(title) ? "打印文档" : title.Trim();
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(baseName.Where(ch => !invalid.Contains(ch)).ToArray());
        if (cleaned.Length == 0)
        {
            cleaned = "打印文档";
        }
        if (cleaned.Length > 60)
        {
            cleaned = cleaned[..60];
        }
        var stamp = timeProvider.GetLocalNow().ToString("yyyyMMddHHmmss",
            System.Globalization.CultureInfo.InvariantCulture);
        return $"{cleaned}-{stamp}";
    }
}

/// <summary>HTML 段落块（标题/正文）；<paramref name="Level"/> 0 表示正文</summary>
internal sealed record HtmlParagraphBlock(string Text, int Level, bool Bold, bool Center);

/// <summary>HTML 表格块</summary>
internal sealed record HtmlTableBlock(IReadOnlyList<IReadOnlyList<string>> Rows);

/// <summary>
/// HTML 打印子集解析：只识别 h1~h6 / p / li / table / br 与纯文本块；
/// 其余标签一律剥离，脚本/样式整段丢弃，不加载任何外部资源。
/// </summary>
internal static partial class HtmlPrintParser
{
    public static IReadOnlyList<object> Parse(string html, IReadOnlyDictionary<string, string> values)
    {
        var cleaned = ScriptStylePattern().Replace(html, string.Empty);
        var blocks = new List<object>();

        foreach (Match match in BlockPattern().Matches(cleaned))
        {
            var tag = match.Groups["tag"].Value.ToLowerInvariant();
            var inner = match.Groups["inner"].Value;
            switch (tag)
            {
                case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                {
                    var level = tag[1] - '0';
                    var text = ToPlainText(inner);
                    if (text.Length > 0)
                    {
                        blocks.Add(new HtmlParagraphBlock(ReplacePlaceholders(text, values), level,
                            HasBold(inner), HasCenter(inner)));
                    }
                    break;
                }
                case "p" or "li" or "div":
                {
                    var text = ToPlainText(inner);
                    if (text.Length > 0)
                    {
                        blocks.Add(new HtmlParagraphBlock(ReplacePlaceholders(text, values), 0,
                            HasBold(inner), HasCenter(inner)));
                    }
                    break;
                }
                case "table":
                {
                    var table = ParseTable(inner, values);
                    if (table is not null)
                    {
                        blocks.Add(table);
                    }
                    break;
                }
            }
        }

        if (blocks.Count == 0)
        {
            // 没有块级标签：按 br 分段输出纯文本
            var text = ToPlainText(cleaned);
            foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                blocks.Add(new HtmlParagraphBlock(ReplacePlaceholders(line, values), 0, false, false));
            }
        }

        return blocks;
    }

    private static HtmlTableBlock? ParseTable(string inner, IReadOnlyDictionary<string, string> values)
    {
        var rows = new List<IReadOnlyList<string>>();
        foreach (Match rowMatch in RowPattern().Matches(inner))
        {
            var cells = new List<string>();
            foreach (Match cellMatch in CellPattern().Matches(rowMatch.Groups["inner"].Value))
            {
                cells.Add(ReplacePlaceholders(ToPlainText(cellMatch.Groups["inner"].Value), values));
            }
            if (cells.Count > 0)
            {
                rows.Add(cells);
            }
        }
        return rows.Count > 0 ? new HtmlTableBlock(rows) : null;
    }

    /// <summary>剥离标签并转义实体；br 转换行</summary>
    public static string ToPlainText(string html)
    {
        var text = BrPattern().Replace(html, "\n");
        text = TagPattern().Replace(text, string.Empty);
        text = WebUtility.HtmlDecode(text);
        return string.Join('\n', text.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0));
    }

    private static bool HasBold(string html) => BoldPattern().IsMatch(html);

    private static bool HasCenter(string html) => CenterPattern().IsMatch(html);

    private static string ReplacePlaceholders(string text, IReadOnlyDictionary<string, string> values)
        => PlaceholderPattern().Replace(text, match =>
            values.TryGetValue(match.Groups[1].Value, out var value) ? value : match.Value);

    [GeneratedRegex(@"<(script|style)[^>]*>[\s\S]*?</\1>", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex ScriptStylePattern();

    [GeneratedRegex(@"(?<tag>h[1-6]|p|li|div|table)\b[^>]*>(?<inner>[\s\S]*?)</\k<tag>>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex BlockPattern();

    [GeneratedRegex(@"<tr[^>]*>(?<inner>[\s\S]*?)</tr>", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex RowPattern();

    [GeneratedRegex(@"<t[dh]\b[^>]*>(?<inner>[\s\S]*?)</t[dh]>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex CellPattern();

    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex BrPattern();

    [GeneratedRegex(@"<[^>]+>", RegexOptions.Compiled)]
    private static partial Regex TagPattern();

    [GeneratedRegex(@"<(b|strong)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex BoldPattern();

    [GeneratedRegex(@"text-align\s*:\s*center", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex CenterPattern();

    [GeneratedRegex(@"\$\{([A-Za-z0-9_.\[\]]{1,128})\}", RegexOptions.Compiled)]
    private static partial Regex PlaceholderPattern();
}
