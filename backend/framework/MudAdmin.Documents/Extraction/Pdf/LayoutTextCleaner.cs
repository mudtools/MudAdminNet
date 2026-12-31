using System.Text;

using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Documents.Extraction.Pdf;

/// <summary>
/// 版面文本护栏清洗：跨页重复页眉页脚、底部页码与夹杂目录行在生成最终全文前剔除。
/// <para>
/// 每页执行正文保留率兜底：剔除过多或中部正文被误删时整页回滚，保证最坏情况不差于未清洗。
/// 低置信水印只标记不删除；纯目录页原样保留并记录诊断。
/// </para>
/// </summary>
internal static class LayoutTextCleaner
{
    private const double BandRatio = 0.08d;
    private const int MaxHeaderFooterChars = 120;
    private const int MinRepeatPages = 3;
    private const double RollbackRemainingRatio = 0.5d;
    private const int RollbackMinRemainingChars = 20;
    private const double BodyRemovalRollbackRatio = 0.4d;

    public static LayoutCleanResult Clean(IReadOnlyList<DocumentSection> sections,
        IReadOnlyList<DocumentPageGeometry> pages, int totalPageCount,
        IReadOnlyList<IReadOnlyList<DocumentLineBox>>? lineGroups = null)
    {
        var heights = pages.Where(page => page.Height > 0)
            .ToDictionary(page => page.Page, page => page.Height);
        // 分段为不可变记录：目录行重写只替换列表元素引用，入参恒为原文，回滚据此整页恢复
        var source = sections;
        var original = sections.ToList();
        var removed = new HashSet<int>();
        var rollbackPages = new List<int>();
        var tocRetained = new List<int>();
        var audit = new List<LayoutFilterAuditItem>();

        MarkRepeatedHeaders(original, heights, removed, audit);
        MarkPageNumbers(original, heights, removed, audit);

        var toc = MarkTocLines(original, heights, removed, totalPageCount, tocRetained, audit);
        if (toc.Count > 0)
        {
            // 目录按行剔除会改变分段文本：重建受影响分段，保持其余字段不变
            foreach (var (index, lines) in toc)
            {
                original[index] = original[index] with { Text = string.Join("\n", lines) };
            }
        }

        // 逐页正文保留率兜底；异常页整页恢复
        var pageChars = original.Select((section, index) => (section, index))
            .Where(item => item.section.Page is { } page && heights.ContainsKey(page))
            .GroupBy(item => item.section.Page!.Value)
            .ToArray();
        var bodyRemoved = 0;
        var bodyTotal = 0;
        foreach (var group in pageChars)
        {
            var page = group.Key;
            var height = heights[page];
            var total = group.Sum(item => item.section.Text.Length);
            var removedChars = group.Where(item => removed.Contains(item.index))
                .Sum(item => item.section.Text.Length);
            var bodyZone = group.Where(item => !IsBand(item.section, height)).ToList();
            // 正文损失同时计入整段剔除与目录行重写：original 已应用目录行编辑，source 保留原文
            var pageBodyOriginal = bodyZone.Sum(item => source[item.index].Text.Length);
            var pageBodyAfter = bodyZone.Where(item => !removed.Contains(item.index))
                .Sum(item => original[item.index].Text.Length);
            var pageBodyRemoved = pageBodyOriginal - pageBodyAfter;
            bodyRemoved += pageBodyRemoved;
            bodyTotal += pageBodyOriginal;

            if ((total > 0 && total - removedChars < Math.Max(RollbackMinRemainingChars, total * RollbackRemainingRatio))
                || (pageBodyOriginal > 0 && pageBodyRemoved > pageBodyOriginal * BodyRemovalRollbackRatio))
            {
                AddAudit(audit, "layout_filter_rollback", group.First().section);
                foreach (var item in group)
                {
                    removed.Remove(item.index);
                    // 整页恢复原文：本页已生效的目录行重写一并撤销
                    original[item.index] = source[item.index];
                }

                rollbackPages.Add(page);
            }
        }

        var kept = original.Where((_, index) => !removed.Contains(index)).ToList();
        // 行框组随分段同步收缩，保持“行组数 == 分段数”，避免快照因数量错位被丢弃
        var keptGroups = lineGroups is null
            ? []
            : lineGroups.Where((_, index) => index < original.Count && !removed.Contains(index)).ToList();
        var filteredSpans = removed.Count;
        var filteredChars = original.Where((_, index) => removed.Contains(index))
            .Sum(section => section.Text.Length);
        var watermarkSuspects = CountWatermarkSuspects(original, heights, removed);
        return new LayoutCleanResult(kept, keptGroups, filteredSpans, filteredChars,
            rollbackPages.Order().ToList(), tocRetained.Order().ToList(),
            bodyTotal == 0 ? null : (double)(bodyTotal - bodyRemoved) / bodyTotal, watermarkSuspects, audit);
    }

