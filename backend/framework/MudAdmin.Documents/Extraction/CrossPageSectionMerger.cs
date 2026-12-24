using System.Text;
using System.Text.RegularExpressions;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Pdf;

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
    /// <summary>跨页合并结果：保留段与同步合并后的行框组（严格同序同长）。</summary>
    internal sealed record CrossPageMergeResult(
        IReadOnlyList<DocumentSection> Sections,
        IReadOnlyList<IReadOnlyList<DocumentLineBox>> LineGroups);

    /// <summary>表头行完全一致才续接，避免把两张相似表误并。</summary>
    private const double TableHeaderThreshold = 1.0;

    private static readonly Regex TableRow = GetTableRow();

    public static IReadOnlyList<DocumentSection> Merge(List<DocumentSection> sections)
        => Merge(sections, null).Sections;

    /// <summary>
    /// 跨页合并并同步合并行框组：被吸收段的行保序追加进保留段，最终两列表严格一一对应。
    /// </summary>
    public static CrossPageMergeResult Merge(List<DocumentSection> sections,
        List<IReadOnlyList<DocumentLineBox>>? lineGroups)
    {
        var groups = PdfSectionLines.Align(sections, lineGroups);
        if (sections.Count < 2)
        {
            return new CrossPageMergeResult(sections, groups);
        }

        var removed = new bool[sections.Count];
        for (var index = 0; index < sections.Count; index++)
        {
            if (removed[index])
            {
                continue;
            }
            var current = sections[index];
            if (CrossPageMergeRules.IsTable(current))
            {
                MergeFollowingTables(sections, groups, removed, index, ref current);
            }
            else if (TryMergeFollowingParagraph(sections, removed, index, current, out var paragraph))
            {
                removed[index + 1] = true;
                PdfSectionLines.Absorb(groups, index, index + 1);
                current = paragraph;
                sections[index] = current;
            }
            sections[index] = current;
        }

        var keptSections = new List<DocumentSection>();
        var keptGroups = new List<IReadOnlyList<DocumentLineBox>>();
        for (var index = 0; index < sections.Count; index++)
        {
            if (removed[index])
            {
                continue;
            }
            keptSections.Add(sections[index]);
            keptGroups.Add(groups[index]);
        }
        return new CrossPageMergeResult(keptSections, keptGroups);
    }

    /// <summary>表格续页：沿页码连续方向寻找下一张表，表头一致时吸收其数据行并标记删除。</summary>
    private static void MergeFollowingTables(List<DocumentSection> sections,
        List<IReadOnlyList<DocumentLineBox>> groups, bool[] removed,
        int index, ref DocumentSection current)
    {
        var guard = 0;
        var cursorPage = current.Page;
        while (guard++ < sections.Count)
        {
            var nextIndex = FindNextPageIndex(sections, removed, index, cursorPage);
            if (nextIndex < 0 || !CrossPageMergeRules.IsTable(sections[nextIndex]))
            {
                return;
            }
            var next = sections[nextIndex];
            if (!CrossPageMergeRules.HeaderEquals(current.Text, next.Text))
            {
                return;
            }

            current = current with
            {
                Text = JoinTableText(current.Text, next.Text),
                Html = JoinTableHtml(current.Html, next.Html)
            };
            sections[index] = current;
            PdfSectionLines.Absorb(groups, index, nextIndex);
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
        if (!CrossPageMergeRules.LooksLikeBrokenWord(current.Text, next.Text))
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

    [GeneratedRegex(@"<tr\b[^>]*>.*?</tr>", RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.Singleline, "zh-CN")]
    private static partial Regex GetTableRow();
}
