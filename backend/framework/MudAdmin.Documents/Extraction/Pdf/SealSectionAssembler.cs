using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Documents.Extraction.Pdf;

/// <summary>
/// 印章段装配：识别结果由调用方预先算好（异步），此处只做定位、去重与独立成段。
/// 印章文字已出现在整页 OCR 行里，以识别结果为准，不重复进正文。
/// </summary>
internal static class SealSectionAssembler
{
    public static void Build(RegionAssemblyContext ctx, RegionAssemblyDraft draft)
    {
        var regions = ctx.Layout!.Regions;
        foreach (var (index, sealText) in ctx.SealTexts)
        {
            if (index < 0 || index >= regions.Count || string.IsNullOrWhiteSpace(sealText))
            {
                continue;
            }

            var region = regions[index];
            draft.BodySpans.RemoveAll(span => PdfRegionAssembler.InBox(span.CenterX, span.CenterY,
                region.Left, region.Top, region.Right, region.Bottom));
            draft.SealSections[index] = new DocumentSection(sealText, Page: ctx.PageNumber,
                Top: region.Top, Left: region.Left, Kind: DocumentSectionKind.Seal,
                RegionLabel: region.RawLabel, SemanticDescription: PdfRegionAssembler.DescriptionOf(ctx, region));
            ctx.Tally.SealCount++;
            draft.Consumed[index] = true;
        }
    }
}
