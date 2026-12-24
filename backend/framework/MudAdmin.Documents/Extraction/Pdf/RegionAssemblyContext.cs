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
