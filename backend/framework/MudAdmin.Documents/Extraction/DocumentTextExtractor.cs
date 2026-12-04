using System.Globalization;
using System.Text;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;

using NPOI.SS.UserModel;
using NPOI.XSSF.UserModel;
using NPOI.XWPF.UserModel;

using UglyToad.PdfPig;

namespace MudAdmin.Documents.Extraction;

/// <summary>
/// 文档文本抽取（对话附件，ADR-08）：txt/md/csv/json/log/docx/xlsx/pdf。
/// 全部走内存流，不落临时文件；超长按 <see cref="AiOptions.Attachment"/> 的字符上限截断并标记
/// <see cref="DocumentTextResult.Truncated"/>；扫描件 PDF 明确提示改传截图。
/// </summary>
public sealed class DocumentTextExtractor(IOptions<AiOptions> options) : IDocumentTextExtractor
{
    private static readonly HashSet<string> PlainTextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".markdown", ".csv", ".json", ".log", ".xml", ".yaml", ".yml",
    };

    private static readonly string[] SupportedExtensionList =
    [
        .. PlainTextExtensions.Order(StringComparer.Ordinal),
        ".docx", ".xlsx", ".pdf"
    ];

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
            if (PlainTextExtensions.Contains(extension))
            {
                return BuildResult(DecodeText(content.Span), limits);
            }

            return extension switch
            {
                ".docx" => FromWord(content.ToArray(), limits),
                ".xlsx" => FromExcel(content.ToArray(), limits),
                ".pdf" => await FromPdfAsync(content, limits, ct),
                _ => DocumentTextResult.Fail(
                    $"暂不支持的文件类型：{extension}。支持 txt/md/csv/json/log/docx/xlsx/pdf"),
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

    /// <summary>判定"有内容才成功"：抽取为空视为失败，避免给模型塞空上下文</summary>
    private static DocumentTextResult BuildResult(string text, DocumentExtractionLimits limits)
    {
        var normalized = text.Replace("\r\n", "\n").Trim();
        if (normalized.Length == 0)
        {
            return DocumentTextResult.Fail("文件未包含可提取的文本");
        }

        if (normalized.Length > limits.MaxChars)
        {
            return DocumentTextResult.Ok(normalized[..limits.MaxChars], truncated: true);
        }
        return DocumentTextResult.Ok(normalized);
    }

    private static DocumentTextResult FromWord(byte[] bytes, DocumentExtractionLimits limits)
    {
        using var document = new XWPFDocument(new MemoryStream(bytes));
        var builder = new StringBuilder();
        foreach (var paragraph in document.Paragraphs)
        {
            builder.AppendLine(paragraph.Text);
        }
        foreach (var table in document.Tables)
        {
            foreach (var row in table.Rows)
            {
                builder.AppendLine(string.Join('\t', row.GetTableCells().Select(cell => cell.GetText())));
            }
        }
        return BuildResult(builder.ToString(), limits);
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
                // 提前止损：超过单文件上限后无需继续遍历（BuildResult 会再精确截断）
                if (builder.Length > limits.MaxChars * 2)
                {
                    return BuildResult(builder.ToString(), limits);
                }
            }
        }
        return BuildResult(builder.ToString(), limits);
    }

    private static async Task<DocumentTextResult> FromPdfAsync(ReadOnlyMemory<byte> content, DocumentExtractionLimits limits,
        CancellationToken ct)
    {
        await Task.Yield();
        using var document = PdfDocument.Open(content.ToArray());
        var builder = new StringBuilder();
        var truncated = false;
        var pages = 0;

        foreach (var page in document.GetPages())
        {
            ct.ThrowIfCancellationRequested();
            if (++pages > limits.MaxPdfPages)
            {
                truncated = true;
                break;
            }

            builder.AppendLine(page.Text);
            if (builder.Length > limits.MaxChars)
            {
                truncated = true;
                break;
            }
        }

        var normalized = builder.ToString().Trim();
        if (normalized.Length == 0)
        {
            return DocumentTextResult.Fail(
                "该 PDF 未包含可提取的文本（可能是扫描件），请上传截图或可复制文本的 PDF", scanned: true);
        }

        if (normalized.Length > limits.MaxChars)
        {
            return DocumentTextResult.Ok(normalized[..limits.MaxChars], truncated: true);
        }
        return DocumentTextResult.Ok(normalized, truncated);
    }
}
