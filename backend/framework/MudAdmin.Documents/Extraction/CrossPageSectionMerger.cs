using System.Text;
using System.Text.RegularExpressions;

using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Documents.Extraction;

/// <summary>
/// 跨页元素合并，只作用于相邻页边界；<code>Text</code> 保持各原文切片拼接，不改写坐标契约。
/// <list type="bullet">
/// <item>跨页表格：页码连续的下一表格片段，表头（<see cref="DocumentSection.Text"/> 首行网格，文本集合相同）与当前一致则视为同表续页，
/// 正文行与 HTML 行直接续接，<c>Page</c> 取起始页；不再依赖 Markdown 形态，无线表回退无 HTML 时同样可续接。</item>
/// <item>跨页段落：页码连续的两个页首主片段，上一段以字母/数字收尾、下一段以小写字母或汉字起头（典型断词/标点续接）时合并为连续块，<c>Page</c> 取起始页。</item>
/// </list>
/// </summary>
internal static partial class CrossPageSectionMerger
{
    /// <summary>表头行完全一致才续接，避免把两张相似表误并。</summary>
    private const double TableHeaderThreshold = 1.0;

    private static readonly Regex TableRow = GetTableRow();

    public static IReadOnlyList<DocumentSection> Merge(List<DocumentSection> sections)
    {
        if (sections.Count < 2)
        {
            return sections;
        }

        var removed = new bool[sections.Count];
        for (var index = 0; index < sections.Count; index++)
        {
            if (removed[index])
            {
                continue;
            }
            var current = sections[index];
            if (IsTable(current))
            {
                MergeFollowingTables(sections, removed, index, ref current);
            }
            else if (TryMergeFollowingParagraph(sections, removed, index, current, out var paragraph))
            {
                removed[index + 1] = true;
                current = paragraph;
                sections[index] = current;
            }
            sections[index] = current;
        }

        return sections.Where((_, index) => !removed[index]).ToArray();
    }

    /// <summary>表格续页：沿页码连续方向寻找下一张表，表头一致时吸收其数据行并标记删除。</summary>
    private static void MergeFollowingTables(List<DocumentSection> sections, bool[] removed,
        int index, ref DocumentSection current)
    {
        var guard = 0;
        var cursorPage = current.Page;
        while (guard++ < sections.Count)
        {
            var nextIndex = FindNextPageIndex(sections, removed, index, cursorPage);
            if (nextIndex < 0 || !IsTable(sections[nextIndex]))
            {
                return;
            }
            var next = sections[nextIndex];
            if (!HeaderEquals(current.Text, next.Text))
            {
                return;
            }

            current = current with
            {
                Text = JoinTableText(current.Text, next.Text),
                Html = JoinTableHtml(current.Html, next.Html)
            };
            sections[index] = current;
            removed[nextIndex] = true;
            // 已吸收到该页，下一次从该页继续找它的下一页，否则游标停留起始页导致多页断链
            cursorPage = next.Page;
        }
    }

    /// <summary>
    /// 段落续接：下一段必须是下一页面页首主片段（前面一段是上一页末尾），且呈断词/标点续接形态。
    /// </summary>
    private static bool TryMergeFollowingParagraph(List<DocumentSection> sections, bool[] removed,
        int index, DocumentSection current, out DocumentSection merged)
    {
        merged = current;
        // 只有正文参与段落续接：区域级 section 后 Title/Figure/Seal/Formula 若也参与，
        // 会把两页标题拼成一段、把两页印章拼成一行（docs/需求说明-06-AI知识库.md）
        if (current.Page is not { } page || current.Html is not null || current.Kind != DocumentSectionKind.Body)
        {
            return false;
        }
        var nextIndex = FindNextPageIndex(sections, removed, index, page);
        if (nextIndex < 0)
        {
            return false;
        }
        var next = sections[nextIndex];
        if (next.Page != page + 1 || next.Html is not null || next.Text.Length == 0 || current.Text.Length == 0
            || next.Kind != DocumentSectionKind.Body)
        {
            return false;
        }
        if (!LooksLikeBrokenWord(current.Text, next.Text))
        {
            return false;
        }

        merged = current with
        {
            Text = current.Text + next.Text
        };
        return true;
    }

    /// <summary>在当前片段之后定位页码恰为 <paramref name="page"/> + 1 的下一片段下标。</summary>
    private static int FindNextPageIndex(List<DocumentSection> sections, bool[] removed,
        int index, int? page)
    {
        if (page is null)
        {
            return -1;
        }
        for (var candidate = index + 1; candidate < sections.Count; candidate++)
        {
            if (removed[candidate] || sections[candidate].Page is not { } candidatePage)
            {
                continue;
            }
            return candidatePage == page.Value + 1 ? candidate : -1;
        }
        return -1;
    }

    private static bool IsTable(DocumentSection section)
        => section.Kind == DocumentSectionKind.Table
           && section.Text.Length > 0
           && (section.Html is not null || section.Text.Contains('\t'));

    /// <summary>两张表的表头行单元格文本集合是否完全一致。</summary>
    private static bool HeaderEquals(string first, string second)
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

    /// <summary>合并文本网格：续页去掉重复表头，其余行直接追加。</summary>
    private static string JoinTableText(string first, string second)
    {
        var builder = new StringBuilder(first.TrimEnd());
        var skippedHeader = false;
        foreach (var rawLine in second.Split('\n'))
        {
            var line = rawLine.TrimEnd();
            if (line.Length == 0)
            {
                continue;
            }
            if (!skippedHeader)
            {
                skippedHeader = true;
                continue;
            }
            builder.Append('\n').Append(line);
        }
        return builder.ToString();
    }

    /// <summary>合并 HTML：跳过续页首个 <c>&lt;tr&gt;</c>（表头已比对一致），其余行追加到 <c>&lt;table&gt;</c> 末尾。</summary>
    private static string? JoinTableHtml(string? first, string? second)
    {
        if (first is null || second is null)
        {
            return first;
        }
        var rows = TableRow.Matches(second);
        var appended = new StringBuilder();
        var index = 0;
        foreach (Match row in rows)
        {
            if (index++ == 0)
            {
                continue;
            }
            appended.Append('\n').Append(row.Value);
        }

        var insertAt = first.LastIndexOf("</table>", StringComparison.OrdinalIgnoreCase);
        return insertAt < 0
            ? first
            : first.Insert(insertAt, appended.ToString());
    }

    /// <summary>
    /// 断词/标点续接判定：上段以字母或数字收尾（未完结语句），下段以小写字母、汉字或数字起头。
    /// 页尾已是句末标点的不合并——绝大多数正常分页属于此类。
    /// </summary>
    private static bool LooksLikeBrokenWord(string left, string right)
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

    private static bool IsCjk(char value) => value is >= '\u4E00' and <= '\u9FFF';

    [GeneratedRegex(@"<tr\b[^>]*>.*?</tr>", RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.Singleline, "zh-CN")]
    private static partial Regex GetTableRow();
}
