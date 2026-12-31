using System.Text;

using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Documents.Extraction.Pdf;

/// <summary>
/// 页内区域去重：同页同栏几何重叠的完全相同文本或子串包含文本只保留信息更完整的一份。
/// <para>
/// 跨页、跨栏、无行框、几何不重叠的相同文本一律保留，避免双栏同文与合法重复条款被误删。
/// </para>
/// </summary>
internal static class LayoutRegionDeduplicator
{
    private const int MinTextChars = 8;
    private const double IdenticalIou = 0.5d;
    private const double ContainmentRatio = 0.8d;
    private const double ShortContainmentRatio = 0.9d;
    private const double SubstringOverlapRatio = 0.8d;

    public static LayoutDedupResult Dedupe(IReadOnlyList<DocumentSection> sections,
        IReadOnlyList<IReadOnlyList<DocumentLineBox>>? groups)
    {
        var removed = new bool[sections.Count];
        var bounds = new Bounds?[sections.Count];
        var normalizedTexts = new string[sections.Count];
        for (var index = 0; index < sections.Count; index++)
        {
            bounds[index] = BuildBounds(groups, index);
            normalizedTexts[index] = Normalize(sections[index].Text);
        }

        var audit = new List<LayoutFilterAuditItem>();
        for (var first = 0; first < sections.Count; first++)
        {
            if (removed[first] || bounds[first] is not { } firstBox)
            {
                continue;
            }

            for (var second = first + 1; second < sections.Count; second++)
            {
                if (removed[second] || bounds[second] is not { } secondBox
                    || sections[first].Page is null || sections[first].Page != sections[second].Page
                    // 跨栏相同文本不判重：左右栏常有相同的公式符号说明、栏目词或重复条款
                    || sections[first].ColumnIndex != sections[second].ColumnIndex)
                {
                    continue;
                }

                var firstBounds = firstBox;
                var secondBounds = secondBox;
                var intersection = Intersection(firstBounds, secondBounds);
                if (intersection <= 0)
                {
                    continue;
                }

                var normalizedFirst = normalizedTexts[first];
                var normalizedSecond = normalizedTexts[second];
                var duplicate = IsIdenticalDuplicate(normalizedFirst, normalizedSecond,
                                       intersection, firstBounds, secondBounds, out var keepFirst)
                               || IsSubstringDuplicate(normalizedFirst, normalizedSecond,
                                       intersection, firstBounds, secondBounds, out keepFirst);
                if (!duplicate)
                {
                    continue;
                }

                var removedIndex = keepFirst ? second : first;
                removed[removedIndex] = true;
                var reason = normalizedFirst.Length > 0 && normalizedFirst == normalizedSecond
                    ? "region_identical"
                    : "region_substring_overlap";
                audit.Add(CreateAudit(reason, sections[removedIndex],
                    removedIndex == first ? firstBounds : secondBounds));
                if (!keepFirst)
                {
                    break;
                }
            }
        }

        return BuildResult(sections, groups, removed, audit);
    }

    private static bool IsIdenticalDuplicate(string first, string second, double intersection,
        Bounds firstBounds, Bounds secondBounds, out bool keepFirst)
    {
        keepFirst = false;
        if (first.Length == 0 || first != second)
        {
            return false;
        }

        var union = firstBounds.Area + secondBounds.Area - intersection;
        var containment = intersection / Math.Min(firstBounds.Area, secondBounds.Area);
        var qualified = first.Length >= MinTextChars
            ? union > 0 && intersection / union >= IdenticalIou || containment >= ContainmentRatio
            : containment >= ShortContainmentRatio;
        if (!qualified)
        {
            return false;
        }

        keepFirst = first.Length > second.Length
            || (first.Length == second.Length && firstBounds.Confidence >= secondBounds.Confidence);
        return true;
    }

