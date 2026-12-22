using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Layout;

namespace MudAdmin.Documents.Extraction.Pdf;

/// <summary>
/// 区域装配输入快照：把原先 10 个位置参数收敛为单一对象，调用方与四个协作者共用一份事实，避免各处拼装漂移。
/// </summary>
internal sealed record RegionAssemblyContext(
    string PageText,
    IReadOnlyList<TextSpan> Spans,
    DocumentLayoutPage? Layout,
    DocumentNormalizedPage? Normalized,
    int PageNumber,
    DocumentPageImage PageImage,
    DocumentExtractionLimits Limits,
    IReadOnlyDictionary<int, string> SealTexts,
    PdfPageTally Tally,
    Dictionary<DocumentLayoutRegion, string>? RegionDescriptions,
    Dictionary<DocumentLayoutRegion, DocumentSectionMedia>? RegionMedia = null);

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
}
