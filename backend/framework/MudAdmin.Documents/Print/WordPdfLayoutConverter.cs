using Microsoft.Extensions.Options;

using MigraDoc.DocumentObjectModel;
using MigraDocDocument = MigraDoc.DocumentObjectModel.Document;
using MigraDocParagraphAlignment = MigraDoc.DocumentObjectModel.ParagraphAlignment;
using NpoiParagraphAlignment = NPOI.XWPF.UserModel.ParagraphAlignment;
using MigraDoc.DocumentObjectModel.Tables;

using NPOI.XWPF.UserModel;

using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Documents.Print;

/// <summary>Word → PDF 轻量转换：按 body 顺序输出段落与表格（字号/粗体/对齐/表格边框），不做像素级版式还原。</summary>
internal sealed class WordPdfLayoutConverter(
    PrintPdfDocumentWriter writer,
    IOptions<PdfOptions> pdfOptions)
{
    private readonly PdfOptions _limits = pdfOptions.Value;

    public byte[] ConvertToPdf(byte[] docx)
    {
        using var input = new MemoryStream(docx, writable: false);
        using var document = new XWPFDocument(input);

        var output = writer.CreateDocument(10.5, out var section);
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

        return PrintPdfDocumentWriter.Render(output);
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
}
