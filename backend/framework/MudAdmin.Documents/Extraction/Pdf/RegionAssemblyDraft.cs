using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Layout;

namespace MudAdmin.Documents.Extraction.Pdf;

/// <summary>
/// 单页装配中间态：表格边界 / 已消费区域 / 预置段（表格、印章、图注合并）与正文片段池。
/// 由 <see cref="PdfRegionAssembler"/> 创建后按「表格 → 印章 → 图注 → 主脊」顺序在各协作者间传递。
/// </summary>
internal sealed class RegionAssemblyDraft
{
    public RegionAssemblyDraft(int regionCount)
    {
        Consumed = new bool[regionCount];
    }

    /// <summary>最终输出段（按阅读顺序追加）。</summary>
    public List<DocumentSection> Sections { get; } = [];

    /// <summary>与 <see cref="Sections"/> 同序同长的区域片段池，供行框快照导出使用。</summary>
    public List<IReadOnlyList<TextSpan>> SectionSpanGroups { get; } = [];

    /// <summary>已被结构化片段吸收的区域下标（不进正文）。</summary>
    public bool[] Consumed { get; }

    /// <summary>参与正文过滤的表格包围盒。</summary>
    public List<DocumentLayoutTable> TableBounds { get; } = [];

    /// <summary>表格区域下标 → 表格段。</summary>
    public Dictionary<int, DocumentSection> TableSections { get; } = [];

    /// <summary>印章区域下标 → 印章段。</summary>
    public Dictionary<int, DocumentSection> SealSections { get; } = [];

    /// <summary>图形区域下标 → 图注合并段。</summary>
    public Dictionary<int, DocumentSection> FigureMerges { get; } = [];

    /// <summary>排除表格/印章/图注后的正文字段池。</summary>
    public List<TextSpan> BodySpans { get; set; } = [];

    /// <summary>追加输出段并同步登记其片段池，保证两个列表严格一一对应。</summary>
    public void Add(DocumentSection section, IReadOnlyList<TextSpan>? spans)
    {
        Sections.Add(section);
        SectionSpanGroups.Add(spans ?? []);
    }
}
