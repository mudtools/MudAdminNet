using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Layout;

namespace MudAdmin.Documents.Extraction.Pdf;

/// <summary>
/// 行框快照纯函数：页级行框导出、跨页对齐/吸收与全篇快照组装，供人工校对按行画框使用。
/// </summary>
internal static class PdfSectionLines
{
    /// <summary>单页行框数据：显示 pt 页几何 + 每段行框组。</summary>
    internal sealed record PdfPageLineData(DocumentPageGeometry? Geometry,
        IReadOnlyList<IReadOnlyList<DocumentLineBox>> SectionLines);

    /// <summary>把装配片段池导出为每段显示 pt 行框；旋转页逆映射回源坐标并钳制在页几何内。</summary>
    internal static IReadOnlyList<IReadOnlyList<DocumentLineBox>> FromGroups(RegionAssemblyContext ctx,
        IReadOnlyList<DocumentSection> sections, IReadOnlyList<IReadOnlyList<TextSpan>> groups)
    {
        var pageWidth = ctx.PageImage.PageWidth;
        var pageHeight = ctx.PageImage.PageHeight;
        var result = new List<IReadOnlyList<DocumentLineBox>>(sections.Count);
        for (var index = 0; index < sections.Count; index++)
        {
            result.Add(index < groups.Count && groups[index].Count > 0
                ? ToLineBoxes(groups[index], ctx.Normalized, pageWidth, pageHeight)
                : []);
        }
        return result;
    }

    /// <summary>把行框与页几何挂到页结果上；无行明细时仍保留几何，便于前端换算页内坐标。</summary>
    internal static PdfPageOutcome Attach(PdfPageOutcome outcome, RegionAssemblyContext ctx,
        IReadOnlyList<DocumentSection> sections, IReadOnlyList<IReadOnlyList<TextSpan>> groups,
        DocumentPageGeometry geometry)
        => outcome with { Lines = new PdfPageLineData(geometry, FromGroups(ctx, sections, groups)) };

    /// <summary>按段数对齐行框组：缺失或越界补空组，保证下标一一对应。</summary>
    internal static List<IReadOnlyList<DocumentLineBox>> Align(IReadOnlyList<DocumentSection> sections,
        IReadOnlyList<IReadOnlyList<DocumentLineBox>>? groups)
    {
        var aligned = new List<IReadOnlyList<DocumentLineBox>>(sections.Count);
        for (var index = 0; index < sections.Count; index++)
        {
            aligned.Add(groups is not null && index < groups.Count ? groups[index] : []);
        }
        return aligned;
    }

    /// <summary>把被吸收段的行保序追加进保留段；源为空时保持原组不变。</summary>
    internal static void Absorb(List<IReadOnlyList<DocumentLineBox>> groups, int target, int source)
    {
        if (groups[source].Count == 0)
        {
            return;
        }
        groups[target] = groups[target].Count == 0 ? groups[source] : [.. groups[target], .. groups[source]];
    }

    /// <summary>取出单页行框组；无行明细的降级页按段数补空组，保证全局下标一致。</summary>
    internal static List<IReadOnlyList<DocumentLineBox>> FromPageOutcome(PdfPageOutcome outcome)
        => outcome.Lines is null
            ? Align(outcome.Sections, null)
            : Align(outcome.Sections, outcome.Lines.SectionLines);

    /// <summary>构造全篇行快照：组下标与段下标一一对应；缺几何或组数不齐时为 null。</summary>
    internal static DocumentLineSnapshot? BuildSnapshot(IReadOnlyList<DocumentSection> sections,
        IReadOnlyList<DocumentPageGeometry>? pages, IReadOnlyList<IReadOnlyList<DocumentLineBox>>? lineGroups)
    {
        if (pages is null || lineGroups is null || pages.Count == 0 || lineGroups.Count != sections.Count)
        {
            return null;
        }
        var groups = new List<DocumentSectionLineGroup>(sections.Count);
        for (var index = 0; index < sections.Count; index++)
        {
            groups.Add(new DocumentSectionLineGroup(index, sections[index].Page, lineGroups[index]));
        }
        return new DocumentLineSnapshot(pages.Count, pages, groups);
    }

    private static List<DocumentLineBox> ToLineBoxes(IReadOnlyList<TextSpan> spans,
        DocumentNormalizedPage? normalized, double pageWidth, double pageHeight)
    {
        var boxes = new List<DocumentLineBox>();
        foreach (var (line, score) in PdfScoredTextLines.GroupLinesDetailed(spans))
        {
            var (left, top, right, bottom) = normalized is not null && normalized.OrientationDegrees != 0
                ? normalized.ToSourceBounds(line.Left, line.Top, line.Right, line.Bottom)
                : (line.Left, line.Top, line.Right, line.Bottom);
            boxes.Add(new DocumentLineBox(line.Text,
                Clamp(left, pageWidth), Clamp(top, pageHeight),
                Clamp(right, pageWidth), Clamp(bottom, pageHeight), score));
        }
        return boxes;
    }

    private static double Clamp(double value, double max) => Math.Max(0, Math.Min(max, value));
}