    /// <summary>低置信水印只计数不删除：中部正文区跨页重复短文本进入诊断，由后续人工/规则复核。</summary>
    private static int CountWatermarkSuspects(List<DocumentSection> sections,
        Dictionary<int, double> heights, HashSet<int> removed)
    {
        return sections.Select((section, index) => (section, index))
            .Where(item => !removed.Contains(item.index) && IsCentralText(item.section, heights))
            .GroupBy(item => Normalize(item.section.Text))
            .Count(group => group.Select(item => item.section.Page).Distinct().Count() >= MinRepeatPages);
    }

    private static bool IsCentralText(DocumentSection section, Dictionary<int, double> heights)
    {
        if (section.Page is not { } page || !heights.TryGetValue(page, out var height)
            || section.Top is null || section.Text.Length is < 4 or > MaxHeaderFooterChars)
        {
            return false;
        }

        return section.Top > height * BandRatio && section.Top < height * (1 - BandRatio);
    }

    private static void MarkRepeatedHeaders(List<DocumentSection> sections,
        Dictionary<int, double> heights, HashSet<int> removed, List<LayoutFilterAuditItem> audit)
    {
        var candidates = sections.Select((section, index) => (section, index))
            .Where(item => IsHeaderFooterCandidate(item.section, heights))
            .GroupBy(item => Normalize(item.section.Text))
            // 跨页重复证据按“不同页数”计：同一页内多次出现只是段内重复，不构成页眉
            .Where(group => group.Select(item => item.section.Page).Distinct().Count() >= MinRepeatPages)
            .ToArray();
        foreach (var group in candidates)
        {
            var ordered = group.OrderBy(item => item.section.Page).ToArray();
            var firstPage = ordered[0].section.Page;
            foreach (var (section, index) in ordered)
            {
                // 首页整页保护：同一文本出现在首页时保留该页全部实例（首页多为封面/大标题），其余页剔除。
                if (section.Page == firstPage)
                {
                    continue;
                }

                AddAudit(audit, "repeated_header_footer", section);
                removed.Add(index);
            }
        }
    }

    private static void MarkPageNumbers(List<DocumentSection> sections,
        Dictionary<int, double> heights, HashSet<int> removed, List<LayoutFilterAuditItem> audit)
    {
        for (var index = 0; index < sections.Count; index++)
        {
            var section = sections[index];
            if (section.Page is not { } page || !heights.TryGetValue(page, out var height)
                || section.Top is null || section.Top < height * (1 - BandRatio))
            {
                continue;
            }

            var trimmed = section.Text.Trim();
            if (TryParsePageNumber(trimmed, out var number) && Math.Abs(number - page) <= 2)
            {
                AddAudit(audit, "page_number", section);
                removed.Add(index);
            }
        }
    }

    private static Dictionary<int, List<string>> MarkTocLines(List<DocumentSection> sections,
        Dictionary<int, double> heights, HashSet<int> removed, int totalPages,
        List<int> tocRetained, List<LayoutFilterAuditItem> audit)
    {
        var result = new Dictionary<int, List<string>>();
        var pageRemoved = new Dictionary<int, int>();
        var pageTotal = new Dictionary<int, int>();
        for (var index = 0; index < sections.Count; index++)
        {
            var section = sections[index];
            if (section.Page is not { } page || string.IsNullOrWhiteSpace(section.Text))
            {
                continue;
            }

            pageTotal[page] = pageTotal.GetValueOrDefault(page) + section.Text.Length;
            var lines = section.Text.Split('\n').ToList();
            var keptLines = new List<string>(lines.Count);
            foreach (var line in lines)
            {
                if (IsTocLine(line, totalPages))
                {
                    pageRemoved[page] = pageRemoved.GetValueOrDefault(page) + line.Length;
                    AddAudit(audit, "toc_line", page, line, section.Top, section.Left);
                }
                else
                {
                    keptLines.Add(line);
                }
            }

            if (pageRemoved.GetValueOrDefault(page) > 0)
            {
                result[index] = keptLines;
            }
        }

        foreach (var (page, removedChars) in pageRemoved)
        {
            var total = pageTotal.GetValueOrDefault(page);
            if (total <= 0)
            {
                continue;
            }

            var ratio = removedChars * 1d / total;
            if (ratio >= 0.7d)
            {
                tocRetained.Add(page);
                RemoveTocEditsForPage(result, sections, page);
            }
            else if (ratio is >= 0.3d and < 0.7d)
            {
                // 灰区保守保留：撤销本页已标记的目录行剔除
                RemoveTocEditsForPage(result, sections, page);
            }

            if (ratio >= 0.3d)
            {
                var sample = sections.FirstOrDefault(section => section.Page == page);
                if (sample is not null)
                {
                    AddAudit(audit, "toc_page_retained", sample);
                }
            }
        }

        return result;
    }

