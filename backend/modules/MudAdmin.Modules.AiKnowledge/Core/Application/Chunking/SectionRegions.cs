using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>结构化片段在全文中的绝对区间及其元数据。</summary>
internal readonly record struct SectionRegion(int Start, int End, string? Heading, int? HeadingLevel, int? Page,
    double? Top = null, double? Left = null, DocumentSectionKind Kind = DocumentSectionKind.Body,
    string? RegionLabel = null, string? SemanticDescription = null)
{
    public int Length => End - Start;

    /// <summary>
    /// 纯标题区域（docs/需求说明-06-AI知识库.md §5.9 R12）：只入标题栈、不单独成块。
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
/// 抽取器保证 <c>Text == string.Join("\n", sections.Select(s =&gt; s.Text))</c>，因此区间可以<b>构造性</b>累加得到：
/// 每段占 <c>Text.Length</c> 字符，其后是一个换行分隔符。空正文的区域片段（BUG-01 的图形/表格/印章占位）
/// 占用 0 个字符但仍保留一条 <c>[cursor, cursor)</c> 记录，使 <c>RegionLabel</c>/<c>Top</c>/<c>Left</c>
/// 能回链到版面位置。旧的 <c>IndexOf</c> 实现对空串虽能返回游标，但依赖“后续非空片段一定能在游标之后命中”，
/// 构造式累加更稳且天然支持空片段。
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
            var length = section.Text.Length;
            regions.Add(new SectionRegion(cursor, cursor + length, section.Heading,
                section.HeadingLevel, section.Page, section.Top, section.Left, section.Kind,
                section.RegionLabel, section.SemanticDescription));
            cursor += length + 1;
        }

        // 末尾没有分隔符：累加值应恰好等于全文长度（坐标契约的构造性自检，见 ExtractorSectionJoinTests）。
        if (regions.Count > 0 && cursor - 1 != fullText.Length)
        {
            throw new InvalidOperationException(
                $"结构化片段与全文长度不一致（片段总长 {cursor - 1}，全文 {fullText.Length}），坐标契约被破坏");
        }

        return regions;
    }
}
