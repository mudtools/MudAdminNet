using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>结构化片段在全文中的绝对区间及其元数据。</summary>
internal readonly record struct SectionRegion(int Start, int End, string? Heading, int? HeadingLevel, int? Page,
    double? Top = null, double? Left = null)
{
    public int Length => End - Start;
}

/// <summary>
/// 把 <see cref="DocumentSection"/> 映射为全文绝对区间。
/// <para>
/// 抽取器保证 <c>Text == string.Join("\n", sections.Select(s => s.Text))</c>，因此按顺序 <c>IndexOf</c>
/// 一定能命中且区间互不重叠——这是"结构化分块坐标回链全文"的构造性前提
/// （由 <c>ExtractorSectionJoinTests</c> 锁定）。
/// </para>
/// </summary>
internal static class SectionRegions
{
    public static List<SectionRegion> Build(IReadOnlyList<DocumentSection> sections, string fullText)
    {
        var regions = new List<SectionRegion>(sections.Count);
        var cursor = 0;
        foreach (var section in sections)
        {
            if (string.IsNullOrEmpty(section.Text))
            {
                continue;
            }

            var index = fullText.IndexOf(section.Text, cursor, StringComparison.Ordinal);
            if (index < 0)
            {
                throw new InvalidOperationException("结构化片段在原文中未找到，段落坐标不一致");
            }

            regions.Add(new SectionRegion(index, index + section.Text.Length, section.Heading,
                section.HeadingLevel, section.Page, section.Top, section.Left));
            cursor = index + section.Text.Length;
        }

        return regions;
    }
}