    private static bool IsSubstringDuplicate(string first, string second, double intersection,
        Bounds firstBounds, Bounds secondBounds, out bool keepFirst)
    {
        keepFirst = false;
        var firstLength = first.Length;
        var secondLength = second.Length;
        if (firstLength == 0 || secondLength == 0 || firstLength == secondLength)
        {
            return false;
        }

        if (firstLength < secondLength)
        {
            if (!second.Contains(first, StringComparison.Ordinal)
                || intersection / firstBounds.Area < SubstringOverlapRatio)
            {
                return false;
            }

            keepFirst = false;
            return true;
        }

        if (!first.Contains(second, StringComparison.Ordinal)
            || intersection / secondBounds.Area < SubstringOverlapRatio)
        {
            return false;
        }

        keepFirst = true;
        return true;
    }

    private static LayoutDedupResult BuildResult(IReadOnlyList<DocumentSection> sections,
        IReadOnlyList<IReadOnlyList<DocumentLineBox>>? groups, bool[] removed,
        List<LayoutFilterAuditItem> audit)
    {
        var keptSections = new List<DocumentSection>(sections.Count);
        var keptGroups = new List<IReadOnlyList<DocumentLineBox>>(sections.Count);
        var removedSpans = 0;
        var removedChars = 0;
        for (var index = 0; index < sections.Count; index++)
        {
            if (removed[index])
            {
                removedSpans++;
                removedChars += sections[index].Text.Length;
                continue;
            }

            keptSections.Add(sections[index]);
            keptGroups.Add(groups is not null && index < groups.Count ? groups[index] : []);
        }

        return new LayoutDedupResult(keptSections, keptGroups, removedSpans, removedChars, audit);
    }

    private static Bounds? BuildBounds(IReadOnlyList<IReadOnlyList<DocumentLineBox>>? groups, int index)
    {
        if (groups is null || index >= groups.Count || groups[index].Count == 0)
        {
            return null;
        }

        var hasValue = false;
        var left = double.MaxValue;
        var top = double.MaxValue;
        var right = double.MinValue;
        var bottom = double.MinValue;
        var confidence = 0d;
        foreach (var line in groups[index])
        {
            if (line.Left is null || line.Top is null || line.Right is null || line.Bottom is null
                || line.Right <= line.Left || line.Bottom <= line.Top)
            {
                return null;
            }

            hasValue = true;
            left = Math.Min(left, line.Left.Value);
            top = Math.Min(top, line.Top.Value);
            right = Math.Max(right, line.Right.Value);
            bottom = Math.Max(bottom, line.Bottom.Value);
            confidence = Math.Max(confidence, line.Score ?? 0d);
        }

        return hasValue ? new Bounds(left, top, right, bottom, confidence) : null;
    }

    private static double Intersection(Bounds first, Bounds second)
        => Math.Max(0, Math.Min(first.Right, second.Right) - Math.Max(first.Left, second.Left))
           * Math.Max(0, Math.Min(first.Bottom, second.Bottom) - Math.Max(first.Top, second.Top));

    private static string Normalize(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            if (char.IsWhiteSpace(character))
            {
                continue;
            }

            var value = character;
            if (value is >= '！' and <= '～')
            {
                value = (char)(value - 0xFEE0);
            }

            builder.Append(char.ToLowerInvariant(value));
        }

        return builder.ToString();
    }

    private static LayoutFilterAuditItem CreateAudit(string reason, DocumentSection section, Bounds bounds)
    {
        var hash = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(section.Text)));
        return new LayoutFilterAuditItem(reason, section.Page ?? 0, bounds.Top, bounds.Left,
            hash.Length <= 16 ? hash : hash[..16], section.Text.Length,
            section.Text.Length <= 40
                ? section.Text.Replace('\n', ' ')
                : section.Text[..40].Replace('\n', ' '));
    }

    private readonly record struct Bounds(double Left, double Top, double Right, double Bottom,
        double Confidence)
    {
        public double Area => (Right - Left) * (Bottom - Top);
    }
}
