using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>结构化片段在全文中的绝对区间及其元数据。</summary>
internal readonly record struct SectionRegion(int Start, int End, string? Heading, int? HeadingLevel, int? Page,
    double? Top = null, double? Left = null, DocumentSectionKind Kind = DocumentSectionKind.Body)
{
    public int Length => End - Start;

    /// <summary>
    /// 纯标题区域（docs/PRD/PRD-24 §5.9 R12）：只入标题栈、不单独成块。
    /// <para>
    /// 判据是语义类别而不是“文字长短”：区域级 section 让每个 <c>Title</c> 区域自成一节，
    /// 若照常成块，200 页手册会多出上千个只有标题的碎片块（embedding 成本、召回同质化）。
    /// 标题文字本身不会丢——Hierarchical 的面包屑与父子块的 PrefixText 都会带上它。
    /// </para>
    /// </summary>
    public bool IsHeadingOnly => Kind == DocumentSectionKind.Title;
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
                section.HeadingLevel, section.Page, section.Top, section.Left, section.Kind));
            cursor = index + section.Text.Length;
        }

        return regions;
    }
}