    private static void RemoveTocEditsForPage(Dictionary<int, List<string>> edits,
        List<DocumentSection> sections, int page)
    {
        foreach (var index in edits.Keys.Where(index => sections[index].Page == page).ToList())
        {
            edits.Remove(index);
        }
    }

    private static bool IsHeaderFooterCandidate(DocumentSection section,
        Dictionary<int, double> heights)
    {
        if (section.Page is not { } page || !heights.TryGetValue(page, out var height)
            || section.Top is null || string.IsNullOrWhiteSpace(section.Text)
            || section.Text.Length > MaxHeaderFooterChars || section.HeadingLevel is not null)
        {
            return false;
        }

        return IsBand(section, height);
    }

    private static bool IsBand(DocumentSection section, double pageHeight)
        => section.Top is { } top && (top <= pageHeight * BandRatio
            || top >= pageHeight * (1 - BandRatio));

    private static bool IsTocLine(string line, int totalPages)
    {
        var trimmed = line.Trim();
        if (trimmed.Length == 0 || trimmed.Length > 200)
        {
            return false;
        }

        var lastSpace = trimmed.LastIndexOf(' ');
        var lastTab = trimmed.LastIndexOf('\t');
        var split = Math.Max(lastSpace, lastTab);
        if (split < 0 || !int.TryParse(trimmed[(split + 1)..], out var pageNumber)
            || pageNumber < 1 || pageNumber > totalPages)
        {
            return false;
        }

        var leader = trimmed[..split];
        return leader.Contains("....", StringComparison.Ordinal)
            || leader.Contains("……", StringComparison.Ordinal)
            || leader.Count(char.IsWhiteSpace) >= 4;
    }

    private static bool TryParsePageNumber(string text, out int number)
    {
        number = 0;
        var value = text.Trim();
        if (value.StartsWith('第') && value.EndsWith('页') && value.Length > 2)
        {
            value = value[1..^1];
        }

        value = value.Trim(['-', '—', '–', ' ', '\t']);
        return int.TryParse(value, out number) && number >= 0;
    }

    private static void AddAudit(List<LayoutFilterAuditItem> audit, string reason,
        DocumentSection section)
        => AddAudit(audit, reason, section.Page ?? 0, section.Text, section.Top, section.Left);

    private static void AddAudit(List<LayoutFilterAuditItem> audit, string reason,
        int page, string text, double? top = null, double? left = null)
    {
        var value = text ?? string.Empty;
        var hash = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value)));
        audit.Add(new LayoutFilterAuditItem(reason, page, top, left,
            hash.Length <= 16 ? hash : hash[..16], value.Length,
            value.Length <= 40 ? value.Replace('\n', ' ') : value[..40].Replace('\n', ' ')));
    }

    private static string Normalize(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (char.IsWhiteSpace(ch))
            {
                continue;
            }

            builder.Append(char.ToLowerInvariant(ch));
        }

        return builder.ToString();
    }
}

/// <summary>版面护栏清洗结果与逐框审计明细。</summary>
internal sealed record LayoutCleanResult(
    IReadOnlyList<DocumentSection> Sections,
    /// <summary>与 <see cref="Sections"/> 同序同长的行框组；未传入行框组时为空。</summary>
    IReadOnlyList<IReadOnlyList<DocumentLineBox>> Groups,
    int FilteredSpanCount,
    int FilteredCharCount,
    IReadOnlyList<int> RollbackPages,
    IReadOnlyList<int> TocRetainedPages,
    double? BodyTextRetentionRatio,
    int WatermarkSuspectCount = 0,
    IReadOnlyList<LayoutFilterAuditItem>? AuditItems = null);
