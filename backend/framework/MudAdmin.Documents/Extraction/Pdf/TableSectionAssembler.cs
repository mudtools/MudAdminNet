using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Layout;
using MudAdmin.Documents.Extraction.Tables;

namespace MudAdmin.Documents.Extraction.Pdf;

/// <summary>
/// 表格段装配：官方 Merge（结构可用）→ 无线表聚类回退 → 区域文本降级，三段都保证“内容不丢”。
/// </summary>
internal static class TableSectionAssembler
{
    public static void Build(RegionAssemblyContext ctx, RegionAssemblyDraft draft)
    {
        var layout = ctx.Layout!;
        var regions = layout.Regions;
        foreach (var table in layout.Tables ?? [])
        {
            var regionIndex = PdfRegionAssembler.FindTableRegion(regions, table);
            if (regionIndex >= 0)
            {
                draft.Consumed[regionIndex] = true;
            }
            draft.TableBounds.Add(table);

            if (TryProduce(ctx, table, out var text, out var html))
            {
                var section = ProducedSection(ctx, table, regionIndex, regions, text, html);
                AddStructured(draft, section, regionIndex);
                ctx.Tally.TableCount++;
                continue;
            }

            ctx.Tally.Reason("table-degraded");
            AppendDegraded(ctx, draft, table, regionIndex, regions);
        }
    }

    /// <summary>官方结构还原优先，其次无线表聚类；两者都失败返回 false 走区域文本降级。</summary>
    private static bool TryProduce(RegionAssemblyContext ctx, DocumentLayoutTable table,
        out string text, out string? html)
    {
        text = string.Empty;
        html = null;
        if (table.Structure is not null && table.RowCount > 1 && table.ColumnCount > 1
            && TableOfficialRenderer.TryRender(table, ctx.Spans,
                new PageGeometry(ctx.PageImage.PageWidth, ctx.PageImage.PageHeight,
                    ctx.PageImage.PixelWidth, ctx.PageImage.PixelHeight),
                out var renderedHtml, out var renderedText))
        {
            text = renderedText;
            html = renderedHtml;
            return true;
        }

        if (table.Kind == DocumentTableKind.Wireless)
        {
            var grid = TableWirelessText.Build(table, ctx.Spans);
            if (grid is not null)
            {
                text = grid;
                return true;
            }
        }
        return false;
    }

    private static DocumentSection ProducedSection(RegionAssemblyContext ctx, DocumentLayoutTable table,
        int regionIndex, IReadOnlyList<DocumentLayoutRegion> regions, string text, string? html)
    {
        var anchor = PdfRegionAssembler.FirstSpanIn(ctx.Spans, table.Left, table.Top, table.Right, table.Bottom);
        var hasRegion = regionIndex >= 0;
        var section = new DocumentSection(text, Page: ctx.PageNumber, Html: html,
            Top: anchor?.Top ?? table.Top, Left: anchor?.Left ?? table.Left,
            Kind: DocumentSectionKind.Table,
            RegionLabel: hasRegion ? regions[regionIndex].RawLabel : null,
            SemanticDescription: hasRegion ? PdfRegionAssembler.DescriptionOf(ctx, regions[regionIndex]) : null);
        return PdfRegionAssembler.WithConfidence(section,
            hasRegion ? PdfRegionAssembler.SpansInRegion(ctx.Spans, regions[regionIndex]) : null);
    }

    private static void AppendDegraded(RegionAssemblyContext ctx, RegionAssemblyDraft draft,
        DocumentLayoutTable table, int regionIndex, IReadOnlyList<DocumentLayoutRegion> regions)
    {
        var regionText = regionIndex >= 0 ? PdfRegionAssembler.JoinRegion(ctx.Spans, regions[regionIndex]) : string.Empty;
        if (regionText.Length == 0)
        {
            return;
        }

        var degraded = PdfRegionAssembler.WithConfidence(
            new DocumentSection(regionText, Page: ctx.PageNumber,
                Top: regions[regionIndex].Top, Left: regions[regionIndex].Left,
                Kind: DocumentSectionKind.Table,
                RegionLabel: regions[regionIndex].RawLabel,
                SemanticDescription: PdfRegionAssembler.DescriptionOf(ctx, regions[regionIndex])),
            PdfRegionAssembler.SpansInRegion(ctx.Spans, regions[regionIndex]));
        AddStructured(draft, degraded, regionIndex);
    }

    private static void AddStructured(RegionAssemblyDraft draft, DocumentSection section, int regionIndex)
    {
        if (regionIndex >= 0)
        {
            draft.TableSections[regionIndex] = section;
        }
        else
        {
            draft.Sections.Add(section);
        }
    }
}
