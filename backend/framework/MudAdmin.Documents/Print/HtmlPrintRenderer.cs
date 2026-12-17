using System.Text;

using Microsoft.Extensions.Options;

using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDocParagraphAlignment = MigraDoc.DocumentObjectModel.ParagraphAlignment;

using MudAdmin.Api.Contracts.Documents.Print;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Documents.Print;

/// <summary>
/// HTML 打印模板渲染：受控子集（h1~h6 / p / br / li / table），只做文本与表格排版，
/// 不执行脚本、不加载外链资源。
/// </summary>
internal sealed class HtmlPrintRenderer(
    PrintPdfDocumentWriter writer,
    IOptions<PdfOptions> pdfOptions)
{
    /// <summary>HTML 原文长度上限</summary>
    private const int MaxHtmlCharacters = 2 * 1024 * 1024;

    private readonly PdfOptions _limits = pdfOptions.Value;

    public byte[] Render(DocumentRenderRequest request, IReadOnlyDictionary<string, string> values)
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

        var output = writer.CreateDocument(11, out var section);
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

        return PrintPdfDocumentWriter.Render(output);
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
}
