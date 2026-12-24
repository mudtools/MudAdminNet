using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Layout;

namespace MudAdmin.Documents.Extraction.Pdf;

/// <summary>
/// 主脊顺序输出：按阅读序把预置段（表格/印章/图注）与普通区域段落到 <see cref="RegionAssemblyDraft.Sections"/>，
/// 并把未归属任何区域的片段追加到页尾（版面漏检的正文比错序更严重）。
/// </summary>
internal static class SectionOrderEmitter
{
    public static void Emit(RegionAssemblyContext ctx, RegionAssemblyDraft draft)
    {
        var regions = ctx.Layout!.Regions;
        foreach (var index in RegionOrderer.Order(regions))
        {
            var region = regions[index];
            if (EmitStructured(ctx, draft, index, region))
            {
                continue;
            }
            if (draft.Consumed[index])
            {
                continue;
            }
            EmitByKind(ctx, draft, index, region);
        }

        EmitOrphans(ctx, draft);
    }

    /// <summary>预置段（表格/印章/图注合并）优先于普通分支输出。</summary>
    private static bool EmitStructured(RegionAssemblyContext ctx, RegionAssemblyDraft draft,
        int index, DocumentLayoutRegion region)
    {
        var section = ResolveStructuredSection(draft, index);
        if (section is null)
        {
            return false;
        }
        draft.Add(PdfRegionAssembler.WithOutputPoint(section, region, ctx.Normalized),
            PdfRegionAssembler.SpansInRegion(ctx.Spans, region));
        return true;
    }

    /// <summary>同一区域同时命中多类预置段时按表格 → 印章 → 图注合并取先者。</summary>
    private static DocumentSection? ResolveStructuredSection(RegionAssemblyDraft draft, int index)
    {
        if (draft.TableSections.TryGetValue(index, out var tableSection))
        {
            return tableSection;
        }
        if (draft.SealSections.TryGetValue(index, out var sealSection))
        {
            return sealSection;
        }
        return draft.FigureMerges.GetValueOrDefault(index);
    }

    private static void EmitByKind(RegionAssemblyContext ctx, RegionAssemblyDraft draft,
        int index, DocumentLayoutRegion region)
    {
        var inside = PdfRegionAssembler.SpansInRegion(draft.BodySpans, region);
        var text = string.Join('\n', PdfTextLines.GroupLines(inside).Select(line => line.Text));
        switch (region.Kind)
        {
            case DocumentRegionKind.HeaderFooter:
                return;
            case DocumentRegionKind.PageNumber:
                EmitPageNumber(ctx, draft, region, text, inside);
                return;
            case DocumentRegionKind.Table:
                EmitTableRegion(ctx, draft, region, text, inside);
                return;
            case DocumentRegionKind.Figure:
                EmitFigure(ctx, draft, region, text, inside);
                return;
            case DocumentRegionKind.Seal:
                EmitSeal(ctx, draft, region, text, inside);
                return;
            case DocumentRegionKind.Title:
                EmitTitle(ctx, draft, region, text, inside);
                return;
            default:
                EmitBody(ctx, draft, region, text, inside);
                return;
        }
    }

    /// <summary>页码需过形状 + 位置守卫：表格里的短数字被误标时不能丢正文。</summary>
    private static void EmitPageNumber(RegionAssemblyContext ctx, RegionAssemblyDraft draft,
        DocumentLayoutRegion region, string text, IReadOnlyList<TextSpan> inside)
    {
        if (text.Length == 0
            || PageNumberGuard.IsPageNumber(text, ctx.PageImage.PageHeight, region.Top, region.Bottom))
        {
            return;
        }
        Append(ctx, draft, new DocumentSection(text, Page: ctx.PageNumber), region, inside);
    }

    /// <summary>无结构网格的表格区域：按区域文本输出，语义仍是表格；无文字时也必产出。</summary>
    private static void EmitTableRegion(RegionAssemblyContext ctx, RegionAssemblyDraft draft,
        DocumentLayoutRegion region, string text, IReadOnlyList<TextSpan> inside)
    {
        if (text.Length > 0)
        {
            ctx.Tally.Reason("table-structure-unavailable");
        }
        Append(ctx, draft, new DocumentSection(text, Page: ctx.PageNumber,
            Kind: DocumentSectionKind.Table, RegionLabel: region.RawLabel,
            SemanticDescription: PdfRegionAssembler.DescriptionOf(ctx, region)), region, inside);
    }

