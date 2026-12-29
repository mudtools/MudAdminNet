using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Documents.Extraction.Pdf;

/// <summary>
/// 跨页续接判定纯函数：表格身份、表头一致性与断词/标点续接形态；供跨页合并器与测试直调复用。
/// </summary>
internal static class CrossPageMergeRules
{
    internal static bool IsTable(DocumentSection section)
        => section.Kind == DocumentSectionKind.Table
           && section.Text.Length > 0
           && (section.Html is not null || section.Text.Contains('\t'));

    /// <summary>两张表的表头行单元格文本集合是否完全一致。</summary>
    internal static bool HeaderEquals(string first, string second)
    {
        var firstHeader = FirstGridRow(first);
        var secondHeader = FirstGridRow(second);
        if (firstHeader.Length == 0 || firstHeader.Length != secondHeader.Length)
        {
            return false;
        }
        return firstHeader.SequenceEqual(secondHeader);
    }

    /// <summary>取首行网格单元格（`\t` 切分，剔除空片）。</summary>
    private static string[] FirstGridRow(string text)
    {
        var line = text.Split('\n').FirstOrDefault(candidate => candidate.Trim().Length > 0);
        return line is null
            ? []
            : line.Split('\t', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    /// <summary>
    /// 断词/标点续接判定：上段以字母或数字收尾（未完结语句），下段以小写字母、汉字或数字起头。
    /// 页尾已是句末标点的不合并——绝大多数正常分页属于此类。
    /// </summary>
    internal static bool LooksLikeBrokenWord(string left, string right)
    {
        var tail = left.TrimEnd();
        var head = right.TrimStart();
        if (tail.Length == 0 || head.Length == 0)
        {
            return false;
        }
        var last = tail[^1];
        var first = head[0];
        if (!char.IsLetterOrDigit(last))
        {
            return false;
        }
        return char.IsLower(first) || char.IsLetterOrDigit(first) || IsCjk(first);
    }

    private static bool IsCjk(char value)
        => value is >= '\u4E00' and <= '\u9FFF';
}
