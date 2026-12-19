using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Layout;

namespace MudAdmin.Documents.Extraction.Pdf;

/// <summary>
/// 图注吸附：图片在图注上方且阅读序相邻时合并为一段（图在前、注在后），否则各自成段。
/// </summary>
internal static class FigureCaptionBinder
{
    public static void Bind(RegionAssemblyContext ctx, RegionAssemblyDraft draft)
    {
        var regions = ctx.Layout!.Regions;
        var order = RegionOrderer.Order(regions);
        var position = new int[regions.Count];
        for (var i = 0; i < order.Count; i++)
        {
            position[order[i]] = i;
        }

        for (var index = 0; index < regions.Count; index++)
        {
            if (regions[index].Kind != DocumentRegionKind.FigureCaption || draft.Consumed[index])
            {
                continue;
            }
            var figureIndex = PdfRegionAssembler.MatchFigure(regions, index, position);
            if (figureIndex < 0)
            {
                continue;
            }
            if (!TryMerge(ctx, draft, regions, index, figureIndex))
            {
                continue;
            }
            draft.Consumed[index] = true;
            draft.Consumed[figureIndex] = true;
            RemoveRegionSpans(draft.BodySpans, regions, index, figureIndex);
        }
    }

    private static bool TryMerge(RegionAssemblyContext ctx, RegionAssemblyDraft draft,
        IReadOnlyList<DocumentLayoutRegion> regions, int captionIndex, int figureIndex)
    {
        var figureInside = PdfRegionAssembler.SpansInRegion(draft.BodySpans, regions[figureIndex]);
        var captionInside = PdfRegionAssembler.SpansInRegion(draft.BodySpans, regions[captionIndex]);
        var figureText = string.Join('\n', PdfTextLines.GroupLines(figureInside).Select(line => line.Text));
        var captionText = string.Join('\n', PdfTextLines.GroupLines(captionInside).Select(line => line.Text));
        if (figureText.Length == 0 && captionText.Length == 0)
        {
            return false;
        }

        var text = figureText.Length == 0 ? captionText
            : captionText.Length == 0 ? figureText
            : figureText + "\n" + captionText;
        var heading = captionText.Length == 0 ? null : PdfRegionAssembler.FirstLine(captionText);
        draft.FigureMerges[figureIndex] = PdfRegionAssembler.WithConfidence(
            new DocumentSection(text, heading, Page: ctx.PageNumber,
                Top: regions[figureIndex].Top, Left: regions[figureIndex].Left,
                Kind: DocumentSectionKind.Figure),
            PdfRegionAssembler.MergeSpans(figureInside, captionInside));
        return true;
    }

    private static void RemoveRegionSpans(List<TextSpan> spans, IReadOnlyList<DocumentLayoutRegion> regions,
        params int[] indexes)
    {
        foreach (var index in indexes)
        {
            var region = regions[index];
            spans.RemoveAll(span => PdfRegionAssembler.InBox(span.CenterX, span.CenterY,
                region.Left, region.Top, region.Right, region.Bottom));
        }
    }
}