    /// <summary>图形内文字无条件保留（不依赖图注配对）；无文字同样必产出。</summary>
    private static void EmitFigure(RegionAssemblyContext ctx, RegionAssemblyDraft draft,
        DocumentLayoutRegion region, string text, IReadOnlyList<TextSpan> inside)
    {
        ctx.Tally.FigureCount++;
        Append(ctx, draft, new DocumentSection(text, Page: ctx.PageNumber,
            Kind: DocumentSectionKind.Figure, RegionLabel: region.RawLabel,
            SemanticDescription: PdfRegionAssembler.DescriptionOf(ctx, region),
            Media: PdfRegionAssembler.MediaOf(ctx, region)), region, inside);
    }

    /// <summary>印章识别失败/关闭：按正文保留（不丢文字）；无文字时以区域标签占位。</summary>
    private static void EmitSeal(RegionAssemblyContext ctx, RegionAssemblyDraft draft,
        DocumentLayoutRegion region, string text, IReadOnlyList<TextSpan> inside)
    {
        Append(ctx, draft, new DocumentSection(text, Page: ctx.PageNumber,
            Kind: DocumentSectionKind.Seal, RegionLabel: region.RawLabel,
            SemanticDescription: PdfRegionAssembler.DescriptionOf(ctx, region)), region, inside);
    }

    private static void EmitTitle(RegionAssemblyContext ctx, RegionAssemblyDraft draft,
        DocumentLayoutRegion region, string text, IReadOnlyList<TextSpan> inside)
    {
        if (text.Length == 0) return;
        var heading = PdfRegionAssembler.FirstLine(text);
        var level = HeadingGuards.TryInferLevel(heading)
                                ?? LayoutLabelMapper.TitleLevel(region.RawLabel);
        Append(ctx, draft, new DocumentSection(text, heading, level, ctx.PageNumber,
            Kind: DocumentSectionKind.Title), region, inside);
    }

    private static void EmitBody(RegionAssemblyContext ctx, RegionAssemblyDraft draft,
        DocumentLayoutRegion region, string text, IReadOnlyList<TextSpan> inside)
    {
        if (text.Length == 0) return;
        Append(ctx, draft, new DocumentSection(text, Page: ctx.PageNumber,
            Kind: PdfRegionAssembler.ToSectionKind(region.Kind)), region, inside);
    }

    private static void Append(RegionAssemblyContext ctx, RegionAssemblyDraft draft,
        DocumentSection section, DocumentLayoutRegion region, IReadOnlyList<TextSpan> inside)
    {
        draft.Add(PdfRegionAssembler.WithOutputPoint(
            PdfRegionAssembler.WithConfidence(section, inside), region, ctx.Normalized), inside);
    }

    private static void EmitOrphans(RegionAssemblyContext ctx, RegionAssemblyDraft draft)
    {
        var regions = ctx.Layout!.Regions;
        var orphanSpans = draft.BodySpans
            .Where(span => !regions.Any(region => PdfRegionAssembler.InBox(span.CenterX, span.CenterY,
                region.Left, region.Top, region.Right, region.Bottom)))
            .ToList();
        if (orphanSpans.Count == 0)
        {
            return;
        }

        var orphanText = string.Join('\n', PdfTextLines.GroupLines(orphanSpans).Select(line => line.Text));
        if (orphanText.Length == 0)
        {
            return;
        }

        var point = PdfRegionAssembler.ToOutput(orphanSpans[0], ctx.Normalized);
        draft.Add(PdfRegionAssembler.WithConfidence(new DocumentSection(orphanText, Page: ctx.PageNumber,
            Top: point.Top, Left: point.Left), orphanSpans), orphanSpans);
    }

    /// <summary>
    /// 空正文且无语义描述的图形/表格/印章段计入诊断：这类段在索引里等于不存在。
    /// 该计数只进诊断，用于解释“为什么图搜不到”，不改变输出。
    /// </summary>
    public static void ReportSkippedRegions(RegionAssemblyContext ctx, RegionAssemblyDraft draft)
    {
        foreach (var section in draft.Sections)
        {
            if (section.Kind is DocumentSectionKind.Figure or DocumentSectionKind.Table
                or DocumentSectionKind.Seal
                && section.Text.Length == 0 && string.IsNullOrEmpty(section.SemanticDescription))
            {
                ctx.Tally.SkippedRegionCount++;
            }
        }
    }
}
