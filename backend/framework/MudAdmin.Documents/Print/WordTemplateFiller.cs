using System.IO.Compression;
using System.Text.RegularExpressions;

using NPOI.XWPF.UserModel;

using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Documents.Print;

/// <summary>
/// Word 模板占位符填充：NPOI 打开 .docx，在段落/表格/页眉页脚中按 <c>${占位符}</c> 替换（跨 run 也能替换）。
/// 打开前校验 ZIP 条目/单条目/总大小预算，避免高压缩比文档耗尽内存与 CPU。
/// </summary>
internal static partial class WordTemplateFiller
{
    /// <summary>DOCX ZIP 条目数上限</summary>
    private const int MaxWordZipEntries = 1024;

    /// <summary>DOCX 单个 ZIP 条目解压后字节上限</summary>
    private const long MaxWordZipEntryBytes = 32L * 1024 * 1024;

    /// <summary>DOCX 全部 ZIP 条目解压后总字节上限</summary>
    private const long MaxWordZipTotalBytes = 64L * 1024 * 1024;

    /// <summary>占位符替换：按 run 拼接后回填，保留尽量多的原格式（替换文本落在 token 起始 run）</summary>
    public static byte[] Fill(byte[] template, IReadOnlyDictionary<string, string> values)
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
}
